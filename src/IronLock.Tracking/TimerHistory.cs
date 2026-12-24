using System.Collections.Immutable;

namespace IronLock.Tracking;

public readonly record struct TimerTotals(long FocusMs, long BreakMs)
{
    public long TotalMs => FocusMs + BreakMs;
    // The focus stopwatch can run independently from the lock. Keep the
    // actual ratio, including values above 100%, and never divide by zero.
    public double? ProductivityRate(long? lockMs) => lockMs is > 0 ? 100d * FocusMs / lockMs.Value : null;
    public long this[TimerKind kind] => kind == TimerKind.Focus ? FocusMs : BreakMs;
    public static TimerTotals operator +(TimerTotals a, TimerTotals b) =>
        new(a.FocusMs + b.FocusMs, a.BreakMs + b.BreakMs);
    internal static TimerTotals For(TimerKind kind, long ms) =>
        kind == TimerKind.Focus ? new(ms, 0) : new(0, ms);
}

public sealed record LockHistory(IReadOnlyDictionary<DateOnly,long> Milliseconds, IReadOnlySet<DateOnly> OverlapDays);

public readonly record struct TimerDay(DateOnly Date, TimerTotals Time, long? LockMs, bool HasOverlap)
{
    public double? ProductivityRate => HasOverlap ? Time.ProductivityRate(LockMs) : null;
}

public sealed record TimerPeriod(TimerDay[] Days, TimerTotals Total, bool HasOlder, long? LockMs,
    int MatchedDays, long MatchedFocusMs, long MatchedLockMs)
{
    public double? ProductivityRate => MatchedLockMs>0 ? 100d*MatchedFocusMs/MatchedLockMs : null;
}

// Immutable snapshots let WPF update the live session while the store adds
// newly completed sessions on a worker thread. Nothing is written back to the log.
public sealed class TimerHistory
{
    private readonly ImmutableDictionary<DateOnly, TimerTotals> days;
    private readonly DateOnly? first;
    public TimerTotals AllTime { get; }
    public static TimerHistory Empty { get; } = new(ImmutableDictionary<DateOnly, TimerTotals>.Empty, null, default);

    private TimerHistory(ImmutableDictionary<DateOnly, TimerTotals> days, DateOnly? first, TimerTotals allTime)
        => (this.days, this.first, AllTime) = (days, first, allTime);

    public TimerTotals On(DateOnly date) => days.GetValueOrDefault(date);

    public TimerDay Day(DateOnly date, LockHistory? locks)
    {
        var time=On(date);
        long? ms=locks?.Milliseconds.GetValueOrDefault(date);
        bool matched=ms>0 && time.FocusMs>0 && locks!.OverlapDays.Contains(date);
        return new(date,time,ms,matched);
    }

    public TimerPeriod Ending(DateOnly end, int length, LockHistory? locks = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        var start = end.AddDays(1 - length);
        var rows = new TimerDay[length];
        TimerTotals sum = default;
        long? locked = locks == null ? null : 0;
        int matched=0;
        long focusMs=0, lockMs=0;
        for (int i = 0; i < length; i++)
        {
            var date = start.AddDays(i);
            rows[i] = Day(date,locks);
            sum += rows[i].Time;
            locked += rows[i].LockMs;
            // Overlap qualifies a date. Use the complete daily durations, including
            // breaks spent under lock, rather than averaging daily percentages.
            if(!rows[i].HasOverlap)continue;
            matched++;
            focusMs+=rows[i].Time.FocusMs;
            lockMs+=rows[i].LockMs!.Value;
        }
        bool older = first < start || locks?.Milliseconds.Any(x => x.Key < start && x.Value > 0) == true;
        return new(rows, sum, older, locked, matched, focusMs, lockMs);
    }

    internal TimerHistory Add(TimerKind kind, DateTimeOffset start, DateTimeOffset stop, long elapsed)
    {
        var date = DateOnly.FromDateTime(start.Date);
        var last = DateOnly.FromDateTime(stop.Date);
        var earliest = first == null || date < first ? date : first;
        var result = days;
        long credited = 0;
        // Local dates select the buckets. Uptime remains authoritative for the
        // duration, even if the wall clock moved during the session.
        while (date < last && credited < elapsed)
        {
            var midnight = date.AddDays(1).ToDateTime(TimeOnly.MinValue);
            var zone = TimeZoneInfo.Local;
            var offset = zone.GetUtcOffset(start) == start.Offset && zone.GetUtcOffset(stop) == stop.Offset
                ? zone.GetUtcOffset(midnight) : start.Offset;
            var boundary = new DateTimeOffset(midnight, offset);
            var ms = Math.Clamp((boundary - start).Ticks / TimeSpan.TicksPerMillisecond, credited, elapsed);
            result = result.SetItem(date, result.GetValueOrDefault(date) + TimerTotals.For(kind, ms - credited));
            credited = ms;
            date = date.AddDays(1);
        }
        if (elapsed > credited)
            result = result.SetItem(date, result.GetValueOrDefault(date) + TimerTotals.For(kind, elapsed - credited));
        return new(result, earliest, AllTime + TimerTotals.For(kind, elapsed));
    }
}
