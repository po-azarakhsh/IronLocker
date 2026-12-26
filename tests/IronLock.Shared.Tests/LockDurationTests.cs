namespace IronLock.Shared.Tests;

public sealed class LockDurationTests
{
    [Theory]
    [InlineData("37",2220)]
    [InlineData(" ۳۷ ",2220)]
    [InlineData("٤٣",2580)]
    [InlineData("۰٫۵",30)]
    [InlineData("2.75",165)]
    [InlineData("۰:۰۰:۰۱",1)]
    [InlineData("1:15",4500)]
    [InlineData("۱۲:۳۴:۵۶",45296)]
    [InlineData("20161",1209660)]
    [InlineData("596523:14:07",int.MaxValue)]
    [InlineData("10h",36000)]
    [InlineData("24 h",86400)]
    [InlineData("1.5h",5400)]
    [InlineData("7d",604800)]
    [InlineData("30d",2592000)]
    [InlineData("365 days",31536000)]
    [InlineData("2d 12h",216000)]
    [InlineData("1h 30m 15s",5415)]
    [InlineData("45m",2700)]
    [InlineData("30s",30)]
    [InlineData("۱۰h",36000)]
    [InlineData("۷d",604800)]
    [InlineData("24855d",2147472000)]
    public void Parse(string input,int expected)
    {
        Assert.True(LockDuration.TryParse(input,out int value));
        Assert.Equal(expected,value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-17")]
    [InlineData("۵-")]
    [InlineData("0:00:00")]
    [InlineData("2:65")]
    [InlineData("4:00:70")]
    [InlineData("4:")]
    [InlineData("0.0001")]
    [InlineData("1e9")]
    [InlineData("596523:14:08")]
    [InlineData("99999999999999999999999999999999999")]
    [InlineData("0d")]
    [InlineData("-5h")]
    [InlineData("2h 3h")]
    [InlineData("24x")]
    [InlineData("24h 5")]
    [InlineData("10:00h")]
    [InlineData("24856d")]
    public void RejectInvalid(string input)
    {
        Assert.False(LockDuration.TryParse(input,out int value));
        Assert.Equal(0,value);
    }

    [Theory]
    [InlineData(30,"30s")]
    [InlineData(1800,"30m")]
    [InlineData(3600,"1h")]
    [InlineData(5400,"1h 30m")]
    [InlineData(36000,"10h")]
    [InlineData(86400,"24h")]
    [InlineData(90000,"1d 1h")]
    [InlineData(604800,"7d")]
    [InlineData(2592000,"30d")]
    public void FormatShort(int seconds,string expected)
    {
        Assert.Equal(expected,LockDuration.Format(seconds));
    }

    [Theory]
    [InlineData(Tier.Standard)]
    [InlineData(Tier.Heavy)]
    [InlineData(Tier.Frozen)]
    public void LongCustomLockAndExtensionSurvivePersistence(Tier tier)
    {
        State state=new();
        var now=DateTime.Now;
        LockTimerStateMachine.Advance(state,100,"boot",now);
        LockTimerStateMachine.Apply(state,new(Op.Start,state.Profiles.First().Id,
            Options:new(11357,tier,Confirmation:tier==Tier.Frozen?"LOCK":"",Seconds:23)),now);
        var s=state.Sessions.Single();
        LockTimerStateMachine.Apply(state,new(Op.Extend,s.Id,Minutes:11222,Seconds:41),now);
        var saved=PipeProtocol.Copy(state);
        LockTimerStateMachine.Advance(saved,3100,"boot",now);
        Assert.Equal((11357+11222)*60+64,saved.Sessions.Single().Duration);
        Assert.Equal(s.Duration-3,saved.Sessions.Single().Remaining);
        Assert.Throws<InvalidOperationException>(()=>LockTimerStateMachine.Apply(state,
            new(Op.Extend,s.Id,Minutes:int.MaxValue),now));
        Assert.Throws<InvalidOperationException>(()=>LockTimerStateMachine.Apply(state,
            new(Op.Extend,s.Id,Minutes:2,Seconds:-1),now));
        Assert.Equal(s.Duration,s.Remaining);
    }

    [Fact]
    public void OneSecondCountdownDoesNotInheritIdleTicks()
    {
        State state=new();
        var now=DateTime.Now;
        LockTimerStateMachine.Advance(state,0,"boot",now);
        LockTimerStateMachine.Advance(state,990,"boot",now);
        LockTimerStateMachine.Apply(state,new(Op.Start,state.Profiles[0].Id,Options:new(0,Seconds:1)),now);
        LockTimerStateMachine.Advance(state,1989,"boot",now);
        Assert.Single(state.Sessions);
        LockTimerStateMachine.Advance(state,1990,"boot",now);
        Assert.Empty(state.Sessions);
    }

    [Fact]
    public void FrozenSupportsMultiDayWithSecondsAndGuardsOverflow()
    {
        State state=new();
        var now=DateTime.Now;
        var opts=new LockOptions(30*1440,Tier.Frozen,Confirmation:"LOCK",Seconds:1);
        LockTimerStateMachine.Apply(state,new(Op.Start,state.Profiles[0].Id,Options:opts),now);
        var s=state.Sessions.Single();
        LockTimerStateMachine.Apply(state,new(Op.Extend,s.Id,Minutes:7*1440,Seconds:59),now);
        Assert.Equal(37*86400+60,s.Duration);
        Assert.Throws<InvalidOperationException>(()=>LockTimerStateMachine.Apply(state,
            new(Op.Extend,s.Id,Minutes:int.MaxValue/60),now));
    }
}
