using System.Globalization;
using System.Windows.Controls;
using System.Windows.Media;
using static IronLock.App.Ui;
using static IronLock.App.TimerView;

namespace IronLock.App;

internal sealed class TimerHistoryView
{
    private static readonly CultureInfo English=CultureInfo.InvariantCulture;
    private readonly TextBlock dates=Text("",13,"Ink",true);
    private readonly TextBlock focus=Text("",15,"Ink",true);
    private readonly TextBlock pause=Text("",15,"Ink",true);
    private readonly TextBlock total=Text("",15,"Ink",true);
    private readonly TextBlock dayFocus=Text("",15,"Accent",true);
    private readonly TextBlock dayLock=Text("",15,"Ink",true);
    private readonly TextBlock dayRate=Text("",19,"Amber",true);
    private readonly TextBlock matched=Text("",15,"Ink",true);
    private readonly TextBlock periodLabel=Text("",12,"Dim");
    private readonly TextBlock rate=Text("",16,"Amber",true);
    private readonly ContentControl body=new() { HorizontalContentAlignment=HorizontalAlignment.Stretch };
    private readonly Button older,newer,chart,table;
    private TimerHistory history=TimerHistory.Empty;
    private CategoryHistory[] categories=[];
    private readonly CategoryBreakdown breakdown=new();
    private LockHistory? lockTimes;
    private DateOnly today,end;
    private int length=7;
    private bool showTable;
    private Action<TimerPeriod>? updateBody;
    public Border Panel { get; }
    public Border TodayPanel { get; }

    public TimerHistoryView()
    {
        older=Arrow("EarlierDays","Previous period","\uE76B",()=>Move(-length));
        newer=Arrow("LaterDays","Next period","\uE76C",()=>Move(length));
        var period=Choice(["7 days","30 days"]);
        period.Name="HistoryLength";
        period.Width=111;
        period.SelectionChanged+=(_,_)=>{
            length=period.SelectedIndex==0?7:30;
            end=today;
            Refresh(true);
        };
        chart=Mode("Chart",false);
        table=Mode("Table",true);
        var modes=Surface(Row(chart,table),3,"Input",11);
        var controls=Row(older,dates.Space(11,0,11),newer,period.Space(l:12));
        focus.Name="PeriodFocusTime";
        dayLock.Name="TodayLockTime";
        dayRate.Name="ProductivityRate";
        dayFocus.Name="TodayFocusTime";
        rate.Name="PeriodRate";
        matched.Name="MatchedDays";
        static StackPanel Field(string title,TextBlock text)
        {
            text.FontFamily=new("Cascadia Mono, Consolas");
            text.VerticalAlignment=VerticalAlignment.Center;
            var label=Text(title,13,"Dim");
            label.VerticalAlignment=VerticalAlignment.Center;
            return Row(label.Space(r:8),text);
        }
        var current=Row(Glyph("\uE916",16,"Accent").Space(r:9),Text("Today",15,"Ink",true).Space(r:24),
            Field("Focus",dayFocus).Space(r:24),Field("Lock time",dayLock));
        current.VerticalAlignment=VerticalAlignment.Center;
        TodayPanel=Surface(Pair(current,Field("Productivity rate",dayRate)),12,"Card",14);
        TodayPanel.Padding=new(18,10,18,10);
        var heading=Row(new Border {Width=9,Height=9,Background=Brush("Amber"),CornerRadius=new(3)}.Space(r:6),periodLabel);
        rate.FontFamily=new("Cascadia Mono, Consolas");
        var summary=Columns(8,Statistic("Focus",focus,"Accent"),Statistic("Break",pause,"Green"),
            Statistic("Timer total",total),Statistic("Days in rate",matched),Stack(heading,rate.Space(t:3)));
        var title=Row(H("History").Space(r:16),modes);
        Panel=Surface(Stack(Pair(title,controls),summary.Space(t:10,b:12),body,
            Line().Space(t:14,b:14),breakdown),19);
        Panel.Padding=new(19,14,19,14);
    }

    private static Button Arrow(string name,string hint,string glyph,Action move)
    {
        var b=Btn("",move);
        b.Name=name;
        b.Content=Glyph(glyph,12);
        b.ToolTip=hint;
        b.Padding=new(10);
        System.Windows.Automation.AutomationProperties.SetName(b,hint);
        return b;
    }

    private Button Mode(string label,bool asTable)
    {
        var button=Btn(label,()=>{
            if(showTable==asTable)return;
            showTable=asTable;
            Refresh(true);
        });
        button.Name="History"+label;
        button.Padding=new(13,5,13,5);
        return button;
    }

