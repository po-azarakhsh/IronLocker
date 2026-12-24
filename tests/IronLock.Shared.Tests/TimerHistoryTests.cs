using IronLock.Tracking;

namespace IronLock.Shared.Tests;

public sealed class TimerHistoryTests
{
    private static readonly DateTimeOffset Start=new(2026,12,24,23,50,0,TimeSpan.FromHours(3.5));
    private static readonly DateOnly Day=DateOnly.FromDateTime(Start.Date);
    private static Moment At(long ms)=>new(Start.AddMilliseconds(ms),ms+10000,"first");

    [Fact]
    public void EmptyHistoryStillHasOneRowPerDay()
    {
        using var store=new ActivityStore(":memory:");
        var empty=store.Timers().HistoryAt(At(0));
        var month=empty.Ending(Day,30);
        Assert.False(month.HasOlder);
        Assert.Equal(30,month.Days.Length);
        Assert.Equal(Day.AddDays(-29),month.Days.First().Date);
        Assert.Equal(Day,month.Days.Last().Date);
        Assert.All(month.Days,d=>Assert.Equal(0,d.Time.TotalMs));
        Assert.Equal(0,empty.AllTime.TotalMs);
    }

    [Fact]
    public void RunningTimeAccumulatesOnceEvenAfterSwitchingAndPaging()
    {
        using var store=new ActivityStore(":memory:");
        var first=store.Switch(TimerAction.StartFocus,null,At(0));
        Assert.Equal(new TimerTotals(30000,0),first.HistoryAt(At(30000)).AllTime);
        var second=store.Switch(TimerAction.StopFocus,first.Active!.Id,At(60000));
        Assert.Equal(new TimerTotals(60000,15000),second.HistoryAt(At(75000)).AllTime);
        var third=store.Switch(TimerAction.StartFocus,second.Active!.Id,At(90000));
        var now=At(100000);
        var expected=new TimerTotals(70000,30000);
        Assert.Equal(expected,third.HistoryAt(now).AllTime);
        Assert.Equal(expected,third.HistoryAt(now).On(Day));
        Assert.Equal(expected,store.Timers(1).HistoryAt(now).AllTime);
        Assert.Equal(new TimerTotals(30000,0),first.HistoryAt(At(30000)).AllTime);
    }

    [Fact]
    public void MidnightSplitsLiveAndCompletedTimeWithoutLosingMilliseconds()
    {
        using var store=new ActivityStore(":memory:");
        var work=store.Switch(TimerAction.StartFocus,null,At(599125));
        var tomorrow=Day.AddDays(1);
        var live=work.HistoryAt(At(600625));
        Assert.Equal(new TimerTotals(875,0),live.On(Day));
        Assert.Equal(new TimerTotals(625,0),live.On(tomorrow));
        var rest=store.Switch(TimerAction.StopFocus,work.Active!.Id,At(600625));
        var saved=rest.HistoryAt(At(605625));
        Assert.Equal(live.On(Day),saved.On(Day));
        Assert.Equal(new TimerTotals(625,5000),saved.On(tomorrow));
        Assert.Equal(6500,saved.AllTime.TotalMs);
    }

    [Fact]
    public void PreviousPeriodsAndLongSessionsUseTheEntireLog()
    {
        using var store=new ActivityStore(":memory:");
        const long day=86400000;
        var rest=store.Switch(TimerAction.StartBreak,null,At(0));
        var stop=store.Switch(TimerAction.StopBreak,rest.Active!.Id,At(9*day));
        var history=stop.HistoryAt(At(10*day));
        Assert.Equal(9*day,history.AllTime.BreakMs);
        var week=history.Ending(Day.AddDays(9),7);
        var earlier=history.Ending(Day.AddDays(2),7);
        Assert.True(week.HasOlder);
        Assert.False(earlier.HasOlder);
        Assert.Equal(7*day-600000,week.Total.BreakMs);
        Assert.Equal(history.AllTime,week.Total+earlier.Total);
        Assert.Equal(history.AllTime,history.Ending(Day.AddDays(9),30).Total);
    }

    [Fact]
    public void HistoryDoesNotDependOnVisibleRowsOrUsageRecording()
    {
        using var store=new ActivityStore(":memory:");
        store.SetEnabled(false);
        long? id=null;
        for(int i=0;i<32;i++)
            id=store.Switch(i%2==0?TimerAction.StartFocus:TimerAction.StopFocus,id,At(i*1000)).Active!.Id;
        store.Switch(TimerAction.StopBreak,id,At(32000));
        store.ClearUsage();
        foreach(int page in new[]{0,2,1,0})
        {
            var history=store.Timers(page).HistoryAt(At(33000));
            Assert.Equal(new TimerTotals(16000,16000),history.AllTime);
            Assert.Equal(history.AllTime,history.Ending(Day,7).Total);
        }
    }

    [Fact]
    public void ReadsOldSessionsAfterRestartAndCountsTimeAcrossBoots()
    {
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".db");
        try
        {
            using(var store=new ActivityStore(path))
            {
                var work=store.Switch(TimerAction.StartFocus,null,At(0));
                store.Switch(TimerAction.StopFocus,work.Active!.Id,At(300000));
            }
            using var next=new ActivityStore(path);
            var reboot=At(900000) with {Tick=50,Boot="second"};
            var report=next.Timers();
            var live=report.HistoryAt(reboot);
            Assert.Equal(new TimerTotals(300000,600000),live.AllTime);
            Assert.Equal(new TimerTotals(300000,300000),live.On(Day));
            Assert.Equal(new TimerTotals(0,300000),live.On(Day.AddDays(1)));
            var stopped=next.Switch(TimerAction.StopBreak,report.Active!.Id,reboot);
            Assert.Equal(live.AllTime,stopped.HistoryAt(reboot).AllTime);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ClockAdjustmentsCannotCreateOrLoseElapsedTime()
    {
        using var store=new ActivityStore(":memory:");
        var live=store.Switch(TimerAction.StartFocus,null,At(0));
        var jump=At(45000) with {Local=Start.AddDays(4)};
        var back=At(45000) with {Local=Start.AddDays(-1)};
        foreach(var moment in new[]{jump,back})
        {
            var history=live.HistoryAt(moment);
            Assert.Equal(45000,history.AllTime.FocusMs);
            Assert.Equal(history.AllTime,history.Ending(Day.AddDays(4),7).Total);
        }
    }
}
