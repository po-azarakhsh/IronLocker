using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static IronLock.App.Ui;

namespace IronLock.App;

public partial class MainWindow
{
    private ToastWindow? toast;
    private void Toast(string message)
    {
        if(test)return;
        toast?.Close();
        toast=new(message);
        toast.Show();
    }

    private Window Dialog(string title,FrameworkElement content,double width=460)
    {
        var w=new Window
        {
            Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,Title="IronLock",
            Width=width,MaxHeight=Math.Min(780,SystemParameters.WorkArea.Height-36),
            SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,
            Content=new ScrollViewer {VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=Stack(
                Text(title,19,"Ink",true).Space(b:12),content).Space(18,16,18,18)}
        };
        DwmGlassHelper.Attach(w);
        w.PreviewKeyDown+=(_,e)=>{ if(e.Key==Key.Escape) w.Close(); };
        return w;
    }
    private bool Confirm(string title,string question,string action)
    {
        var yes=Btn(action,null,true);
        var no=Btn("Back");
        var w=Dialog(title,Stack(Text(question,14,"Dim").Space(b:22),Columns(10,no,yes)),420);
        yes.Click+=(_,_)=>w.DialogResult=true;
        no.Click+=(_,_)=>w.Close();
        return w.ShowDialog()==true;
    }

    private static int Number(TextBox box,int low,int high,string name)
    {
        if(!int.TryParse(LockDuration.NormalizeDigits(box.Text),out int value)||value<low||value>high)
            throw new ArgumentException($"{name} must be between {low} and {high}.");
        return value;
    }
    private static int Time(TextBox box)
    {
        if(!TimeOnly.TryParseExact(LockDuration.NormalizeDigits(box.Text),["H:mm","HH:mm"],System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,out var t)) throw new ArgumentException("Use 24-hour time, such as 14:30.");
        return t.Hour*60+t.Minute;
    }

