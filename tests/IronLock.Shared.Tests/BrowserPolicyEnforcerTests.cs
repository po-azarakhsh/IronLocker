using IronLock.Service;

namespace IronLock.Shared.Tests;

public sealed class BrowserPolicyEnforcerTests
{
    private sealed class FakePolicyRegistry : IPolicyRegistry
    {
        public Dictionary<string, FakeKey> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);

        public FakeKey Seed(string path, params (string Name, object Value)[] values)
        {
            if (!Keys.TryGetValue(path, out var key))
                Keys[path] = key = new();
            foreach (var (name, value) in values) key.Values[name] = value;
            return key;
        }

        public IPolicyKey CreateSubKey(string path)
        {
            var parts = path.Split('\\');
            string current = "";
            foreach (var part in parts)
            {
                current = current.Length == 0 ? part : current + "\\" + part;
                if (!Keys.ContainsKey(current)) Keys[current] = new();
            }
            return new Handle(this, path, Keys[path]);
        }

        public IPolicyKey? OpenSubKey(string path) =>
            Keys.TryGetValue(path, out var key) ? new Handle(this, path, key) : null;

        public void DeleteSubKey(string path) => Keys.Remove(path);

        private int DirectChildCount(string path)
        {
            string prefix = path + "\\";
            return Keys.Keys.Count(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                !k[prefix.Length..].Contains('\\'));
        }

        public sealed class FakeKey
        {
            public Dictionary<string, object> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
            public int SubKeyCount { get; set; }
        }

