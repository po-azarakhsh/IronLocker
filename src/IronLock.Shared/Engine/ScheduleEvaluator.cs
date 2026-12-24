namespace IronLock.Shared;

public static class ScheduleEvaluator
{
    public static (DateTime Start, DateTime End)? Window(ScheduleRule schedule, DateTime now)
    {
        var start = now.Date.AddMinutes(schedule.Start);
        if (now < start) start = start.AddDays(-1);
        if ((schedule.Days & (1 << (int)start.DayOfWeek)) == 0) return null;
        var end = start.Date.AddMinutes(schedule.End);
        if (end <= start) end = end.AddDays(1);
        return now < end ? (start, end) : null;
    }

    public static bool Protected(ScheduleRule s, DateTime now) =>
        s.Protect && (Window(s, now) != null || Window(s, now.AddMinutes(5)) != null);
}
