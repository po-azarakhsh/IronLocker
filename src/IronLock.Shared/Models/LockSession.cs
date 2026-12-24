using System.Text.Json.Serialization;

namespace IronLock.Shared;

public enum Tier { Standard, Heavy, Frozen }

public sealed record Allowance(int Minutes = 0, int Uses = 1, int CooldownMinutes = 0,
    bool Guard = true, bool NetFocus = false);

public sealed record LockOptions(int Minutes = 60, Tier Tier = Tier.Heavy, Allowance? Pass = null,
    bool Emergency = false, string Confirmation = "", int Seconds = 0);

public sealed class LockSession
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid Source { get; init; }
    public required BlockProfile Profile { get; set; }
    public Tier Tier { get; set; }
    public bool Emergency { get; set; }
    public int Duration { get; set; }
    public int Remaining { get; set; }
    public Allowance Pass { get; init; } = new();
    public int Bank { get; set; }
    public int Uses { get; set; }
    public int Cooldown { get; set; }
    public string[] Released { get; set; } = [];
    public int Guard { get; set; } = -1;
    public int EscapeWait { get; set; } = -1;
    public string? Challenge { get; set; }
    public int UsedSeconds { get; set; }
    public bool ActivePass => Released.Length > 0;
    public int PassLeft => Pass.NetFocus ? Bank : Math.Min(Bank, Remaining);

    [JsonIgnore]
    public BlockProfile Effective => Profile with
    {
        Apps = Profile.Apps.Where(a => !Released.Contains(a.Key)).ToArray(),
        Sites = Profile.Sites.Where(s => !Released.Contains(s)).ToArray(),
        Study = Profile.Study && !Released.Contains("*"),
        Exceptions = Profile.Exceptions.Concat(Released.Where(s => s != "*" && !s.StartsWith("app:")))
            .Where(e => (Profile.Study && !Released.Contains("*")) ||
                Profile.Sites.Any(s => !Released.Contains(s) && DomainNormalizer.Matches(s, e))).Distinct().ToArray()
    };
}
