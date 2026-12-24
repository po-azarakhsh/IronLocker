namespace IronLock.Tracking;

public enum UsageKind { Application, Website }
public sealed record UsageRow(UsageKind Kind, string Name, long Milliseconds);
public sealed record UsageReport(bool Enabled, UsageRow[] Apps, UsageRow[] Sites);
internal readonly record struct UsageKey(DateOnly Day, UsageKind Kind, string Name);

public sealed record ForegroundTarget(string Executable, string? Domain)
{
    // Keep distinct app processes distinct. Only display names are prettified.
    public static string AppName(string executable) => executable.ToLowerInvariant() switch
    {
        "codex.exe" => "Codex", "antigravity.exe" => "Antigravity",
        "code.exe" => "Visual Studio Code", "explorer.exe" => "File Explorer",
        "chrome.exe" => "Google Chrome", "msedge.exe" => "Microsoft Edge",
        "firefox.exe" => "Firefox", "brave.exe" => "Brave", "opera.exe" => "Opera",
        "vivaldi.exe" => "Vivaldi", "librewolf.exe" => "LibreWolf",
        "ironlock.app.exe" => "IronLock", "windowsterminal.exe" => "Windows Terminal",
        _ => Path.GetFileNameWithoutExtension(executable)
    };

    // The full address is transient. Do not retain paths, query strings, page titles or credentials.
    public static string? Site(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        string raw=address.Trim();
        if (raw.Length>65536 || raw.Contains('\\')) return null;
        if (!raw.Contains("://")) raw="https://"+raw;
        if (!Uri.TryCreate(raw,UriKind.Absolute,out var url) || url.Scheme is not ("http" or "https")
            || url.UserInfo.Length!=0 || url.HostNameType!=UriHostNameType.Dns) return null;
        string host=url.IdnHost.TrimEnd('.').ToLowerInvariant();
        if (host.StartsWith("www.",StringComparison.Ordinal)) host=host[4..];
        if (!host.Contains('.') || host.Length>253 || Uri.CheckHostName(host)!=UriHostNameType.Dns) return null;
        if (host is "youtu.be" or "youtube.com" || host.EndsWith(".youtube.com",StringComparison.Ordinal))
            return "youtube.com";
        return host;
    }
}

// Samples bracket a foreground interval. Missing samples, tray exit and sleep
// never leave an open interval accruing minutes against the last application.
internal sealed class UsageAccumulator
{
    internal readonly Dictionary<UsageKey,long> Pending = [];
    private ForegroundTarget? previous;
    private Moment last;

    public void Reset() => previous = null;

    public void Sample(Moment now, ForegroundTarget? current)
    {
        var before = previous;
        var start = last;
        previous = current;
        last = now;
        long ms = now.Tick - start.Tick;
        if (before == null || ms is <= 0 or > 3000 || now.Boot != start.Boot) return;

        void Credit(DateOnly day, long amount)
        {
            if (amount <= 0) return;
            void Add(UsageKind kind, string name)
            {
                var key = new UsageKey(day,kind,name);
                Pending[key] = Pending.GetValueOrDefault(key) + amount;
            }
            Add(UsageKind.Application,before.Executable.ToLowerInvariant());
            if (before.Domain != null) Add(UsageKind.Website,before.Domain);
        }

        var firstDay = DateOnly.FromDateTime(start.Local.DateTime);
        var lastDay = DateOnly.FromDateTime(now.Local.DateTime);
        long first = ms;
        if (firstDay != lastDay)
            first = Math.Min(ms,(long)(start.Local.Date.AddDays(1)-start.Local.DateTime).TotalMilliseconds);
        Credit(firstDay,first);
        Credit(lastDay,ms-first);
    }
}
