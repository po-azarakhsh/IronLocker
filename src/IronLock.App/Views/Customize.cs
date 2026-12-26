using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static IronLock.App.Ui;

namespace IronLock.App;

public partial class MainWindow
{
    private List<CustomSiteRule> customRules = [];
    private string customSites = "";
    private string customLabel = "";
    private string customDuration = "24h";
    private Tier customTier = Tier.Heavy;

    private bool IsSavedProfile(LockSession session) =>
        state.Profiles.Any(p => p.Id == session.Profile.Id);

    private void SaveCustomRules()
    {
        if (!client.Local) CustomLockStore.Save(customRules);
    }

    private static string TierColor(Tier tier) => tier switch
    {
        Tier.Frozen => "Red",
        Tier.Heavy => "Amber",
        _ => "Accent"
    };

    private FrameworkElement CustomizeCard()
    {
        var activeCustom = state.Sessions.Where(x => !IsSavedProfile(x)).ToArray();
        var unlocked = customRules.Where(r => !state.Sessions.Any(s => s.Source == r.Id)).ToArray();
        var badge = activeCustom.Length > 0
            ? Tag($"{activeCustom.Length} active", activeCustom.Any(s => s.Tier == Tier.Frozen) ? "Red" : "Amber")
            : Tag(customRules.Count > 0 ? $"{customRules.Count} {(customRules.Count == 1 ? "rule" : "rules")}" : "Per-site locks");
        var lockAll = Btn(unlocked.Length > 0 ? $"Lock all ({unlocked.Length})" : "Lock all",
            () => _ = EngageAllCustomRules(), true, "\uE72E");
        lockAll.Name = "CustomizeLockAll";
        lockAll.IsEnabled = unlocked.Length > 0;

        var sitesBox = Field(customSites, 2000);
        sitesBox.Name = "CustomizeSites";
        sitesBox.TextChanged += (_, _) => customSites = sitesBox.Text;
        var labelBox = Field(customLabel, 64);
        labelBox.Name = "CustomizeLabel";
        labelBox.TextChanged += (_, _) => customLabel = labelBox.Text;

        var topRow = new Grid();
        topRow.ColumnDefinitions.Add(new() { Width = new(1.65, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new() { Width = new(10) });
        topRow.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        var sitesField = Hint(sitesBox, "Website(s), e.g. x.com or site1.com, site2.com");
        var labelField = Hint(labelBox, "Label (optional)");
        Grid.SetColumn(sitesField, 0);
        Grid.SetColumn(labelField, 2);
        topRow.Children.Add(sitesField);
        topRow.Children.Add(labelField);

        var tierBox = Choice(["Standard", "Heavy", "Frozen"], (int)customTier);
        tierBox.Name = "CustomizeTier";
        tierBox.SelectionChanged += (_, _) =>
        {
            if (tierBox.SelectedIndex is >= 0 and <= 2) customTier = (Tier)tierBox.SelectedIndex;
        };

        var durBox = new DurationInput(customDuration, "Custom lock duration") { FontSize = 14 };
        durBox.Name = "CustomizeDuration";
        var addBtn = Btn("+ Add", () => AddCustomRule());
        addBtn.Name = "CustomizeAdd";
        var lockNowBtn = Btn("Lock now", () => _ = LockCustomDraft(), true, "\uE72E");
        lockNowBtn.Name = "CustomizeLockNow";

        var controlRow = new Grid();
        controlRow.ColumnDefinitions.Add(new() { Width = new(136) });
        controlRow.ColumnDefinitions.Add(new() { Width = new(10) });
        controlRow.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        controlRow.ColumnDefinitions.Add(new() { Width = new(10) });
        controlRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        controlRow.ColumnDefinitions.Add(new() { Width = new(8) });
        controlRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Grid.SetColumn(tierBox, 0);
        Grid.SetColumn(durBox, 2);
        Grid.SetColumn(addBtn, 4);
        Grid.SetColumn(lockNowBtn, 6);
        controlRow.Children.Add(tierBox);
        controlRow.Children.Add(durBox);
        controlRow.Children.Add(addBtn);
        controlRow.Children.Add(lockNowBtn);

        var hint = Text("", 12, "Dim");
        hint.Name = "CustomizeDurationHint";
        hint.VerticalAlignment = VerticalAlignment.Center;
        var chips = Wrap();
        var chipButtons = new Dictionary<int, Button>();
        foreach (var (text, value) in new (string, int)[]
        {
            ("1h", 3600), ("10h", 36000), ("24h", 86400), ("7d", 7 * 86400), ("30d", 30 * 86400)
        })
        {
            var chip = Btn(text, () => durBox.Text = text);
            chip.Padding = new(10, 5, 10, 5);
            chip.FontSize = 12;
            chipButtons[value] = chip;
            chips.Children.Add(chip.Space(r: 6));
        }

        void SyncDuration()
        {
            customDuration = durBox.Text;
            int seconds = durBox.Seconds;
            bool valid = seconds > 0;
            addBtn.IsEnabled = valid;
            lockNowBtn.IsEnabled = valid;
            hint.Text = valid
                ? $"{LockDuration.Format(seconds)}   ·   {Countdown(seconds)}"
                : durBox.Text.Length == 0 ? "Enter a duration" : "Try 10h, 24h, 7d or 30d";
            hint.Foreground = Brush(valid ? "Dim" : "Amber");
            foreach (var (sec, btn) in chipButtons)
            {
                bool on = seconds == sec;
                btn.Background = Brush(on ? "Selected" : "Hover");
                btn.Foreground = Brush(on ? "Accent" : "Ink");
                btn.BorderBrush = Brush(on ? "Accent" : "Line");
            }
        }
        durBox.TextChanged += (_, _) => SyncDuration();
        SyncDuration();

        void OnDraftEnter(object? _, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || !addBtn.IsEnabled) return;
            e.Handled = true;
            AddCustomRule();
        }
        sitesBox.KeyDown += OnDraftEnter;
        labelBox.KeyDown += OnDraftEnter;
        durBox.KeyDown += OnDraftEnter;

        var composer = Surface(Stack(
            topRow.Space(b: 10),
            controlRow.Space(b: 10),
            Pair(chips, hint)), 14, "Input", 12);

        var list = Stack();
        if (customRules.Count == 0 && activeCustom.Length == 0)
        {
            list.Children.Add(Text("No custom site locks yet. Add rules such as x.com (Heavy · 24h) or another site (Frozen · 30d).", 13, "Dim").Space(t: 12));
        }
        else
        {
            for (int i = 0; i < customRules.Count; i++)
            {
                var rule = customRules[i];
                var live = state.Sessions.Find(s => s.Source == rule.Id);
                list.Children.Add(CustomRuleRow(rule, live, i));
            }
            var unlisted = activeCustom.Where(s => !customRules.Any(r => r.Id == s.Source)).ToArray();
            for (int i = 0; i < unlisted.Length; i++)
            {
                var live = unlisted[i];
                var synthetic = new CustomSiteRule(live.Source, live.Profile.Name, live.Profile.Sites, live.Tier, LockDuration.Format(live.Duration));
                list.Children.Add(CustomRuleRow(synthetic, live, customRules.Count + i));
            }
        }

        return Surface(Stack(
            Pair(Row(H("Customize").Space(r: 10), badge), lockAll).Space(b: 6),
            Text("Lock individual websites or groups with their own lock strength and duration. Frozen has no time limit.", 13, "Dim").Space(b: 14),
            composer,
            list));
    }

    private FrameworkElement CustomRuleRow(CustomSiteRule rule, LockSession? live, int index)
    {
        var tier = live?.Tier ?? rule.Tier;
        var sites = live?.Profile.Sites ?? rule.Sites;
        string name = live?.Profile.Name ?? rule.Name;
        var header = Row(Text(name, 14, "Ink", true).Space(r: 10), Tag(tier.ToString(), TierColor(tier)).Space(r: 10));
        if (live != null)
        {
            var clock = Text(Countdown(live.Remaining), 14, tier == Tier.Frozen ? "Red" : "Amber", true);
            clock.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            clock.VerticalAlignment = VerticalAlignment.Center;
            times[live.Id] = clock;
            header.Children.Add(clock);
        }
        else
        {
            var durText = Text(rule.Duration, 13, "Dim", true);
            durText.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(durText);
        }

        var left = Stack(header);
        bool showSites = sites.Length > 1 || !string.Equals(name, sites[0], StringComparison.OrdinalIgnoreCase);
        if (showSites)
        {
            string joined = string.Join("  ·  ", sites);
            var sub = Text(joined, 12, "Dim").Space(t: 4);
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            sub.TextWrapping = TextWrapping.NoWrap;
            sub.ToolTip = string.Join(Environment.NewLine, sites);
            left.Children.Add(sub);
        }

        var actions = Row();
        actions.VerticalAlignment = VerticalAlignment.Center;
        if (live != null)
        {
            actions.Children.Add(Tag("Locked", tier == Tier.Frozen ? "Red" : "Amber").Space(r: 10));
            var manage = Btn("Manage", () => Manage(live));
            manage.Name = "ManageCustomRule" + index;
            manage.Padding = new(12, 6, 12, 6);
            actions.Children.Add(manage);
        }
        else
        {
            var lockBtn = Btn("Lock", () => _ = EngageCustomRule(rule), true);
            lockBtn.Name = "LockCustomRule" + index;
            lockBtn.Padding = new(12, 6, 12, 6);
            var editBtn = Link("Edit", () => EditCustomRule(rule));
            editBtn.Name = "EditCustomRule" + index;
            var removeBtn = Link("Remove", () => RemoveCustomRule(rule));
            removeBtn.Name = "RemoveCustomRule" + index;
            actions.Children.Add(lockBtn.Space(r: 8));
            actions.Children.Add(editBtn.Space(r: 4));
            actions.Children.Add(removeBtn);
        }

        return Stack(Line().Space(t: 10, b: 10), Pair(left, actions.Space(l: 12)));
    }

    private CustomSiteRule? TryBuildDraft()
    {
        try
        {
            return CustomLockStore.Create(customSites, customLabel, customTier, customDuration);
        }
        catch (Exception ex)
        {
            Toast(ex.Message);
            return null;
        }
    }

    private void AddCustomRule()
    {
        if (TryBuildDraft() is not { } rule) return;
        customRules.Add(rule);
        SaveCustomRules();
        customSites = "";
        customLabel = "";
        Draw();
        Toast($"{rule.Name} added to Customize");
    }

    private async Task LockCustomDraft()
    {
        if (TryBuildDraft() is not { } rule) return;
        string confirm = "";
        if (rule.Tier == Tier.Frozen)
        {
            if (!ConfirmFrozenLocks([rule])) return;
            confirm = "LOCK";
        }
        customRules.Add(rule);
        SaveCustomRules();
        customSites = "";
        customLabel = "";
        if (!await StartCustomRule(rule, confirm)) Draw();
    }

    private async Task EngageCustomRule(CustomSiteRule rule)
    {
        string confirm = "";
        if (rule.Tier == Tier.Frozen)
        {
            if (!ConfirmFrozenLocks([rule])) return;
            confirm = "LOCK";
        }
        await StartCustomRule(rule, confirm);
    }

    private async Task EngageAllCustomRules()
    {
        var pending = customRules.Where(r => !state.Sessions.Any(s => s.Source == r.Id)).ToArray();
        if (pending.Length == 0) return;
        var frozen = pending.Where(r => r.Tier == Tier.Frozen).ToArray();
        string confirm = "";
        if (frozen.Length > 0)
        {
            if (!ConfirmFrozenLocks(frozen)) return;
            confirm = "LOCK";
        }
        int started = 0;
        foreach (var rule in pending)
        {
            if (await StartCustomRule(rule, rule.Tier == Tier.Frozen ? confirm : "")) started++;
        }
        if (started > 1) Toast($"Started {started} custom locks");
    }

    private async Task<bool> StartCustomRule(CustomSiteRule rule, string confirmation)
    {
        if (!LockDuration.TryParse(rule.Duration, out int seconds))
        {
            Toast(LockDuration.InputHint);
            return false;
        }
        var profile = new BlockProfile { Id = Guid.NewGuid(), Name = rule.Name, Sites = rule.Sites };
        var options = new LockOptions(seconds / 60, rule.Tier, Confirmation: confirmation, Seconds: seconds % 60);
        return await Send(new(Op.StartCustom, rule.Id, Profile: profile, Options: options));
    }

    private void RemoveCustomRule(CustomSiteRule rule)
    {
        if (state.Sessions.Any(s => s.Source == rule.Id))
        {
            Toast("Cannot remove an active custom lock.");
            return;
        }
        customRules.RemoveAll(r => r.Id == rule.Id);
        SaveCustomRules();
        Draw();
    }

    private void EditCustomRule(CustomSiteRule rule)
    {
        if (state.Sessions.Any(s => s.Source == rule.Id))
        {
            Toast("Cannot edit an active custom lock.");
            return;
        }
        var label = Field(rule.Name, 64);
        var sites = Field(string.Join(", ", rule.Sites), 2000);
        var tier = Choice(["Standard", "Heavy", "Frozen"], (int)rule.Tier);
        var duration = new DurationInput(rule.Duration, "Custom rule duration") { FontSize = 14 };
        var error = Text("", 13, "Red");
        error.Visibility = Visibility.Collapsed;
        var save = Btn("Save rule", null, true);
        var cancel = Btn("Cancel");
        var w = Dialog("Edit custom lock", Stack(
            Label("Label"), label.Space(b: 12),
            Label("Website(s) (comma or space separated)"), sites.Space(b: 12),
            Columns(12, Stack(Label("Lock strength"), tier), Stack(Label("Duration (e.g. 10h, 24h, 7d, 30d)"), duration)).Space(b: 12),
            error.Space(b: 8),
            Columns(10, cancel, save)), 480);
        cancel.Click += (_, _) => w.Close();
        save.Click += (_, _) =>
        {
            try
            {
                var updated = CustomLockStore.Create(sites.Text, label.Text, (Tier)tier.SelectedIndex, duration.Text, rule.Id);
                int ix = customRules.FindIndex(r => r.Id == rule.Id);
                if (ix >= 0) customRules[ix] = updated;
                SaveCustomRules();
                w.DialogResult = true;
            }
            catch (Exception ex)
            {
                error.Text = ex.Message;
                error.Visibility = Visibility.Visible;
            }
        };
        if (w.ShowDialog() == true) Draw();
    }

    private bool ConfirmFrozenLocks(CustomSiteRule[] rules)
    {
        var lines = Stack();
        foreach (var r in rules)
        {
            string desc = r.Sites.Length == 1 ? r.Sites[0] : $"{r.Sites[0]} (+{r.Sites.Length - 1} more)";
            lines.Children.Add(Pair(
                Stack(Text(r.Name, 14, "Ink", true), Text(desc, 12, "Dim").Space(t: 2)),
                Tag(r.Duration, "Red")).Space(b: 8));
        }
        var input = Field("", 4);
        input.Name = "FrozenConfirmInput";
        var error = Text("", 13, "Red");
        error.Visibility = Visibility.Collapsed;
        var ok = Btn(rules.Length == 1 ? "Engage Frozen lock" : $"Engage {rules.Length} Frozen locks", null, true, "\uE72E");
        ok.Name = "ConfirmFrozenLock";
        var cancel = Btn("Cancel");
        var w = Dialog("Confirm Frozen lock", Stack(
            Text("Frozen locks cannot be cancelled and allow no passes. They stay locked for the full duration.", 13, "Amber").Space(b: 14),
            Surface(lines, 12, "Input", 12).Space(b: 14),
            Label("Type LOCK to continue"),
            input.Space(b: 8),
            error.Space(b: 8),
            Columns(10, cancel, ok)), 460);
        cancel.Click += (_, _) => w.Close();
        void Submit()
        {
            if (input.Text == "LOCK") { w.DialogResult = true; return; }
            error.Text = "Type LOCK in capital letters to confirm.";
            error.Visibility = Visibility.Visible;
        }
        ok.Click += (_, _) => Submit();
        input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Submit(); } };
        return w.ShowDialog() == true;
    }
}
