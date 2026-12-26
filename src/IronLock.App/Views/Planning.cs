using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using static IronLock.App.Ui;

namespace IronLock.App;

public partial class MainWindow
{
    private static string Day(int i)=>new[]{"Sun","Mon","Tue","Wed","Thu","Fri","Sat"}[i];
    private static string FormatMinute(int m)=>$"{m/60:D2}:{m%60:D2}";
    private BlockProfile Profile(Guid id)=>state.Profiles.First(p=>p.Id==id);

    private void AddSchedule(int? day=null)
    {
        if (Selected.Empty) { Toast("Add apps or websites to this profile first."); return; }
        int mask=day is int d ? 1<<d : 79;
        StartDialog(Selected,new(Guid.NewGuid(),Selected.Id,mask,540,780,new()));
    }

    private async Task SetCap(BlockProfile profile,int minutes)
    {
        if (profile.Empty) { Toast("Add apps or websites to this profile first."); return; }
        if (minutes is < 1 or > 1440) { Toast("Choose 1 to 1,440 minutes."); return; }
        var existing=state.Budgets.Find(b=>b.ProfileId==profile.Id);
        var budget=new AllowanceBudget(existing?.Id??Guid.NewGuid(),profile.Id,minutes);
        await Send(new(Op.SaveBudget,Budget:budget),()=>Toast(existing==null
            ?profile.Name+" is capped at "+minutes+" minutes a day"
            :profile.Name+" daily cap is now "+minutes+" minutes"));
    }

    private static Border Tap(Border box,Action click)
    {
        box.Cursor=Cursors.Hand;
        box.MouseLeftButtonUp+=(_,e)=>{ click(); e.Handled=true; };
        return box;
    }

    internal static string CapLeft(int seconds)
    {
        seconds=Math.Max(0,seconds);
        if (seconds>=3600) return $"{seconds/3600}h {seconds/60%60}m left";
        if (seconds>=60) return $"{seconds/60} min left";
        return seconds+"s left";
    }

    internal static string CapUsed(int used,int minutes)
    {
        used=Math.Max(0,used);
        if (used<=0) return "0 of "+minutes+" minutes used today";
        if (used<60) return "Less than a minute used today";
        return used/60+" of "+minutes+" minutes used today";
    }

    private FrameworkElement CapCard(AllowanceBudget budget)
    {
        var profile=Profile(budget.ProfileId);
        int left=Math.Max(0,budget.Minutes*60-budget.Used);
        times[budget.Id]=Text(CapLeft(left),22,"Ink",true);
        budgetMeters[budget.Id]=new BudgetMeter();
        budgetMeters[budget.Id].Update(budget.Used,budget.Minutes);
        budgetUsed[budget.Id]=Text(CapUsed(budget.Used,budget.Minutes),13,"Dim");
        var amount=Field(budget.Minutes.ToString(),4);
        amount.Name="DailyCapMinutes";
        var chips=Wrap(new[]{15,30,45,60,90}.Select(m=>Btn(m+" min",()=>_=SetCap(profile,m),budget.Minutes==m).Space(r:6,b:8)).ToArray());
        return Stack(
            Pair(Stack(Text(profile.Name,14,"Ink",true),Text(budget.Minutes+" minutes daily",13,"Dim").Space(t:3)),
                Link("Remove",()=>{
                    if(Confirm("Remove daily cap?",profile.Name+" will no longer lock at a daily limit.","Remove"))
                        _=Send(new(Op.RemoveBudget,budget.Id));
                })),
            times[budget.Id].Space(t:12,b:8),
            budgetMeters[budget.Id].Space(b:8),
            budgetUsed[budget.Id].Space(b:14),
            Text("Change daily limit",13,"Dim",true).Space(b:8),
            chips,
            Pair(Hint(amount,"Minutes").Space(r:10),Btn("Change cap",()=>{
                if(int.TryParse(LockDuration.NormalizeDigits(amount.Text),out int n)) _=SetCap(profile,n);
                else Toast("Enter a number of minutes.");
            })));
    }

