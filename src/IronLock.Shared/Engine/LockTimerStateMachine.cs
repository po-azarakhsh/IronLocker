using System.Security.Cryptography;

namespace IronLock.Shared;

public static class LockTimerStateMachine
{
    private static void Require(bool valid, string reason)
    {
        if (!valid) throw new InvalidOperationException(reason);
    }

    private static BlockProfile Find(State state, Guid id) =>
        state.Profiles.Find(p => p.Id == id) ?? throw new InvalidOperationException("Select a saved profile.");

    private static int Validate(LockOptions options)
    {
        Require(Enum.IsDefined(options.Tier), "Choose a valid lock strength.");
        int duration = LockDuration.ToSeconds(options.Minutes, options.Seconds);
        var pass = options.Pass ?? new();
        Require(pass.Minutes is 0 or >= 5 and <= 120 && pass.Uses is >= 1 and <= 3 &&
            pass.CooldownMinutes is >= 0 and <= 1440, "Passes must be 5–120 minutes with 1–3 uses.");
        Require(!options.Emergency || options.Tier == Tier.Heavy, "Challenges are available on Heavy locks only.");
        if (options.Tier == Tier.Frozen)
        {
            Require(options.Confirmation == "LOCK", "Type LOCK to confirm a Frozen lock.");
            Require(pass.Minutes == 0, "Frozen locks do not allow passes.");
        }
        return duration;
    }

    private static void Start(State state, BlockProfile profile, LockOptions options, DateTime now,
        Guid source = default, int? seconds = null)
    {
        int requested = Validate(options);
        Require(!profile.Empty, "Choose at least one app or website.");
        int duration = seconds ?? requested;
        var s = new LockSession { Profile = profile, Duration = duration, Remaining = duration,
            Tier = options.Tier, Emergency = options.Emergency, Source = source,
            Pass = options.Pass ?? new(), Bank = (options.Pass?.Minutes ?? 0) * 60 };
        state.Sessions.Add(s);
        state.Log(now, $"{profile.Name} · {s.Tier} lock started");
    }

    private static void CheckEditable(State state, Guid id, DateTime now)
    {
        Require(!state.Sessions.Any(s => s.Profile.Id == id || s.Source == id) &&
            !state.Schedules.Any(r => (r.Id == id || r.ProfileId == id) && ScheduleEvaluator.Protected(r, now)),
            "This profile or rule is protected during a lock or scheduled window.");
    }

