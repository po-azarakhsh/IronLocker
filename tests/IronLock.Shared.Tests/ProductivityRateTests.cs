using IronLock.Tracking;

namespace IronLock.Shared.Tests;

public sealed class ProductivityRateTests
{
    private static readonly DateOnly Day=new(2026,12,24);
    private const long Minute=60000;
    private static Moment At(int minutes)=>new(
        new DateTimeOffset(2026,12,24,0,0,0,TimeSpan.Zero).AddMinutes(minutes),
        1440*Minute+minutes*Minute,"boot");

    [Fact]
    public void FocusIsDividedByActualLockTimeIndependentlyOfBreaks()
    {
        using var store=new ActivityStore(":memory:");
        var start=store.Switch(TimerAction.StartFocus,null,At(0));
        var pause=store.Switch(TimerAction.StopFocus,start.Active!.Id,At(45));
        var times=new Dictionary<DateOnly,long>{{Day,60*Minute}};
        var locks=new LockHistory(times,new HashSet<DateOnly>{Day});
        var week=pause.HistoryAt(At(75)).Ending(Day,7,locks);
        Assert.Equal(75*Minute,week.Total.TotalMs);
        Assert.Equal(60*Minute,week.LockMs);
        Assert.Equal(75d,week.ProductivityRate);
        Assert.Equal(75d,week.Days[^1].ProductivityRate);
        times[Day]=90*Minute;
        Assert.Equal(50d,pause.HistoryAt(At(75)).Ending(Day,7,locks).ProductivityRate);
    }

    [Fact]
    public void PeriodUsesRatioOfSumsAndSplitsAtMidnight()
    {
        using var store=new ActivityStore(":memory:");
        var focus=store.Switch(TimerAction.StartFocus,null,At(-30));
        var history=focus.HistoryAt(At(15));
        var locks=new LockHistory(new Dictionary<DateOnly,long>
        {
            [Day.AddDays(-1)]=120*Minute,
            [Day]=15*Minute,
            [Day.AddDays(-10)]=45*Minute
        },new HashSet<DateOnly>{Day.AddDays(-1),Day});
        var week=history.Ending(Day,7,locks);
        Assert.Equal(25d,week.Days[^2].ProductivityRate);
        Assert.Equal(100d,week.Days[^1].ProductivityRate);
        Assert.Equal(100d/3,week.ProductivityRate!.Value,8);
        Assert.True(week.HasOlder);
        Assert.Equal(week.ProductivityRate,history.Ending(Day,30,locks).ProductivityRate);
        Assert.Equal(2,week.MatchedDays);
        Assert.Equal(45*Minute,week.MatchedFocusMs);
        Assert.Equal(135*Minute,week.MatchedLockMs);
        Assert.Null(history.Ending(Day.AddDays(-7),7,locks).ProductivityRate);
    }

    [Fact]
    public void DistinguishesOfflineMissingZeroAndIndependentFocus()
    {
        using var store=new ActivityStore(":memory:");
        var start=store.Switch(TimerAction.StartFocus,null,At(0));
        var history=start.HistoryAt(At(90));
        var offline=history.Ending(Day,7);
        Assert.Null(offline.ProductivityRate);
        Assert.Null(offline.LockMs);
        var times=new Dictionary<DateOnly,long>();
        var locks=new LockHistory(times,new HashSet<DateOnly>{Day});
        var unlocked=history.Ending(Day,7,locks);
        Assert.Null(unlocked.ProductivityRate);
        Assert.Equal(0L,unlocked.LockMs);
        times[Day]=60*Minute;
        var live=history.Ending(Day,7,locks);
        Assert.Equal(150d,live.ProductivityRate);
        Assert.Null(live.Days[^2].ProductivityRate);
        Assert.Null(TimerHistory.Empty.Ending(Day,7,locks).ProductivityRate);
    }

    [Fact]
    public void OnlyTodayQualifiesDespiteTwoOlderLockDaysAndAnUnrelatedFocus()
    {
        using var store=new ActivityStore(":memory:");
        var earlier=store.Switch(TimerAction.StartFocus,null,At(-3*1440));
        var rest=store.Switch(TimerAction.StopFocus,earlier.Active!.Id,At(-3*1440+15));
        var current=store.Switch(TimerAction.StartFocus,rest.Active!.Id,At(0));
        var at=At(473) with {Tick=At(473).Tick+48000,Local=At(473).Local.AddSeconds(48)};
        var history=current.HistoryAt(at);
        var times=new Dictionary<DateOnly,long>
        {
            [Day.AddDays(-2)]=3600_000,
            [Day.AddDays(-1)]=46816_000,
            [Day]=34699_000
        };
        var locks=new LockHistory(times,new HashSet<DateOnly>{Day});
        var week=history.Ending(Day,7,locks);
        Assert.Equal(85115_000,week.LockMs);
        Assert.Equal(1,week.MatchedDays);
        Assert.Equal(28428_000,week.MatchedFocusMs);
        Assert.Equal(34699_000,week.MatchedLockMs);
        Assert.Equal(81.9,week.ProductivityRate!.Value,1);
        Assert.Equal(history.Day(Day,locks).ProductivityRate,week.ProductivityRate);
        Assert.All(week.Days[..^1],d=>Assert.Null(d.ProductivityRate));
    }

