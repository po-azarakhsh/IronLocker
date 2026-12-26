using IronLock.App;

namespace IronLock.Shared.Tests;

public sealed class CustomLockTests
{
    private readonly State state = new();
    private static readonly DateTime Now = new(2026, 12, 26, 15, 0, 0);
    private long time;

    private void Send(Request r) => LockTimerStateMachine.Apply(state, r, Now);
    private void Tick(int seconds, int wallHours = 0, string boot = "boot") =>
        LockTimerStateMachine.Advance(state, time += seconds * 1000L, boot, Now.AddHours(wallHours));

    [Fact]
    public void ConcurrentHeterogeneousCustomLocksRunWithoutTouchingSavedProfiles()
    {
        int initialProfiles = state.Profiles.Count;
        Tick(0);
        var r1 = Guid.NewGuid();
        var r2 = Guid.NewGuid();
        var r3 = Guid.NewGuid();

        Send(new(Op.StartCustom, r1,
            Profile: new BlockProfile { Name = "X1", Sites = ["x1.example.com"] },
            Options: new(24 * 60, Tier.Heavy)));
        Send(new(Op.StartCustom, r2,
            Profile: new BlockProfile { Name = "X2", Sites = ["x2.example.com"] },
            Options: new(10 * 60, Tier.Frozen, Confirmation: "LOCK")));
        Send(new(Op.StartCustom, r3,
            Profile: new BlockProfile { Name = "Long Block", Sites = ["a.example.org", "b.example.org"] },
            Options: new(90 * 1440, Tier.Frozen, Confirmation: "LOCK")));

        Assert.Equal(initialProfiles, state.Profiles.Count);
        Assert.Equal(3, state.Sessions.Count);

        var plan = EnforcementPlan.From(state.Sessions.Select(x => x.Effective));
        Assert.Contains("x1.example.com", plan.Hosts);
        Assert.Contains("x2.example.com", plan.Hosts);
        Assert.Contains("a.example.org", plan.Hosts);
        Assert.Contains("b.example.org", plan.Hosts);

        // Monotonic uptime remains authoritative: wall clock jump & reboot do not shorten locks.
        Tick(600, wallHours: 48);
        Assert.Equal(24 * 3600 - 600, state.Sessions.Single(s => s.Source == r1).Remaining);
        Assert.Equal(10 * 3600 - 600, state.Sessions.Single(s => s.Source == r2).Remaining);
        Assert.Equal(90 * 86400 - 600, state.Sessions.Single(s => s.Source == r3).Remaining);

        LockTimerStateMachine.Advance(state, 5000, "rebooted", Now.AddDays(120));
        Assert.Equal(90 * 86400 - 600, state.Sessions.Single(s => s.Source == r3).Remaining);
    }

    [Fact]
    public void CustomLocksEnforceValidationDuplicatesAndTightenOnlyRules()
    {
        Tick(0);
        var source = Guid.NewGuid();
        var profile = new BlockProfile { Name = "Adult Block", Sites = ["site1.example.com"] };

        // Frozen requires LOCK confirmation and forbids passes.
        Assert.Throws<InvalidOperationException>(() => Send(new(Op.StartCustom, source,
            Profile: profile, Options: new(30 * 1440, Tier.Frozen))));
        Assert.Throws<InvalidOperationException>(() => Send(new(Op.StartCustom, source,
            Profile: profile, Options: new(30 * 1440, Tier.Frozen, Pass: new(15), Confirmation: "LOCK"))));

        // Cannot collide with a saved profile ID.
        Assert.Throws<InvalidOperationException>(() => Send(new(Op.StartCustom, source,
            Profile: profile with { Id = state.Profiles[0].Id }, Options: new(60, Tier.Heavy))));
        Assert.Throws<InvalidOperationException>(() => Send(new(Op.StartCustom, state.Profiles[0].Id,
            Profile: profile, Options: new(60, Tier.Heavy))));

        // Start Frozen for 30 days.
        Send(new(Op.StartCustom, source, Profile: profile, Options: new(30 * 1440, Tier.Frozen, Confirmation: "LOCK")));
        var session = state.Sessions.Single();

        // Duplicate active source ID is rejected.
        Assert.Throws<InvalidOperationException>(() => Send(new(Op.StartCustom, source,
            Profile: new BlockProfile { Name = "Dup", Sites = ["site2.example.com"] }, Options: new(60, Tier.Heavy))));

        // Cannot cancel Frozen, can add more sites and extend further.
        Assert.Throws<InvalidOperationException>(() => Send(new(Op.Cancel, session.Id, Text: "CANCEL")));
        Send(new(Op.Add, session.Id, Profile: new BlockProfile { Sites = ["site2.example.com"] }));
        Send(new(Op.Extend, session.Id, Minutes: 60 * 1440));
        Assert.Contains("site2.example.com", session.Effective.Sites);
        Assert.Equal(90 * 86400, session.Duration);

        // Standard custom lock can be cancelled with CANCEL.
        Send(new(Op.StartCustom, Guid.NewGuid(),
            Profile: new BlockProfile { Name = "Temp", Sites = ["temp.example.com"] },
            Options: new(60, Tier.Standard)));
        var standard = state.Sessions.Single(s => s.Tier == Tier.Standard);
        Send(new(Op.Cancel, standard.Id, Text: "CANCEL"));
        Assert.Single(state.Sessions);
    }

    [Fact]
    public void CustomLockStoreParsesPersistsAndHandlesCorruptFiles()
    {
        var parsed = CustomLockStore.ParseSites("https://X1.Example.com, x2.example.com; x1.example.com\nreddit.com/r/all");
        Assert.Equal(["x1.example.com", "x2.example.com", "reddit.com/r/all"], parsed);

        var r1 = CustomLockStore.Create("x1.example.com", "", Tier.Heavy, "24 h");
        Assert.Equal("x1.example.com", r1.Name);
        Assert.Equal("24h", r1.Duration);

        var r2 = CustomLockStore.Create("a.example.com, b.example.com", "Adult sites", Tier.Frozen, "30d");
        Assert.Equal("Adult sites", r2.Name);
        Assert.Equal("30d", r2.Duration);
        Assert.Equal(Tier.Frozen, r2.Tier);

        var path = Path.Combine(Path.GetTempPath(), $"ironlock-custom-{Guid.NewGuid():N}.json");
        try
        {
            CustomLockStore.Save(path, [r1, r2]);
            var loaded = CustomLockStore.Load(path);
            Assert.Equal(2, loaded.Count);
            Assert.Equal(r1.Id, loaded[0].Id);
            Assert.Equal(r2.Sites, loaded[1].Sites);
            Assert.Equal(Tier.Frozen, loaded[1].Tier);

            File.WriteAllText(path, "{ broken json");
            Assert.Empty(CustomLockStore.Load(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
