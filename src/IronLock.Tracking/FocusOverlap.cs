using System.Collections.Immutable;

namespace IronLock.Tracking;

// Service history is newest first. It records lock starts and ends, but does
// not always record pass endings. Never infer overlap just from two nonzero totals.
public readonly record struct LockWindow(DateTime Start, DateTime End)
{
    public static IReadOnlyList<LockWindow> Reconstruct(DateTime now, int active,
        IEnumerable<(DateTime When, bool Started)> events)
    {
        var windows=new List<LockWindow>();
        var end=now;
        var last=now;
        foreach(var (when,started) in events)
        {
            if(when>last)return [];
            last=when;
            if(active==0)end=when;
            active+=started ? -1 : 1;
            if(active<0)return [];
            if(active==0 && end>when)windows.Add(new(when,end));
        }
        return windows;
    }
}

public sealed partial class ActivityStore
{
    private ImmutableHashSet<DateOnly>? confirmed;

    // Persist only the date of a verified intersection. A lock keeps counting
    // during a break, but a break can never qualify a day by itself.
    private void Confirm(DateOnly date)
    {
        using var cmd=Command("INSERT OR IGNORE INTO focus_lock_days(day) VALUES($day)");
        cmd.Parameters.AddWithValue("$day",date.DayNumber);
        cmd.ExecuteNonQuery();
        confirmed=confirmed!.Add(date);
    }

    public ImmutableHashSet<DateOnly> OverlapDays(DateTime stamp, bool locked,
        IReadOnlyDictionary<DateOnly,long> lockMs, IEnumerable<LockWindow>? recover=null)
    {
        lock(gate)
        {
            if(confirmed==null)
            {
                using var cmd=Command("SELECT day FROM focus_lock_days");
                using var rows=cmd.ExecuteReader();
                var days=ImmutableHashSet.CreateBuilder<DateOnly>();
                while(rows.Read())days.Add(DateOnly.FromDayNumber(rows.GetInt32(0)));
                confirmed=days.ToImmutable();
            }
            var today=DateOnly.FromDateTime(stamp);
            if(locked && !confirmed.Contains(today) && Latest(TimerKind.Focus) is {} focus &&
                focus.Start.Local.DateTime<stamp && (focus.Stop==null || stamp<focus.Stop.Value.DateTime))
                Confirm(today);
            if(recover!=null)RecoverOverlaps(stamp,lockMs,recover);
            return confirmed;
        }
    }

    private void RecoverOverlaps(DateTime now,IReadOnlyDictionary<DateOnly,long> lockMs,
        IEnumerable<LockWindow> history)
    {
        // Backfill older timers and time spent away from the desktop. For each
        // day, find the maximum amount of the lock that could fall OUTSIDE
        // Focus. If the service counted more, at least one overlap is certain.
        // Skip incomplete days at the retained history boundary and clock jumps.
        var windows=history.ToArray();
        if(windows.Length==0)return;
        var earliest=windows[^1].Start.Date;
        var focus=new List<(DateTime Start,DateTime End)>();
        using(var cmd=Command("SELECT * FROM timer_sessions WHERE kind=$kind AND (stopped IS NULL OR stopped >= $from) ORDER BY started"))
        {
            cmd.Parameters.AddWithValue("$kind",(int)TimerKind.Focus);
            cmd.Parameters.AddWithValue("$from",earliest.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture));
            using var rows=cmd.ExecuteReader();
            while(rows.Read())
            {
                var entry=Read(rows);
                var end=entry.Stop?.DateTime??now;
                if(end>earliest && end>entry.Start.Local.DateTime)
                    focus.Add((entry.Start.Local.DateTime,end));
            }
        }
        foreach(var (date,ms) in lockMs)
        {
            if(ms<=0 || confirmed!.Contains(date))continue;
            var midnight=date.ToDateTime(TimeOnly.MinValue);
            if(midnight<earliest || midnight>now)continue;
            var tomorrow=midnight.AddDays(1);
            double possible=0,inside=0;
            int segments=0;
            foreach(var window in windows)
            {
                var start=window.Start<midnight?midnight:window.Start;
                var end=window.End>tomorrow?tomorrow:window.End;
                if(end<=start)continue;
                segments++;
                possible+=(end-start).TotalMilliseconds;
                var cursor=start;
                foreach(var session in focus)
                {
                    if(session.Start>=end)break;
                    if(session.End<=cursor)continue;
                    if(session.Start>cursor)cursor=session.Start;
                    var stop=session.End<end?session.End:end;
                    inside+=(stop-cursor).TotalMilliseconds;
                    cursor=stop;
                }
            }
            // The service counts whole seconds. Allow for fractional start
            // and stop ticks without turning adjacent intervals into matches.
            var tolerance=segments*1000L;
            if(inside>0 && possible+tolerance>=ms && ms>possible-inside+tolerance)Confirm(date);
        }
    }
}
