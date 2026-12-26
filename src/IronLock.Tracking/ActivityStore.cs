using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace IronLock.Tracking;

// This connection belongs to the interactive desktop user. Nothing here opens
// the enforcement database or sends commands to the Windows service.
public sealed partial class ActivityStore : IDisposable
{
    private readonly object gate = new();
    private readonly SqliteConnection db;
    private readonly UsageAccumulator usage = new();
    private TimerHistory completed = TimerHistory.Empty;
    private long lastCompleted;
    private volatile bool enabled;
    private volatile int generation;
    public int Generation => generation;
    private bool disposed;
    private long flushed;
    public const int PageSize = 12;
    public bool Enabled => enabled;

    public ActivityStore(string path)
    {
        db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource=path, Pooling=false, DefaultTimeout=2
        }.ToString());
        try
        {
            db.Open();
            using var setup=Command("""
                PRAGMA journal_mode=WAL;
                PRAGMA synchronous=NORMAL;
                CREATE TABLE IF NOT EXISTS timer_sessions (
                    id INTEGER PRIMARY KEY, kind INTEGER NOT NULL,
                    started TEXT NOT NULL, tick INTEGER NOT NULL, boot TEXT NOT NULL,
                    stopped TEXT, elapsed INTEGER);
                CREATE UNIQUE INDEX IF NOT EXISTS one_active ON timer_sessions((1)) WHERE stopped IS NULL;
                CREATE INDEX IF NOT EXISTS by_timer ON timer_sessions(kind,id);
                CREATE TABLE IF NOT EXISTS focus_lock_days (day INTEGER PRIMARY KEY);
                CREATE TABLE IF NOT EXISTS daily_usage (
                    day INTEGER NOT NULL, kind INTEGER NOT NULL, name TEXT NOT NULL, ms INTEGER NOT NULL,
                    PRIMARY KEY(day,kind,name));
                CREATE TABLE IF NOT EXISTS preferences (name TEXT PRIMARY KEY, value INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS timer_categories (
                    id INTEGER PRIMARY KEY, name TEXT NOT NULL, name_key TEXT NOT NULL UNIQUE);
                CREATE TABLE IF NOT EXISTS timer_session_categories (
                    session_id INTEGER PRIMARY KEY, category_id INTEGER NOT NULL, prior_focus_ms INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS todo_tasks (
                    id INTEGER PRIMARY KEY, title TEXT NOT NULL, created TEXT NOT NULL, completed TEXT);
                CREATE INDEX IF NOT EXISTS by_todo_state ON todo_tasks(completed,id);
                """);
            setup.ExecuteNonQuery();
            using var preference=Command("SELECT value FROM preferences WHERE name='track_usage'");
            enabled=preference.ExecuteScalar() is not 0L;
            LoadReminders();
            LoadTasks();
        }
        catch { db.Dispose(); throw; }
    }

    private SqliteCommand Command(string sql, SqliteTransaction? tx=null)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        var command=db.CreateCommand();
        command.CommandText=sql;
        command.Transaction=tx;
        return command;
    }

    private static TimerSession Read(SqliteDataReader row)
    {
        static DateTimeOffset Stamp(string text) => DateTimeOffset.ParseExact(text,"O",CultureInfo.InvariantCulture);
        return new(row.GetInt64(0),(TimerKind)row.GetInt32(1),
            new(Stamp(row.GetString(2)),row.GetInt64(3),row.GetString(4)),
            row.IsDBNull(5)?null:Stamp(row.GetString(5)),row.IsDBNull(6)?null:row.GetInt64(6));
    }

    private TimerSession? Latest(TimerKind? kind, SqliteTransaction? tx=null)
    {
        using var cmd=Command(TaggedSessions+(kind==null
            ? " WHERE stopped IS NULL"
            : " WHERE kind=$kind ORDER BY t.id DESC LIMIT 1"),tx);
        if (kind!=null) cmd.Parameters.AddWithValue("$kind",(int)kind);
        using var reader=cmd.ExecuteReader();
        return reader.Read() ? ReadTagged(reader) : null;
    }

    public TimerReport Timers(int page=0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(page);
        lock(gate)
        {
            // Sessions are appended in order, and only the newest row can be
            // open. Replay the existing log once, then only newly stopped rows.
            using (var history=Command(TaggedSessions+" WHERE t.id > $after AND stopped IS NOT NULL ORDER BY t.id"))
            {
                history.Parameters.AddWithValue("$after",lastCompleted);
                using var entries=history.ExecuteReader();
                while(entries.Read())
                {
                    var entry=ReadTagged(entries);
                    var bucket=categoryTotals.GetValueOrDefault(entry.CategoryId,TimerHistory.Empty);
                    categoryTotals=categoryTotals.SetItem(entry.CategoryId,
                        bucket.Add(entry.Kind,entry.Start.Local,entry.Stop!.Value,entry.DurationMs!.Value));
                    completed=completed.Add(entry.Kind,entry.Start.Local,entry.Stop!.Value,entry.DurationMs!.Value);
                    lastCompleted=entry.Id;
                }
            }
            List<TimerSession> rows=[];
            using var cmd=Command(TaggedSessions+" ORDER BY t.id DESC LIMIT $size OFFSET $skip");
            cmd.Parameters.AddWithValue("$size",PageSize+1);
            cmd.Parameters.AddWithValue("$skip",(long)page*PageSize);
            using (var result=cmd.ExecuteReader())
                while(result.Read()) rows.Add(ReadTagged(result));
            return new(Latest(TimerKind.Focus),Latest(TimerKind.Break),rows.Take(PageSize).ToArray(),rows.Count>PageSize)
                { Completed=completed, Reminder=reminder, Categories=ReadCategories(),
                  SelectedCategoryId=SelectedCategory(), CategoryTotals=categoryTotals };
        }
    }

    public TimerReport Switch(TimerAction action, long? expectedActiveId, Moment now)
    {
        lock(gate)
        {
            using var tx=db.BeginTransaction();
            var active=Latest(null,tx);
            if (active?.Id!=expectedActiveId)
                throw new InvalidOperationException("The timer changed. Refresh and try again.");
            var next=TimerSession.Next(active?.Kind,action);
            if (active!=null) StopSession(active,now,tx);
            if (next!=null) StartSession(next.Value,now,SelectedCategory(tx),0,tx);
            tx.Commit();
            reminderFocus=null;
            lastInterval=0;
            var report=Timers();
            if(next==TimerKind.Focus)reminderFocus=report.Active;
            return report;
        }
    }

    public void Observe(Moment now, ForegroundTarget? target, int? observedGeneration=null)
    {
        lock(gate)
        {
            // A browser read started before Clear or Pause may finish afterwards.
            if (disposed || !enabled || (observedGeneration!=null && observedGeneration!=generation)) return;
            if (target!=null)
            {
                // Validate again at the persistence boundary. No raw URL or full path can enter the tables.
                string name=Path.GetFileName(target.Executable);
                target=string.IsNullOrWhiteSpace(name) || name.Length>260 || name.Any(char.IsControl)
                    ? null : new(name, ForegroundTarget.Site(target.Domain));
            }
            usage.Sample(now,target);
            if (now.Tick-flushed>=10000)
            {
                Flush();
                flushed=now.Tick;
            }
        }
    }

    private void Flush()
    {
        if(usage.Pending.Count==0)return;
        using var tx=db.BeginTransaction();
        using var add=Command("""
            INSERT INTO daily_usage(day,kind,name,ms) VALUES($day,$kind,$name,$ms)
            ON CONFLICT(day,kind,name) DO UPDATE SET ms=ms+excluded.ms
            """,tx);
        var day=add.Parameters.Add("$day",SqliteType.Integer);
        var kind=add.Parameters.Add("$kind",SqliteType.Integer);
        var name=add.Parameters.Add("$name",SqliteType.Text);
        var ms=add.Parameters.Add("$ms",SqliteType.Integer);
        foreach(var (key,amount) in usage.Pending)
        {
            day.Value=key.Day.DayNumber;
            kind.Value=(int)key.Kind;
            name.Value=key.Name;
            ms.Value=amount;
            add.ExecuteNonQuery();
        }
        tx.Commit();
        usage.Pending.Clear();
    }

    public void SetEnabled(bool track)
    {
        lock(gate)
        {
            Flush();
            using var cmd=Command("INSERT OR REPLACE INTO preferences(name,value) VALUES('track_usage',$value)");
            cmd.Parameters.AddWithValue("$value",track?1:0);
            cmd.ExecuteNonQuery();
            usage.Reset();
            enabled=track;
            generation++;
        }
    }

    public void ClearUsage()
    {
        lock(gate)
        {
            using var cmd=Command("DELETE FROM daily_usage");
            cmd.ExecuteNonQuery();
            usage.Pending.Clear();
            usage.Reset();
            generation++;
        }
    }

    public UsageReport Usage(DateOnly from, DateOnly through)
    {
        lock(gate)
        {
            var totals=new Dictionary<(UsageKind Kind,string Name),long>();
            using var cmd=Command("""
                SELECT kind,name,SUM(ms) FROM daily_usage
                WHERE day BETWEEN $from AND $through GROUP BY kind,name
                """);
            cmd.Parameters.AddWithValue("$from",from.DayNumber);
            cmd.Parameters.AddWithValue("$through",through.DayNumber);
            using (var reader=cmd.ExecuteReader())
                while(reader.Read())
                    totals[((UsageKind)reader.GetInt32(0),reader.GetString(1))]=reader.GetInt64(2);
            foreach(var (key,value) in usage.Pending)
            {
                if(key.Day<from || key.Day>through)continue;
                var entry=(key.Kind,key.Name);
                totals[entry]=totals.GetValueOrDefault(entry)+value;
            }
            UsageRow[] Rows(UsageKind kind) => totals.Where(x=>x.Key.Kind==kind)
                .Select(x=>new UsageRow(x.Key.Kind,x.Key.Name,x.Value))
                .OrderByDescending(x=>x.Milliseconds).ThenBy(x=>x.Name,StringComparer.Ordinal).ToArray();
            return new(enabled,Rows(UsageKind.Application),Rows(UsageKind.Website));
        }
    }

    public void Dispose()
    {
        lock(gate)
        {
            if(disposed)return;
            try { Flush(); }
            finally { disposed=true; db.Dispose(); }
        }
    }
}
