namespace IronLock.Tracking;

public static class BrowserSupport
{
    // Match actual foreground browser executables. Electron apps such as Codex
    // also use Chromium window classes and must remain ordinary desktop apps.
    private static readonly HashSet<string> Executables = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome.exe", "msedge.exe", "brave.exe", "opera.exe", "opera_gx.exe", "vivaldi.exe",
        "firefox.exe", "librewolf.exe", "waterfox.exe", "floorp.exe", "zen.exe", "zen-browser.exe",
        "arc.exe", "browser.exe", "chromium.exe", "thorium.exe", "avastbrowser.exe", "iexplore.exe"
    };
    public static bool IsBrowser(string exe) => Executables.Contains(exe);

    public static bool AddressBar(string id,string className,string name,string shortcut)
    {
        if (id.ToLowerInvariant() is "addresseditbox" or "urlbar-input" or "omnibox" or "addressfield"
            or "address-field" or "address_field" or "urlbar" or "addressbar" or "address-bar") return true;
        if (className.Equals("OmniboxViewViews",StringComparison.OrdinalIgnoreCase)) return true;
        if (shortcut.ToLowerInvariant() is "ctrl+l" or "alt+d" or "control+l") return true;
        return name.ToLowerInvariant() is "address and search bar" or "search or enter web address"
            or "address bar" or "search with google or enter address" or "address and search"
            or "address field" or "search or enter address" or "نوار نشانی و جستجو" or "نوار آدرس";
    }
}
