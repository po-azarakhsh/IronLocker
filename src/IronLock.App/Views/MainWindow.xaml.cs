using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Input;
using static IronLock.App.Ui;

namespace IronLock.App;

public partial class MainWindow : Window
{
    private readonly PipeClientService client;
    private readonly ActivityTracker activity;
    private readonly DispatcherTimer timer = new() { Interval=TimeSpan.FromSeconds(1) };
    private readonly bool test;
    private volatile State state = new();
    private Guid current;
    private Guid selectedSession;
    private int page;
    private bool busy,online,observing;
    private string signature = "";
    private string viewedProfileLock = "";
    private long? lastNotice;
    private TimerRing? ring;
    private string durationText = "60";
    private TextBlock? allowance;
    private readonly DashboardViewModel dashboard = new();
    private readonly Dictionary<Guid,TextBlock> times = [];
    private readonly Dictionary<Guid,BudgetMeter> budgetMeters = [];
    private readonly Dictionary<Guid,TextBlock> budgetUsed = [];
    private readonly Dictionary<Guid,AllowanceHudWindow> huds = [];
    private BlockProfile? draft;
    private int section;
    private bool morePresets;
    private const int TimerPage=4, UsagePage=5, SettingsPage=6;
    private bool PersonalPage => page is TimerPage or UsagePage;
    private readonly string[] titles = ["Dashboard","Profiles","Schedule","Analytics","Tasks","Usage","Settings"];
    private readonly string[] icons = ["\uE80F","\uE8B7","\uE787","\uE9D2","\uE762","\uE9F9","\uE713"];
    private BlockProfile Selected => state.Profiles.Find(x=>x.Id==current) ?? state.Profiles[0];
    private LockSession? Active => state.Sessions.Find(x=>x.Id==selectedSession && x.Profile.Id==Selected.Id)
        ?? state.Sessions.Find(x=>x.Profile.Id==Selected.Id);

    internal MainWindow(PipeClientService client,bool test)
    {
        this.client=client;
        this.test=test;
        InitializeComponent();
        activity=new ActivityTracker(client.Local);
        if (!client.Local) customRules = CustomLockStore.Load();
        DataContext=dashboard;
        DwmGlassHelper.Attach(this,false);
        MaxHeight=SystemParameters.WorkArea.Height;
        Height=Math.Min(Height,MaxHeight);
        void Caption(string icon,string hint,Action action)
        {
            var b = Btn("",action);
            b.ToolTip=hint;
            b.Content=Glyph(icon,10);
            b.Background=b.BorderBrush=Brushes.Transparent;
            b.Width=38; b.Height=28;
            WindowButtons.Children.Add(b);
        }
        Caption("\uE921","Minimize",()=> WindowState=WindowState.Minimized);
        Caption("\uE922","Maximize or restore",()=> WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized);
        Caption("\uE8BB","Minimize to tray",Hide);
        Closing += (_,e) => { if (!test) { e.Cancel=true; Hide(); } };
        PreviewKeyDown += (_,e) => { if (e.Key==Key.Escape) Hide(); };
        Navigate(0);
        if (!test)
        {
            timer.Tick += async (_,_)=>{
                if(activity.PollReminder() is long minutes)
                    new ToastWindow(minutes).Show();
                if(activity.PollTaskReminder() is {} taskAlert)
                    new ToastWindow(taskAlert).Show();
                await Refresh();
            };
            timer.Start();
            _=Refresh();
        }
    }

    private async Task Refresh()
    {
        if (busy) return;
        busy=true;
        try
        {
            var next = await client.Send(new(Op.Status));
            Accept(next,false);
            if (!client.Local && !observing && (state.Sessions.Any(x=>x.Effective.Study || x.Effective.Sites.Length>0) || state.Budgets.Count>0))
                _=Observe(next);
        }
        catch (Exception ex) { Offline(ex.Message); }
        finally { busy=false; }
    }