    private void StartDialog(BlockProfile p,ScheduleRule? schedule=null)
    {
        bool weekly=schedule!=null;
        var existing=schedule?.Options??new LockOptions();
        var pass=existing.Pass??new();
        var content=Stack(Text(p.Name,14.5,"Accent",true).Space(b:8));
        var duration=new DurationInput(durationText,"Lock duration");
        var until=Toggle("Until",false);
        var end=Field(DateTime.Now.AddHours(1).ToString("HH:mm"),5);
        end.IsEnabled=false;
        until.Click+=(_,_)=>{end.IsEnabled=until.IsChecked==true; duration.IsEnabled=!end.IsEnabled;};
        CheckBox[] days=[];
        var begin=Field(FormatMinute(schedule?.Start??540),5);
        var finish=Field(FormatMinute(schedule?.End??780),5);
        var protect=Toggle("Protect edits from five minutes before start",schedule?.Protect??true);
        if(weekly)
        {
            days=Enumerable.Range(0,7).Select(i=>Toggle("",(schedule!.Days & (1<<i))!=0)).ToArray();
            content.Children.Add(Columns(4,days.Select((d,i)=>Center(Stack(Center(Text(Day(i),12,"Dim",true)).Space(b:6),
                d.Space(l:8)))).ToArray()).Space(b:8));
            content.Children.Add(Columns(12,Stack(Label("From"),begin),Stack(Label("To"),finish)).Space(t:6,b:14));
            content.Children.Add(protect.Space(b:14));
        }
        else
        {
            content.Children.Add(Label("Duration (minutes, h:mm:ss, or 10h / 7d)"));
            content.Children.Add(Columns(14,duration,until,end));
            var preview=Text("",13,"Dim").Space(t:6,b:12);
            void Preview()
            {
                int value=duration.Seconds;
                bool useEnd=until.IsChecked==true;
                preview.Text=useEnd?"Local end time in 24-hour format":value==0?LockDuration.InputHint:
                    $"Lock duration   {Clock(value)}" + (value>=86400?$"   ·   {value/86400}d {Clock(value%86400)}":"");
                preview.Foreground=Brush(!useEnd && value==0?"Amber":"Dim");
            }
            duration.TextChanged+=(_,_)=>Preview();
            until.Click+=(_,_)=>Preview();
            Preview();
            content.Children.Add(preview);
        }
        var tier=Choice(["Standard","Heavy","Frozen"],(int)existing.Tier);
        tier.Name="LockStrength";
        var emergency=Toggle("Allow emergency challenge and 5-minute wait",existing.Emergency);
        var frozen=Field("",4);
        var warning=Text("",13,"Dim").Space(t:8,b:11);
        var enable=Toggle("Usage allowance",pass.Minutes>0);
        var amount=Field((pass.Minutes==0?30:pass.Minutes).ToString(),3);
        var uses=Choice(["Single use","2 uses","3 uses"],pass.Uses-1);
        var cooldown=Field(pass.CooldownMinutes.ToString(),4);
        var guard=Toggle("Wait 10 seconds before use",pass.Guard);
        var net=Toggle("Extend lock by time used",pass.NetFocus);
        var quick=Columns(7,new[]{15,30,45,60}.Select(m=>Btn(m+" min",()=>amount.Text=m.ToString())).ToArray());
        var passPanel=Stack(quick.Space(b:11),Columns(9,Stack(Label("Minutes"),amount),Stack(Label("Bank"),uses),Stack(Label("Cooldown (min)"),cooldown)),
            guard.Space(t:13),net.Space(t:11)).Space(t:12);
        content.Children.Add(Label("Lock strength"));
        content.Children.Add(tier);
        content.Children.Add(warning);
        content.Children.Add(frozen.Space(b:8));
        content.Children.Add(emergency.Space(b:6));
        content.Children.Add(enable.Space(t:8));
        content.Children.Add(passPanel);
        void Update()
        {
            warning.Text=tier.SelectedIndex switch {
                0=>"You can end this lock after a confirmation.",
                1=>"You can add rules or extend time. You cannot cancel.",
                _=>"No cancellation or pass. No time limit. Type LOCK to continue."
            };
            emergency.Visibility=tier.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;
            frozen.Visibility=tier.SelectedIndex==2?Visibility.Visible:Visibility.Collapsed;
            enable.Visibility=tier.SelectedIndex==2?Visibility.Collapsed:Visibility.Visible;
            passPanel.Visibility=tier.SelectedIndex!=2 && enable.IsChecked==true
                ?Visibility.Visible:Visibility.Collapsed;
            cooldown.IsEnabled=uses.SelectedIndex!=0;
        }
        Update();
        tier.SelectionChanged+=(_,_)=>Update(); enable.Click+=(_,_)=>Update(); uses.SelectionChanged+=(_,_)=>Update();
        var error=Text("",13,"Red");
        error.Visibility=Visibility.Collapsed;
        var ok=Btn(weekly?"Save schedule":client.Local?"Start simulation":"Engage lock",null,true,"\uE72E");
        ok.Name="ConfirmLock";
        content.Children.Add(Text(client.Local?"Simulation only. No apps or websites will be blocked.":
            "Save work first. Matching apps can close without saving. Website policies apply to this computer.",13,"Amber").Space(t:16));
        content.Children.Add(error.Space(t:6));
        content.Children.Add(ok.Space(t:7));
        var w=Dialog(weekly?"Weekly focus hours":"Start a focus lock",content,480);
        ok.Click+=async (_,_)=>{
            try
            {
                ok.IsEnabled=false;
                var level=(Tier)tier.SelectedIndex;
                Allowance? config=enable.IsChecked==true && level!=Tier.Frozen?new(Number(amount,5,120,"Allowance"),uses.SelectedIndex+1,
                    uses.SelectedIndex==0?0:Number(cooldown,0,1440,"Cooldown"),guard.IsChecked==true,net.IsChecked==true):null;
                int totalSeconds=3600;
                if(!weekly)
                {
                    if (until.IsChecked==true)
                    {
                        var now=DateTime.Now;
                        var target=now.Date.AddMinutes(Time(end));
                        if(target<=now)target=target.AddDays(1);
                        totalSeconds=(int)Math.Ceiling((target-now).TotalSeconds);
                    }
                    else
                    {
                        totalSeconds=duration.Seconds;
                        if (totalSeconds==0) throw new ArgumentException(LockDuration.InputHint);
                        durationText=duration.Text;
                    }
                }
                var opts=new LockOptions(totalSeconds/60,level,config,level==Tier.Heavy && emergency.IsChecked==true,
                    frozen.Text,Seconds:totalSeconds%60);
                if (!client.Local && p.Apps.Any(a=>a.Hash==null))
                {
                    var apps=await Task.Run(()=>InstalledAppScanner.EnrichAll(p.Apps));
                    if (!apps.SequenceEqual(p.Apps) && !await Send(new(Op.SaveProfile,Profile:p with { Apps=apps }))) return;
                }
                Request r;
                if (weekly)
                {
                    int mask=days.Select((d,i)=>d.IsChecked==true?1<<i:0).Sum();
                    r=new(Op.SaveSchedule,Schedule:schedule! with { Days=mask,Start=Time(begin),End=Time(finish),Options=opts,Protect=protect.IsChecked==true });
                }
                else r=new(Op.Start,p.Id,Options:opts);
                if(await Send(r)) w.Close();
            }
            catch(Exception e){error.Text=e.Message;error.Visibility=Visibility.Visible;}
            finally{ok.IsEnabled=true;}
        };
        w.ShowDialog();
    }

