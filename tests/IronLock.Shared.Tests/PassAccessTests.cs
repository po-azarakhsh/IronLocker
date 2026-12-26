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
}