    [Fact]
    public void TwoSessionsOnTheSameDateAreInsufficientUnlessTheyOverlap()
    {
        using var store=new ActivityStore(":memory:");
        var focus=store.Switch(TimerAction.StartFocus,null,At(60));
        var rest=store.Switch(TimerAction.StopFocus,focus.Active!.Id,At(120));
        var times=new Dictionary<DateOnly,long>{{Day,60*Minute}};
        DateTime Time(int m)=>At(m).Local.DateTime;
        var days=store.OverlapDays(Time(180),false,times,[new(Time(120),Time(180))]);
        var history=rest.HistoryAt(At(180));
        var unpaired=history.Ending(Day,7,new(times,days));
        Assert.Null(unpaired.ProductivityRate);
        Assert.Equal(0,unpaired.MatchedDays);
        Assert.Equal(60*Minute,unpaired.Total.FocusMs);
        Assert.Empty(store.OverlapDays(Time(120),true,times));
        Assert.Empty(store.OverlapDays(Time(90),false,times));
        var paired=store.OverlapDays(Time(90),true,times);
        Assert.Single(paired);
        Assert.Empty(days);
        Assert.Equal(100d,history.Ending(Day,7,new(times,paired)).ProductivityRate);
    }

    [Fact]
    public void RecoveryMergesConcurrentLocksAndSkipsPossiblePassOnlyFocus()
    {
        using var store=new ActivityStore(":memory:");
        var focus=store.Switch(TimerAction.StartFocus,null,At(60));
        store.Switch(TimerAction.StopFocus,focus.Active!.Id,At(75));
        DateTime Time(int m)=>At(m).Local.DateTime;
        var windows=LockWindow.Reconstruct(Time(120),0,
            [(Time(120),false),(Time(110),false),(Time(45),true),(Time(30),true)]).ToArray();
        Assert.Equal(90d,windows.Sum(w=>(w.End-w.Start).TotalMinutes));
        var times=new Dictionary<DateOnly,long>{{Day,75*Minute}};
        Assert.Empty(store.OverlapDays(Time(180),false,times,windows));
        times[Day]=80*Minute;
        Assert.Contains(Day,store.OverlapDays(Time(180),false,times,windows));
    }

    [Fact]
    public void MatchedDatesPersistAcrossRestartAndSplitAtLocalMidnight()
    {
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".db");
        var times=new Dictionary<DateOnly,long>{{Day.AddDays(-1),10*Minute},{Day,5*Minute}};
        DateTime Time(int m)=>At(m).Local.DateTime;
        try
        {
            using(var store=new ActivityStore(path))
            {
                store.SetEnabled(false);
                store.Switch(TimerAction.StartFocus,null,At(-6));
                var windows=LockWindow.Reconstruct(Time(5),1,[(Time(-10),true)]);
                Assert.Equal(2,store.OverlapDays(Time(5),true,times,windows).Count);
                store.ClearUsage();
            }
            using var next=new ActivityStore(path);
            var matches=next.OverlapDays(Time(10),false,times);
            Assert.Equal(2,matches.Count);
            var week=next.Timers().HistoryAt(At(5)).Ending(Day,7,new(times,matches));
            Assert.Equal(2,week.MatchedDays);
            Assert.Equal(60d,week.Days[^2].ProductivityRate);
            Assert.Equal(100d,week.Days[^1].ProductivityRate);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ServiceCounterCountsConcurrentLocksOnceAndSkipsPassOnlyTime()
    {
        var state=new State();
        var now=Day.ToDateTime(TimeOnly.MinValue);
        LockTimerStateMachine.Advance(state,0,"boot",now);
        LockTimerStateMachine.Apply(state,new(Op.Start,state.Profiles[0].Id,
            Options:new(60,Pass:new(5,Guard:false))),now);
        var first=state.Sessions.Single();
        LockTimerStateMachine.Apply(state,new(Op.Start,state.Profiles[1].Id,Options:new(1)),now);
        LockTimerStateMachine.Advance(state,Minute,"boot",now.AddMinutes(1));
        Assert.Equal(60,state.Stats[Day].Seconds);
        LockTimerStateMachine.Apply(state,new(Op.ActivatePass,first.Id,Items:["app:telegram.exe"]),now.AddMinutes(1));
        LockTimerStateMachine.Advance(state,2*Minute,"boot",now.AddMinutes(2));
        Assert.Equal(60,state.Stats[Day].Seconds);
        Assert.Equal(60,state.Stats[Day].PassSeconds);
    }
}
