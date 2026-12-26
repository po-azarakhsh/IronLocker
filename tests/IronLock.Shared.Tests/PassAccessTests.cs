using IronLock.App;
using IronLock.Tracking;

namespace IronLock.Shared.Tests;

public sealed class PassAccessTests
{
    [Fact]
    public void CheckDetectsActiveHostsAndBrowserPoliciesAndIgnoresComments()
    {
        const string site = "www.linkedin.com";
        Assert.Null(PassAccess.Check([site], ["# 0.0.0.0 www.linkedin.com", "0.0.0.0 x.com"], _ => []));
        Assert.Contains("hosts", PassAccess.Check([site], ["0.0.0.0 www.linkedin.com"], _ => [])!);
        Assert.Contains("hosts", PassAccess.Check([site], [":: www.linkedin.com"], _ => [])!);
        Assert.Contains("hosts", PassAccess.Check([site], ["127.0.0.1 www.linkedin.com"], _ => [])!);
        Assert.Contains("hosts", PassAccess.Check([site], ["::1 www.linkedin.com"], _ => [])!);

        Assert.Contains("Chrome", PassAccess.Check([site], [],
            key => key == @"Google\Chrome\URLBlocklist" ? [site] : [])!);
        Assert.Null(PassAccess.Check([site], [],
            key => key is @"Google\Chrome\URLBlocklist" or @"Google\Chrome\URLAllowlist" ? [site] : []));

        string ffRule = DomainNormalizer.Firefox(site);
        Assert.Contains("Firefox", PassAccess.Check([site], [],
            key => key == @"Mozilla\Firefox\WebsiteFilter\Block" ? [ffRule] : [])!);
        Assert.Null(PassAccess.Check([site], [],
            key => key is @"Mozilla\Firefox\WebsiteFilter\Block" or @"Mozilla\Firefox\WebsiteFilter\Exceptions" ? [ffRule] : []));
    }

    [Fact]
    public void WarningDetectsOverlappingLockDuplicateAppRelatedSiteAndPresetVariants()
    {
        var whatsapp = BuiltInPresets.All.Single(p => p.Name == "WhatsApp");
        var primary = new LockSession
        {
            Profile = new BlockProfile
            {
                Name = "Deep Work",
                Apps = [..whatsapp.Apps, new("MyChat.exe", Product: "MyChat Suite"), new("MyChatCopy.exe", Product: "MyChat Suite")],
                Sites = ["linkedin.com", "www.linkedin.com", "web.whatsapp.com"]
            }
        };
        var secondary = new LockSession
        {
            Profile = new BlockProfile { Name = "Other Lock", Sites = ["linkedin.com"], Apps = [new("OtherApp.exe")] }
        };

        var overlapping = new State { Sessions = [primary, secondary] };
        Assert.Contains("Other Lock", PassAccess.Warning(overlapping, primary, ["www.linkedin.com"])!);

        var solo = new State { Sessions = [primary] };
        Assert.Contains("MyChatCopy.exe", PassAccess.Warning(solo, primary, ["app:mychat.exe"])!);
        Assert.Contains("www.linkedin.com", PassAccess.Warning(solo, primary, ["linkedin.com"])!);
        Assert.Contains("WhatsApp", PassAccess.Warning(solo, primary, ["app:whatsapp.exe"])!);
        Assert.Null(PassAccess.Warning(solo, primary, whatsapp.Apps.Select(a => a.Key).Append("web.whatsapp.com").ToArray()));
    }

    [Fact]
    public void BrowserTabSweeperMatchesExtendedBrowserSupportAndExcludesElectron()
    {
        foreach (var browser in new[] { "chrome.exe", "msedge.exe", "firefox.exe", "zen.exe", "arc.exe", "opera_gx.exe", "thorium.exe", "waterfox.exe", "floorp.exe" })
            Assert.True(BrowserTabSweeper.IsSupportedBrowser(browser));
        foreach (var nonBrowser in new[] { "codex.exe", "antigravity.exe", "msedgewebview2.exe", "telegram.exe" })
            Assert.False(BrowserTabSweeper.IsSupportedBrowser(nonBrowser));

        Assert.True(BrowserSupport.AddressBar("", "", "نوار نشانی و جستجو", ""));
        Assert.True(BrowserSupport.AddressBar("", "", "نوار آدرس", ""));
        Assert.True(BrowserSupport.AddressBar("", "", "", "Ctrl+L"));
    }

    [Fact]
    public void PresetOrderPersistsReorderingAndAppendsMissingPresets()
    {
        string temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + "-presets.txt");
        try
        {
            var initial = PresetOrder.Load(temp);
            Assert.Equal(BuiltInPresets.All.Length, initial.Length);
            PresetOrder.SaveVisible(temp, initial, ["Shopping", "Instagram", "Telegram"], 3);
            var reloaded = PresetOrder.Load(temp);
            Assert.Equal("Shopping", reloaded[0].Name);
            Assert.Equal("Instagram", reloaded[1].Name);
            Assert.Equal("Telegram", reloaded[2].Name);
            Assert.Equal(BuiltInPresets.All.Length, reloaded.Length);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    [Fact]
    public void AppUpdatePointsToUserRepoAndParsesHashesAndVersions()
    {
        Assert.Equal("po-azarakhsh/IronLocker", AppUpdate.Repo);
        string sampleHash = new string('A', 64);
        string parsed = AppUpdate.ParseExpectedHash([
            "# checksums",
            $"{sampleHash}  IronLock-Setup-x64.exe",
            "0000  publish/IronLock.App.exe"
        ]);
        Assert.Equal(sampleHash, parsed);
        Assert.True(new AppUpdate.Release("99.0.0", "https://example.org/a", "https://example.org/b").Newer);
        Assert.False(new AppUpdate.Release("0.0.1", "https://example.org/a", "https://example.org/b").Newer);
        Assert.Equal("1h 5m left", MainWindow.CapLeft(3900));
        Assert.Equal("15 min left", MainWindow.CapLeft(900));
        Assert.Equal("5 of 30 minutes used today", MainWindow.CapUsed(300, 30));
    }

    [Fact]
    public void CustomThemeNormalizesHexAccentsAndComputesContrastLuma()
    {
        Assert.Equal("#5EB1C4", IronLock.App.App.NormalizeAccent("5eb1c4"));
        Assert.Equal("#AABBCC", IronLock.App.App.NormalizeAccent("#abc"));
        Assert.Equal("#EC4899", IronLock.App.App.NormalizeAccent(" #ec4899 "));
        Assert.Null(IronLock.App.App.NormalizeAccent(""));
        Assert.Null(IronLock.App.App.NormalizeAccent("not-a-color"));
        Assert.True(IronLock.App.App.Luma(System.Windows.Media.Color.FromRgb(0xF5, 0xF5, 0xF5)) > 165);
        Assert.True(IronLock.App.App.Luma(System.Windows.Media.Color.FromRgb(0x20, 0x20, 0x40)) < 165);
    }
}
