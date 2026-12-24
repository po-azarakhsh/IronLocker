using System.Diagnostics;
using System.Security.Cryptography;

namespace IronLock.Shared;

public static class ProcessFingerprintMatcher
{
    public static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
        { "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "vivaldi.exe",
          "iexplore.exe", "msedgewebview2.exe", "browser.exe", "chrome_proxy.exe", "msedge_proxy.exe", "librewolf.exe" };

    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "smss.exe", "wininit.exe", "explorer.exe", "svchost.exe", "csrss.exe", "lsass.exe",
        "winlogon.exe", "dwm.exe", "taskmgr.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "conhost.exe",
        "services.exe", "regedit.exe", "mmc.exe", "sihost.exe", "runtimebroker.exe", "searchhost.exe",
        "startmenuexperiencehost.exe", "shellexperiencehost.exe", "applicationframehost.exe", "msiexec.exe",
        "securityhealthsystray.exe", "userinit.exe", "logonui.exe", "windowsTerminal.exe", "consent.exe",
        "ironlock.service.exe", "ironlock.app.exe", "unins000.exe", "taskhostw.exe", "rundll32.exe",
        "dllhost.exe", "ctfmon.exe", "smartscreen.exe", "textinputhost.exe", "systemsettings.exe"
    };
    private static bool Exempt(string? name) =>
        name != null && (Protected.Contains(name) || Browsers.Contains(name));
    public static bool Safe(AppRule a) => !Exempt(a.Name) && !Exempt(a.Original) &&
        !Exempt(Path.GetFileName(a.Path)) &&
        !(a.Path?.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\",
            StringComparison.OrdinalIgnoreCase) ?? false);

    public static void Validate(AppRule a)
    {
        if (string.IsNullOrWhiteSpace(a.Name) || a.Name.Length is < 5 or > 255 ||
            !a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            a.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !Safe(a) ||
            a.Path?.Length > 1024 || a.Original?.Length > 255 || a.Product?.Length > 255 ||
            (a.Hash != null && (a.Hash.Length != 64 || !a.Hash.All(Uri.IsHexDigit))))
            throw new ArgumentException("Choose a desktop executable. Browsers, IronLock and system tools are protected.");
    }

    public static AppRule Inspect(string path, bool hash = true)
    {
        string full = Path.GetFullPath(path);
        var info = FileVersionInfo.GetVersionInfo(full);
        string? digest = null;
        if (hash)
        {
            using var file = File.Open(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            digest = Convert.ToHexString(SHA256.HashData(file));
        }
        return new(Path.GetFileName(full), full, info.OriginalFilename, info.ProductName, digest);
    }

    private static bool Same(string? x, string? y) =>
        !string.IsNullOrWhiteSpace(x) && string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
    private static bool SamePath(string? x, string? y)
    {
        if (x == null || y == null || !Path.IsPathFullyQualified(x) || !Path.IsPathFullyQualified(y)) return false;
        try { return Same(Path.GetFullPath(x),Path.GetFullPath(y)); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { return false; }
    }
    public static bool Matches(AppRule rule, AppRule actual) => Safe(actual) && Safe(rule) &&
        (Same(rule.Name, actual.Name) || SamePath(rule.Path, actual.Path) ||
         Same(rule.Name, actual.Original) || Same(rule.Original, actual.Original) ||
         Same(rule.Hash, actual.Hash) || (rule.Product?.Length > 3 && Same(rule.Product, actual.Product)));
}
