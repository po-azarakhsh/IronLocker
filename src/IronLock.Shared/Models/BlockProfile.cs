namespace IronLock.Shared;

public sealed record AppRule(string Name, string? Path = null, string? Original = null,
    string? Product = null, string? Hash = null)
{
    public string Key => "app:" + Name.ToLowerInvariant();
}

public sealed record BlockProfile
{
    public const int MaxRules = 500;
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "Deep Work Default";
    public AppRule[] Apps { get; init; } = [];
    public string[] Sites { get; init; } = [];
    public string[] Exceptions { get; init; } = [];
    public bool Study { get; init; }
    public bool Empty => !Study && Apps.Length + Sites.Length == 0;

    public BlockProfile Normalize()
    {
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(Name) || Name.Length > 64 || Name.Any(char.IsControl))
            throw new ArgumentException("Choose a profile name of 1 to 64 characters.");
        if (Apps.Length + Sites.Length + Exceptions.Length > MaxRules)
            throw new ArgumentException("This profile exceeds 500 rules.");
        foreach (var app in Apps) ProcessFingerprintMatcher.Validate(app);
        var next = this with
        {
            Name = Name.Trim(),
            Sites = Sites.Select(DomainNormalizer.Normalize).Distinct().ToArray(),
            Exceptions = Exceptions.Select(DomainNormalizer.Normalize).Distinct().ToArray(),
            Apps = Apps.DistinctBy(a => a.Key).ToArray()
        };
        if (next.Study && next.Exceptions.Length == 0)
            throw new ArgumentException("Add at least one study website first.");
        if (!next.Study && next.Exceptions.Any(e => !next.Sites.Any(s => DomainNormalizer.Matches(s, e))))
            throw new ArgumentException("Each exception must be inside a blocked domain or path.");
        return next;
    }

    public BlockProfile Add(IEnumerable<AppRule> apps, IEnumerable<string> sites) => this with
    {
        Apps = Apps.Concat(apps).DistinctBy(x => x.Key).ToArray(),
        Sites = Sites.Concat(sites).Distinct().ToArray()
    };

    public bool Blocks(string url) =>
        (Study || Sites.Any(s => DomainNormalizer.Matches(s, url))) &&
        !Exceptions.Any(e => DomainNormalizer.Matches(e, url));
}

public sealed record Preset(string Name, AppRule[] Apps, string[] Sites)
{
    public bool Selected(BlockProfile p) => Sites.All(p.Sites.Contains) &&
        Apps.All(a => p.Apps.Any(x => x.Key == a.Key));
}

public static class BuiltInPresets
{
    private static readonly Preset LegacyWhatsApp = new("WhatsApp",
        [new("WhatsApp.exe"), new("WhatsAppNative.exe")],
        ["web.whatsapp.com", "whatsapp.com", "wa.me", "api.whatsapp.com"]);
    private static readonly AppRule WhatsAppRoot = new("WhatsApp.Root.exe", Original: "WhatsApp.Root.dll");

    // Apply once on upgrade. Leave partial selections, web-only profiles and
    // existing rules with a user-selected path or fingerprint intact.
    public static BlockProfile UpgradeWhatsApp(BlockProfile profile)
    {
        if (!LegacyWhatsApp.Selected(profile) || profile.Apps.Any(a => a.Key == WhatsAppRoot.Key) ||
            profile.Apps.Length + profile.Sites.Length + profile.Exceptions.Length >= BlockProfile.MaxRules)
            return profile;
        return profile with { Apps = [..profile.Apps, WhatsAppRoot] };
    }

    public static readonly Preset[] LegacySocial =
    [
        new("Telegram", [new("Telegram.exe", Original: "Telegram.exe", Product: "Telegram Desktop"),
            new("Unigram.exe"), new("Kotatogram.exe")], ["web.telegram.org", "t.me", "telegram.me", "telegram.org"]),
        new("X / Twitter", [new("Twitter.exe"), new("X.exe")],
            ["x.com", "twitter.com", "mobile.twitter.com", "pro.x.com", "tweetdeck.twitter.com", "t.co", "twimg.com"]),
        new("YouTube Shorts", [], ["youtube.com/shorts", "www.youtube.com/shorts", "m.youtube.com/shorts"]),
        LegacyWhatsApp with { Apps = [..LegacyWhatsApp.Apps, WhatsAppRoot] },
        new("Instagram", [new("Instagram.exe")],
            ["instagram.com", "www.instagram.com", "m.instagram.com", "i.instagram.com", "instagr.am"])
    ];