    private FrameworkElement Schedule()
    {
        HeaderAction.Content=ProfilePicker();
        var heading=Pair(H("Weekly focus hours"),Btn("+ Add schedule",()=>AddSchedule(),true));
        var week=Stack(heading.Space(b:8),
            Text("Click a day to add hours or click a block to edit it.",13,"Dim").Space(b:14));
        var cells=Enumerable.Range(0,7).Select(d=>{
            var today=(int)DateTime.Today.DayOfWeek==d;
            var column=Stack(Center(Text(Day(d),13,today?"Accent":"Dim",true)).Space(b:9));
            var rules=state.Schedules.Where(r=>(r.Days & (1<<d))!=0).OrderBy(r=>r.Start).ToArray();
            foreach(var rule in rules)
            {
                var block=Surface(Center(Stack(Text(FormatMinute(rule.Start),13,"Accent",true),
                    Text(FormatMinute(rule.End),13,"Dim"))),7,"Selected",9).Space(b:6);
                block.ToolTip="Edit "+Profile(rule.ProfileId).Name;
                column.Children.Add(Tap(block,()=>StartDialog(Profile(rule.ProfileId),rule)));
            }
            if(rules.Length==0) column.Children.Add(Center(Text("–",16,"Muted")));
            var cell=Surface(column,9,"Input",11);
            if (today) cell.BorderBrush=Brush("Accent");
            cell.ToolTip="Add hours on "+Day(d);
            return Tap(cell,()=>AddSchedule(d));
        }).ToArray();
        week.Children.Add(Columns(6,cells).Space(b:15));
        foreach(var r in state.Schedules)
        {
            week.Children.Add(Line());
            string days=string.Join(", ",Enumerable.Range(0,7).Where(i=>(r.Days & (1<<i))!=0).Select(Day));
            week.Children.Add(Pair(Stack(Text(Profile(r.ProfileId).Name+" · "+r.Options.Tier,14,"Ink",true),
                Text($"{days}   {FormatMinute(r.Start)} – {FormatMinute(r.End)}",13,"Dim").Space(t:4)),
                Row(Link("Edit",()=>StartDialog(Profile(r.ProfileId),r)),Link("Remove",()=>_=Send(new(Op.RemoveSchedule,r.Id))))).Space(t:11,b:11));
        }
        if (state.Schedules.Count==0)week.Children.Add(Text("Choose a profile above, then click a day or add its first recurring time block.",13,"Dim"));
        var selectedCap=state.Budgets.Find(b=>b.ProfileId==Selected.Id);
        var amount=Field("",4);
        amount.Name="DailyCapMinutes";
        var budgets=Stack(H("Daily usage limits"),Text("Time in the foreground counts while IronLock is in the tray. At the limit, the profile locks until midnight.",13,"Dim").Space(t:7,b:15));
        if (selectedCap!=null)
            budgets.Children.Add(CapCard(selectedCap));
        else
        {
            budgets.Children.Add(Label(Selected.Name+"  ·  Minutes per day"));
            budgets.Children.Add(Wrap(new[]{15,30,45,60,90}.Select(m=>Btn(m+" min",()=>_=SetCap(Selected,m)).Space(r:6,b:8)).ToArray()));
            budgets.Children.Add(Pair(Hint(amount,"Minutes").Space(r:10),Btn("Add daily cap",()=>{
                if(int.TryParse(LockDuration.NormalizeDigits(amount.Text),out int n)) _=SetCap(Selected,n);
                else Toast("Enter a number of minutes.");
            },true)).Space(b:8));
        }
        var others=state.Budgets.Where(b=>b.ProfileId!=Selected.Id).ToArray();
        if (others.Length>0)
        {
            budgets.Children.Add(Text("Other profiles",13,"Dim",true).Space(t:12,b:8));
            foreach(var b in others) budgets.Children.Add(Surface(CapCard(b),14,"Input",12).Space(b:10));
        }
        return Stack(Surface(week),Surface(budgets).Space(t:18));
    }

