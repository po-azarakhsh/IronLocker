using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using static IronLock.App.Ui;

namespace IronLock.App;

internal sealed class TodoListView : Border
{
    private enum Mode { Active, Archive, Report }

    private static readonly CultureInfo English = CultureInfo.InvariantCulture;
    private readonly ActivityTracker tracker;
    private readonly Func<bool> confirmClearArchive;
    private readonly TextBlock pendingTagText = Text("0 pending", 12, "Green", true);
    private readonly Border pendingTag;
    private readonly Button activeBtn, archiveBtn, reportBtn;
    private readonly CheckBox reminderEnabled;
    private readonly TextBox reminderMinutes = Field("", 5);
    private readonly Button reminderSave;
    private readonly TextBlock reminderStatus = Text("", 12, "Dim");
    private readonly ContentControl body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock errorText = Text("", 13, "Red");

    private TodoSnapshot? snapshot;
    private TaskSummary? reportSummary;
    private TaskReminderSettings reminderSettings = new();
    private Mode mode = Mode.Active;
    private int activePage, archivePage, reportRangeIndex = 1; // Default: Last 7 days
    private string archiveQuery = "";
    private long? editingTaskId;
    private bool busy, savingReminder, reminderFailed;
    private const int ActivePageSize = 8;
    private const int ArchivePageSize = 8;

    internal TodoSnapshot? Snapshot => snapshot;

