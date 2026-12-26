using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace IronLock.App;

internal static class AppUpdate
{
    public const string Repo = "po-azarakhsh/IronLocker";
    public static string Current => typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    internal sealed record Release(string Version, string InstallerUrl, string SumsUrl)
    {
        public bool Newer => Parse(Version) > Parse(Current);
    }

    public static async Task<Release> Check()
    {
        using var http = Client(TimeSpan.FromSeconds(20));
        using var response = await http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest");
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new InvalidOperationException("No IronLock release is published yet.");
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        string tag = json.RootElement.GetProperty("tag_name").GetString() ?? "";
        string version = tag.Trim().TrimStart('v', 'V');
        if (!Version.TryParse(version, out _))
            throw new InvalidOperationException("The latest release version could not be read.");
        string? installer = null, sums = null;
        foreach (var asset in json.RootElement.GetProperty("assets").EnumerateArray())
        {
            string name = asset.GetProperty("name").GetString() ?? "";
            string url = asset.GetProperty("browser_download_url").GetString() ?? "";
            if (name == "IronLock-Setup-x64.exe") installer = url;
            if (name == "SHA256SUMS.txt") sums = url;
        }
        if (installer == null || sums == null)
            throw new InvalidOperationException("The latest release is missing the installer or hash file.");
        return new(version, installer, sums);
    }

    public static async Task<string> Download(Release release)
    {
        string folder = Path.Combine(Path.GetTempPath(), "IronLockUpdate");
        Directory.CreateDirectory(folder);
        string installer = Path.Combine(folder, "IronLock-Setup-x64.exe");
        string sums = Path.Combine(folder, "SHA256SUMS.txt");
        using var http = Client(TimeSpan.FromMinutes(10));
        await File.WriteAllBytesAsync(sums, await http.GetByteArrayAsync(release.SumsUrl));
        await File.WriteAllBytesAsync(installer, await http.GetByteArrayAsync(release.InstallerUrl));
        string expected = ParseExpectedHash(File.ReadLines(sums));
        string actual = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(installer)));
        if (expected.Length != 64 || !actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The downloaded installer did not match the published hash.");
        return installer;
    }

    internal static string ParseExpectedHash(IEnumerable<string> lines) =>
        lines.Select(line => line.Trim())
            .Where(line => line.EndsWith("IronLock-Setup-x64.exe", StringComparison.OrdinalIgnoreCase))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0])
            .FirstOrDefault() ?? "";

    public static void Start(string installer)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(installer)
        {
            Arguments = InstallMode.User
                ? "/CURRENTUSER /MODE=user /SILENT /NORESTART /CLOSEAPPLICATIONS"
                : "/ALLUSERS /MODE=full /SILENT /NORESTART /CLOSEAPPLICATIONS",
            UseShellExecute = true
        });
    }

    private static HttpClient Client(TimeSpan timeout)
    {
        var http = new HttpClient { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("IronLock/" + Current);
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    internal static Version Parse(string value) =>
        Version.TryParse(value, out var version) ? version : new Version(0, 0, 0);
}
