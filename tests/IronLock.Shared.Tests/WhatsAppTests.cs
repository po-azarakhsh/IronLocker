using IronLock.Service;

namespace IronLock.Shared.Tests;

public sealed class WhatsAppTests
{
    private static readonly Preset WhatsApp = BuiltInPresets.All.Single(p => p.Name == "WhatsApp");
    private static readonly AppRule StoreApp = new("WhatsApp.Root.exe",
        @"C:\Program Files\WindowsApps\5319275A.WhatsAppDesktop_2.2649.103.0_x64__cv1g1gvanyjgm\WhatsApp.Root.exe",
        Original:"WhatsApp.Root.dll", Product:"WhatsApp.Root");

    private static BlockProfile OldProfile() => new()
    {
        Apps = [new("WhatsApp.exe"), new("WhatsAppNative.exe"), new("Telegram.exe")],
        Sites = ["whatsapp.com", "web.whatsapp.com", "wa.me", "api.whatsapp.com"]
    };

    private static bool Blocks(BlockProfile p, AppRule app) =>
        p.Apps.Any(a => ProcessFingerprintMatcher.Matches(a, app));

    [Theory]
    [InlineData("WhatsApp.exe")]
    [InlineData("WhatsAppNative.exe")]
    [InlineData("whatsapp.ROOT.exe")]
    public void AllDesktopVariantsAreSelectedByDefault(string name)
    {
        var saved = BuiltInPresets.Seed()[0].Normalize();
        Assert.True(WhatsApp.Selected(saved));
        Assert.True(Blocks(saved, new(name)));
    }

    [Fact]
    public void MatchesStoreExecutableWithoutBlockingOtherWebViewApps()
    {
        var old = OldProfile();
        Assert.False(Blocks(old, StoreApp));
        var updated = BuiltInPresets.UpgradeWhatsApp(old);
        Assert.True(Blocks(updated, StoreApp));
        Assert.True(Blocks(updated, StoreApp with {Name="copy.exe",Path=null}));
        Assert.False(Blocks(updated, new("msedgewebview2.exe", Original:"WhatsApp.Root.dll")));
        Assert.False(Blocks(updated, new("WhatsApp.Root.Helper.exe")));
        Assert.False(Blocks(updated, new("createdump.exe")));
        Assert.Same(updated, BuiltInPresets.UpgradeWhatsApp(updated));
    }

    [Fact]
    public void LeavesWebOnlyPartialFullAndCustomizedProfilesIntact()
    {
        var old = OldProfile();
        var full = old with {Sites = [..old.Sites, ..Enumerable.Range(0,
            BlockProfile.MaxRules-old.Apps.Length-old.Sites.Length).Select(i=>$"site{i}.example.com")]};
        foreach (var profile in new[]
        {
            old with {Apps=[]}, old with {Apps=[new("WhatsApp.exe")]}, old with {Sites=[]},
            old.Add([StoreApp], []), full
        })
            Assert.Same(profile, BuiltInPresets.UpgradeWhatsApp(profile));
    }

    [Fact]
    public void MigratesSavedProfileOnceAndPreservesCurrentLockAndPass()
    {
        using var repo = new StateRepository(true);
        var old = OldProfile();
        var now = new DateTime(2026,12,24,17,0,0);
        var state = new State { Profiles=[old] };
        LockTimerStateMachine.Apply(state,new(Op.Start,old.Id,Options:new(60,Tier.Heavy,new(5,Guard:false))),now);
        var session = Assert.Single(state.Sessions);
        LockTimerStateMachine.Apply(state,new(Op.Add,session.Id,Profile:new(){Apps=[StoreApp]}),now);
        LockTimerStateMachine.Apply(state,new(Op.ActivatePass,session.Id,Items:["app:telegram.exe"]),now);
        repo.Save("state",state);

        var upgraded=repo.LoadForEnforcement();
        var saved=Assert.Single(upgraded.Profiles);
        Assert.Equal(old.Id,saved.Id);
        Assert.Equal(old.Sites,saved.Sites);
        Assert.True(WhatsApp.Selected(saved));
        Assert.True(Blocks(Assert.Single(repo.Load<State>("state").Profiles),StoreApp));
        var active=Assert.Single(upgraded.Sessions);
        Assert.Equal(session.Id,active.Id);
        Assert.Equal(session.Remaining,active.Remaining);
        Assert.Equal(session.Released,active.Released);
        Assert.Equal(session.Profile.Apps,active.Profile.Apps);
        Assert.True(Blocks(active.Effective,StoreApp));
        Assert.False(Blocks(active.Effective,new("Telegram.exe")));

        upgraded.Profiles[0]=old;
        repo.Save("state",upgraded);
        Assert.False(Blocks(Assert.Single(repo.LoadForEnforcement().Profiles),StoreApp));
    }

    [Fact]
    public void WhatsAppPassCoversStoreAppAndRelockRestoresIt()
    {
        var state=new State();
        var now=DateTime.Today;
        LockTimerStateMachine.Apply(state,new(Op.Start,state.Profiles[0].Id,Options:new(Pass:new(5,Guard:false))),now);
        var session=Assert.Single(state.Sessions);
        var items=WhatsApp.Apps.Select(x=>x.Key).Concat(WhatsApp.Sites).ToArray();
        LockTimerStateMachine.Apply(state,new(Op.ActivatePass,session.Id,Items:items),now);
        Assert.False(Blocks(session.Effective,StoreApp));
        Assert.True(Blocks(session.Effective,new("Telegram.exe")));
        LockTimerStateMachine.Apply(state,new(Op.Relock,session.Id),now);
        Assert.True(Blocks(session.Effective,StoreApp));
    }
}
