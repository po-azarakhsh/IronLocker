using System.Windows.Controls;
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

    private FrameworkElement Schedule()
    {
        HeaderAction.Content=ProfilePicker();
        var heading=Pair(H("Weekly focus hours"),Btn("+ Add schedule",()=>StartDialog(Selected,
            new(Guid.NewGuid(),Selected.Id,79,540,780,new())),true));
        var week=Stack(heading.Space(b:16));
        var cells=Enumerable.Range(0,7).Select(d=>{
            var today=(int)DateTime.Today.DayOfWeek==d;
            var column=Stack(Center(Text(Day(d),13,today?"Accent":"Dim",true)).Space(b:9));
            foreach(var rule in state.Schedules.Where(r=>(r.Days & (1<<d))!=0).OrderBy(r=>r.Start))
            {
                var block=Surface(Center(Stack(Text(FormatMinute(rule.Start),13,"Accent",true),
                    Text(FormatMinute(rule.End),13,"Dim"))),7,"Selected",9).Space(b:6);
                block.ToolTip=Profile(rule.ProfileId).Name;
                column.Children.Add(block);
            }
            if(column.Children.Count==1) column.Children.Add(Center(Text("–",16,"Muted")));
            return Surface(column,9,"Input",11);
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
        if (state.Schedules.Count==0)week.Children.Add(Text("Choose a profile above, then add its first recurring time block.",13,"Dim"));
        var amount=Field("20",4);
        var add=Btn("Add daily cap",()=>{
            if(int.TryParse(LockDuration.NormalizeDigits(amount.Text),out int n)) _=Send(new(Op.SaveBudget,Budget:new(Guid.NewGuid(),Selected.Id,n)));
            else Toast("Enter a number of minutes.");
        });
        var budgets=Stack(H("Daily usage limits"),Text("Time in the foreground counts while IronLock is in the tray. At the limit, the profile locks until midnight.",13,"Dim").Space(t:7,b:17),
            Label(Selected.Name+"  ·  Minutes per day"),Pair(amount.Space(r:10),add).Space(b:13));
        foreach(var b in state.Budgets)
        {
            budgets.Children.Add(Line());
            times[b.Id]=Text(Clock(b.Minutes*60-b.Used)+" left",14,"Amber",true);
            budgets.Children.Add(Pair(Stack(Text(Profile(b.ProfileId).Name,14,"Ink",true),Text(b.Minutes+" minutes daily",13,"Dim")),
                Row(times[b.Id],Link("Remove",()=>_=Send(new(Op.RemoveBudget,b.Id))).Space(l:10))).Space(t:10,b:8));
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
        var theme=Toggle("Light Glass",App.Light);
        theme.Click+=(_,_)=>{App.Theme(theme.IsChecked==true,!test);Draw();};
        return Stack(Surface(Stack(H("Appearance").Space(b:15),theme)),
            Surface(Stack(H("Protection").Space(b:13),Text(client.Local?
            "Simulation runs in memory. Closing the tray clears it. Apps, tabs, policies and hosts stay untouched.":
            "The Windows service manages timers, browser policies, hosts entries and matching apps. Website changes can affect every user on this PC.",
            14,"Dim"),Text("Keep the tray running for tab checks and daily usage tracking. Browser support and policy refresh times vary. Save work before starting a lock.",14,"Dim").Space(t:12),
            Text("Heavy locks can only be extended or tightened. Frozen locks have a 24-hour limit and no passes. An administrator can uninstall IronLock to restore access.",14,"Dim").Space(t:12))).Space(t:17),
            Surface(Stack(H("Local data").Space(b:10),Text("Timer logs and daily totals by application and website stay in your Windows account. Usage stores domains only. You can pause recording or clear totals from Usage. The lock service receives only matching profile IDs for daily limits.",14,"Dim"),
                Text($"IronLock   ·   Windows x64   ·   {typeof(App).Assembly.GetName().Version?.ToString(3)}",13,"Accent",true).Space(t:18))).Space(t:17));
    }
}