    private async Task Observe(State snapshot)
    {
        observing=true;
        try
        {
            var result = await Task.Run(()=>BrowserTabSweeper.Observe(snapshot,()=>state));
            if (snapshot.Budgets.Count>0) await client.Send(new(Op.Foreground,Items:result.Profiles));
            if (result.Closed) await client.Send(new(Op.TabBlocked));
        }
        catch (Exception) { /* regular heartbeat reports transport failures */ }
        finally { observing=false; }
    }

    private void Offline(string message)
    {
        online=false;
        activity.SetLockTimes(null);
        dashboard.SetOffline();
        ServiceDot.Fill=Brush("Red");
        Problem.Text=message;
        Banner.Visibility=Visibility.Visible;
        Body.IsEnabled=HeaderAction.IsEnabled=PersonalPage;
    }

    private static string ProfileLockKey(State snapshot, Guid profileId) =>
        string.Join('|', snapshot.Sessions.Where(x => x.Profile.Id == profileId)
            .Select(x => $"{x.Id}{x.ActivePass}{x.Profile.Apps.Length}{x.Profile.Sites.Length}"));

    private void Accept(State next,bool redraw)
    {
        var previous = state;
        if (!online) { redraw=true; current=next.Sessions.FirstOrDefault(s=>next.Profiles.Any(p=>p.Id==s.Profile.Id))?.Profile.Id ?? next.Profiles[0].Id; }
        state=next;
        activity.Boot=next.Boot;
        _=activity.ObserveLocks(next);
        online=true;
        Body.IsEnabled=HeaderAction.IsEnabled=true;
        bool ok=string.IsNullOrEmpty(next.Health);
        dashboard.Update(next,client.Local,client.UserMode);
        ServiceDot.Fill=Brush(client.Local||client.UserMode||!ok?"Amber":"Green");
        Problem.Text=next.Health;
        Banner.Visibility=ok?Visibility.Collapsed:Visibility.Visible;
        string fingerprint=string.Join('|',state.Sessions.Select(s=>$"{s.Id}{s.ActivePass}{s.EscapeWait==0}{s.Cooldown==0}"));
        if (redraw || fingerprint!=signature)
        {
            bool defer = !redraw && !PersonalPage && Keyboard.FocusedElement is TextBox &&
                ((page == 1 && ProfileLockKey(next, draft?.Id ?? Selected.Id) == viewedProfileLock) ||
                 (page == 2 && previous.Schedules.Count == next.Schedules.Count && previous.Budgets.Count == next.Budgets.Count));
            if (!defer)
            {
                signature=fingerprint;
                if (!PersonalPage) Draw();
            }
        }
        if (lastNotice!=null && lastNotice!=next.NoticeId && !test) Toast(next.Notice);
        lastNotice=next.NoticeId;
        if (Active is {} s)
        {
            ring?.Update(s.Remaining,s.Duration);
            if (allowance!=null) allowance.Text=PassText(s);
        }
        foreach(var session in state.Sessions)
        {
            if (times.TryGetValue(session.Id,out var text)) text.Text=Countdown(session.Remaining);
            if (!session.ActivePass || test) continue;
            if (!huds.TryGetValue(session.Id,out var hud))
            {
                huds.Add(session.Id,hud=new AllowanceHudWindow(()=>_=Send(new(Op.Relock,session.Id))));
                hud.Show();
            }
            if (hud.Update(session)) Toast("One minute left. Save your work before IronLock re-locks.");
        }
        foreach(var key in huds.Keys.Where(k=>!state.Sessions.Any(x=>x.Id==k && x.ActivePass)).ToArray())
        { huds[key].Close(); huds.Remove(key); }
        foreach(var b in state.Budgets)
        {
            if (times.TryGetValue(b.Id,out var t)) t.Text=CapLeft(b.Minutes*60-b.Used);
            if (budgetUsed.TryGetValue(b.Id,out var used)) used.Text=CapUsed(b.Used,b.Minutes);
            if (budgetMeters.TryGetValue(b.Id,out var meter)) meter.Update(b.Used,b.Minutes);
        }
    }

    private async Task<bool> Send(Request r,Action? onSuccess=null)
    {
        try
        {
            var next=await client.Send(r);
            onSuccess?.Invoke();
            Accept(next,true);
            return true;
        }
        catch(Exception ex)
        {
            if (ex is IOException) Offline(ex.Message);
            if (test) throw;
            Toast(ex.Message);
            return false;
        }
    }

