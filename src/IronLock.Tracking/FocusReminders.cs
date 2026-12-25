namespace IronLock.Tracking;

public sealed record FocusReminderSettings(int Minutes = 30, bool Enabled = true)
{
    public long IntervalMs => Minutes * 60_000L;
    public long UntilNext(long elapsedMs) => IntervalMs - elapsedMs % IntervalMs;
}

public sealed partial class ActivityStore
{
    private FocusReminderSettings reminder = new();
    private TimerSession? reminderFocus;
    private long? lastInterval;

    private void LoadReminders()
    {
        using (var cmd = Command("SELECT name,value FROM preferences WHERE name IN ('focus_minutes','focus_reminders')"))
        using (var row = cmd.ExecuteReader())
        {
            while (row.Read())
            {
                var value = row.GetInt64(1);
                if (row.GetString(0) == "focus_reminders")
                    reminder = reminder with { Enabled = value != 0 };
                else if (value is > 0 and <= int.MaxValue)
                    reminder = reminder with { Minutes = (int)value };
            }
        }
        reminderFocus = Latest(null) is { Kind: TimerKind.Focus } active ? active : null;
        // On startup the first sample establishes the baseline. Do not replay
        // notifications from before the tray was started.
        lastInterval = null;
    }

    public void SetReminder(FocusReminderSettings settings, Moment now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(settings.Minutes);
        lock (gate)
        {
            if (settings == reminder) return;
            using var cmd = Command("""
                INSERT OR REPLACE INTO preferences(name,value)
                VALUES('focus_minutes',$minutes),('focus_reminders',$enabled)
                """);
            cmd.Parameters.AddWithValue("$minutes", settings.Minutes);
            cmd.Parameters.AddWithValue("$enabled", settings.Enabled ? 1 : 0);
            cmd.ExecuteNonQuery();
            reminder = settings;
            lastInterval = reminderFocus?.ContinuousElapsed(now) / settings.IntervalMs;
        }
    }

    // Called by the desktop heartbeat, even with no visible Timer tab. Never
    // wait for a database operation on the UI thread or read SQLite here.
    public long? PollReminder(Moment now)
    {
        if (!Monitor.TryEnter(gate)) return null;
        try
        {
            if (disposed || !reminder.Enabled || reminderFocus == null) return null;
            long interval = reminderFocus.ContinuousElapsed(now) / reminder.IntervalMs;
            if (lastInterval == null) lastInterval = interval;
            if (interval <= lastInterval) return null;
            // A delayed tick can cross several boundaries. Notify just once.
            lastInterval = interval;
            return interval * reminder.Minutes;
        }
        finally { Monitor.Exit(gate); }
    }
}
