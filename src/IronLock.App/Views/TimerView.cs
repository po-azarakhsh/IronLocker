using System.Globalization;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using static IronLock.App.Ui;

namespace IronLock.App;

internal sealed partial class TimerView : StackPanel
{
    private readonly ActivityTracker tracker;
    private readonly TodoListView todo;
    private readonly DispatcherTimer pulse=new() { Interval=TimeSpan.FromMilliseconds(200) };
    private readonly Dictionary<TextBlock,(TimerSession Session,bool Continuous)> running=[];
    private readonly Dictionary<TimerKind,(TextBlock Today,TextBlock All)> totals=[];
    private readonly TimerHistoryView history=new();
    private FocusReminderView? reminder;
    private long lastSecond=-1;
    private DateOnly lastDay;
    private LockHistory? lastLocks;
    private readonly List<Button> actions=[];
    private readonly TextBlock error=Text("",13,"Red");
    private bool pending;
    private int page;
    internal TimerReport? Report { get; private set; }
    internal TodoListView Todo => todo;

    internal TimerView(ActivityTracker tracker, Func<bool> confirmClearArchive)
    {
        this.tracker=tracker;
        todo=new(tracker,confirmClearArchive);
        Children.Add(Text("Loading tasks…",14,"Dim"));
        pulse.Tick+=(_,_)=>{if(IsVisible)UpdateClocks();};
        Loaded+=async (_,_)=>{pulse.Start();await Load(0);};
        Unloaded+=(_,_)=>pulse.Stop();
    }

    private async Task Load(int index, TimerAction? action=null,
        Func<ActivityStore,long?,Moment,TimerReport>? edit=null)
    {
        if(pending)return;
        pending=true;
        if(categoryPanel!=null)categoryPanel.IsEnabled=false;
        foreach(var button in actions) button.IsEnabled=false;
        try
        {
            var when=tracker.Now;
            long? expected=Report?.Active?.Id;
            var snapshot=await tracker.Read(db=>edit!=null?edit(db,expected,when):
                action.HasValue?db.Switch(action.Value,expected,when):db.Timers(index));
            page=index;
            Report=snapshot;
            Render(snapshot);
        }
        catch(ArgumentException ex) when(edit!=null)
        {
            categoryError.Text=ex.Message;
            categoryError.Visibility=Visibility.Visible;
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
            if(categoryPanel!=null)categoryPanel.IsEnabled=true;
            foreach(var button in actions) button.IsEnabled=true;
        }
    }

    private void UpdateClocks()
    {
        todo.UpdateCountdown();
        if(Report==null)return;
        var now=tracker.Now;
        var today=DateOnly.FromDateTime(now.Local.Date);
        long second=(Report.Active?.Elapsed(now)??0)/1000;
        if(lastDay==today && second==lastSecond && lastLocks==tracker.LockTimes)return;
        lastDay=today;
        lastSecond=second;
        lastLocks=tracker.LockTimes;
        reminder?.Update(Report.Active is {Kind:TimerKind.Focus} active ? active.ContinuousElapsed(now) : null);
        foreach(var (label,(session,continuous)) in running)
        {
            string value=Time(continuous?session.ContinuousElapsed(now):session.Elapsed(now));
            if(label.Text!=value) label.Text=value;
        }
        var snapshot=Report.HistoryAt(now);
        foreach(var (kind,labels) in totals)
        {
            labels.Today.Text=Time(snapshot.On(today)[kind]);
            labels.All.Text=Time(snapshot.AllTime[kind]);
        }
        var categories=Report.CategoriesAt(now);
        var selected=categories.First(c=>c.Category.Id==Report.SelectedCategoryId).History;
        topicToday.Text=Time(selected.On(today).FocusMs);
        topicTotal.Text=Time(selected.AllTime.FocusMs);
        history.Update(snapshot,today,lastLocks,categories);
    }

    internal static string Time(long milliseconds)
    {
        long seconds=milliseconds/1000;
        return $"{seconds/3600:D2}:{seconds/60%60:D2}:{seconds%60:D2}";
    }