    private void Navigate(int index)
    {
        page=index;
        draft=null;
        section=0;
        Scroller.ScrollToTop();
        Draw();
    }

    private void Draw()
    {
        if (PresetReorder.Dragging) return;
        ring=null; allowance=null; times.Clear(); budgetMeters.Clear(); budgetUsed.Clear();
        viewedProfileLock = page == 1 ? ProfileLockKey(state, draft?.Id ?? Selected.Id) : "";
        Nav.Children.Clear();
        Nav.Children.Add(Text("WORKSPACE",10,"Muted",true).Space(10,b:8));
        Body.IsEnabled=HeaderAction.IsEnabled=online || PersonalPage;
        foreach(int i in new[]{0,TimerPage,1,2,UsagePage,3,SettingsPage})
        {
            int index=i;
            var b=Btn("",()=>Navigate(index)).Space(b:3);
            var color=i==page?"Accent":"Dim";
            b.Content=Row(Glyph(icons[i],15,color).Space(r:11),Text(titles[i],13,color,true));
            b.HorizontalContentAlignment=HorizontalAlignment.Left;
            b.Padding=new(11,8,11,8);
            b.Background=i==page?Brush("Selected"):Brushes.Transparent;
            b.BorderBrush=i==page?Brush("Line"):Brushes.Transparent;
            if(i==SettingsPage) Nav.Children.Add(Line().Space(8,10,8,14));
            Nav.Children.Add(b);
        }
        Heading.Text=titles[page];
        Subtitle.Text=page switch
        {
            0=>DateTime.Now.ToString("dddd, MMMM d",System.Globalization.CultureInfo.InvariantCulture),
            1=>"Group desktop apps and websites for different kinds of work.",
            2=>"Set recurring focus hours and daily usage limits.",
            3=>"Your focus history, stored only on this computer.",
            TimerPage=>"Manage your to-do checklist, Focus and Break timers, and task reports.",
            UsagePage=>"Time spent in the foreground while the IronLock tray is running.",
            _=>"Personalize IronLock and review how protection works."
        };
        HeaderAction.Content=null;
        Body.Content=page switch
        {
            0=>Dashboard(),1=>Profiles(),2=>Schedule(),3=>Analytics(),
            TimerPage=>new TimerView(activity,()=>Confirm("Clear archived tasks?",
                "Delete all completed tasks from Archive? Pending tasks and timer logs will stay unchanged.","Clear archive")),
            UsagePage=>new UsageView(activity,()=>Confirm("Clear usage history?",
                "Delete all recorded app and website totals on this device? Timer logs, locks and daily limits will stay unchanged.","Clear history")),
            _=>Settings()
        };
    }

    internal void StopTracking()
    {
        timer.Stop();
        activity.Dispose();
    }

    private ComboBox ProfilePicker()
    {
        var picker=Choice(state.Profiles.Select(p=>p.Name+(state.Sessions.Any(s=>s.Profile.Id==p.Id)?"   ·   Locked":"")),state.Profiles.IndexOf(Selected));
        picker.MinWidth=220;
        picker.MaxWidth=320;
        picker.SelectionChanged+=(_,_)=>{
            if (picker.SelectedIndex<0 || picker.SelectedIndex>=state.Profiles.Count) return;
            current=state.Profiles[picker.SelectedIndex].Id;
            draft=null;
            Draw();
        };
        return picker;
    }

    private static string PassText(LockSession s)=>s.ActivePass?"Active  ·  "+Clock(s.PassLeft):
        s.Cooldown>0?"Ready in "+Clock(s.Cooldown):s.Bank>0?ShortTime(s.Bank)+" available":s.Pass.Minutes==0?"No pass":"Exhausted";

