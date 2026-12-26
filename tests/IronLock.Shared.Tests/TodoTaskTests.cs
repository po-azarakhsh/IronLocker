using IronLock.Tracking;

namespace IronLock.Shared.Tests;

public sealed class TodoTaskTests
{
    private static readonly DateTimeOffset Origin = new(2026, 12, 26, 10, 0, 0, TimeSpan.FromHours(3.5));
    private static readonly DateOnly Day = DateOnly.FromDateTime(Origin.Date);
    private static Moment At(int minutes, int ms = 0) => new(
        Origin.AddMinutes(minutes).AddMilliseconds(ms),
        10_000L + minutes * 60_000L + ms,
        "boot-1");

    [Fact]
    public void AddCompleteRestoreRenameDeleteAndClearArchive()
    {
        using var store = new ActivityStore(":memory:");
        foreach (var bad in new[] { "", "   ", "line\nbreak", new string('x', TodoTask.MaxTitleLength + 1) })
            Assert.Throws<ArgumentException>(() => store.AddTask(bad, At(0)));

        var s1 = store.AddTask("  Write chapter 4  ", At(0));
        var t1 = Assert.Single(s1.Active);
        Assert.Equal("Write chapter 4", t1.Title);
        Assert.Empty(s1.Archived);

        var s2 = store.AddTask("Send summary", At(10));
        Assert.Equal(2, s2.Active.Length);

        var renamed = store.RenameTask(t1.Id, "Finish chapter 4");
        Assert.Equal("Finish chapter 4", renamed.Active[0].Title);

        var archived = store.SetTaskCompleted(t1.Id, true, At(45));
        Assert.Single(archived.Active);
        var done = Assert.Single(archived.Archived);
        Assert.Equal("Finish chapter 4", done.Title);
        Assert.Equal(45 * 60_000L, done.CompletionMs);

        // Clearing Usage must leave both active and archived tasks untouched.
        store.ClearUsage();
        Assert.Single(store.Tasks().Active);
        Assert.Single(store.Tasks().Archived);

        var restored = store.SetTaskCompleted(t1.Id, false, At(50));
        Assert.Equal(2, restored.Active.Length);
        Assert.Empty(restored.Archived);

        store.SetTaskCompleted(t1.Id, true, At(60));
        var cleared = store.ClearArchivedTasks();
        Assert.Single(cleared.Active);
        Assert.Empty(cleared.Archived);

        var afterDelete = store.DeleteTask(s2.Active[1].Id, At(65));
        Assert.Empty(afterDelete.Active);
    }

    [Fact]
    public void HourlyReminderFiresEveryHourWhilePendingAndStopsWhenAllCompleted()
    {
        using var store = new ActivityStore(":memory:");
        Assert.Equal(new TaskReminderSettings(60, true), store.Tasks().Reminder);
        Assert.Null(store.PollTaskReminder(At(0)));
        Assert.Null(store.TaskReminderNextMs(At(0)));

        var added = store.AddTask("First task", At(0));
        var second = store.AddTask("Second task", At(5));
        Assert.Null(store.PollTaskReminder(At(59, 59_999)));

        var firstAlert = store.PollTaskReminder(At(60));
        Assert.NotNull(firstAlert);
        Assert.Equal(2, firstAlert.PendingCount);
        Assert.Equal(["First task", "Second task"], firstAlert.SampleTitles);
        Assert.Equal(60, firstAlert.IntervalMinutes);
        Assert.Null(store.PollTaskReminder(At(60, 500)));

        // Completing one of two tasks keeps the hourly anchor running uninterrupted.
        store.SetTaskCompleted(added.Active[0].Id, true, At(90));
        Assert.Null(store.PollTaskReminder(At(119)));
        var secondAlert = store.PollTaskReminder(At(120));
        Assert.NotNull(secondAlert);
        Assert.Equal(1, secondAlert.PendingCount);
        Assert.Equal(["Second task"], secondAlert.SampleTitles);

        // Completing the final pending task stops all reminders until a new task is added.
        store.SetTaskCompleted(second.Active[1].Id, true, At(130));
        Assert.Null(store.PollTaskReminder(At(180)));
        Assert.Null(store.TaskReminderNextMs(At(180)));

        store.AddTask("Fresh task", At(200));
        Assert.Null(store.PollTaskReminder(At(259)));
        var freshAlert = store.PollTaskReminder(At(260));
        Assert.NotNull(freshAlert);
        Assert.Equal(["Fresh task"], freshAlert.SampleTitles);
    }