    private TextBlock Digits(TimerSession? session,double size,string color,bool continuous=false)
    {
        var ms=continuous?session?.ContinuousElapsed(tracker.Now):session?.Elapsed(tracker.Now);
        var clock=Text(Time(ms??0),size,color,true);
        clock.FontFamily=new("Cascadia Mono, Consolas");
        clock.TextWrapping=TextWrapping.NoWrap;
        if(session is {Stop:null}) running.Add(clock,(session,continuous));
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
        var time=Center(Digits(active?session:null,42,active?accent:"Ink",true)).Space(t:4);
        time.Name=kind+"Clock";
        var note=Center(Text(session==null?(focus?"Start when you begin working":"Starts when you stop Focus"):
            active?CategoryName(session.CategoryId)+" since "+TimeOf(session.Start.Local):"Last session ended at "+TimeOf(session.Stop!.Value),13,"Dim")).Space(b:10);
        note.TextWrapping=TextWrapping.NoWrap;
        note.TextTrimming=TextTrimming.CharacterEllipsis;
        note.ToolTip=note.Text;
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
        var today=Digits(null,17,accent);
        today.Name=kind+"Today";
        var all=Digits(null,17,"Ink");
        all.Name=kind+"AllTime";
        totals[kind]=(today,all);
        var summary=Columns(12,
            Center(Stack(Center(Text("Today",12,"Dim")),today.Space(t:2))),
            Center(Stack(Center(Text("All time",12,"Dim")),all.Space(t:2))));
        var divider=new Border { Width=1,Background=Brush("Line"),HorizontalAlignment=HorizontalAlignment.Center };
        Grid.SetColumn(divider,1);
        summary.Children.Add(divider);
        var card=Surface(Stack(heading,time,note,button,summary.Space(t:10)),15);
        if(active) card.BorderBrush=Brush(focus?"#A38E89FF":"#9951D8B4");
        return card;
    }

    private static Grid LogColumns(FrameworkElement kind,FrameworkElement category,FrameworkElement start,FrameworkElement stop,FrameworkElement duration)
    {
        var grid=Columns(10,kind,category,start,stop,duration);
        grid.ColumnDefinitions[0].Width=new GridLength(76);
        grid.ColumnDefinitions[2].Width=new GridLength(1.6,GridUnitType.Star);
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
        totals.Clear();
        lastDay=default;
        Children.Add(todo.Space(b:14));
        categoryPanel=BuildPicker(report);
        Children.Add(categoryPanel.Space(b:10));
        Children.Add(Columns(18,Card(TimerKind.Focus,report.Focus),Card(TimerKind.Break,report.Break)));
        reminder??=new(tracker,report.Reminder);
        Children.Add(reminder.Space(t:10));
        Children.Add(history.TodayPanel.Space(t:8,b:10));
        Children.Add(history.Panel.Space(b:16));
        var back=Btn("Newer",()=>_=Load(page-1));
        var next=Btn("Older",()=>_=Load(page+1));
        back.IsEnabled=page>0;
        next.IsEnabled=report.More;
        var pager=Row(back,Text((page+1).ToString(),13,"Dim",true).Space(l:12,r:12),next);
        if(page==0 && !report.More)pager.Visibility=Visibility.Collapsed;
        var log=Stack(Pair(H("Session log"),pager).Space(b:16),
            LogColumns(Label("Timer"),Label("Category"),Label("Start"),Label("Stop"),Label("Duration")));
        if(report.Rows.Length==0)
            log.Children.Add(Stack(Line(),Center(Text("Your first session will appear here when you start a timer.",14,"Dim")).Space(t:26,b:18)));
        foreach(var entry in report.Rows)
        {
            var accent=entry.Kind==TimerKind.Focus?"Accent":"Green";
            log.Children.Add(Line());
            log.Children.Add(LogColumns(Tag(entry.Kind.ToString(),accent),
                CategoryBreakdown.Caption(entry.CategoryId,CategoryName(entry.CategoryId)),
                Stamp(entry.Start.Local),
                entry.Stop.HasValue?Stamp(entry.Stop.Value):Text("Running",14,accent,true),
                Digits(entry,16,entry.Stop.HasValue?"Ink":accent)).Space(t:10,b:10));
        }
        Children.Add(Surface(log));
        UpdateClocks();
    }
}