    private FrameworkElement ExtensionControl(LockSession s,Window? dialog=null)
    {
        var extra=new DurationInput("60","Time to add");
        extra.Name="ExtendDuration";
        var hint=Text("",11.5);
        var extend=Btn("Extend");
        extra.ValidateAndPreview(extend,hint,"Minutes, h:mm:ss, or 10h / 7d");
        extend.Click+=async (_,_)=>{
            int value=extra.Seconds;
            if(value<=0)return;
            extend.IsEnabled=false;
            extra.IsEnabled=false;
            try
            {
                if (await Send(new(Op.Extend,s.Id,Minutes:value/60,Seconds:value%60))) dialog?.Close();
            }
            finally { extend.IsEnabled=extra.IsEnabled=true; }
        };
        return Pair(Columns(8,Stack(Text("Add time",13,"Ink",true),hint.Space(t:1)),extra).Space(r:8),extend);
    }

    private void Manage(LockSession s)
    {
        var confirm=Field("",4);
        var content=Stack();
        var w=Dialog("Manage lock",content);
        void Run(Request request) { w.Close();_=Send(request); }
        content.Children.Add(Pair(
            Row(Text(s.Profile.Name,15,"Accent",true).Space(r:10),Tag(s.Tier.ToString(),TierColor(s.Tier))),
            Text(Countdown(s.Remaining),14,s.Tier==Tier.Frozen?"Red":"Amber",true)).Space(b:s.Profile.Sites.Length>0?6:14));
        if(s.Profile.Sites.Length>0)
        {
            var siteLine=Text(string.Join("  ·  ",s.Profile.Sites),12,"Dim");
            siteLine.TextTrimming=TextTrimming.CharacterEllipsis;
            siteLine.TextWrapping=TextWrapping.NoWrap;
            siteLine.ToolTip=string.Join(Environment.NewLine,s.Profile.Sites);
            content.Children.Add(siteLine.Space(b:14));
        }
        content.Children.Add(ExtensionControl(s,w).Space(b:14));
        if(!s.Profile.Study)
        {
            var extraSites=Field("",2000);
            var addSites=Btn("+ Add");
            async Task SubmitSites()
            {
                addSites.IsEnabled=false;
                try
                {
                    var sites=CustomLockStore.ParseSites(extraSites.Text);
                    if(await Send(new(Op.Add,s.Id,new(){Sites=sites}))) w.Close();
                }
                catch(Exception ex){Toast(ex.Message);}
                finally{addSites.IsEnabled=true;}
            }
            addSites.Click+=async (_,_)=>await SubmitSites();
            extraSites.KeyDown+=async (_,e)=>{ if(e.Key==Key.Enter && addSites.IsEnabled){ e.Handled=true; await SubmitSites(); } };
            content.Children.Add(Label("Add websites to this lock"));
            content.Children.Add(Pair(Hint(extraSites,"e.g. site1.com, site2.com").Space(r:8),addSites).Space(b:14));
        }
        if(s.Tier!=Tier.Frozen)
        {
            if(s.Tier==Tier.Heavy)
            {
                content.Children.Add(Label("Type LOCK to upgrade to Frozen and forfeit all passes"));
                content.Children.Add(confirm.Space(b:9));
            }
            var next=s.Tier==Tier.Standard?Tier.Heavy:Tier.Frozen;
            content.Children.Add(Btn("Upgrade to "+next,()=>Run(new(Op.Upgrade,s.Id,Options:new(Tier:next,Confirmation:confirm.Text)))).Space(b:9));
        }
        if(s.Bank>0)content.Children.Add(Btn("Forfeit remaining allowance",()=>Run(new(Op.Forfeit,s.Id))).Space(b:9));
        if(s.Tier==Tier.Standard)
            content.Children.Add(Btn("End Standard lock",()=>{
                w.Close();
                if(Confirm("End lock early?","All protection for this session will stop.","End lock"))
                    _=Send(new(Op.Cancel,s.Id,Text:"CANCEL"));
            }));
        if(s.Emergency)
        {
            var b=Btn(s.EscapeWait>0?"Wait "+Clock(s.EscapeWait):s.EscapeWait==0?"End lock":"Emergency challenge",()=>{
                w.Close();
                if(s.EscapeWait==0)_=Send(new(Op.Escape,s.Id)); else _=Challenge(s);
            });
            b.IsEnabled=s.EscapeWait<=0;
            content.Children.Add(b);
        }
        w.ShowDialog();
    }