    private FrameworkElement Analytics()
    {
        var time=Text("",22,"Ink",true);
        var attempts=Text("",22,"Ink",true);
        var streak=Text("",22,"Ink",true);
        var values=Columns(12,Metric("\uE916","Lock time",time,"Accent"),
            Metric("\uEA18","Blocked attempts",attempts,"Green"),
            Metric("\uE945","Current streak",streak,"Amber"));
        var rate=Text("—",14,"Amber",true);
        rate.Name="AnalyticsRate";
        var badge=Row(Tag("Lock time").Space(r:8),Tag("Attempts","Green").Space(r:12),
            Text("7-day productivity",13,"Dim"),rate.Space(l:6));
        var chart=Stack(Pair(H("Last seven days"),badge).Space(b:18));
        static Rectangle Bar(string color)=>new()
        {
            Width=15,RadiusX=4,RadiusY=4,Fill=Brush(color),VerticalAlignment=VerticalAlignment.Bottom
        };
        var columns=Enumerable.Range(0,7).Select(_=>new
        {
            Detail=Text("",12,"Dim"),Locked=Bar("Primary"),Attempts=Bar("Green"),
            Day=Text("",13,"Dim",true),Rate=Text("—",13,"Amber",true)
        }).ToArray();
        var plot=new Grid { Height=120 };
        var groups=columns.Select(c=>{
            var group=new Grid { Background=Brushes.Transparent };
            group.Children.Add(Center(Row(c.Locked.Space(r:5),c.Attempts)));
            return group;
        }).ToArray();
        var trend=new ProductivityLine();
        plot.Children.Add(Columns(0,groups));
        plot.Children.Add(trend);
        chart.Children.Add(Columns(0,columns.Select(c=>Center(c.Detail)).ToArray()).Space(b:10));
        chart.Children.Add(plot);
        chart.Children.Add(Line().Space(b:7));
        chart.Children.Add(Columns(0,columns.Select(c=>Stack(Center(c.Day),Center(c.Rate).Space(t:3))).ToArray()));
        TimerReport? timers=null;
        var byCategory=new CategoryBreakdown();
        var topics=Surface(byCategory).Space(b:16);
        topics.Visibility=Visibility.Collapsed;
        var passes=Text("",13,"Dim").Space(t:7,b:16);
        void Update()
        {
            var now=activity.Now;
            var today=DateOnly.FromDateTime(now.Local.Date);
            var period=(timers?.HistoryAt(now)??TimerHistory.Empty)
                .Ending(today,7,timers==null?null:activity.LockTimes);
            var categories=timers?.CategoriesAt(now)??[];
            if(timers!=null)
            {
                byCategory.Update(categories,period);
                topics.Visibility=Visibility.Visible;
            }
            var stats=period.Days.Select(d=>state.Stats.GetValueOrDefault(d.Date)??new()).ToArray();
            time.Text=ShortTime(stats.Sum(x=>x.Seconds));
            attempts.Text=stats.Sum(x=>x.Attempts).ToString();
            streak.Text=dashboard.Streak;
            passes.Text=$"{stats.Sum(x=>x.Passes)} passes this week   ·   {ShortTime(stats.Sum(x=>x.PassSeconds))} used   ·   {ShortTime(stats.Sum(x=>x.Saved))} unused";
            rate.Text=ProductivityLine.Percent(period.ProductivityRate);
            badge.ToolTip=ProductivityLine.Summary(period);
            trend.Update(period);
            var maxSeconds=Math.Max(1,stats.Max(x=>x.Seconds));
            var maxAttempts=Math.Max(1,stats.Max(x=>x.Attempts));
            for(int i=0;i<columns.Length;i++)
            {
                var day=period.Days[i];
                var c=columns[i];
                c.Detail.Text=$"{ShortTime(stats[i].Seconds)} · {stats[i].Attempts}";
                c.Locked.Height=plot.Height*stats[i].Seconds/maxSeconds;
                c.Attempts.Height=plot.Height*stats[i].Attempts/maxAttempts;
                c.Day.Text=day.Date==today?"Today":Day((int)day.Date.DayOfWeek);
                c.Rate.Text=ProductivityLine.Percent(day.ProductivityRate);
                groups[i].ToolTip=c.Rate.ToolTip=timers==null?"Timer history unavailable":CategoryBreakdown.Details(day,categories);
            }
        }
        var pulse=new DispatcherTimer { Interval=TimeSpan.FromSeconds(1) };
        pulse.Tick+=(_,_)=>{if(chart.IsVisible)Update();};
        chart.Loaded+=async (_,_)=>{
            pulse.Start();
            try { timers=await activity.Read(db=>db.Timers()); }
            catch(Exception) { timers=null; }
            if(chart.IsLoaded)Update();
        };
        chart.Unloaded+=(_,_)=>pulse.Stop();
        Update();
        var history=Stack(H("Session history"),passes);
        if (state.History.Count==0) history.Children.Add(Text("Completed locks and allowance notes will appear here.",14,"Dim"));
        foreach(var log in state.History)
            history.Children.Add(Stack(Line(),Pair(Text(log.Description),Text(log.When.ToString("MMM d   HH:mm",System.Globalization.CultureInfo.InvariantCulture),12,"Dim").Space(l:15)).Space(t:11,b:11)));
        return Stack(values.Space(b:16),Surface(chart).Space(b:16),topics,Surface(history));
    }

