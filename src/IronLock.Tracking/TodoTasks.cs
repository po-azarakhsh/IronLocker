using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;

namespace IronLock.Tracking;

public sealed record TodoTask(long Id, string Title, DateTimeOffset Created, DateTimeOffset? Completed)
{
    public const int MaxTitleLength = 160;
    public bool IsCompleted => Completed.HasValue;
    public long? CompletionMs => Completed.HasValue
        ? Math.Max(0, (Completed.Value - Created).Ticks / TimeSpan.TicksPerMillisecond)
        : null;
}

public sealed record TaskReminderSettings(int Minutes = 60, bool Enabled = true)
{
    public long IntervalMs => Minutes * 60_000L;
    public long UntilNext(long elapsedMs) => IntervalMs - elapsedMs % IntervalMs;
}

public sealed record TaskReminderAlert(int PendingCount, string[] SampleTitles, int IntervalMinutes);

public readonly record struct TaskDayStats(DateOnly Date, int Created, int Completed);

public sealed record TaskSummary(
    DateOnly From,
    DateOnly Through,
    int CreatedInPeriod,
    int CompletedInPeriod,
    int ActiveCount,
    int ArchivedCount,
    double? CompletionRate,
    long? AverageCompletionMs,
    TaskDayStats[] Days);

public sealed record TodoSnapshot(TodoTask[] Active, TodoTask[] Archived, TaskReminderSettings Reminder);

public sealed partial class ActivityStore
{
    private TaskReminderSettings taskReminder = new();
    private int pendingTaskCount;
    private string[] pendingTaskTitles = [];
    private Moment? taskReminderOrigin;
    private long lastTaskInterval;

    private static DateTimeOffset ParseStamp(string text) =>
        DateTimeOffset.ParseExact(text, "O", CultureInfo.InvariantCulture);

    private static string FormatStamp(DateTimeOffset stamp) =>
        stamp.ToString("O", CultureInfo.InvariantCulture);

    private static string ValidateTaskTitle(string input)
    {
        var title = input.Trim().Normalize();
        if (title.Length is 0 or > TodoTask.MaxTitleLength || title.Any(char.IsControl))
            throw new ArgumentException($"Enter a task with 1 to {TodoTask.MaxTitleLength} characters.");
        return title;
    }

    private void LoadTasks()
    {
        using (var cmd = Command("SELECT name,value FROM preferences WHERE name IN ('task_reminder_minutes','task_reminders')"))
        using (var row = cmd.ExecuteReader())
        {
            while (row.Read())
            {
                var value = row.GetInt64(1);
                if (row.GetString(0) == "task_reminders")
                    taskReminder = taskReminder with { Enabled = value != 0 };
                else if (value is > 0 and <= int.MaxValue)
                    taskReminder = taskReminder with { Minutes = (int)value };
            }
        }
        RefreshPendingTaskCache();
        // Establish startup baseline on first PollTaskReminder without replaying missed alerts.
        taskReminderOrigin = null;
        lastTaskInterval = 0;
    }

    private void RefreshPendingTaskCache(SqliteTransaction? tx = null)
    {
        using (var count = Command("SELECT COUNT(*) FROM todo_tasks WHERE completed IS NULL", tx))
            pendingTaskCount = Convert.ToInt32(count.ExecuteScalar());
        List<string> titles = [];
        using (var sample = Command("SELECT title FROM todo_tasks WHERE completed IS NULL ORDER BY id ASC LIMIT 3", tx))
        using (var rows = sample.ExecuteReader())
            while (rows.Read()) titles.Add(rows.GetString(0));
        pendingTaskTitles = titles.ToArray();
    }

    private void SyncTaskReminderAnchor(int previousCount, Moment now)
    {
        if (pendingTaskCount == 0)
        {
            taskReminderOrigin = null;
            lastTaskInterval = 0;
        }
        else if (previousCount == 0 || taskReminderOrigin == null)
        {
            taskReminderOrigin = now;
            lastTaskInterval = 0;
        }
    }

