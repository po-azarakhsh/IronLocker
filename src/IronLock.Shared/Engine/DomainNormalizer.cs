using System.Text.RegularExpressions;

namespace IronLock.Shared;

public static partial class DomainNormalizer
{
    [GeneratedRegex(@"^(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z][a-z0-9-]{1,62}$")]
    private static partial Regex Host();
    public static string Normalize(string input)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input);
        string s = input.Trim();
        if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) s = s[8..];
        else if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) s = s[7..];
        if (s.StartsWith("*.")) s = s[2..];
        if (s.EndsWith('*')) s = s[..^1];
        if (s.Length > 512 || s.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) ||
            s.IndexOfAny(['#', '?', '\\', '@', ':', '*']) >= 0 ||
            !Uri.TryCreate("https://" + s, UriKind.Absolute, out var uri) ||
            !Host().IsMatch(uri.IdnHost) || uri.IdnHost.Length > 253 ||
            uri.IdnHost.EndsWith(".localhost") || uri.AbsolutePath.Contains('@'))
            throw new ArgumentException("Enter a domain or path like reddit.com/r/all, without query parameters.");
        var path = uri.AbsolutePath.TrimEnd('/');
        if (s.Contains('/') && s[(s.IndexOf('/') + 1)..].Trim('/').Length > 0 && path == "")
            throw new ArgumentException("This path would block the entire site.");
        return uri.IdnHost + path;
    }

    // Both values use canonical host + path syntax. Paths are case-sensitive prefixes.
    public static bool Matches(string rule, string address)
    {
        var r = rule.Split('/', 2);
        var a = address.Split('/', 2);
        return (a[0] == r[0] || a[0].EndsWith("." + r[0], StringComparison.Ordinal)) &&
               (r.Length == 1 || (a.Length == 2 && a[1].StartsWith(r[1], StringComparison.Ordinal)));
    }

    public static string Firefox(string rule) => rule == "*" ? "*://*/*" :
        "*://*." + rule + (rule.Contains('/') ? "*" : "/*");

    public static string? Suggest(string rule) => rule.ToLowerInvariant() switch
    {
        "twitter.com" => "x.com", "x.com" => "twitter.com",
        "telegram.org" => "t.me", "instagram.com" => "instagr.am",
        "whatsapp.com" => "wa.me", _ => null
    };
}

public sealed record EnforcementPlan(AppRule[] Apps, string[] Block, string[] Allow, string[] Hosts)
{
    private static readonly string[] CommonSubdomains = ["www.", "m.", "mobile.", "api.", "web."];

    private static IEnumerable<string> ExpandHosts(string site) =>
        CommonSubdomains.Any(prefix => site.StartsWith(prefix, StringComparison.Ordinal) &&
            site.IndexOf('.', prefix.Length) >= 0)
            ? [site]
            : CommonSubdomains.Select(prefix => prefix + site).Prepend(site);

    public static EnforcementPlan From(IEnumerable<BlockProfile> source)
    {
        var profiles = source.ToArray();
        var sites = profiles.SelectMany(p => p.Sites).Distinct().ToArray();
        var allow = profiles.SelectMany(p => p.Exceptions).Distinct()
            .Where(e => !profiles.Any(p => p.Blocks(e))).ToArray();
        var blocks = profiles.Any(p => p.Study) ? sites.Prepend("*").ToArray() : sites;
        if (blocks.Length > 1000 || allow.Length > 1000)
            throw new ArgumentException("Browser policies accept up to 1,000 rules. Reduce the list.");
        var hosts = sites.Where(s => !s.Contains('/'))
            .SelectMany(ExpandHosts)
            .Where(h => h.Length <= 253 && !allow.Any(e => e.Split('/')[0] == h || DomainNormalizer.Matches(e, h)))
            .Distinct().Order(StringComparer.Ordinal).ToArray();
        return new(profiles.SelectMany(p => p.Apps).Distinct().ToArray(), blocks, allow, hosts);
    }
}
