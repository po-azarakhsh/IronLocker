namespace IronLock.Tracking;

public enum TimerKind { Focus, Break }
public enum TimerAction { StartFocus, StopFocus, StartBreak, StopBreak }

public readonly record struct Moment(DateTimeOffset Local, long Tick, string Boot)
{
    public static Moment Now(string boot) => new(DateTimeOffset.Now, Environment.TickCount64, boot);
}

public sealed record TimerSession(long Id, TimerKind Kind, Moment Start, DateTimeOffset? Stop, long? DurationMs)
{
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
    public FocusReminderSettings Reminder { get; init; } = new();
    public TimerSession? Active => Focus is { Stop:null } ? Focus : Break is { Stop:null } ? Break : null;
    internal TimerHistory Completed { get; init; } = TimerHistory.Empty;
    public TimerHistory HistoryAt(Moment now) => Active is { } running
        ? Completed.Add(running.Kind, running.Start.Local, now.Local, running.Elapsed(now))
        : Completed;
}