    private long ElapsedTaskReminderMs(Moment now)
    {
        if (taskReminderOrigin is not { } origin) return 0;
        if (origin.Boot.Length != 0 && origin.Boot == now.Boot && now.Tick >= origin.Tick)
            return now.Tick - origin.Tick;
        return Math.Max(0, (now.Local - origin.Local).Ticks / TimeSpan.TicksPerMillisecond);
    }

    private TodoSnapshot ReadTasks(SqliteTransaction? tx = null)
    {
        List<TodoTask> active = [];
        List<TodoTask> archived = [];
        using (var cmd = Command("SELECT id,title,created,completed FROM todo_tasks ORDER BY id ASC", tx))
        using (var rows = cmd.ExecuteReader())
        {
            while (rows.Read())
            {
                var task = new TodoTask(
                    rows.GetInt64(0),
                    rows.GetString(1),
                    ParseStamp(rows.GetString(2)),
                    rows.IsDBNull(3) ? null : ParseStamp(rows.GetString(3)));
                if (task.IsCompleted) archived.Add(task);
                else active.Add(task);
            }
        }
        archived.Sort((a, b) =>
        {
            int byCompleted = b.Completed!.Value.CompareTo(a.Completed!.Value);
            return byCompleted != 0 ? byCompleted : b.Id.CompareTo(a.Id);
        });
        return new(active.ToArray(), archived.ToArray(), taskReminder);
    }

    public TodoSnapshot Tasks()
    {
        lock (gate) return ReadTasks();
    }

    public TodoSnapshot AddTask(string title, Moment now)
    {
        var clean = ValidateTaskTitle(title);
        lock (gate)
        {
            int before = pendingTaskCount;
            using var tx = db.BeginTransaction();
            using var cmd = Command("INSERT INTO todo_tasks(title,created) VALUES($title,$created)", tx);
            cmd.Parameters.AddWithValue("$title", clean);
            cmd.Parameters.AddWithValue("$created", FormatStamp(now.Local));
            cmd.ExecuteNonQuery();
            RefreshPendingTaskCache(tx);
            tx.Commit();
            SyncTaskReminderAnchor(before, now);
            return ReadTasks();
        }
    }

    public TodoSnapshot RenameTask(long id, string title)
    {
        var clean = ValidateTaskTitle(title);
        lock (gate)
        {
            using var tx = db.BeginTransaction();
            using var cmd = Command("UPDATE todo_tasks SET title=$title WHERE id=$id", tx);
            cmd.Parameters.AddWithValue("$title", clean);
            cmd.Parameters.AddWithValue("$id", id);
            if (cmd.ExecuteNonQuery() == 0) throw new ArgumentException("Task not found.");
            RefreshPendingTaskCache(tx);
            tx.Commit();
            return ReadTasks();
        }
    }

    public TodoSnapshot SetTaskCompleted(long id, bool completed, Moment now)
    {
        lock (gate)
        {
            int before = pendingTaskCount;
            using var tx = db.BeginTransaction();
            using var cmd = Command("UPDATE todo_tasks SET completed=$completed WHERE id=$id", tx);
            cmd.Parameters.AddWithValue("$completed", completed ? FormatStamp(now.Local) : DBNull.Value);
            cmd.Parameters.AddWithValue("$id", id);
            if (cmd.ExecuteNonQuery() == 0) throw new ArgumentException("Task not found.");
            RefreshPendingTaskCache(tx);
            tx.Commit();
            SyncTaskReminderAnchor(before, now);
            return ReadTasks();
        }
    }

    public TodoSnapshot DeleteTask(long id, Moment now)
    {
        lock (gate)
        {
            int before = pendingTaskCount;
            using var tx = db.BeginTransaction();
            using var cmd = Command("DELETE FROM todo_tasks WHERE id=$id", tx);
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
            RefreshPendingTaskCache(tx);
            tx.Commit();
            SyncTaskReminderAnchor(before, now);
            return ReadTasks();
        }
    }

