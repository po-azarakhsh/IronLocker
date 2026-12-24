namespace IronLock.Shared;

public sealed record ScheduleRule(Guid Id, Guid ProfileId, int Days, int Start, int End,
    LockOptions Options, bool Protect = true)
{
    public string? LastOccurrence { get; set; }
}

public sealed record AllowanceBudget(Guid Id, Guid ProfileId, int Minutes)
{
    public int Used { get; set; }
    public DateOnly Day { get; set; }
}

public sealed class FocusStats
{
    public int Seconds { get; set; }
    public int Attempts { get; set; }
    public int Passes { get; set; }
    public int PassSeconds { get; set; }
    public int Saved { get; set; }
}

public sealed record Activity(DateTime When, string Description);
public sealed class State
{
    public List<BlockProfile> Profiles { get; set; } = BuiltInPresets.Seed();
    public List<LockSession> Sessions { get; set; } = [];
    public List<ScheduleRule> Schedules { get; set; } = [];
    public List<AllowanceBudget> Budgets { get; set; } = [];
    public Dictionary<DateOnly, FocusStats> Stats { get; set; } = [];
    public List<Activity> History { get; set; } = [];
    public DateTime Checkpoint { get; set; }
    public long Tick { get; set; }
    public string Boot { get; set; } = "";
    public long NoticeId { get; set; }
    public string Notice { get; set; } = "";
    public string Health { get; set; } = "";

    public void Notify(string text) { Notice = text; NoticeId++; }

    public void Log(DateTime now, string message)
    {
        History.Insert(0, new(now, message));
        if (History.Count > 250) History.RemoveAt(250);
    }
    public FocusStats Today(DateTime now)
    {
        var date = DateOnly.FromDateTime(now);
        if (!Stats.TryGetValue(date, out var stats)) Stats.Add(date, stats = new());
        return stats;
    }
}
