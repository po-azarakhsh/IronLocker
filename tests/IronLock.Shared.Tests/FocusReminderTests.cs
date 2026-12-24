using IronLock.Tracking;

namespace IronLock.Shared.Tests;

public sealed class FocusReminderTests
{
    private static readonly DateTimeOffset Start=new(2026,12,24,23,42,0,TimeSpan.FromHours(3.5));
    private static Moment At(int minutes, int ms=0) => new(
        Start.AddMinutes(minutes).AddMilliseconds(ms), 10000L+minutes*60000L+ms, "boot");

    [Fact]
    public void RepeatsOncePerIntervalAcrossMidnightWithoutStoppingFocus()
    {
        using var store=new ActivityStore(":memory:");
        Assert.Null(store.PollReminder(At(0)));
        var report=store.Switch(TimerAction.StartFocus,null,At(0));
        Assert.Equal(new FocusReminderSettings(30,true),report.Reminder);
        Assert.Null(store.PollReminder(At(30,-1)));
        Assert.Equal(30,store.PollReminder(At(30)));
        Assert.Null(store.PollReminder(At(30,500)));
        Assert.Equal(60,store.PollReminder(At(60,235)));
        Assert.Equal(90,store.PollReminder(At(90)));
        Assert.Equal(report.Active,store.Timers().Active);
        Assert.Single(store.Timers().Rows);
    }

    [Fact]
    public void OnlyContinuousFocusCountsEvenWhenUsageRecordingIsOff()
    {
        using var store=new ActivityStore(":memory:");
        store.SetEnabled(false);
        var first=store.Switch(TimerAction.StartFocus,null,At(0));
        var rest=store.Switch(TimerAction.StopFocus,first.Active!.Id,At(29));
        Assert.Null(store.PollReminder(At(61)));
        var next=store.Switch(TimerAction.StartFocus,rest.Active!.Id,At(62));
        Assert.Null(store.PollReminder(At(63)));
        Assert.Null(store.PollReminder(At(92,-1)));
        Assert.Equal(30,store.PollReminder(At(92)));
        var pause=store.Switch(TimerAction.StartBreak,next.Active!.Id,At(93));
        store.Switch(TimerAction.StopBreak,pause.Active!.Id,At(94));
        Assert.Null(store.PollReminder(At(124)));
    }

    [Fact]
    public void ChangingIntervalMidSessionWaitsForNextMultipleAndSkipsMissedAlerts()
    {
        using var store=new ActivityStore(":memory:");
        store.Switch(TimerAction.StartFocus,null,At(0));
        store.SetReminder(new(25),At(40));
        Assert.Equal(10*60000L,store.Timers().Reminder.UntilNext(40*60000L));
        Assert.Null(store.PollReminder(At(40)));
        Assert.Equal(50,store.PollReminder(At(50)));
        Assert.Equal(150,store.PollReminder(At(159)));
        Assert.Null(store.PollReminder(At(160)));
        store.SetReminder(new(25,false),At(160));
        Assert.Null(store.PollReminder(At(175)));
        store.SetReminder(new(25),At(200));
        Assert.Null(store.PollReminder(At(200)));
        Assert.Equal(225,store.PollReminder(At(225)));
    }

    [Fact]
    public void ReopeningKeepsPreferenceAndDoesNotReplayOldReminders()
    {
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".db");
        try
        {
            using(var store=new ActivityStore(path))
            {
                store.SetReminder(new(17),At(0));
                store.Switch(TimerAction.StartFocus,null,At(0));
                Assert.Equal(17,store.PollReminder(At(17)));
            }
            using(var reopened=new ActivityStore(path))
            {
                Assert.Equal(new FocusReminderSettings(17),reopened.Timers().Reminder);
                Assert.Null(reopened.PollReminder(At(52)));
                Assert.Equal(68,reopened.PollReminder(At(68)));
                reopened.SetReminder(new(17,false),At(69));
                reopened.ClearUsage();
            }
            using var disabled=new ActivityStore(path);
            Assert.Equal(new FocusReminderSettings(17,false),disabled.Timers().Reminder);
            Assert.Null(disabled.PollReminder(At(70)));
            Assert.Null(disabled.PollReminder(At(85)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void InvalidIntervalsCannotReplaceExistingPreferenceOrResetTheTimer()
    {
        using var store=new ActivityStore(":memory:");
        store.SetReminder(new(1),At(0));
        store.Switch(TimerAction.StartFocus,null,At(0));
        Assert.Throws<ArgumentOutOfRangeException>(()=>store.SetReminder(new(0),At(1)));
        Assert.Throws<ArgumentOutOfRangeException>(()=>store.SetReminder(new(-1),At(1)));
        Assert.Equal(1,store.PollReminder(At(1)));
        store.SetReminder(new(int.MaxValue),At(1));
        Assert.Null(store.PollReminder(At(90)));
        Assert.True(store.Timers().Reminder.IntervalMs>int.MaxValue);
    }
}