    private FrameworkElement Dashboard()
    {
        HeaderAction.Content=ProfilePicker();
        var s=Active;
        var p=s?.Profile??Selected;
        var body=Stack();
        var left=Stack(Pair(H("Lock timer"),Tag(s?.Tier.ToString()??"Standby",s!=null?"Amber":"Accent")));
        ring=new(s,s?.Remaining??0);
        left.Children.Add(Center(ring).Space(t:0,b:2));
        if (s==null)
        {
            var duration = new DurationInput(durationText,"Custom duration");
            duration.Name="MainDuration";
            var hint = Text("",11.5);
            var caption=Stack(Text("Custom duration",13,"Ink",true),hint.Space(t:1));
            left.Children.Add(Columns(10,caption,duration).Space(b:7));
            var options=new Dictionary<int,Button>();
            foreach(var (label,m) in new (string,int)[]{("30 min",30),("1 hr",60),("2 hr",120),("4 hr",240),("10 hr",600)})
            {
                var b=Btn(label,()=>duration.Text=m.ToString());
                b.Padding=new(3,6,3,6);
                b.FontSize=12;
                options.Add(m*60,b);
            }
            left.Children.Add(Columns(6,options.Values.ToArray()).Space(b:8));
            var engage=Btn("Engage lock",()=>StartDialog(p),true,"\uE72E");
            duration.ValidateAndPreview(engage,hint,"Minutes, h:mm:ss, or 10h / 7d",seconds=>
            {
                durationText=duration.Text;
                ring?.Update(seconds,seconds);
                foreach(var (time,b) in options)
                {
                    bool selected=seconds==time;
                    b.Background=Brush(selected?"Selected":"Hover");
                    b.Foreground=Brush(selected?"Accent":"Ink");
                    b.BorderBrush=Brush(selected?"Accent":"Line");
                }
            });
            engage.Height=36;
            left.Children.Add(engage);
        }
        else
        {
            left.Children.Add(ExtensionControl(s).Space(b:7));
            left.Children.Add(Columns(6,Btn("+15 min",()=>_=Send(new(Op.Extend,s.Id,Minutes:15))),
                Btn("+30 min",()=>_=Send(new(Op.Extend,s.Id,Minutes:30))),Btn("More",()=>Manage(s))).Space(b:8));
            allowance=Text(PassText(s),12,"Dim");
            var pass=Btn(s.ActivePass?"Re-lock now":"Use pass",()=>{
                if(s.ActivePass) _=Send(new(Op.Relock,s.Id)); else _=PassDialog(s);
            },true);
            pass.IsEnabled=s.ActivePass || LockTimerStateMachine.CanUse(s);
            left.Children.Add(Pair(Stack(Text("Usage allowance",13,"Ink",true),allowance),pass));
        }

        var right=Stack(Pair(H("Quick presets"),Link("Edit profile  ›",()=>Navigate(1))).Space(b:4));
        var order=PresetOrder.Load();
        int visible=morePresets?order.Length:Math.Min(5,order.Length);
        var presetList=new StackPanel();
        var presetRows=new List<Border>();
        var presetToggles=new List<CheckBox>();
        for(int i=0;i<visible;i++)
        {
            var preset=order[i];
            var enabled=preset.Selected(p);
            var toggle=Toggle("",enabled);
            toggle.IsEnabled=!(s!=null && enabled);
            toggle.ToolTip=preset.Name;
            toggle.Click+=async (_,_)=>{
                toggle.IsEnabled=false;
                var added=await PresetChange(p,preset, !enabled);
                if (!await Send(s==null?new(Op.SaveProfile,Profile:added):new(Op.Add,s.Id,
                    new() { Apps=added.Apps.Where(x=>preset.Apps.Any(a=>a.Key==x.Key)).ToArray(),Sites=preset.Sites }))) Draw();
            };
            var (title,caption) = preset.Name switch
            {
                "YouTube Shorts" => (preset.Name+" only","Path only · Keeps videos open"),
                "X / Twitter" => (preset.Name,"Apps, domains & short links"),
                "Shopping" => (preset.Name,"Major stores · Desktop & web"),
                _ => (preset.Name,"Desktop & web")
            };
            var grip=new Border {
                Width=20, Height=28, Background=Brushes.Transparent, Cursor=Cursors.SizeAll,
                ToolTip="Drag to reorder", VerticalAlignment=VerticalAlignment.Center,
                Child=Center(Glyph("\uE784",12,"Muted"))
            };
            var item=Row(grip.Space(r:5),Logo(preset.Name).Space(r:10),Stack(Text(title,13,"Ink",true),Text(caption,11,"Dim").Space(t:1)));
            var row=new Border {
                Child=Pair(item,toggle), Tag=preset.Name, Padding=new(2,5,2,5),
                Background=Brushes.Transparent, Cursor=Cursors.SizeAll
            };
            presetRows.Add(row);
            presetToggles.Add(toggle);
            presetList.Children.Add(row);
        }
        PresetReorder.Attach(presetList,presetRows,presetToggles,names=>
            PresetOrder.SaveVisible(order,names,visible));
        right.Children.Add(presetList);
        if (order.Length>5)
        {
            right.Children.Add(Line());
            var toggleMore=Btn(morePresets?"Hide extra presets":$"More presets ({order.Length-5})",()=>{ morePresets=!morePresets; Draw(); });
            toggleMore.Name="ToggleMorePresets";
            toggleMore.Padding=new(10,5,10,5);
            toggleMore.FontSize=12;
            right.Children.Add(toggleMore.Space(t:7,b:3));
        }
        right.Children.Add(Line());
        right.Children.Add(Pair(Text($"{p.Apps.Length} apps   ·   {p.Sites.Length} sites & paths",12,"Dim"),Link("+ Add rules",()=>Navigate(1))).Space(t:8));
        body.Children.Add(Columns(14,Surface(left),Surface(right)));
        if (state.Budgets.Find(b=>b.ProfileId==Selected.Id) is { } cap)
        {
            int leftSeconds=Math.Max(0,cap.Minutes*60-cap.Used);
            times[cap.Id]=Text(CapLeft(leftSeconds),18,"Ink",true);
            budgetMeters[cap.Id]=new BudgetMeter();
            budgetMeters[cap.Id].Update(cap.Used,cap.Minutes);
            budgetUsed[cap.Id]=Text(CapUsed(cap.Used,cap.Minutes),12,"Dim");
            body.Children.Add(Surface(Stack(
                Pair(H("Daily cap"),Link("Change  ›",()=>Navigate(2))).Space(b:6),
                Pair(times[cap.Id],Text(cap.Minutes+" minutes daily",12,"Dim")),
                budgetMeters[cap.Id].Space(t:7,b:6),
                budgetUsed[cap.Id]),13).Space(t:10));
        }
        body.Children.Add(CustomizeCard().Space(t:10));
        foreach(var other in state.Sessions.Where(x=>x.Id!=s?.Id && IsSavedProfile(x)))
        {
            times[other.Id]=Text(Countdown(other.Remaining),13.5,"Amber",true);
            body.Children.Add(Surface(Pair(Row(Text(other.Profile.Name,13.5,"Ink",true).Space(r:12),times[other.Id]),
                Link("View lock",()=>{ current=other.Profile.Id; selectedSession=other.Id; Draw(); })),11).Space(t:8));
        }
        body.Children.Add(Pair(H("Today"),Link("View analytics  ›",()=>Navigate(3))).Space(t:9,b:6));
        TextBlock Counter(string binding)
        {
            var text=Text("",17,"Ink",true);
            text.SetBinding(TextBlock.TextProperty,binding);
            return text;
        }
        body.Children.Add(Columns(10,Metric("\uE916","Lock time",Counter(nameof(dashboard.FocusTime)),"Accent"),
            Metric("\uEA18","Distractions blocked",Counter(nameof(dashboard.Attempts)),"Green"),
            Metric("\uE945","Focus streak",Counter(nameof(dashboard.Streak)),"Amber")));
        return body;
    }

    private static Border Metric(string glyph,string title,TextBlock value,string color)
    {
        var badge=Surface(Glyph(glyph,15,color),7,"Hover",9);
        badge.VerticalAlignment=VerticalAlignment.Center;
        return Surface(Row(badge.Space(r:10),Stack(Text(title,11,"Dim"),value)),10);
    }

}
