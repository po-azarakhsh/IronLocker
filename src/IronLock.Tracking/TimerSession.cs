using System.Collections.Immutable;

namespace IronLock.Tracking;

public enum TimerKind { Focus, Break }
public enum TimerAction { StartFocus, StopFocus, StartBreak, StopBreak }

public readonly record struct Moment(DateTimeOffset Local, long Tick, string Boot)
{
    public static Moment Now(string boot) => new(DateTimeOffset.Now, Environment.TickCount64, boot);
}

public sealed record TimerSession(long Id, TimerKind Kind, Moment Start, DateTimeOffset? Stop, long? DurationMs)
{
    public long CategoryId { get; init; }
    internal long PriorFocusMs { get; init; }
    // The main clock and reminder continue across topic changes. History and
    // the session log count only this segment's Elapsed time.
    public long ContinuousElapsed(Moment now) => PriorFocusMs + Elapsed(now);

    public long Elapsed(Moment now)
    {
        if (DurationMs.HasValue) return DurationMs.Value;
        // A running stopwatch continues across closing the tray. After a reboot,
        // uptime has a different origin, so use the absolute timestamps instead.
        if (Start.Boot.Length != 0 && Start.Boot == now.Boot && now.Tick >= Start.Tick)
            return now.Tick - Start.Tick;
        return Math.Max(0, (now.Local - Start.Local).Ticks / TimeSpan.TicksPerMillisecond);
    }

    public static TimerKind? Next(TimerKind? active, TimerAction action) => (active,action) switch
    {
        (null or TimerKind.Break, TimerAction.StartFocus) => TimerKind.Focus,
        (TimerKind.Focus, TimerAction.StopFocus) => TimerKind.Break,
        (null or TimerKind.Focus, TimerAction.StartBreak) => TimerKind.Break,
        (TimerKind.Break, TimerAction.StopBreak) => null,
        _ => throw new InvalidOperationException("The timer has already changed. Refresh and try again.")
    };
}

public sealed record TimerReport(TimerSession? Focus, TimerSession? Break, TimerSession[] Rows, bool More)
{
    public TimerCategory[] Categories { get; init; } = [TimerCategory.Uncategorized];
    public long SelectedCategoryId { get; init; }
    internal ImmutableDictionary<long,TimerHistory> CategoryTotals { get; init; } = ImmutableDictionary<long,TimerHistory>.Empty;
    public CategoryHistory[] CategoriesAt(Moment now) => Categories.Select(category =>
    {
        var totals=CategoryTotals.GetValueOrDefault(category.Id,TimerHistory.Empty);
        if(Active is {} active && active.CategoryId==category.Id)
            totals=totals.Add(active.Kind,active.Start.Local,now.Local,active.Elapsed(now));
        return new CategoryHistory(category,totals);
    }).ToArray();

    public FocusReminderSettings Reminder { get; init; } = new();
    public TimerSession? Active => Focus is { Stop:null } ? Focus : Break is { Stop:null } ? Break : null;
    internal TimerHistory Completed { get; init; } = TimerHistory.Empty;
    public TimerHistory HistoryAt(Moment now) => Active is { } running
        ? Completed.Add(running.Kind, running.Start.Local, now.Local, running.Elapsed(now))
        : Completed;
}
