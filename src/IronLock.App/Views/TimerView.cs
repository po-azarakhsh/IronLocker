using System.Globalization;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using static IronLock.App.Ui;

namespace IronLock.App;

internal sealed class TimerView : StackPanel
{
    private readonly ActivityTracker tracker;
    private readonly DispatcherTimer pulse=new() { Interval=TimeSpan.FromMilliseconds(200) };
    private readonly Dictionary<TextBlock,TimerSession> running=[];
    private readonly List<Button> actions=[];
    private readonly TextBlock error=Text("",13,"Red");
    private bool pending;
    private int page;
    internal TimerReport? Report { get; private set; }

    internal TimerView(ActivityTracker tracker)
    {
        this.tracker=tracker;
        Children.Add(Text("Loading timer log…",14,"Dim"));
        pulse.Tick+=(_,_)=>UpdateClocks();
        Loaded+=async (_,_)=>{pulse.Start();await Load(0);};
        Unloaded+=(_,_)=>pulse.Stop();
    }

    private async Task Load(int index, TimerAction? action=null)
    {
        if(pending)return;
        pending=true;
        foreach(var button in actions) button.IsEnabled=false;
        try
        {
            var when=tracker.Now;
            long? expected=Report?.Active?.Id;
            var snapshot=await tracker.Read(db=>action.HasValue?db.Switch(action.Value,expected,when):db.Timers(index));
            page=index;
            Report=snapshot;
            Render(snapshot);
        }
        catch(Exception)
        {
            Children.Clear();
            actions.Clear();
            running.Clear();
            Children.Add(error);
            Children.Add(Btn("Reload",()=>_=Load(0)).Space(t:16));
            error.Text="The timer log could not be updated. Check local storage and reload this tab.";
            error.Visibility=Visibility.Visible;
        }
        finally
        {
            pending=false;
            foreach(var button in actions) button.IsEnabled=true;
        }
    }

    private void UpdateClocks()
    {
        var now=tracker.Now;
        foreach(var (label,session) in running)
        {
            string value=Time(session.Elapsed(now));
            if(label.Text!=value) label.Text=value;
        }
    }

    internal static string Time(long milliseconds)
    {
        long seconds=milliseconds/1000;
        return $"{seconds/3600:D2}:{seconds/60%60:D2}:{seconds%60:D2}";
    }

    private TextBlock Digits(TimerSession? session,double size,string color)
    {
        var clock=Text(Time(session?.Elapsed(tracker.Now)??0),size,color,true);
        clock.FontFamily=new("Cascadia Mono, Consolas");
        clock.TextWrapping=TextWrapping.NoWrap;
        if(session is {Stop:null}) running.Add(clock,session);
        return clock;
    }

    private static string TimeOf(DateTimeOffset t)=>t.ToString("HH:mm:ss",CultureInfo.InvariantCulture);
    private static string DayOf(DateTimeOffset t)=>t.ToString("MMM d, yyyy",CultureInfo.InvariantCulture);

    private Border Card(TimerKind kind,TimerSession? session)
    {
        bool focus=kind==TimerKind.Focus;
        bool active=session is {Stop:null};
        var accent=focus?"Accent":"Green";
        var icon=Surface(Glyph(focus?"\uE916":"\uE823",19,accent),10,focus?"Selected":"Hover",12);
        var heading=Pair(Row(icon.Space(r:12),H(kind.ToString())),
            Tag(active?"●  Running":session==null?"Ready":"Stopped",active?accent:"Dim"));
        var time=Center(Digits(session,44,active?accent:"Ink")).Space(t:21,b:4);
        var note=Center(Text(session==null?(focus?"Start when you begin working":"Starts when you stop Focus"):
            active?"Started at "+TimeOf(session.Start.Local):"Last session ended at "+TimeOf(session.Stop!.Value),13,"Dim")).Space(b:22);
        var action=focus ? (active?TimerAction.StopFocus:TimerAction.StartFocus) :
            (active?TimerAction.StopBreak:TimerAction.StartBreak);
        var button=Btn((active?"Stop ":"Start ")+(focus?"focus":"break"),()=>_=Load(0,action),
            focus,active?"\uE71A":"\uE768");
        button.Name=action.ToString();
        button.Height=44;
        if(!focus)
        {
            button.Background=Brush("#202BC995");
            button.BorderBrush=Brush("#5049DCAE");
        }
        actions.Add(button);
        var card=Surface(Stack(heading,time,note,button));
        if(active) card.BorderBrush=Brush(focus?"#A38E89FF":"#9951D8B4");
        return card;
    }

    private static Grid LogColumns(FrameworkElement kind,FrameworkElement start,FrameworkElement stop,FrameworkElement duration)
    {
        var grid=Columns(12,kind,start,stop,duration);
        grid.ColumnDefinitions[0].Width=new GridLength(.8,GridUnitType.Star);
        duration.HorizontalAlignment=HorizontalAlignment.Right;
        return grid;
    }

    private static FrameworkElement Stamp(DateTimeOffset value)=>Stack(
        Text(TimeOf(value),14,"Ink",true),Text(DayOf(value),12,"Dim").Space(t:2));

    private void Render(TimerReport report)
    {
        Children.Clear();
        actions.Clear();
        running.Clear();
        Children.Add(Columns(18,Card(TimerKind.Focus,report.Focus),Card(TimerKind.Break,report.Break)));
        Children.Add(Row(Glyph("\uE72E",14,"Dim").Space(r:8),
            Text("Taking a break keeps all locks and daily limits in effect.",13,"Dim")).Space(3,14,0,20));
        var back=Btn("Newer",()=>_=Load(page-1));
        var next=Btn("Older",()=>_=Load(page+1));
        back.IsEnabled=page>0;
        next.IsEnabled=report.More;
        var pager=Row(back,Text((page+1).ToString(),13,"Dim",true).Space(l:12,r:12),next);
        if(page==0 && !report.More)pager.Visibility=Visibility.Collapsed;
        var log=Stack(Pair(H("Session log"),pager).Space(b:16),
            LogColumns(Label("Timer"),Label("Start"),Label("Stop"),Label("Duration")));
        if(report.Rows.Length==0)
            log.Children.Add(Stack(Line(),Center(Text("Your first session will appear here when you start a timer.",14,"Dim")).Space(t:26,b:18)));
        foreach(var entry in report.Rows)
        {
            var accent=entry.Kind==TimerKind.Focus?"Accent":"Green";
            log.Children.Add(Line());
            log.Children.Add(LogColumns(Tag(entry.Kind.ToString(),accent),
                Stamp(entry.Start.Local),
                entry.Stop.HasValue?Stamp(entry.Stop.Value):Text("Running",14,accent,true),
                Digits(entry,16,entry.Stop.HasValue?"Ink":accent)).Space(t:10,b:10));
        }
        Children.Add(Surface(log));
        UpdateClocks();
    }
}