    public static readonly Preset[] Social =
    [
        ..LegacySocial,
        new("Facebook", [new("Facebook.exe")],
            ["facebook.com", "www.facebook.com", "m.facebook.com", "web.facebook.com", "fb.com", "fb.me"]),
        new("TikTok", [new("TikTok.exe")],
            ["tiktok.com", "www.tiktok.com", "m.tiktok.com", "vm.tiktok.com"]),
        new("Reddit", [new("Reddit.exe")],
            ["reddit.com", "www.reddit.com", "old.reddit.com", "m.reddit.com", "redd.it"]),
        new("Snapchat", [new("Snapchat.exe")],
            ["snapchat.com", "www.snapchat.com", "web.snapchat.com"]),
        new("LinkedIn", [new("LinkedIn.exe")],
            ["linkedin.com", "www.linkedin.com", "lnkd.in"])
    ];

    public static readonly Preset Shopping = new("Shopping",
        [new("WindowsShoppingApp.exe"), new("Amazon.exe"), new("Amazon Shopping.exe"),
            new("eBay.exe"), new("Walmart.exe"), new("Target.exe"), new("BestBuy.exe"), new("Etsy.exe")],
        ["amazon.com", "ebay.com", "walmart.com", "target.com", "etsy.com", "aliexpress.com",
            "temu.com", "shein.com", "bestbuy.com", "costco.com", "wayfair.com", "newegg.com",
            "alibaba.com", "homedepot.com", "ikea.com", "macys.com"]);

    public static readonly Preset[] All = [..Social, Shopping];

    private static readonly AppRule[] LegacyGamingApps = [new("Steam.exe"), new("Discord.exe")];
    private static readonly string[] LegacyGamingSites =
        ["twitch.tv", "store.steampowered.com", "discord.com", "netflix.com"];

    public static BlockProfile WithSocial(BlockProfile profile) => profile.Add(
        Social.SelectMany(x => x.Apps), Social.SelectMany(x => x.Sites));

    public static BlockProfile GamingDefault() => new()
    {
        Name = "Gaming & Entertainment",
        Apps =
        [
            new("Steam.exe"), new("Discord.exe"), new("EpicGamesLauncher.exe"), new("Battle.net.exe"),
            new("GalaxyClient.exe"), new("EADesktop.exe"), new("upc.exe"), new("RobloxPlayerBeta.exe")
        ],
        Sites =
        [
            "twitch.tv", "store.steampowered.com", "discord.com", "netflix.com", "epicgames.com",
            "battle.net", "gog.com", "ea.com", "ubisoft.com", "roblox.com", "disneyplus.com", "hulu.com"
        ]
    };

    public static BlockProfile SocialDefault() => WithSocial(new() { Name = "Social apps" });

    public static List<BlockProfile> Seed() =>
    [
        WithSocial(new()).Normalize(),
        GamingDefault().Normalize(),
        new() { Name = "Strict Study Allowlist", Study = true, Exceptions =
            ["youtube.com", "scholar.google.com", "github.com", "stackoverflow.com", "arxiv.org"] },
        SocialDefault().Normalize()
    ];

    // Apply once on upgrade. Only extend profiles that still match the complete previous defaults.
    public static BlockProfile UpgradeDefaultPresets(BlockProfile profile)
    {
        if (profile.Name == "Gaming & Entertainment" && IsLegacyGaming(profile))
            return GamingDefault() with { Id = profile.Id };
        if (LegacySocial.All(p => p.Selected(profile)) && Social.Any(p => !p.Selected(profile)))
        {
            var expanded = WithSocial(profile);
            if (expanded.Apps.Length + expanded.Sites.Length + expanded.Exceptions.Length <= BlockProfile.MaxRules)
                return expanded;
        }
        return profile;
    }

    private static bool IsLegacyGaming(BlockProfile profile) =>
        !profile.Study && profile.Exceptions.Length == 0 &&
        profile.Apps.Select(a => a.Key).OrderBy(x => x).SequenceEqual(LegacyGamingApps.Select(a => a.Key).OrderBy(x => x)) &&
        profile.Sites.OrderBy(x => x).SequenceEqual(LegacyGamingSites.OrderBy(x => x));
}