    private async Task Challenge(LockSession s)
    {
        if(!await Send(new(Op.Challenge,s.Id)))return;
        if(state.Sessions.Find(x=>x.Id==s.Id) is not { Challenge: {} code }) return;
        var sequence=Text(code,16,"Accent",true);
        sequence.FontFamily=new FontFamily("Consolas");
        var answer=Field("",120);
        answer.AllowDrop=false;
        DataObject.AddPastingHandler(answer,(_,e)=>e.CancelCommand());
        var submit=Btn("Start 5-minute wait",null,true);
        var w=Dialog("Emergency challenge",Stack(Text("Type the characters exactly. After the wait you can end the lock from More.",14,"Dim"),
            sequence.Space(t:14,b:12),answer.Space(b:15),submit));
        submit.Click+=async (_,_)=>{if(await Send(new(Op.Answer,s.Id,Text:answer.Text)))w.Close();};
        w.ShowDialog();
    }

    private async Task PassDialog(LockSession s)
    {
        if(!await Send(new(Op.PreparePass,s.Id)))return;
        if(state.Sessions.Find(x=>x.Id==s.Id) is {} live)ShowPass(live);
    }

    private void ShowPass(LockSession s)
    {
        var whole=Toggle("Release entire profile",s.Profile.Study);
        var items=LockTimerStateMachine.Items(s.Profile).Where(i=>i!="*")
            .Select(i=>(key:i,box:Toggle(i.StartsWith("app:")?i[4..]:i,false).Space(b:8))).ToArray();
        var list=Stack(items.Select(p=>p.box).ToArray());
        var groups=Wrap();
        var scroll=new ScrollViewer {Content=Stack(groups.Space(b:8),list),MaxHeight=280,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        bool sending=false;
        var summary=Text("",13,"Dim");
        var warning=Text("",13,"Amber");
        var button=Btn("Activate allowance",null,true);
        foreach(var preset in BuiltInPresets.All)
        {
            var keys=preset.Sites.Concat(preset.Apps.Select(x=>x.Key)).ToHashSet();
            var matches=items.Where(entry=>keys.Contains(entry.key)).ToArray();
            if(matches.Length<2)continue;
            groups.Children.Add(Link("Select "+preset.Name,()=>{
                foreach(var entry in matches)entry.box.IsChecked=true;
                Update();
            }).Space(r:6,b:4));
        }
        string[] SelectedItems()=>whole.IsChecked==true?LockTimerStateMachine.Items(s.Profile):
            items.Where(x=>x.box.IsChecked==true).Select(x=>x.key).ToArray();
        whole.Click+=(_,_)=>Update();
        foreach(var item in items)item.box.Click+=(_,_)=>Update();
        var note=Field("",180);
        var w=Dialog("Usage allowance",Stack(Text($"{ShortTime(s.Bank)} remaining · {s.Pass.Uses-s.Uses} use(s) left",14,"Dim"),
            whole.Space(t:16,b:14),scroll,summary.Space(t:10),warning.Space(t:6),
            Label("What do you need to do? (optional)").Space(t:14,b:7),note.Space(b:15),button));
        var countdown=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(250)};
        void Update()
        {
            scroll.Visibility=whole.IsChecked==true?Visibility.Collapsed:Visibility.Visible;
            var live=state.Sessions.Find(x=>x.Id==s.Id);
            var selected=SelectedItems();
            var names=string.Join(", ",selected.Select(k=>k.StartsWith("app:")?k[4..]:k));
            summary.Text=whole.IsChecked==true?"All rules in this profile":selected.Length==0?
                "Choose one or more items. Group buttons add to your selection.":
                $"{selected.Length} selected · "+(names.Length>92?names[..90]+"…":names);
            summary.ToolTip=names;
            warning.Text=PassAccess.Warning(state,s,selected)??"";
            warning.Visibility=warning.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
            button.IsEnabled=!sending && live?.Guard==0 && selected.Length>0;
            button.Content=sending?"Activating…":live==null?"Lock ended":live.Guard>0?$"Wait {live.Guard} seconds":"Activate allowance";
        }
        countdown.Tick+=(_,_)=>Update(); Update(); countdown.Start();
        button.Click+=async (_,_)=>{
            if(sending)return;
            var selected=SelectedItems();
            sending=true;
            w.IsEnabled=false;
            Update();
            if(!await Send(new(Op.ActivatePass,s.Id,Items:selected,Text:note.Text)))
            {
                sending=false;
                w.IsEnabled=true;
                Update();
                return;
            }
            if(w.IsVisible)w.Close();
            if(!client.Local)await CheckWebPass(s.Id,selected);
        };
        w.ShowDialog();
        countdown.Stop();
    }