    public TodoListView(ActivityTracker tracker, Func<bool> confirmClearArchive)
    {
        this.tracker = tracker;
        this.confirmClearArchive = confirmClearArchive;

        pendingTagText.Name = "TodoPendingTag";
        pendingTag = new Border
        {
            Child = pendingTagText,
            CornerRadius = new(9),
            Padding = new(10, 4, 10, 4),
            Background = Brush("Hover"),
            VerticalAlignment = VerticalAlignment.Center
        };

        activeBtn = ModeButton("Active", Mode.Active, "TodoModeActive");
        archiveBtn = ModeButton("Archive", Mode.Archive, "TodoModeArchive");
        reportBtn = ModeButton("Report", Mode.Report, "TodoModeReport");
        var switcher = Surface(Row(activeBtn, archiveBtn, reportBtn), 3, "Input", 11);

        var title = Row(
            Surface(Glyph("\uE762", 16, "Accent"), 8, "Selected", 10).Space(r: 10),
            H("To Do List").Space(r: 10),
            pendingTag);
        title.VerticalAlignment = VerticalAlignment.Center;

        reminderEnabled = Toggle("Hourly reminder", true);
        reminderEnabled.Name = "TaskReminderEnabled";
        reminderEnabled.ToolTip = "Notify on Windows while pending tasks remain. Stops automatically when all tasks are done.";
        reminderEnabled.Click += (_, _) => _ = SaveReminder();

        reminderMinutes.Name = "TaskReminderMinutes";
        AutomationProperties.SetName(reminderMinutes, "Minutes between pending task reminders");
        reminderMinutes.Text = "60";
        reminderMinutes.TextAlignment = TextAlignment.Center;
        reminderMinutes.Height = 30;
        reminderMinutes.Width = 70;
        reminderMinutes.FontSize = 13;
        reminderMinutes.FontWeight = FontWeights.SemiBold;
        reminderMinutes.GotKeyboardFocus += (_, _) => reminderMinutes.SelectAll();
        reminderMinutes.TextChanged += (_, _) => { reminderFailed = false; UpdateReminderBar(); };
        reminderMinutes.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && !savingReminder) { e.Handled = true; _ = SaveReminder(); }
        };

        reminderSave = Btn("Save", () => _ = SaveReminder(), true);
        reminderSave.Name = "SaveTaskReminder";
        reminderSave.Padding = new(12, 5, 12, 5);
        reminderSave.FontSize = 12;

        reminderStatus.Name = "TaskReminderStatus";
        reminderStatus.VerticalAlignment = VerticalAlignment.Center;

        var reminderEditor = Row(
            reminderEnabled.Space(r: 18),
            Text("Every", 12, "Dim").Space(r: 7),
            reminderMinutes,
            Text("min", 12, "Dim").Space(l: 7, r: 10),
            reminderSave);
        var reminderBar = new Border
        {
            Background = Brush("Input"),
            BorderBrush = Brush("Line"),
            BorderThickness = new(1),
            CornerRadius = new(11),
            Padding = new(14, 7, 14, 7),
            Child = Pair(reminderEditor, reminderStatus)
        };

        errorText.Visibility = Visibility.Collapsed;
        body.Content = Text("Loading tasks…", 13, "Dim").Space(t: 8, b: 4);

        Child = Stack(
            Pair(title, switcher).Space(b: 12),
            reminderBar.Space(b: 12),
            errorText.Space(b: 8),
            body);
        Background = Brush("Card");
        BorderBrush = Brush("Rim");
        BorderThickness = new(1);
        CornerRadius = new(18);
        Padding = new(20, 16, 20, 16);

        UpdateModeButtons();
        UpdateReminderBar();
        Loaded += async (_, _) => { if (snapshot == null) await Refresh(); };
    }

    private Button ModeButton(string label, Mode target, string name)
    {
        var button = Btn(label, () =>
        {
            if (mode == target) return;
            mode = target;
            editingTaskId = null;
            errorText.Visibility = Visibility.Collapsed;
            UpdateModeButtons();
            if (mode == Mode.Report) _ = RefreshReport();
            else RenderBody();
        });
        button.Name = name;
        button.Padding = new(12, 5, 12, 5);
        return button;
    }

    private void UpdateModeButtons()
    {
        int archived = snapshot?.Archived.Length ?? 0;
        archiveBtn.Content = archived > 0 ? $"Archive · {archived}" : "Archive";
        foreach (var (button, target) in new[] { (activeBtn, Mode.Active), (archiveBtn, Mode.Archive), (reportBtn, Mode.Report) })
        {
            bool selected = mode == target;
            button.Background = selected ? Brush("Selected") : Brushes.Transparent;
            button.Foreground = Brush(selected ? "Accent" : "Dim");
            button.BorderBrush = Brushes.Transparent;
        }
    }

    private int ParsedMinutes => int.TryParse(LockDuration.NormalizeDigits(reminderMinutes.Text.Trim()),
        NumberStyles.None, English, out var value) && value > 0 ? value : 0;

    private async Task SaveReminder()
    {
        if (savingReminder) return;
        bool on = reminderEnabled.IsChecked == true;
        var next = new TaskReminderSettings(on ? ParsedMinutes : reminderSettings.Minutes, on);
        if (next.Minutes == 0 || next == reminderSettings) return;
        savingReminder = true;
        reminderFailed = false;
        UpdateReminderBar();
        try
        {
            await tracker.Read(db => { db.SetTaskReminder(next, tracker.Now); return true; });
            reminderSettings = next;
            reminderMinutes.Text = next.Minutes.ToString(English);
        }
        catch (Exception)
        {
            reminderEnabled.IsChecked = reminderSettings.Enabled;
            reminderFailed = true;
        }
        finally
        {
            savingReminder = false;
            UpdateReminderBar();
        }
    }

    public void UpdateCountdown() => UpdateReminderBar();

    private void UpdateReminderBar()
    {
        bool on = reminderEnabled.IsChecked == true;
        bool valid = ParsedMinutes > 0;
        bool changed = ParsedMinutes != reminderSettings.Minutes;
        int pending = snapshot?.Active.Length ?? 0;
        reminderEnabled.IsEnabled = !savingReminder;
        reminderMinutes.IsEnabled = on && !savingReminder;
        reminderSave.IsEnabled = on && !savingReminder && valid && changed;
        reminderStatus.Foreground = Brush(reminderFailed || !valid ? "Amber" : "Dim");
        if (savingReminder) reminderStatus.Text = "Saving…";
        else if (reminderFailed) reminderStatus.Text = "Could not save";
        else if (!on) reminderStatus.Text = "Off";
        else if (!valid) reminderStatus.Text = "Enter minutes above 0";
        else if (changed) reminderStatus.Text = "Save to apply";
        else if (pending == 0) reminderStatus.Text = "All caught up";
        else
        {
            var nextMs = tracker.TaskReminderNextMs();
            reminderStatus.Text = nextMs is long ms ? "Next in " + TimerView.Time(ms + 999) : "Active";
        }
    }

    private (DateOnly From, DateOnly Through, DateOnly ChartEnd, int ChartLength, string Label) SelectedReportWindow()
    {
        var today = DateOnly.FromDateTime(tracker.Now.Local.Date);
        return reportRangeIndex switch
        {
            0 => (today, today, today, 7, "Today"),
            2 => (today.AddDays(-29), today, today, 30, "Last 30 days"),
            3 => (DateOnly.MinValue, DateOnly.MaxValue, today, 30, "All time"),
            _ => (today.AddDays(-6), today, today, 7, "Last 7 days")
        };
    }

    public async Task Refresh(Func<ActivityStore, Moment, TodoSnapshot>? mutation = null)
    {
        if (busy) return;
        busy = true;
        errorText.Visibility = Visibility.Collapsed;
        try
        {
            var now = tracker.Now;
            var window = SelectedReportWindow();
            var result = await tracker.Read(db =>
            {
                var snap = mutation != null ? mutation(db, now) : db.Tasks();
                var summary = mode == Mode.Report
                    ? db.TaskReport(window.From, window.Through, window.ChartEnd, window.ChartLength)
                    : null;
                return (snap, summary);
            });
            snapshot = result.snap;
            if (result.summary != null) reportSummary = result.summary;
            reminderSettings = snapshot.Reminder;
            reminderEnabled.IsChecked = reminderSettings.Enabled;
            if (!reminderMinutes.IsKeyboardFocusWithin)
                reminderMinutes.Text = reminderSettings.Minutes.ToString(English);
            UpdateHeader();
            UpdateModeButtons();
            UpdateReminderBar();
            RenderBody();
        }
        catch (ArgumentException ex)
        {
            errorText.Text = ex.Message;
            errorText.Visibility = Visibility.Visible;
        }
        catch (Exception)
        {
            errorText.Text = "Could not update tasks. Check local storage and try again.";
            errorText.Visibility = Visibility.Visible;
        }
        finally { busy = false; }
    }

    private async Task RefreshReport()
    {
        if (busy) return;
        busy = true;
        try
        {
            var window = SelectedReportWindow();
            reportSummary = await tracker.Read(db =>
                db.TaskReport(window.From, window.Through, window.ChartEnd, window.ChartLength));
            RenderBody();
        }
        catch (Exception)
        {
            errorText.Text = "Could not build the task report.";
            errorText.Visibility = Visibility.Visible;
        }
        finally { busy = false; }
    }

    private void UpdateHeader()
    {
        int pending = snapshot?.Active.Length ?? 0;
        pendingTagText.Text = pending == 0 ? "All done" : pending == 1 ? "1 pending" : $"{pending} pending";
        pendingTagText.Foreground = Brush(pending == 0 ? "Green" : "Amber");
        pendingTag.Background = Brush(pending == 0 ? "Hover" : "Selected");
    }

    private void RenderBody()
    {
        if (snapshot == null) return;
        body.Content = mode switch
        {
            Mode.Archive => BuildArchive(snapshot.Archived),
            Mode.Report => BuildReport(),
            _ => BuildActive(snapshot.Active)
        };
    }

    private FrameworkElement BuildActive(TodoTask[] active)
    {
        var panel = Stack();
        var input = Field("", TodoTask.MaxTitleLength);
        input.Name = "TodoInput";
        AutomationProperties.SetName(input, "New task title");
        var placeholder = Text("Write a task and press Enter…", 13, "Muted").Space(l: 14);
        placeholder.IsHitTestVisible = false;
        input.TextChanged += (_, _) =>
        {
            placeholder.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            errorText.Visibility = Visibility.Collapsed;
        };
        var inputHost = new Grid();
        inputHost.Children.Add(input);
        inputHost.Children.Add(placeholder);

        var add = Btn("+ Add", null, true);
        add.Name = "AddTodo";
        void Submit()
        {
            var title = input.Text.Trim();
            if (title.Length == 0) return;
            input.Clear();
            _ = Refresh((db, now) => db.AddTask(title, now));
        }
        add.Click += (_, _) => Submit();
        input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Submit(); } };

        panel.Children.Add(Pair(inputHost.Space(r: 10), add).Space(b: 10));

        if (active.Length == 0)
        {
            panel.Children.Add(Line());
            panel.Children.Add(Text("No pending tasks. Add one above or review completed work in Archive.", 13, "Dim").Space(t: 14, b: 6));
            return panel;
        }

        int maxPage = Math.Max(0, (active.Length - 1) / ActivePageSize);
        activePage = Math.Min(activePage, maxPage);
        foreach (var task in active.Skip(activePage * ActivePageSize).Take(ActivePageSize))
        {
            panel.Children.Add(Line());
            panel.Children.Add(BuildActiveRow(task));
        }

        if (maxPage > 0)
            panel.Children.Add(Pager(activePage, maxPage, next => { activePage = next; RenderBody(); }));
        return panel;
    }

    private FrameworkElement BuildActiveRow(TodoTask task)
    {
        if (editingTaskId == task.Id)
        {
            var box = Field(task.Title, TodoTask.MaxTitleLength);
            box.Name = "EditTaskInput";
            box.Height = 34;
            var save = Btn("Save", () =>
            {
                var updated = box.Text.Trim();
                if (updated.Length == 0) return;
                editingTaskId = null;
                _ = Refresh((db, _) => db.RenameTask(task.Id, updated));
            }, true);
            save.Padding = new(12, 5, 12, 5);
            var cancel = Btn("Cancel", () => { editingTaskId = null; RenderBody(); });
            cancel.Name = "CancelTaskEdit";
            cancel.Padding = new(10, 5, 10, 5);
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
                else if (e.Key == Key.Escape) { e.Handled = true; editingTaskId = null; RenderBody(); }
            };
            box.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
            return Pair(box.Space(r: 10), Row(cancel.Space(r: 6), save)).Space(t: 8, b: 8);
        }

        var check = new Button
        {
            Name = "CompleteTask" + task.Id,
            Width = 22,
            Height = 22,
            Padding = new(0),
            Background = Brush("Input"),
            BorderBrush = Brush("Accent"),
            BorderThickness = new(1.5),
            ToolTip = "Check off and move to Archive",
            VerticalAlignment = VerticalAlignment.Center,
            Content = Glyph("\uE73E", 11, "Muted")
        };
        AutomationProperties.SetName(check, "Complete " + task.Title);
        check.Click += (_, _) => _ = Refresh((db, now) => db.SetTaskCompleted(task.Id, true, now));

        var title = Text(task.Title, 14, "Ink", true);
        var meta = Text("Added " + FormatWhen(task.Created), 12, "Dim").Space(t: 2);
        var left = new DockPanel();
        left.Children.Add(check.Space(r: 12));
        left.Children.Add(Stack(title, meta));

        var rename = Btn("", () => { editingTaskId = task.Id; RenderBody(); });
        rename.Content = Glyph("\uE70F", 13, "Dim");
        rename.ToolTip = "Rename task";
        rename.Padding = new(8, 5, 8, 5);
        rename.Background = rename.BorderBrush = Brushes.Transparent;

        var remove = Link("Remove", () => _ = Refresh((db, now) => db.DeleteTask(task.Id, now)));
        remove.Foreground = Brush("Muted");

        return Pair(left, Row(rename, remove.Space(l: 4)).Space(l: 12)).Space(t: 9, b: 9);
    }

    private FrameworkElement BuildArchive(TodoTask[] archived)
    {
        var panel = Stack();
        var search = Field(archiveQuery, 120);
        search.Height = 34;
        var placeholder = Text("Filter archived tasks…", 13, "Muted").Space(l: 12);
        placeholder.IsHitTestVisible = false;
        placeholder.Visibility = archiveQuery.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        search.TextChanged += (_, _) =>
        {
            archiveQuery = search.Text;
            archivePage = 0;
            placeholder.Visibility = archiveQuery.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            RenderBody();
        };
        search.Loaded += (_, _) =>
        {
            if (archiveQuery.Length > 0) { search.Focus(); search.CaretIndex = archiveQuery.Length; }
        };
        var searchBox = new Grid();
        searchBox.Children.Add(search);
        searchBox.Children.Add(placeholder);

        var clear = Link("Clear archive", () =>
        {
            if (archived.Length > 0 && confirmClearArchive())
                _ = Refresh((db, _) => db.ClearArchivedTasks());
        });
        clear.Name = "ClearTodoArchive";
        clear.IsEnabled = archived.Length > 0;

        panel.Children.Add(Pair(searchBox.Space(r: 12), clear).Space(b: 10));

        string q = archiveQuery.Trim();
        var filtered = q.Length == 0
            ? archived
            : archived.Where(t => t.Title.Contains(q, StringComparison.OrdinalIgnoreCase)).ToArray();

        if (filtered.Length == 0)
        {
            panel.Children.Add(Line());
            panel.Children.Add(Text(q.Length > 0 ? "No archived tasks match your filter."
                : "Completed tasks will appear here as soon as you check them off.", 13, "Dim").Space(t: 14, b: 6));
            return panel;
        }

        int maxPage = Math.Max(0, (filtered.Length - 1) / ArchivePageSize);
        archivePage = Math.Min(archivePage, maxPage);
        foreach (var task in filtered.Skip(archivePage * ArchivePageSize).Take(ArchivePageSize))
        {
            panel.Children.Add(Line());
            var badge = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new(6),
                Background = Brush("#202BC995"),
                BorderBrush = Brush("Green"),
                BorderThickness = new(1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = Center(Glyph("\uE73E", 11, "Green"))
            };
            var title = Text(task.Title, 14, "Dim");
            title.TextDecorations = TextDecorations.Strikethrough;
            var meta = Text($"Done {FormatWhen(task.Completed!.Value)}   ·   Completed in {FormatSpan(task.CompletionMs!.Value)}", 12, "Muted").Space(t: 2);
            var left = new DockPanel();
            left.Children.Add(badge.Space(r: 12));
            left.Children.Add(Stack(title, meta));

            var restore = Link("Restore", () => _ = Refresh((db, now) => db.SetTaskCompleted(task.Id, false, now)));
            restore.Name = "RestoreTask" + task.Id;
            var delete = Link("Delete", () => _ = Refresh((db, now) => db.DeleteTask(task.Id, now)));
            delete.Foreground = Brush("Muted");

            panel.Children.Add(Pair(left, Row(restore, delete.Space(l: 6)).Space(l: 12)).Space(t: 9, b: 9));
        }

        if (maxPage > 0)
            panel.Children.Add(Pager(archivePage, maxPage, next => { archivePage = next; RenderBody(); }));
        return panel;
    }

    private FrameworkElement BuildReport()
    {
        var panel = Stack();
        var range = Choice(["Today", "Last 7 days", "Last 30 days", "All time"], reportRangeIndex);
        range.Name = "TaskReportPeriod";
        range.Width = 148;
        range.MinHeight = 34;
        range.HorizontalAlignment = HorizontalAlignment.Left;
        range.SelectionChanged += (_, _) =>
        {
            if (range.SelectedIndex < 0 || range.SelectedIndex == reportRangeIndex) return;
            reportRangeIndex = range.SelectedIndex;
            _ = RefreshReport();
        };

        var copyBtn = Btn("Copy report", null);
        copyBtn.Name = "CopyTaskReport";
        copyBtn.Padding = new(12, 6, 12, 6);
        copyBtn.Click += async (_, _) =>
        {
            var window = SelectedReportWindow();
            try
            {
                string markdown = await tracker.Read(db =>
                    db.FormatTaskReportMarkdown(window.From, window.Through, window.Label, tracker.Now.Local));
                Clipboard.SetText(markdown);
                copyBtn.Content = "Copied";
                await Task.Delay(1400);
                copyBtn.Content = "Copy report";
            }
            catch (Exception)
            {
                errorText.Text = "Could not copy the report to the clipboard.";
                errorText.Visibility = Visibility.Visible;
            }
        };

        var exportBtn = Btn("Export", null, true);
        exportBtn.Name = "ExportTaskReport";
        exportBtn.Padding = new(14, 6, 14, 6);
        exportBtn.Click += async (_, _) =>
        {
            var window = SelectedReportWindow();
            var dialog = new SaveFileDialog
            {
                Title = "Export IronLock Task Report",
                Filter = "Markdown report (*.md)|*.md|CSV spreadsheet (*.csv)|*.csv",
                FileName = $"ironlock-tasks-{tracker.Now.Local:yyyy-MM-dd}"
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            try
            {
                bool csv = Path.GetExtension(dialog.FileName).Equals(".csv", StringComparison.OrdinalIgnoreCase);
                string output = await tracker.Read(db => csv
                    ? db.FormatTaskReportCsv(window.From, window.Through)
                    : db.FormatTaskReportMarkdown(window.From, window.Through, window.Label, tracker.Now.Local));
                await File.WriteAllTextAsync(dialog.FileName, output);
            }
            catch (Exception ex)
            {
                errorText.Text = "Export failed: " + ex.Message;
                errorText.Visibility = Visibility.Visible;
            }
        };

        panel.Children.Add(Pair(range, Row(copyBtn.Space(r: 8), exportBtn)).Space(b: 14));

        if (reportSummary == null)
        {
            panel.Children.Add(Text("Building task report…", 13, "Dim").Space(t: 8, b: 4));
            return panel;
        }

        var s = reportSummary;
        static Border StatCard(string title, string value, string sub, string color, string name, string? tip = null)
        {
            var val = Text(value, 22, color, true);
            val.Name = name;
            val.FontFamily = new("Cascadia Mono, Consolas");
            var card = Surface(Stack(Text(title, 12, "Dim"), val.Space(t: 4), Text(sub, 11, "Muted").Space(t: 2)), 12, "Input", 12);
            if (tip != null) card.ToolTip = tip;
            return card;
        }

        string rateText = s.CompletionRate.HasValue
            ? s.CompletionRate.Value.ToString("0.#", English) + "%"
            : "—";
        string avgText = s.AverageCompletionMs.HasValue ? FormatSpan(s.AverageCompletionMs.Value) : "—";

        panel.Children.Add(Columns(10,
            StatCard("Completed", s.CompletedInPeriod.ToString(English), $"{s.CreatedInPeriod} created in period", "Green", "TaskReportCompleted"),
            StatCard("Remaining", s.ActiveCount.ToString(English), $"{s.ArchivedCount} total archived", "Amber", "TaskReportRemaining"),
            StatCard("Completion rate", rateText, "Completed vs remaining", "Accent", "TaskReportRate",
                "Completed in period ÷ (Completed in period + Remaining active)"),
            StatCard("Avg completion", avgText, "Created to done", "Ink", "TaskReportAvg")
        ).Space(b: 14));

        // Daily Created vs Completed chart
        var legend = Row(
            new Border { Width = 9, Height = 9, CornerRadius = new(3), Background = Brush("Accent") }.Space(r: 6),
            Text("Created", 12, "Dim").Space(r: 14),
            new Border { Width = 9, Height = 9, CornerRadius = new(3), Background = Brush("Green") }.Space(r: 6),
            Text("Completed", 12, "Dim"));
        panel.Children.Add(Pair(Text($"Daily activity ({s.Days.Length} days)", 13, "Ink", true), legend).Space(b: 10));

        const double chartHeight = 92;
        int peak = Math.Max(1, s.Days.Max(d => Math.Max(d.Created, d.Completed)));
        bool dense = s.Days.Length > 7;
        var today = DateOnly.FromDateTime(tracker.Now.Local.Date);
        var columns = new UIElement[s.Days.Length];
        for (int i = 0; i < s.Days.Length; i++)
        {
            var day = s.Days[i];
            var createdBar = new Border
            {
                Background = Brush("Accent"),
                CornerRadius = new(3, 3, 0, 0),
                VerticalAlignment = VerticalAlignment.Bottom,
                Height = day.Created == 0 ? 0 : Math.Max(3, chartHeight * day.Created / peak)
            };
            var doneBar = new Border
            {
                Background = Brush("Green"),
                CornerRadius = new(3, 3, 0, 0),
                VerticalAlignment = VerticalAlignment.Bottom,
                Height = day.Completed == 0 ? 0 : Math.Max(3, chartHeight * day.Completed / peak)
            };
            var pair = Columns(dense ? 1 : 4, createdBar, doneBar);
            pair.Height = chartHeight;
            pair.MaxWidth = dense ? 14 : 32;
            string label = dense
                ? (i == 0 || i == s.Days.Length - 1 || i % 5 == 0 ? day.Date.Day.ToString(English) : "")
                : day.Date == today ? "Today" : day.Date.ToString("ddd", English);
            var caption = Text(label, 11, day.Date == today ? "Accent" : "Dim", day.Date == today);
            caption.TextWrapping = TextWrapping.NoWrap;
            var col = Stack(pair, Center(caption).Space(t: 5));
            col.Background = Brushes.Transparent;
            col.ToolTip = $"{day.Date.ToString("ddd, MMM d, yyyy", English)}\nCreated: {day.Created}\nCompleted: {day.Completed}";
            ToolTipService.SetInitialShowDelay(col, 100);
            columns[i] = col;
        }
        panel.Children.Add(Columns(2, columns));

        if (snapshot?.Active.Length > 0)
        {
            var oldest = snapshot.Active[0];
            long waitingMs = Math.Max(0, (tracker.Now.Local - oldest.Created).Ticks / TimeSpan.TicksPerMillisecond);
            panel.Children.Add(Line().Space(t: 12, b: 10));
            panel.Children.Add(Text($"Oldest pending: {oldest.Title}  ·  waiting {FormatSpan(waitingMs)}", 12, "Dim"));
        }

        return panel;
    }

    private static FrameworkElement Pager(int current, int maxPage, Action<int> go)
    {
        var prev = Btn("Previous", () => go(current - 1));
        var next = Btn("Next", () => go(current + 1));
        prev.Padding = next.Padding = new(11, 5, 11, 5);
        prev.IsEnabled = current > 0;
        next.IsEnabled = current < maxPage;
        return Center(Row(prev, Text($"{current + 1} / {maxPage + 1}", 12, "Dim").Space(l: 12, r: 12), next)).Space(t: 10);
    }

    private string FormatWhen(DateTimeOffset stamp)
    {
        var today = DateOnly.FromDateTime(tracker.Now.Local.Date);
        var day = DateOnly.FromDateTime(stamp.Date);
        if (day == today) return "Today " + stamp.ToString("HH:mm", English);
        if (day == today.AddDays(-1)) return "Yesterday " + stamp.ToString("HH:mm", English);
        return stamp.ToString("MMM d, HH:mm", English);
    }

    private static string FormatSpan(long ms)
    {
        var span = TimeSpan.FromMilliseconds(ms);
        if (span.TotalDays >= 1) return $"{(int)span.TotalDays}d {span.Hours}h";
        if (span.TotalHours >= 1) return $"{(int)span.TotalHours}h {span.Minutes}m";
        if (span.TotalMinutes >= 1) return $"{span.Minutes}m";
        return $"{Math.Max(1, span.Seconds)}s";
    }
}
