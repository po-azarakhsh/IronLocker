using System.Windows.Controls;
using System.Windows.Shapes;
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
        var days=Enumerable.Range(-6,7).Select(i=>DateOnly.FromDateTime(DateTime.Today.AddDays(i))).ToArray();
        var stats=days.Select(d=>state.Stats.GetValueOrDefault(d)??new()).ToArray();
        var values=Columns(12,Metric("\uE916","Focus time",Text(ShortTime(stats.Sum(x=>x.Seconds)),22,"Ink",true),"Accent"),
            Metric("\uEA18","Blocked attempts",Text(stats.Sum(x=>x.Attempts).ToString(),22,"Ink",true),"Green"),
            Metric("\uE945","Current streak",Text(dashboard.Streak,22,"Ink",true),"Amber"));
        Rectangle Bar(int n,int max,string color)
        {
            var bar=new Rectangle {Width=15,Height=Math.Max(3,120.0*n/Math.Max(1,max)),RadiusX=4,RadiusY=4,
                Fill=Brush(n==0?"Line":color),VerticalAlignment=VerticalAlignment.Bottom};
            return bar;
        }
        var chart=Stack(Pair(H("Last seven days"),Row(Tag("Focus time").Space(r:8),Tag("Attempts","Green"))).Space(b:22));
        chart.Children.Add(Columns(6,stats.Select((s,i)=>{
            var bars=Center(Row(Bar(s.Seconds,stats.Max(x=>x.Seconds),"Primary").Space(r:5),Bar(s.Attempts,stats.Max(x=>x.Attempts),"Green")));
            bars.Height=124;
            return Stack(Center(Text($"{ShortTime(s.Seconds)} · {s.Attempts}",12,"Dim")),bars,Line().Space(t:5,b:6),
                Center(Text(Day((int)days[i].DayOfWeek),13,"Dim",true)));
        }).ToArray()));
        var history=Stack(H("Session history"),Text($"{stats.Sum(x=>x.Passes)} passes this week   ·   {ShortTime(stats.Sum(x=>x.PassSeconds))} used   ·   {ShortTime(stats.Sum(x=>x.Saved))} unused",13,"Dim").Space(t:7,b:16));
        if (state.History.Count==0) history.Children.Add(Text("Completed locks and allowance notes will appear here.",14,"Dim"));
        foreach(var log in state.History)
            history.Children.Add(Stack(Line(),Pair(Text(log.Description),Text(log.When.ToString("MMM d   HH:mm",System.Globalization.CultureInfo.InvariantCulture),12,"Dim").Space(l:15)).Space(t:11,b:11)));
        return Stack(values.Space(b:16),Surface(chart).Space(b:16),Surface(history));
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