    public TodoSnapshot ClearArchivedTasks()
    {
        lock (gate)
        {
            using var cmd = Command("DELETE FROM todo_tasks WHERE completed IS NOT NULL");
            cmd.ExecuteNonQuery();
            return ReadTasks();
        }
    }

    public void SetTaskReminder(TaskReminderSettings settings, Moment now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(settings.Minutes);
        lock (gate)
        {
            if (settings == taskReminder) return;
            using var cmd = Command("""
                INSERT OR REPLACE INTO preferences(name,value)
                VALUES('task_reminder_minutes',$minutes),('task_reminders',$enabled)
                """);
            cmd.Parameters.AddWithValue("$minutes", settings.Minutes);
            cmd.Parameters.AddWithValue("$enabled", settings.Enabled ? 1 : 0);
            cmd.ExecuteNonQuery();
            taskReminder = settings;
            if (pendingTaskCount > 0)
            {
                taskReminderOrigin ??= now;
                lastTaskInterval = ElapsedTaskReminderMs(now) / settings.IntervalMs;
            }
            else
            {
                taskReminderOrigin = null;
                lastTaskInterval = 0;
            }
        }
    }

    // Non-blocking heartbeat poll. Never stalls WPF on SQLite.
    public TaskReminderAlert? PollTaskReminder(Moment now)
    {
        if (!Monitor.TryEnter(gate)) return null;
        try
        {
            if (disposed || !taskReminder.Enabled || pendingTaskCount == 0) return null;
            if (taskReminderOrigin == null)
            {
                taskReminderOrigin = now;
                lastTaskInterval = 0;
                return null;
            }
            long interval = ElapsedTaskReminderMs(now) / taskReminder.IntervalMs;
            if (interval <= lastTaskInterval) return null;
            lastTaskInterval = interval;
            return new(pendingTaskCount, pendingTaskTitles, taskReminder.Minutes);
        }
        finally { Monitor.Exit(gate); }
    }

    public long? TaskReminderNextMs(Moment now)
    {
        if (!Monitor.TryEnter(gate)) return null;
        try
        {
            if (disposed || !taskReminder.Enabled || pendingTaskCount == 0) return null;
            if (taskReminderOrigin == null) return taskReminder.IntervalMs;
            return taskReminder.UntilNext(ElapsedTaskReminderMs(now));
        }
        finally { Monitor.Exit(gate); }
    }

    public TaskSummary TaskReport(DateOnly from, DateOnly through, DateOnly chartEnd, int chartLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(chartLength);
        lock (gate)
        {
            var snapshot = ReadTasks();
            var all = snapshot.Active.Concat(snapshot.Archived).ToArray();
            var chartStart = chartEnd.AddDays(1 - chartLength);
            var createdByDay = new Dictionary<DateOnly, int>();
            var completedByDay = new Dictionary<DateOnly, int>();
            int createdInPeriod = 0, completedInPeriod = 0;
            long completionSumMs = 0;

            foreach (var task in all)
            {
                var createdDay = DateOnly.FromDateTime(task.Created.Date);
                if (createdDay >= from && createdDay <= through) createdInPeriod++;
                if (createdDay >= chartStart && createdDay <= chartEnd)
                    createdByDay[createdDay] = createdByDay.GetValueOrDefault(createdDay) + 1;

                if (task.Completed is { } done)
                {
                    var doneDay = DateOnly.FromDateTime(done.Date);
                    if (doneDay >= from && doneDay <= through)
                    {
                        completedInPeriod++;
                        completionSumMs += task.CompletionMs!.Value;
                    }
                    if (doneDay >= chartStart && doneDay <= chartEnd)
                        completedByDay[doneDay] = completedByDay.GetValueOrDefault(doneDay) + 1;
                }
            }

            int activeCount = snapshot.Active.Length;
            int archivedCount = snapshot.Archived.Length;
            int denominator = completedInPeriod + activeCount;
            double? rate = denominator > 0 ? 100d * completedInPeriod / denominator : null;
            long? avgMs = completedInPeriod > 0 ? completionSumMs / completedInPeriod : null;

            var days = new TaskDayStats[chartLength];
            for (int i = 0; i < chartLength; i++)
            {
                var date = chartStart.AddDays(i);
                days[i] = new(date, createdByDay.GetValueOrDefault(date), completedByDay.GetValueOrDefault(date));
            }
            return new(from, through, createdInPeriod, completedInPeriod, activeCount, archivedCount, rate, avgMs, days);
        }
    }

