using System.Text.Json;
using System.Text.Json.Serialization;

namespace IronLock.App;

internal sealed record CustomSiteRule(
    Guid Id,
    string Name,
    string[] Sites,
    Tier Tier = Tier.Heavy,
    string Duration = "24h");

internal static class CustomLockStore
{
    private static readonly string PathName = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IronLock", "custom-locks.json");

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly char[] Separators = [',', ';', '\r', '\n', ' ', '\t'];

    public static string[] ParseSites(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new ArgumentException("Enter at least one website domain or URL path.");
        var tokens = raw.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var sites = tokens.Select(DomainNormalizer.Normalize).Distinct(StringComparer.Ordinal).ToArray();
        if (sites.Length == 0)
            throw new ArgumentException("Enter at least one website domain or URL path.");
        if (sites.Length > BlockProfile.MaxRules)
            throw new ArgumentException($"A custom lock can contain up to {BlockProfile.MaxRules} websites.");
        return sites;
    }

    public static string BuildName(string[] sites, string? rawLabel)
    {
        string text = string.IsNullOrWhiteSpace(rawLabel)
            ? (sites.Length == 1 ? sites[0] : $"{sites[0]} +{sites.Length - 1}")
            : rawLabel.Trim();
        if (text.Any(char.IsControl))
            throw new ArgumentException("Use a single short line for the label.");
        if (text.Length > 64)
            text = sites.Length == 1 ? text[..64] : $"{sites[0][..Math.Min(sites[0].Length, 52)]} +{sites.Length - 1}";
        return text;
    }

    public static CustomSiteRule Create(string rawSites, string? rawLabel, Tier tier, string rawDuration, Guid? id = null)
    {
        var sites = ParseSites(rawSites);
        var name = BuildName(sites, rawLabel);
        if (!Enum.IsDefined(tier))
            throw new ArgumentException("Choose a valid lock strength.");
        if (!LockDuration.TryParse(rawDuration, out int seconds))
            throw new ArgumentException(LockDuration.InputHint);
        return new(id is { } existing && existing != Guid.Empty ? existing : Guid.NewGuid(),
            name, sites, tier, LockDuration.Format(seconds));
    }

    public static List<CustomSiteRule> Load() => Load(PathName);

    internal static List<CustomSiteRule> Load(string path)
    {
        if (!File.Exists(path)) return [];
        try
        {
            var items = JsonSerializer.Deserialize<List<CustomSiteRule>>(File.ReadAllText(path), Json);
            if (items == null) return [];
            var valid = new List<CustomSiteRule>(items.Count);
            var seen = new HashSet<Guid>();
            foreach (var item in items)
            {
                if (item == null || item.Sites == null || item.Sites.Length == 0) continue;
                try
                {
                    var normalized = item.Sites.Select(DomainNormalizer.Normalize).Distinct(StringComparer.Ordinal).ToArray();
                    if (normalized.Length == 0 || normalized.Length > BlockProfile.MaxRules) continue;
                    if (!Enum.IsDefined(item.Tier)) continue;
                    if (!LockDuration.TryParse(item.Duration ?? "", out int seconds)) continue;
                    var ruleId = item.Id != Guid.Empty && seen.Add(item.Id) ? item.Id : Guid.NewGuid();
                    seen.Add(ruleId);
                    valid.Add(new(ruleId, BuildName(normalized, item.Name), normalized, item.Tier, LockDuration.Format(seconds)));
                }
                catch (ArgumentException) { /* Skip malformed saved rule */ }
            }
            return valid;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    public static void Save(IEnumerable<CustomSiteRule> rules) => Save(PathName, rules);

    internal static void Save(string path, IEnumerable<CustomSiteRule> rules)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(rules, Json));
        File.Move(temp, path, overwrite: true);
    }
}