    private async Task CheckWebPass(Guid id,string[] selected)
    {
        var sites=selected.Where(k=>k!="*" && !k.StartsWith("app:")).ToArray();
        if(sites.Length==0)return;
        bool Running()=>state.Sessions.Any(s=>s.Id==id && s.Released.SequenceEqual(selected));
        // The service saves the pass before its worker reconciles hosts and policy.
        string? pending=null;
        foreach(var delay in new[]{350,650,1200,1800})
        {
            await Task.Delay(delay);
            if(!IsLoaded || !Running())return;
            var blocked=sites.FirstOrDefault(site=>state.Sessions.Any(s=>s.Effective.Blocks(site)));
            if(blocked!=null){Toast($"Another lock still blocks {blocked.Split('/')[0]}.");return;}
            pending=await Task.Run(()=>PassAccess.Pending(sites));
            if(!IsLoaded || !Running())return;
            if(pending==null)
            {
                Toast("Pass active. Reload the page. If it stays blocked, restart the browser.");
                return;
            }
        }
        Toast("Pass active. "+pending);
    }
}

internal sealed class AllowanceHudWindow:Window
{
    private readonly TextBlock label=Text("",14,"Green",true);
    private int last=int.MaxValue;
    public AllowanceHudWindow(Action relock)
    {
        WindowStyle=WindowStyle.None;
        ResizeMode=ResizeMode.NoResize;
        Topmost=true; ShowActivated=false; ShowInTaskbar=false;
        Width=410;Height=66;
        Left=SystemParameters.WorkArea.Right-Width-20;
        Top=SystemParameters.WorkArea.Top+20;
        Content=Surface(Pair(label,Btn("Re-lock now",relock)),12);
        MouseLeftButtonDown+=(_,_)=>DragMove();
        DwmGlassHelper.Attach(this);
    }
    public bool Update(LockSession s)
    {
        string target=s.Released.Length==1?s.Released[0].Replace("app:",""):s.Profile.Name;
        if(target.Length>17)target=target[..15]+"…";
        label.Text=$"{target}  ·  {Ui.Clock(s.PassLeft)}";
        label.ToolTip=string.Join("\n",s.Released.Select(x=>x=="*"?"Study mode":x.Replace("app:","")));
        label.Foreground=Brush(s.PassLeft<=60?"Red":s.PassLeft<=300?"Amber":"Green");
        bool warn=last>60 && s.PassLeft<=60;
        last=s.PassLeft;
        return warn;
    }
}