    // Apply to a working copy. The service commits the validated result as one transaction.
    public static void Apply(State state, Request request, DateTime now)
    {
        var id = request.Id;
        Require(request.Text.Length <= 256 && !request.Text.Any(char.IsControl), "Use a single short line.");
        switch (request.Method)
        {
            case Op.Status: return;
            case Op.SaveProfile:
                var p = request.Profile!.Normalize();
                CheckEditable(state, p.Id, now);
                Require(!p.Empty || !(state.Schedules.Any(x=>x.ProfileId==p.Id) || state.Budgets.Any(x=>x.ProfileId==p.Id)),
                    "A scheduled or budgeted profile needs at least one rule.");
                Require(!state.Profiles.Any(x => x.Id != p.Id && x.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)),
                    "That profile name is in use.");
                int ix = state.Profiles.FindIndex(x => x.Id == p.Id);
                if (ix < 0) state.Profiles.Add(p); else state.Profiles[ix] = p;
                break;
            case Op.RemoveProfile:
                CheckEditable(state, id, now);
                Require(state.Profiles.Count > 1 && !state.Schedules.Any(r => r.ProfileId == id) &&
                    !state.Budgets.Any(b => b.ProfileId == id), "Keep one profile and remove linked rules first.");
                state.Profiles.Remove(Find(state, id));
                break;
            case Op.Start:
                Start(state, Find(state, id), request.Options!, now);
                break;
            case Op.StartCustom:
                var custom = (request.Profile ?? throw new InvalidOperationException("Choose at least one app or website.")).Normalize();
                Require(!state.Profiles.Any(x => x.Id == custom.Id), "Custom locks must use their own lock ID.");
                Require(id == Guid.Empty || (!state.Profiles.Any(x => x.Id == id) &&
                    !state.Schedules.Any(x => x.Id == id) && !state.Budgets.Any(x => x.Id == id)),
                    "Custom lock ID conflicts with a saved item.");
                Require(id == Guid.Empty || !state.Sessions.Any(x => x.Source == id),
                    "This custom lock is already active.");
                Start(state, custom, request.Options!, now, source: id);
                break;
            case Op.SaveSchedule:
                var rule = request.Schedule!;
                CheckEditable(state, rule.Id, now);
                Require(!Find(state, rule.ProfileId).Empty, "Choose a profile with at least one rule.");
                Require(rule.Id != Guid.Empty && rule.Days is >= 1 and <= 127 &&
                        rule.Start is >= 0 and < 1440 && rule.End is >= 0 and < 1440 && rule.Start != rule.End,
                        "Select at least one day and a valid time range.");
                Validate(rule.Options);
                var old = state.Schedules.Find(x => x.Id == rule.Id);
                state.Schedules.RemoveAll(x => x.Id == rule.Id);
                state.Schedules.Add(rule with { LastOccurrence = old?.LastOccurrence });
                break;
            case Op.RemoveSchedule:
                CheckEditable(state, id, now);
                state.Schedules.RemoveAll(x => x.Id == id);
                break;
            case Op.SaveBudget:
                var budget = request.Budget!;
                Require(!Find(state, budget.ProfileId).Empty, "Choose a profile with at least one rule.");
                Require(budget.Id != Guid.Empty && budget.Minutes is > 0 and <= 1440, "Choose 1–1,440 minutes.");
                var current = state.Budgets.Find(b => b.ProfileId == budget.ProfileId || b.Id == budget.Id);
                if (current != null)
                {
                    CheckEditable(state, current.Id, now);
                    Require(current.ProfileId == budget.ProfileId, "That cap belongs to another profile.");
                    int used = Math.Min(current.Used, budget.Minutes * 60);
                    state.Budgets[state.Budgets.IndexOf(current)] = current with { Minutes = budget.Minutes, Used = used };
                }
                else
                {
                    CheckEditable(state, budget.Id, now);
                    state.Budgets.Add(budget with { Day = DateOnly.FromDateTime(now), Used = 0 });
                }
                break;
            case Op.RemoveBudget:
                CheckEditable(state, id, now);
                state.Budgets.RemoveAll(x => x.Id == id);
                break;
            case Op.TabBlocked:
                if (state.Sessions.Count != 0) Deflect(state, now, "Website");
                break;
            default:
                var s = state.Sessions.Find(x => x.Id == id) ?? throw new InvalidOperationException("This lock has ended.");
                Change(state, s, request, now);
                break;
        }
        // Reserve list capacity for automatic starts as well as current sessions.
        var pending = state.Schedules.Select(x=>x.ProfileId).Concat(state.Budgets.Select(x=>x.ProfileId)).ToHashSet();
        var all = state.Sessions.Select(x=>x.Profile).Concat(state.Profiles.Where(p=>pending.Contains(p.Id))).ToArray();
        if (all.SelectMany(p=>p.Sites).Distinct().Count() + (all.Any(p=>p.Study)?1:0) > 1000 ||
            all.SelectMany(p=>p.Exceptions).Distinct().Count() > 1000)
            throw new InvalidOperationException("Active and automatic locks exceed the browser policy limit.");
        EnforcementPlan.From(state.Sessions.Select(x => x.Effective));
    }

    private static void Change(State state, LockSession s, Request r, DateTime now)
    {
        switch (r.Method)
        {
            case Op.Add:
                BlockProfile extra = r.Profile!;
                Require(!extra.Study && extra.Exceptions.Length == 0 && !extra.Empty, "Only apps and websites can be added.");
                var merged = s.Profile.Add(extra.Apps, extra.Sites.Select(DomainNormalizer.Normalize)).Normalize();
                Require(!extra.Sites.Select(DomainNormalizer.Normalize).Any(site =>
                    merged.Exceptions.Any(e => DomainNormalizer.Matches(e, site))),
                    "An existing exception covers this site.");
                s.Profile = merged;
                break;
            case Op.Extend:
                int extension = LockDuration.ToSeconds(r.Minutes, r.Seconds);
                Require(extension <= int.MaxValue - s.Duration, "The extended duration is too large for the timer.");
                s.Duration += extension;
                s.Remaining += extension;
                break;
            case Op.Upgrade:
                var tier = r.Options!.Tier;
                Require(tier > s.Tier, "Strictness can only increase.");
                Validate(new(s.Duration / 60, tier, Confirmation: r.Options.Confirmation, Seconds: s.Duration % 60));
                s.Tier = tier;
                s.Emergency = false;
                s.Challenge = null;
                s.EscapeWait = -1;
                if (tier == Tier.Frozen) EndPass(s, true);
                break;
            case Op.Cancel:
                Require(s.Tier == Tier.Standard && r.Text == "CANCEL", "Only Standard locks can be cancelled.");
                s.Remaining = 0;
                break;
            case Op.PreparePass:
                Require(CanUse(s), "No pass is currently available.");
                s.Guard = s.Pass.Guard ? 10 : 0;
                break;
            case Op.ActivatePass:
                Require(CanUse(s) && (!s.Pass.Guard || s.Guard == 0), "Wait for the countdown or check your remaining allowance.");
                var allowed = Items(s.Profile);
                string[] selected = r.Items ?? [];
                Require(selected.Length > 0 && selected.All(allowed.Contains), "Select at least one locked item.");
                Require(!selected.Contains("*") || allowed.All(selected.Contains), "Study mode requires a whole-profile pass.");
                s.Released = selected.Distinct().ToArray();
                s.Uses++;
                s.Guard = -1;
                state.Today(now).Passes++;
                state.Log(now, $"{s.Profile.Name} · Pass {s.Uses} · {s.Released.Length} items" +
                    (r.Text.Length == 0 ? "" : " · " + r.Text));
                break;
            case Op.Relock:
                Require(s.ActivePass, "No allowance is running.");
                EndPass(s, false);
                break;
            case Op.Forfeit:
                EndPass(s, true);
                break;
            case Op.Challenge:
                Require(s.Tier == Tier.Heavy && s.Emergency && s.EscapeWait < 0, "Emergency escape is disabled.");
                s.Challenge = RandomNumberGenerator.GetString("abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789", 120);
                break;
            case Op.Answer:
                Require(s.Emergency && s.Challenge != null && s.Challenge == r.Text, "The challenge does not match.");
                s.EscapeWait = 300;
                s.Challenge = null;
                break;
            case Op.Escape:
                Require(s.Tier == Tier.Heavy && s.Emergency && s.EscapeWait == 0, "Complete the challenge and wait five minutes.");
                s.Remaining = 0;
                break;
            default: throw new InvalidOperationException("Unknown command.");
        }
        if (s.Remaining == 0) Finish(state, s, now);
    }

    public static string[] Items(BlockProfile p) => p.Sites.Concat(p.Apps.Select(x => x.Key))
        .Concat(p.Study ? ["*"] : Array.Empty<string>()).ToArray();

    public static bool CanUse(LockSession s) =>
        s.Tier != Tier.Frozen && s.Bank > 0 && !s.ActivePass && s.Cooldown == 0 && s.Uses < s.Pass.Uses;

    private static void EndPass(LockSession s, bool forfeit)
    {
        s.Released = [];
        s.Guard = -1;
        if (forfeit || s.Uses >= s.Pass.Uses) s.Bank = 0;
        s.Cooldown = s.Bank > 0 ? s.Pass.CooldownMinutes * 60 : 0;
    }

    private static void Finish(State state, LockSession s, DateTime now)
    {
        state.Sessions.Remove(s);
        state.Today(now).Saved += Math.Max(0, s.Pass.Minutes * 60 - s.UsedSeconds);
        state.Log(now, $"{s.Profile.Name} · Lock ended · {s.UsedSeconds / 60} pass minutes used");
        state.Notify(s.Profile.Name + " · Lock finished");
    }

    public static void Deflect(State state, DateTime now, string item)
    {
        state.Today(now).Attempts++;
        state.Notify(item + " is locked");
    }

    // Wall time is used for calendars only. A new boot resumes the persisted
    // countdown conservatively and forfeits an in-flight pass.
    public static bool Advance(State state, long uptime, string boot, DateTime now,
        IReadOnlySet<Guid>? foreground = null)
    {
        bool changed = false;
        bool reset = state.Boot != boot || uptime < state.Tick;
        int elapsed = reset ? 0 : (int)Math.Min((uptime - state.Tick) / 1000, int.MaxValue);
        // Start an idle timer on the command's actual tick. Otherwise a short
        // countdown could lose nearly a second to a pre-existing fractional tick.
        state.Tick = reset || (state.Sessions.Count == 0 && state.Budgets.Count == 0)
            ? uptime : state.Tick + elapsed * 1000L;
        state.Boot = boot;
        state.Checkpoint = now;
        int focused = 0;
        foreach (var s in state.Sessions.ToArray())
        {
            if (reset && s.ActivePass) { EndPass(s, true); changed = true; }
            int used = s.ActivePass ? Math.Min(s.PassLeft, elapsed) : 0;
            focused = Math.Max(focused, Math.Min(s.Remaining, elapsed - used));
            s.Remaining -= elapsed - (s.Pass.NetFocus ? used : 0);
            s.Cooldown = Math.Max(0, s.Cooldown - elapsed);
            if (s.Guard >= 0) s.Guard = Math.Max(0, s.Guard - elapsed);
            if (s.EscapeWait >= 0) s.EscapeWait = Math.Max(0, s.EscapeWait - elapsed);
            if (s.ActivePass)
            {
                s.Bank -= used;
                s.UsedSeconds += used;
                state.Today(now).PassSeconds += used;
                if (s.Bank == 0)
                {
                    EndPass(s, false);
                    state.Notify(s.Profile.Name + " · Allowance ended");
                    changed = true;
                }
            }
            if (s.Remaining <= 0) { Finish(state, s, now); changed = true; }
        }
        if (focused > 0) state.Today(now).Seconds += focused;
        foreach (var rule in state.Schedules)
        {
            var window = ScheduleEvaluator.Window(rule, now);
            if (window == null) continue;
            string key = window.Value.Start.ToString("yyyyMMddHHmm", System.Globalization.CultureInfo.InvariantCulture);
            if (rule.LastOccurrence == key || state.Sessions.Any(s => s.Source == rule.Id)) continue;
            Start(state, Find(state, rule.ProfileId), rule.Options, now, rule.Id,
                (int)Math.Ceiling((window.Value.End - now).TotalSeconds));
            rule.LastOccurrence = key;
            changed = true;
        }
        var day = DateOnly.FromDateTime(now);
        foreach (var b in state.Budgets)
        {
            if (b.Day < day) { b.Day = day; b.Used = 0; changed = true; }
            if (b.Used >= b.Minutes * 60 || foreground?.Contains(b.ProfileId) != true) continue;
            int left = b.Minutes * 60 - b.Used;
            b.Used += Math.Min(elapsed, left);
            if (left > 300 && left - elapsed <= 300) state.Notify(Find(state, b.ProfileId).Name + " · 5 minutes left today");
            if (b.Used == b.Minutes * 60 && !state.Sessions.Any(x => x.Source == b.Id))
            {
                Start(state, Find(state, b.ProfileId), new(), now, b.Id,
                    (int)Math.Ceiling((now.Date.AddDays(1) - now).TotalSeconds));
                changed = true;
            }
        }
        return changed;
    }
}
