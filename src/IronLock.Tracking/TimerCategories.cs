using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace IronLock.Tracking;

public sealed record TimerCategory(long Id, string Name)
{
    public const int MaxNameLength=64;
    public static TimerCategory Uncategorized { get; } = new(0,"Uncategorized");
}

public sealed record CategoryHistory(TimerCategory Category, TimerHistory History);

public sealed partial class ActivityStore
{
    private ImmutableDictionary<long,TimerHistory> categoryTotals=ImmutableDictionary<long,TimerHistory>.Empty;

    // Older databases have no assignments. Keep all existing rows and map them
    // to the default category without rewriting personal history.
    private const string TaggedSessions="""
        SELECT t.id,t.kind,t.started,t.tick,t.boot,t.stopped,t.elapsed,
               COALESCE(c.category_id,0),COALESCE(c.prior_focus_ms,0)
        FROM timer_sessions t LEFT JOIN timer_session_categories c ON c.session_id=t.id
        """;

    private static TimerSession ReadTagged(SqliteDataReader row) =>
        Read(row) with { CategoryId=row.GetInt64(7), PriorFocusMs=row.GetInt64(8) };

    private TimerCategory[] ReadCategories()
    {
        List<TimerCategory> categories=[TimerCategory.Uncategorized];
        using var cmd=Command("SELECT id,name FROM timer_categories ORDER BY id");
        using var rows=cmd.ExecuteReader();
        while(rows.Read())categories.Add(new(rows.GetInt64(0),rows.GetString(1)));
        return categories.ToArray();
    }

    private long SelectedCategory(SqliteTransaction? tx=null)
    {
        using var cmd=Command("SELECT value FROM preferences WHERE name='timer_category'",tx);
        return cmd.ExecuteScalar() is long id ? id : 0;
    }

    private void StopSession(TimerSession active,Moment now,SqliteTransaction tx)
    {
        using var cmd=Command("UPDATE timer_sessions SET stopped=$stamp,elapsed=$ms WHERE id=$id",tx);
        cmd.Parameters.AddWithValue("$stamp",now.Local.ToString("O",CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$ms",active.Elapsed(now));
        cmd.Parameters.AddWithValue("$id",active.Id);
        cmd.ExecuteNonQuery();
    }

    private void StartSession(TimerKind kind,Moment now,long category,long priorFocusMs,SqliteTransaction tx)
    {
        using var cmd=Command("""
            INSERT INTO timer_sessions(kind,started,tick,boot) VALUES($kind,$stamp,$tick,$boot);
            INSERT INTO timer_session_categories(session_id,category_id,prior_focus_ms)
                VALUES(last_insert_rowid(),$category,$prior);
            """,tx);
        cmd.Parameters.AddWithValue("$kind",(int)kind);
        cmd.Parameters.AddWithValue("$stamp",now.Local.ToString("O",CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$tick",now.Tick);
        cmd.Parameters.AddWithValue("$boot",now.Boot);
        cmd.Parameters.AddWithValue("$category",category);
        cmd.Parameters.AddWithValue("$prior",priorFocusMs);
        cmd.ExecuteNonQuery();
    }

    private long SaveName(long? id,string input,SqliteTransaction tx)
    {
        var name=input.Trim().Normalize();
        if(name.Length is 0 or > TimerCategory.MaxNameLength || name.Any(char.IsControl))
            throw new ArgumentException($"Enter a name with 1 to {TimerCategory.MaxNameLength} characters.");
        var key=name.ToUpperInvariant();
        using var check=Command("SELECT id FROM timer_categories WHERE name_key=$key",tx);
        check.Parameters.AddWithValue("$key",key);
        if(key==TimerCategory.Uncategorized.Name.ToUpperInvariant() ||
            (check.ExecuteScalar() is long duplicate && duplicate!=id))
            throw new ArgumentException("That category already exists.");
        using var write=Command(id.HasValue
            ? "UPDATE timer_categories SET name=$name,name_key=$key WHERE id=$id RETURNING id"
            : "INSERT INTO timer_categories(name,name_key) VALUES($name,$key) RETURNING id",tx);
        write.Parameters.AddWithValue("$name",name);
        write.Parameters.AddWithValue("$key",key);
        if(id.HasValue)write.Parameters.AddWithValue("$id",id.Value);
        return write.ExecuteScalar() is long result ? result : throw new ArgumentException("Choose a custom category.");
    }

    public TimerReport RenameCategory(long id,string name)
    {
        lock(gate)
        {
            using var tx=db.BeginTransaction();
            SaveName(id,name,tx);
            tx.Commit();
            return Timers();
        }
    }

    public TimerReport CreateCategory(string name,long? expectedActiveId,Moment now) =>
        ChangeCategory(null,name,expectedActiveId,now);

    public TimerReport SelectCategory(long id,long? expectedActiveId,Moment now) =>
        ChangeCategory(id,null,expectedActiveId,now);

    private TimerReport ChangeCategory(long? id,string? name,long? expectedActiveId,Moment now)
    {
        lock(gate)
        {
            using var tx=db.BeginTransaction();
            var active=Latest(null,tx);
            if(active?.Id!=expectedActiveId)
                throw new InvalidOperationException("The timer changed. Refresh and try again.");
            var category=id??SaveName(null,name!,tx);
            if(id is not null and not 0)
            {
                using var check=Command("SELECT 1 FROM timer_categories WHERE id=$id",tx);
                check.Parameters.AddWithValue("$id",category);
                if(check.ExecuteScalar()==null)throw new ArgumentException("Choose an existing category.");
            }
            using var save=Command("INSERT OR REPLACE INTO preferences(name,value) VALUES('timer_category',$id)",tx);
            save.Parameters.AddWithValue("$id",category);
            save.ExecuteNonQuery();
            // A break belongs to the category it started in. Selecting a topic
            // during a break changes only the next Focus session.
            if(active is { Kind:TimerKind.Focus } && category!=active.CategoryId)
            {
                StopSession(active,now,tx);
                StartSession(TimerKind.Focus,now,category,active.ContinuousElapsed(now),tx);
            }
            tx.Commit();
            var report=Timers();
            if(active?.Kind==TimerKind.Focus)reminderFocus=report.Active;
            return report;
        }
    }
}