internal sealed class ToastWindow:Window
{
    public ToastWindow(string text) : this(
        Pair(Text(text,14,"Ink",true).Space(r:9),Glyph("\uE72E",18,"Accent")),4,24) {}

    // Leave the bottom slot free for lock and allowance notices.
    public ToastWindow(long minutes) : this(
        Pair(Stack(Text("Focus reminder",13,"Accent",true),
            Text($"{minutes} {(minutes==1?"minute":"minutes")} of continuous Focus",16,"Ink",true).Space(t:4,r:8)),
            Glyph("\uE916",22,"Accent")),7,128) {}

    // Sit above both lock notices and Focus reminders so overlapping alerts never collide.
    public ToastWindow(TaskReminderAlert alert) : this(
        Pair(Stack(Text("Pending tasks reminder",13,"Amber",true),
            Text($"{alert.PendingCount} {(alert.PendingCount==1?"task":"tasks")} still remaining",16,"Ink",true).Space(t:4,r:8),
            Text(Preview(alert),12,"Dim").Space(t:5,r:8)),
            Glyph("\uE762",22,"Amber")),8,232) {}

    private static string Preview(TaskReminderAlert alert)
    {
        var shown = alert.SampleTitles.Take(2)
            .Select(t => "• " + (t.Length > 44 ? t[..42] + "…" : t)).ToList();
        int extra = alert.PendingCount - shown.Count;
        if (extra > 0) shown.Add($"+{extra} more");
        return string.Join("\n", shown);
    }

    private ToastWindow(FrameworkElement content,int seconds,int bottom)
    {
        WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize;
        SizeToContent=SizeToContent.Height;
        Topmost=true; ShowActivated=false; ShowInTaskbar=false;
        Width=382;
        Left=SystemParameters.WorkArea.Right-Width-22;
        Content=Surface(content,18);
        DwmGlassHelper.Attach(this);
        var t=new DispatcherTimer{Interval=TimeSpan.FromSeconds(seconds)};
        t.Tick+=(_,_)=>Close();
        Loaded+=(_,_)=>{ Top=SystemParameters.WorkArea.Bottom-ActualHeight-bottom; t.Start(); };
        Closed+=(_,_)=>t.Stop();
    }
}