    public string FormatTaskReportMarkdown(DateOnly from, DateOnly through, string periodLabel, DateTimeOffset generatedAt)
    {
        lock (gate)
        {
            var snapshot = ReadTasks();
            var today = DateOnly.FromDateTime(generatedAt.Date);
            var summary = TaskReport(from, through, today, 7);
            var sb = new StringBuilder();
            sb.AppendLine($"# IronLock Task Report ({periodLabel})");
            sb.AppendLine();
            sb.AppendLine($"- Generated: {generatedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}");
            sb.AppendLine($"- Completed in period: {summary.CompletedInPeriod}");
            sb.AppendLine($"- Created in period: {summary.CreatedInPeriod}");
            sb.AppendLine($"- Remaining active: {summary.ActiveCount}");
            sb.AppendLine($"- Total archived: {summary.ArchivedCount}");
            sb.AppendLine($"- Completion rate: {(summary.CompletionRate.HasValue ? summary.CompletionRate.Value.ToString("0.#", CultureInfo.InvariantCulture) + "%" : "—")}");
            if (summary.AverageCompletionMs is long avg)
                sb.AppendLine($"- Average time to complete: {FormatDuration(avg)}");

            sb.AppendLine();
            sb.AppendLine("## Remaining Tasks");
            if (snapshot.Active.Length == 0) sb.AppendLine("- *(None)*");
            else foreach (var t in snapshot.Active)
                sb.AppendLine($"- [ ] {t.Title} *(created {t.Created.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)})*");

            var doneInPeriod = snapshot.Archived
                .Where(t => DateOnly.FromDateTime(t.Completed!.Value.Date) is var d && d >= from && d <= through)
                .ToArray();
            sb.AppendLine();
            sb.AppendLine($"## Completed ({periodLabel})");
            if (doneInPeriod.Length == 0) sb.AppendLine("- *(None)*");
            else foreach (var t in doneInPeriod)
                sb.AppendLine($"- [x] {t.Title} *(done {t.Completed!.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} · {FormatDuration(t.CompletionMs!.Value)})*");

            return sb.ToString();
        }
    }

    public string FormatTaskReportCsv(DateOnly from, DateOnly through)
    {
        static string Csv(string value) =>
            value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;

        lock (gate)
        {
            var snapshot = ReadTasks();
            var sb = new StringBuilder();
            sb.AppendLine("Id,Status,Title,Created,Completed,DurationMinutes");
            IEnumerable<TodoTask> rows = snapshot.Active.Concat(snapshot.Archived.Where(t =>
                DateOnly.FromDateTime(t.Completed!.Value.Date) is var d && d >= from && d <= through));
            foreach (var t in rows)
            {
                string status = t.IsCompleted ? "Completed" : "Pending";
                string created = t.Created.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                string completed = t.Completed?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "";
                string mins = t.CompletionMs.HasValue
                    ? (t.CompletionMs.Value / 60_000d).ToString("0.##", CultureInfo.InvariantCulture)
                    : "";
                sb.AppendLine($"{t.Id},{status},{Csv(t.Title)},{created},{completed},{mins}");
            }
            return sb.ToString();
        }
    }

    private static string FormatDuration(long ms)
    {
        var span = TimeSpan.FromMilliseconds(ms);
        if (span.TotalDays >= 1) return $"{(int)span.TotalDays}d {span.Hours}h {span.Minutes}m";
        if (span.TotalHours >= 1) return $"{(int)span.TotalHours}h {span.Minutes}m";
        if (span.TotalMinutes >= 1) return $"{span.Minutes}m";
        return $"{Math.Max(1, span.Seconds)}s";
    }
}
