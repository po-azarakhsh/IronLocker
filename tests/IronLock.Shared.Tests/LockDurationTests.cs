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
    public void RejectInvalid(string input)
    {
        Assert.False(LockDuration.TryParse(input,out int value));
        Assert.Equal(0,value);
    }

    [Theory]
    [InlineData(Tier.Standard)]
    [InlineData(Tier.Heavy)]
    public void LongCustomLockAndExtensionSurvivePersistence(Tier tier)
    {
        State state=new();
        var now=DateTime.Now;
        LockTimerStateMachine.Advance(state,100,"boot",now);
        LockTimerStateMachine.Apply(state,new(Op.Start,state.Profiles.First().Id,Options:new(11357,tier,Seconds:23)),now);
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
    public void FrozenLimitIncludesSeconds()
    {
        State state=new();
        var now=DateTime.Now;
        var opts=new LockOptions(1440,Tier.Frozen,Confirmation:"LOCK",Seconds:1);
        Assert.Throws<InvalidOperationException>(()=>LockTimerStateMachine.Apply(state,
            new(Op.Start,state.Profiles[0].Id,Options:opts),now));
        LockTimerStateMachine.Apply(state,new(Op.Start,state.Profiles[0].Id,
            Options:opts with {Minutes=1439,Seconds=59}),now);
        var s=state.Sessions.Single();
        LockTimerStateMachine.Apply(state,new(Op.Extend,s.Id,Seconds:1),now);
        Assert.Throws<InvalidOperationException>(()=>LockTimerStateMachine.Apply(state,new(Op.Extend,s.Id,Seconds:1),now));
        Assert.Equal(86400,s.Duration);
    }
}