    private static StackPanel Statistic(string label,TextBlock value,string? color=null)
    {
        var heading=Row();
        if(color!=null)heading.Children.Add(new Border
            {Width=9,Height=9,Background=Brush(color),CornerRadius=new(3)}.Space(r:6));
        heading.Children.Add(Text(label,12,"Dim"));
        value.FontFamily=new("Cascadia Mono, Consolas");
        return Stack(heading,value.Space(t:3));
    }

    public void Update(TimerHistory data,DateOnly date,LockHistory? locks,CategoryHistory[] topics)
    {
        bool rollover=today!=date || !categories.Select(x=>x.Category).SequenceEqual(topics.Select(x=>x.Category));
        if(end==today || end>date)end=date;
        history=data;
        categories=topics;
        lockTimes=locks;
        today=date;
        var current=history.Day(today,locks);
        dayFocus.Text=Time(current.Time.FocusMs);
        dayLock.Text=ProductivityLine.LockTime(current.LockMs);
        dayRate.Text=ProductivityLine.Percent(current.ProductivityRate);
        TodayPanel.ToolTip=CategoryBreakdown.Details(current,categories)+"\nTaking a break keeps all locks in effect.";
        Refresh(rollover);
    }

    private void Move(int days)
    {
        end=end.AddDays(days);
        if(end>today)end=today;
        Refresh(true);
    }

    private void Refresh(bool rebuild)
    {
        var period=history.Ending(end,length,lockTimes);
        var start=period.Days[0].Date;
        if(rebuild || updateBody==null)
        {
            dates.Text=start.ToString(start.Year==end.Year?"MMM d":"MMM d, yyyy",English)
                +" – "+end.ToString("MMM d, yyyy",English);
            foreach(var button in new[]{chart,table})
            {
                bool selected=(button==table)==showTable;
                button.Background=selected?Brush("Selected"):Brushes.Transparent;
                button.Foreground=Brush(selected?"Accent":"Dim");
                button.BorderBrush=Brushes.Transparent;
            }
            updateBody=showTable?BuildTable(period):BuildChart(period);
        }
        older.IsEnabled=period.HasOlder;
        newer.IsEnabled=end<today;
        focus.Text=Time(period.Total.FocusMs);
        pause.Text=Time(period.Total.BreakMs);
        total.Text=Time(period.Total.TotalMs);
        periodLabel.Text=$"{length}-day rate";
        matched.Text=period.LockMs==null?"—":$"{period.MatchedDays} of {length}";
        rate.Text=ProductivityLine.Percent(period.ProductivityRate);
        matched.ToolTip=rate.ToolTip=periodLabel.ToolTip=ProductivityLine.Summary(period);
        updateBody(period);
        breakdown.Update(categories,period);
    }

    private Action<TimerPeriod> BuildTable(TimerPeriod period)
    {
        static Grid RowOf(TextBlock date,params TextBlock[] values)
        {
            foreach(var value in values)value.HorizontalAlignment=HorizontalAlignment.Right;
            var row=Columns(8,[date,..values]);
            row.ColumnDefinitions[0].Width=new GridLength(1.24,GridUnitType.Star);
            return row;
        }
        var rows=Stack(RowOf(Label("Day"),Label("Focus"),Label("Break"),Label("Timer total"),
            Label("Lock time"),Label("Rate")));
        var labels=new List<(TextBlock Focus,TextBlock Break,TextBlock Total,TextBlock Lock,TextBlock Rate)>();
        foreach(var day in period.Days.Reverse())
        {
            var date=Text(day.Date.ToString("ddd, MMM d",English),14,day.Date==today?"Accent":"Ink",true);
            date.ToolTip=day.Date.ToString("D",English);
            var f=Text("",14,"Accent",true);
            var b=Text("",14,"Green",true);
            var sum=Text("",14,"Ink",true);
            var time=Text("",14,"Ink",true);
            var percent=Text("",14,"Amber",true);
            labels.Add((f,b,sum,time,percent));
            rows.Children.Add(Line());
            rows.Children.Add(RowOf(date,f,b,sum,time,percent).Space(t:9,b:9));
        }
        body.Content=rows;
        return current=>{
            for(int i=0;i<labels.Count;i++)
            {
                var day=current.Days[^(i+1)];
                labels[i].Focus.Text=Time(day.Time.FocusMs);
                labels[i].Break.Text=Time(day.Time.BreakMs);
                labels[i].Total.Text=Time(day.Time.TotalMs);
                labels[i].Lock.Text=ProductivityLine.LockTime(day.LockMs);
                labels[i].Rate.Text=ProductivityLine.Percent(day.ProductivityRate);
                labels[i].Focus.ToolTip=labels[i].Break.ToolTip=labels[i].Rate.ToolTip=CategoryBreakdown.Details(day,categories);
            }
        };
    }