        private sealed class Handle(FakePolicyRegistry owner, string path, FakeKey inner) : IPolicyKey
        {
            public string[] GetValueNames() => inner.Values.Keys.ToArray();
            public object? GetValue(string name) => inner.Values.TryGetValue(name, out var v) ? v : null;
            public void SetValue(string name, string value) => inner.Values[name] = value;
            public void DeleteValue(string name) => inner.Values.Remove(name);
            public int ValueCount => inner.Values.Count;
            public int SubKeyCount => inner.SubKeyCount + owner.DirectChildCount(path);
            public void Dispose() { }
        }
    }

    [Fact]
    public void AppliesAndRemovesChromiumAndFirefoxPoliciesAndDeletesCreatedKeys()
    {
        using var repo = new StateRepository(true);
        var registry = new FakePolicyRegistry();
        int notifications = 0;
        var enforcer = new BrowserPolicyEnforcer(repo, registry, () => notifications++);

        var plan = new EnforcementPlan([], ["x.com", "youtube.com/shorts"], ["reddit.com/r/matlab"], []);
        enforcer.Apply(plan);

        Assert.Equal(1, notifications);
        Assert.Equal(["x.com", "youtube.com/shorts"],
            registry.Keys[@"SOFTWARE\Policies\Google\Chrome\URLBlocklist"].Values.Values.Cast<string>().Order().ToArray());
        Assert.Equal(["reddit.com/r/matlab"],
            registry.Keys[@"SOFTWARE\Policies\Microsoft\Edge\URLAllowlist"].Values.Values.Cast<string>().ToArray());
        Assert.Equal(["*://*.x.com/*", "*://*.youtube.com/shorts*"],
            registry.Keys[@"SOFTWARE\Policies\Mozilla\Firefox\WebsiteFilter\Block"].Values.Values.Cast<string>().Order().ToArray());
        Assert.Equal(["*://*.reddit.com/r/matlab*"],
            registry.Keys[@"SOFTWARE\Policies\Mozilla\Firefox\WebsiteFilter\Exceptions"].Values.Values.Cast<string>().ToArray());

        // Re-applying identical plan should be a no-op with no extra notification.
        enforcer.Apply(plan);
        Assert.Equal(1, notifications);

        enforcer.Apply(new([], [], [], []));
        Assert.Equal(2, notifications);
        Assert.DoesNotContain(@"SOFTWARE\Policies\Google\Chrome\URLBlocklist", registry.Keys.Keys);
        Assert.DoesNotContain(@"SOFTWARE\Policies\Mozilla\Firefox\WebsiteFilter", registry.Keys.Keys);
        Assert.DoesNotContain(@"SOFTWARE\Policies\Mozilla", registry.Keys.Keys);
        Assert.Empty(repo.Load<Dictionary<string, PolicyBackup>>("policies"));
    }

    [Fact]
    public void PreservesPreExistingEntriesAllocatesFreeSlotsAndKeepsOriginalKey()
    {
        using var repo = new StateRepository(true);
        var registry = new FakePolicyRegistry();
        const string chromeBlock = @"SOFTWARE\Policies\Google\Chrome\URLBlocklist";
        registry.Seed(chromeBlock, ("1", "corp-blocked.example"), ("2", "x.com"));
        var enforcer = new BrowserPolicyEnforcer(repo, registry, null);

        enforcer.Apply(new([], ["x.com", "reddit.com"], [], []));

        var values = registry.Keys[chromeBlock].Values;
        Assert.Equal("corp-blocked.example", values["1"]);
        Assert.Equal("x.com", values["2"]);
        Assert.Equal("reddit.com", values["3"]);
        Assert.Equal(3, values.Count);

        enforcer.Apply(new([], [], [], []));

        Assert.True(registry.Keys.ContainsKey(chromeBlock));
        Assert.Equal(2, values.Count);
        Assert.Equal("corp-blocked.example", values["1"]);
        Assert.Equal("x.com", values["2"]);
    }

    [Fact]
    public void NeverRevertsExternalAdminEditToOwnedSlot()
    {
        using var repo = new StateRepository(true);
        var registry = new FakePolicyRegistry();
        const string chromeBlock = @"SOFTWARE\Policies\Google\Chrome\URLBlocklist";
        var enforcer = new BrowserPolicyEnforcer(repo, registry, null);

        enforcer.Apply(new([], ["x.com"], [], []));
        Assert.Equal("x.com", registry.Keys[chromeBlock].Values["1"]);

        // An administrator externally changes IronLock's slot.
        registry.Keys[chromeBlock].Values["1"] = "admin-override.example";

        enforcer.Apply(new([], [], [], []));
        Assert.True(registry.Keys.ContainsKey(chromeBlock));
        Assert.Equal("admin-override.example", registry.Keys[chromeBlock].Values["1"]);
    }

    [Fact]
    public void SkipsConflictingPairWithExternalBlocklistWhileApplyingOtherBrowsers()
    {
        using var repo = new StateRepository(true);
        var registry = new FakePolicyRegistry();
        const string chromeBlock = @"SOFTWARE\Policies\Google\Chrome\URLBlocklist";
        registry.Seed(chromeBlock, ("1", "enterprise-block.example"));
        var enforcer = new BrowserPolicyEnforcer(repo, registry, null);

        var ex = Assert.Throws<IOException>(() =>
            enforcer.Apply(new([], ["reddit.com"], ["reddit.com/r/matlab"], [])));

        Assert.Contains("Existing managed rules conflict with exceptions", ex.Message);
        Assert.Single(registry.Keys[chromeBlock].Values);
        Assert.False(registry.Keys.ContainsKey(@"SOFTWARE\Policies\Google\Chrome\URLAllowlist"));
        Assert.Equal(["reddit.com"],
            registry.Keys[@"SOFTWARE\Policies\Microsoft\Edge\URLBlocklist"].Values.Values.Cast<string>().ToArray());
        Assert.Equal(["reddit.com/r/matlab"],
            registry.Keys[@"SOFTWARE\Policies\Microsoft\Edge\URLAllowlist"].Values.Values.Cast<string>().ToArray());
    }

    [Fact]
    public void PersistsJournalAcrossServiceRestartAndCleansUpCleanly()
    {
        using var repo = new StateRepository(true);
        var registry = new FakePolicyRegistry();
        var first = new BrowserPolicyEnforcer(repo, registry, null);
        first.Apply(new([], ["x.com", "t.me"], [], []));

        // Simulate restart with a fresh enforcer reading the persisted SQLite journal.
        var restarted = new BrowserPolicyEnforcer(repo, registry, null);
        restarted.Apply(new([], [], [], []));

        Assert.DoesNotContain(@"SOFTWARE\Policies\Google\Chrome\URLBlocklist", registry.Keys.Keys);
        Assert.DoesNotContain(@"SOFTWARE\Policies\Mozilla\Firefox\WebsiteFilter", registry.Keys.Keys);
        Assert.Empty(repo.Load<Dictionary<string, PolicyBackup>>("policies"));
    }

    [Fact]
    public void DoesNotDeleteKeyWhenSubKeyExists()
    {
        using var repo = new StateRepository(true);
        var registry = new FakePolicyRegistry();
        var enforcer = new BrowserPolicyEnforcer(repo, registry, null);
        enforcer.Apply(new([], ["x.com"], [], []));
        const string chromeBlock = @"SOFTWARE\Policies\Google\Chrome\URLBlocklist";
        registry.Keys[chromeBlock].SubKeyCount = 1;

        enforcer.Apply(new([], [], [], []));

        Assert.True(registry.Keys.ContainsKey(chromeBlock));
        Assert.Empty(registry.Keys[chromeBlock].Values);
    }

    [Fact]
    public void RejectsWhenAllThousandSlotsAreTaken()
    {
        using var repo = new StateRepository(true);
        var registry = new FakePolicyRegistry();
        const string chromeBlock = @"SOFTWARE\Policies\Google\Chrome\URLBlocklist";
        var key = registry.Seed(chromeBlock);
        for (int i = 1; i <= 1000; i++) key.Values[i.ToString()] = $"site{i}.example";

        var enforcer = new BrowserPolicyEnforcer(repo, registry, null);
        var ex = Assert.Throws<IOException>(() => enforcer.Apply(new([], ["overflow.example"], [], [])));
        Assert.Contains("Browser list is full", ex.Message);
    }

    [Fact]
    public void KeepsParentContainerWhenUnrelatedSiblingPolicyExists()
    {
        using var repo = new StateRepository(true);
        var registry = new FakePolicyRegistry();
        registry.Seed(@"SOFTWARE\Policies\Mozilla\Firefox\OtherPolicy", ("1", "keep"));
        var enforcer = new BrowserPolicyEnforcer(repo, registry, null);
        enforcer.Apply(new([], ["x.com"], [], []));
        enforcer.Apply(new([], [], [], []));

        Assert.False(registry.Keys.ContainsKey(@"SOFTWARE\Policies\Mozilla\Firefox\WebsiteFilter"));
        Assert.True(registry.Keys.ContainsKey(@"SOFTWARE\Policies\Mozilla\Firefox\OtherPolicy"));
    }
}
