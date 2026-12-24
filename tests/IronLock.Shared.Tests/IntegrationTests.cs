namespace IronLock.Shared.Tests;

public sealed class IntegrationTests
{
    private readonly State state = new();
    private static readonly DateTime At = new(2026, 1, 10, 8, 58, 0);
    private void Send(Request r) => LockTimerStateMachine.Apply(state,r,At);
    private void Advance(long ms) => LockTimerStateMachine.Advance(state,ms,"boot",At);

    [Fact]
    public void StandardCanEndOnlyWithConfirmation()
    {
        Send(new(Op.Start,state.Profiles[0].Id,Options:new(30,Tier.Standard)));
        var s = state.Sessions.Single();
        Assert.Throws<InvalidOperationException>(()=>Send(new(Op.Cancel,s.Id)));
        Send(new(Op.Cancel,s.Id,Text:"CANCEL"));
        Assert.Empty(state.Sessions);
    }

    [Fact]
    public void FrozenUpgradeRevokesRunningPassAndChallenge()
    {
        Send(new(Op.Start,state.Profiles[0].Id,Options:new(30,Tier.Heavy,new(5,Guard:false),true)));
        var s = state.Sessions.Single();
        Send(new(Op.Challenge,s.Id));
        Send(new(Op.ActivatePass,s.Id,Items:["x.com"]));
        Send(new(Op.Upgrade,s.Id,Options:new(Tier:Tier.Frozen,Confirmation:"LOCK")));
        Assert.True(s.Effective.Blocks("x.com"));
        Assert.Null(s.Challenge);
        Assert.Equal(0,s.Bank);
        Assert.False(s.Emergency);
    }

    [Fact]
    public void PassDoesNotCoverNewDeposits()
    {
        Send(new(Op.Start,state.Profiles[0].Id,Options:new(Pass:new(20,Guard:false))));
        var s = state.Sessions.Single();
        Send(new(Op.ActivatePass,s.Id,Items:LockTimerStateMachine.Items(s.Profile)));
        Assert.True(s.Effective.Empty);
        Send(new(Op.Add,s.Id,new(){Sites=["example.net"],Apps=[new("Discord.exe")]}));
        Assert.True(s.Effective.Blocks("example.net"));
        Assert.Equal("Discord.exe",s.Effective.Apps.Single().Name);
    }

    [Fact]
    public void OtherLockOverridesTemporaryWebPass()
    {
        var other = new BlockProfile { Name="Chat", Sites=["web.telegram.org"] };
        Send(new(Op.SaveProfile,Profile:other));
        Send(new(Op.Start,state.Profiles[0].Id,Options:new(Pass:new(20,Guard:false))));
        Send(new(Op.ActivatePass,state.Sessions.Single().Id,Items:["web.telegram.org"]));
        Send(new(Op.Start,other.Id,Options:new()));
        var plan=EnforcementPlan.From(state.Sessions.Select(x=>x.Effective));
        Assert.Contains("web.telegram.org",plan.Hosts);
        Assert.DoesNotContain("web.telegram.org",plan.Allow);
    }

    [Fact]
    public void LockedScheduleProtectsProfileBeforeAndDuringWindow()
    {
        var p=state.Profiles[0];
        var r=new ScheduleRule(Guid.NewGuid(),p.Id,127,540,600,new());
        Send(new(Op.SaveSchedule,Schedule:r));
        Assert.Throws<InvalidOperationException>(()=>Send(new(Op.RemoveSchedule,r.Id)));
        Assert.Throws<InvalidOperationException>(()=>Send(new(Op.SaveProfile,Profile:p with { Sites=[] })));
        LockTimerStateMachine.Advance(state,1000,"boot",At.AddMinutes(4));
        Assert.Equal(58*60,state.Sessions.Single().Remaining);
        Assert.Throws<InvalidOperationException>(()=>Send(new(Op.RemoveSchedule,r.Id)));
    }

    [Fact]
    public void SameBootRecoveryPreservesSubSecondRemainder()
    {
        Advance(1000);
        Send(new(Op.Start,state.Profiles[1].Id,Options:new(10)));
        Advance(1999);
        var loaded = PipeProtocol.Copy(state);
        LockTimerStateMachine.Advance(loaded,61000,"boot",At.AddYears(1));
        Assert.Equal(540,loaded.Sessions.Single().Remaining);
        Assert.Equal(60,loaded.Stats.Values.Sum(x=>x.Seconds));
    }

    [Fact]
    public void DamagedMarkersAreNeverSilentlyRemoved()
    {
        var input=System.Text.Encoding.UTF8.GetBytes("original\r\n"+HostsFileRewriter.Start+"\r\noutside");
        Assert.Throws<InvalidDataException>(()=>HostsFileRewriter.Rewrite(input,[]));
    }

    [Fact]
    public void NormalizedPathAndProductEachMatch()
    {
        Assert.True(ProcessFingerprintMatcher.Matches(new("Foo.exe",@"C:\App\..\App\Bar.exe"),
            new("Bar.exe",@"C:\app\bar.exe")));
        Assert.True(ProcessFingerprintMatcher.Matches(new("Foo.exe",Product:"Foo Desktop"),
            new("Renamed.exe",Product:"Foo Desktop")));
        Assert.False(ProcessFingerprintMatcher.Matches(new("Foo.exe",Product:"Foo Desktop"),
            new("Renamed.exe",Original:"chrome.exe",Product:"Foo Desktop")));
    }

    [Fact]
    public async Task JsonPipeRoundTripAndBoundedFrame()
    {
        await using var stream=new MemoryStream();
        var request=new Call(new(Op.Start,state.Profiles[0].Id,Options:new(30,Tier.Heavy,new(15))),42);
        await PipeProtocol.Write(stream,request,default);
        stream.Position=0;
        Assert.Equal(request,await PipeProtocol.Read<Call>(stream,1024,default));
        stream.Position=0;
        await Assert.ThrowsAsync<InvalidDataException>(()=>PipeProtocol.Read<Call>(stream,3,default));
    }
}