    private const int PlotHeight=138;
    private static long Step(long peak)
    {
        // Three equal intervals with labels in whole seconds, minutes or hours.
        foreach(long seconds in new[]{10,20,30,60,120,300,600,900,1200,1800,3600,7200,10800,14400,21600,28800})
            if(peak<=seconds*3000)return seconds*1000;
        return (long)Math.Ceiling(peak/10800000d)*3600000;
    }
    private static string Axis(long ms) => ms==0?"0":ms%3600000==0?$"{ms/3600000}h":
        ms%60000==0?$"{ms/60000}m":$"{ms/1000}s";

    private Action<TimerPeriod> BuildChart(TimerPeriod period)
    {
        var plot=new Grid { Height=PlotHeight+34 };
        var axis=new TextBlock[4];
        for(int i=0;i<axis.Length;i++)
        {
            double y=8+PlotHeight*(3-i)/3d;
            var tick=Text("",11,"Dim");
            tick.VerticalAlignment=VerticalAlignment.Top;
            axis[i]=tick;
            plot.Children.Add(tick.Space(t:y-8));
            var line=Line();
            line.VerticalAlignment=VerticalAlignment.Top;
            plot.Children.Add(line.Space(l:38,t:y,r:47));
        }
        var groups=new Grid().Space(l:38,t:8,r:47);
        plot.Children.Add(groups);
        var trend=new ProductivityLine { Height=PlotHeight,VerticalAlignment=VerticalAlignment.Top };
        plot.Children.Add(trend.Space(l:38,t:8,r:47));
        var scale=new TextBlock[3];
        for(int i=0;i<scale.Length;i++)
        {
            var tick=Text("",11,"Amber");
            tick.HorizontalAlignment=HorizontalAlignment.Right;
            tick.VerticalAlignment=VerticalAlignment.Top;
            scale[i]=tick;
            plot.Children.Add(tick.Space(t:PlotHeight*(2-i)/2d));
        }
        var bars=new List<(CategoryBreakdown.FocusBar Focus,Border Break,StackPanel Group)>();
        bool dense=length>7;
        for(int i=0;i<length;i++)
        {
            var date=period.Days[i].Date;
            var f=new CategoryBreakdown.FocusBar { VerticalAlignment=VerticalAlignment.Bottom };
            var b=new Border { Background=Brush("Green"), CornerRadius=new(3,3,0,0),VerticalAlignment=VerticalAlignment.Bottom };
            var pair=Columns(dense?1:4,f,b);
            pair.Height=PlotHeight;
            pair.MaxWidth=dense?16:37;
            var label=dense ? (i==0 || i==length-1 || i%5==0 ? date.Day.ToString(English) : "")
                : date==today?"Today":date.ToString("ddd",English);
            var caption=Text(label,12,date==today?"Accent":"Dim",date==today);
            caption.TextWrapping=TextWrapping.NoWrap;
            var column=Stack(pair,Center(caption).Space(t:7));
            column.Background=Brushes.Transparent;
            ToolTipService.SetInitialShowDelay(column,100);
            groups.ColumnDefinitions.Add(new());
            Grid.SetColumn(column,i);
            groups.Children.Add(column);
            bars.Add((f,b,column));
        }
        var empty=Center(Text("No time recorded in this period.",14,"Dim"));
        plot.Children.Add(empty);
        body.Content=plot;
        TimerPeriod? previous=null;
        long previousStep=0;
        return current=>{
            var peak=current.Days.Max(d=>Math.Max(d.Time.FocusMs,d.Time.BreakMs));
            long step=Step(peak);
            if(step!=previousStep)
                for(int i=0;i<axis.Length;i++) axis[i].Text=Axis(i*step);
            trend.Update(current);
            for(int i=0;i<scale.Length;i++)
                scale[i].Text=current.MatchedDays>0?ProductivityLine.Percent(trend.Ceiling*i/2):"";
            empty.Visibility=peak==0 && !(current.LockMs>0)?Visibility.Visible:Visibility.Collapsed;
            double Height(long ms)=>ms==0?0:Math.Max(2,ms*PlotHeight/(3d*step));
            for(int i=0;i<bars.Count;i++)
            {
                var day=current.Days[i];
                if(previousStep==step && previous?.Days[i]==day)continue;
                var (f,b,group)=bars[i];
                f.Height=Height(day.Time.FocusMs);
                b.Height=Height(day.Time.BreakMs);
                f.Set(categories,day);
                var tip=CategoryBreakdown.Details(day,categories);
                group.ToolTip=tip;
                System.Windows.Automation.AutomationProperties.SetName(group,tip);
            }
            previousStep=step;
            previous=current;
        };
    }
}