    private FrameworkElement Settings()
    {
        var themes = new Dictionary<string, Button>();
        foreach (var (id, label, swatch) in new[]
        {
            ("dark", "Dark Glass", "#6955F2"),
            ("light", "Light Glass", "#4842CF"),
            ("ocean", "Ocean Glass", "#14B8A6"),
            ("classic", "Classic Dark", "#CBD5E1"),
            ("classic-light", "Classic Light", "#1F2937"),
            ("custom", "Custom Glass", App.CustomAccent)
        })
        {
            bool on = App.ThemeName == id;
            var dot = new Border
            {
                Width = 10, Height = 10, CornerRadius = new(5),
                Background = Brush(swatch), BorderBrush = Brush("Line"), BorderThickness = new(1)
            }.Space(r: 8);
            var b = Btn("", () => { App.Theme(id, !test); Draw(); });
            b.Name = "Theme_" + id.Replace("-", "_");
            b.Content = Row(dot, Text(label, 13, on ? "Accent" : "Ink", on));
            b.Background = Brush(on ? "Selected" : "Hover");
            b.BorderBrush = Brush(on ? "Accent" : "Line");
            themes[id] = b;
        }
        var custom = Stack();
        if (App.ThemeName == "custom")
        {
            bool light = App.CustomBase == "light";
            var darkBase = Btn("Dark Glass base", () => { App.Custom("dark", App.CustomAccent, !test); Draw(); });
            var lightBase = Btn("Light Glass base", () => { App.Custom("light", App.CustomAccent, !test); Draw(); });
            darkBase.Background = Brush(light ? "Hover" : "Selected");
            lightBase.Background = Brush(light ? "Selected" : "Hover");
            darkBase.BorderBrush = Brush(light ? "Line" : "Accent");
            lightBase.BorderBrush = Brush(light ? "Accent" : "Line");

            var hex = Field(App.CustomAccent, 7);
            hex.Name = "CustomAccent";
            void ApplyHex()
            {
                if (App.NormalizeAccent(hex.Text) is not string next) { Toast("Use a hex color such as #5EB1C4."); return; }
                App.Custom(App.CustomBase, next, !test);
                Draw();
            }
            hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; ApplyHex(); } };
            var apply = Btn("Apply color", ApplyHex, true);
            var pick = Btn("Pick color", () =>
            {
                var current = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(App.CustomAccent)!;
                using var dialog = new System.Windows.Forms.ColorDialog
                {
                    FullOpen = true,
                    Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B)
                };
                if (dialog.ShowDialog(new ThemeOwner(this)) != System.Windows.Forms.DialogResult.OK) return;
                App.Custom(App.CustomBase, $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}", !test);
                Draw();
            });
            var swatches = Wrap(new[] { "#6955F2", "#14B8A6", "#3D8BFF", "#3CB371", "#E0B15A", "#E57373", "#EC4899", "#CBD5E1" }.Select(color =>
            {
                bool active = string.Equals(App.CustomAccent, color, StringComparison.OrdinalIgnoreCase);
                var chip = Btn("", () => { App.Custom(App.CustomBase, color, !test); Draw(); });
                chip.Width = 34; chip.Height = 28; chip.Padding = new(0);
                chip.Background = Brush(color);
                chip.BorderBrush = Brush(active ? "Ink" : "Line");
                chip.BorderThickness = new(active ? 2 : 1);
                chip.ToolTip = color;
                return (UIElement)chip.Space(r: 8, b: 8);
            }).ToArray());
            custom.Children.Add(Text("Choose a Dark or Light Glass surface and pick any accent color.", 13, "Dim").Space(t: 14, b: 10));
            custom.Children.Add(Columns(8, darkBase, lightBase).Space(b: 10));
            custom.Children.Add(swatches);
            custom.Children.Add(Columns(8, hex, apply, pick).Space(t: 2));
        }
        var updateText=Text(string.IsNullOrEmpty(updateStatus)
            ?"IronLock "+AppUpdate.Current+" is installed. Check GitHub only when you ask."
            :updateStatus,13,"Dim");
        var update=Btn(pendingUpdate?.Newer==true?"Update IronLock":"Check for updates",null,true);
        update.Name="CheckUpdates";
        update.Click+=async (_,_)=>{
            if (pendingUpdate?.Newer==true) await InstallUpdate(updateText,update);
            else await CheckForUpdates(updateText,update);
        };
        return Stack(Surface(Stack(H("Appearance").Space(b: 8),
            Text("All themes keep the translucent Glassmorphism surfaces and glow.", 13, "Dim").Space(b: 14),
            Columns(8, themes["dark"], themes["light"], themes["ocean"]).Space(b: 8),
            Columns(8, themes["classic"], themes["classic-light"], themes["custom"]),
            custom)),
            Surface(Stack(H("Updates").Space(b:10),
                Text(client.UserMode
                    ?"Updates download from GitHub (po-azarakhsh/IronLocker) only after you click. The installer SHA-256 hash is verified before Setup starts. This-account installs do not need administrator approval."
                    :"Updates download from GitHub (po-azarakhsh/IronLocker) only after you click. The installer SHA-256 hash is verified before Setup starts. Windows still asks for administrator approval.",14,"Dim").Space(b:12),
                updateText.Space(b:12),update)).Space(t:17),
            Surface(Stack(H("Protection").Space(b:13),Text(client.Local?
            "Simulation runs in memory. Closing the tray clears it. Apps, tabs, policies and hosts stay untouched.":
            client.UserMode?
            "This-account install closes matching apps and blocked browser tabs while IronLock is running. It does not change the hosts file or machine browser policies.":
            "The Windows service manages timers, browser policies, hosts entries and matching apps. Website changes can affect every user on this PC.",
            14,"Dim"),Text("Keep the tray running for tab checks and daily usage tracking. Browser support and policy refresh times vary. Save work before starting a lock.",14,"Dim").Space(t:12),
            Text(client.UserMode
                ?"Closing the tray ends this-account protection. Heavy locks can only be extended or tightened. Frozen locks cannot be cancelled and have no passes."
                :"Heavy locks can only be extended or tightened. Frozen locks cannot be cancelled and have no passes. An administrator can uninstall IronLock to restore access.",14,"Dim").Space(t:12))).Space(t:17),
            Surface(Stack(H("Local data").Space(b:10),Text("Tasks, timer logs and daily totals by application and website stay in your Windows account. Usage stores domains only. You can pause recording or clear totals from Usage. The lock service receives only matching profile IDs for daily limits.",14,"Dim"),
                Text($"IronLock   ·   Windows x64   ·   {typeof(App).Assembly.GetName().Version?.ToString(3)}",13,"Accent",true).Space(t:18))).Space(t:17));
    }
}

internal sealed class BudgetMeter : Grid
{
    private readonly Border fill;
    private int used, total = 1;

    public BudgetMeter()
    {
        Height=12;
        Children.Add(new Border { Background=Brush("Line"), CornerRadius=new(6), Height=12 });
        fill=new Border { Background=Brush("Accent"), CornerRadius=new(6), Height=12, HorizontalAlignment=HorizontalAlignment.Left };
        Children.Add(fill);
        SizeChanged+=(_,_)=>Paint();
    }

    public void Update(int usedSeconds,int minutes)
    {
        used=Math.Max(0,usedSeconds);
        total=Math.Max(1,minutes*60);
        Paint();
    }

    private void Paint()
    {
        double remain=Math.Clamp(1-used/(double)total,0,1);
        fill.Width=ActualWidth*remain;
        fill.Background=Brush(remain<=0.1?"Red":remain<=0.25?"Amber":"Accent");
    }
}

file sealed class ThemeOwner : System.Windows.Forms.IWin32Window
{
    public ThemeOwner(Window window) => Handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
    public IntPtr Handle { get; }
}