    [Fact]
    public void StartupBaselineDoesNotReplayMissedAlertsAndPersistsPreference()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        try
        {
            using (var store = new ActivityStore(path))
            {
                store.AddTask("Persistent task", At(0));
                store.SetTaskReminder(new(45, true), At(0));
                Assert.Equal(1, store.PollTaskReminder(At(45))!.PendingCount);
            }
            using (var reopened = new ActivityStore(path))
            {
                Assert.Equal(new TaskReminderSettings(45, true), reopened.Tasks().Reminder);
                // First poll after restart sets baseline without replaying old alerts.
                Assert.Null(reopened.PollTaskReminder(At(180)));
                Assert.Null(reopened.PollTaskReminder(At(224)));
                Assert.Equal(1, reopened.PollTaskReminder(At(225))!.PendingCount);
                reopened.SetTaskReminder(new(45, false), At(226));
            }
            using var disabled = new ActivityStore(path);
            Assert.Equal(new TaskReminderSettings(45, false), disabled.Tasks().Reminder);
            Assert.Null(disabled.PollTaskReminder(At(300)));
            Assert.Null(disabled.PollTaskReminder(At(360)));
            disabled.SetTaskReminder(new(45, true), At(360));
            Assert.Null(disabled.PollTaskReminder(At(360)));
            Assert.Equal(1, disabled.PollTaskReminder(At(405))!.PendingCount);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void DelayedTickAcrossSleepFiresOnceAndRejectsInvalidIntervals()
    {
        using var store = new ActivityStore(":memory:");
        Assert.Throws<ArgumentOutOfRangeException>(() => store.SetTaskReminder(new(0), At(0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => store.SetTaskReminder(new(-10), At(0)));

        store.AddTask("Long waiting task", At(0));
        Assert.Equal(1, store.PollTaskReminder(At(200))!.PendingCount);
        Assert.Null(store.PollTaskReminder(At(201)));
        Assert.Equal(1, store.PollTaskReminder(At(240))!.PendingCount);
    }

    [Fact]
    public void TaskReportCalculatesPeriodStatsDailyBarsAndExportsMarkdownAndCsv()
    {
        using var store = new ActivityStore(":memory:");
        var yesterday = At(-1440);
        var t1 = store.AddTask("Old task", yesterday).Active[0];
        store.SetTaskCompleted(t1.Id, true, At(-1410)); // 30m completion yesterday

        var t2 = store.AddTask("Review, \"ch. 4\"", At(0)).Active[0];
        store.SetTaskCompleted(t2.Id, true, At(60)); // 60m completion today

        store.AddTask("Prepare slides", At(15)); // Still active

        var week = store.TaskReport(Day.AddDays(-6), Day, Day, 7);
        Assert.Equal(3, week.CreatedInPeriod);
        Assert.Equal(2, week.CompletedInPeriod);
        Assert.Equal(1, week.ActiveCount);
        Assert.Equal(2, week.ArchivedCount);
        Assert.Equal(200d / 3, week.CompletionRate!.Value, 6);
        Assert.Equal(45 * 60_000L, week.AverageCompletionMs);
        Assert.Equal(7, week.Days.Length);
        Assert.Equal(new TaskDayStats(Day.AddDays(-1), 1, 1), week.Days[^2]);
        Assert.Equal(new TaskDayStats(Day, 2, 1), week.Days[^1]);

        var todayOnly = store.TaskReport(Day, Day, Day, 7);
        Assert.Equal(2, todayOnly.CreatedInPeriod);
        Assert.Equal(1, todayOnly.CompletedInPeriod);
        Assert.Equal(50d, todayOnly.CompletionRate!.Value, 6);
        Assert.Equal(60 * 60_000L, todayOnly.AverageCompletionMs);

        string md = store.FormatTaskReportMarkdown(Day.AddDays(-6), Day, "Last 7 days", At(90).Local);
        Assert.Contains("# IronLock Task Report (Last 7 days)", md);
        Assert.Contains("- [ ] Prepare slides", md);
        Assert.Contains("- [x] Review, \"ch. 4\"", md);

        string csv = store.FormatTaskReportCsv(Day.AddDays(-6), Day);
        Assert.Contains("Id,Status,Title,Created,Completed,DurationMinutes", csv);
        Assert.Contains("\"Review, \"\"ch. 4\"\"\"", csv);
        Assert.Contains("Pending,Prepare slides", csv);
    }
}
