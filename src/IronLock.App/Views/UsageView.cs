using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using static IronLock.App.Ui;

namespace IronLock.App;

internal sealed class UsageView : StackPanel
{
    private readonly ActivityTracker tracker;
    private readonly ComboBox range=Choice(["Today","Yesterday","Last 7 days","Last 30 days","All time"]);
    private readonly TextBox filter=Field("",253);
    private readonly Button recording=Btn("Pause");
    private readonly Button clear;
    private readonly ContentControl list=new(){ HorizontalContentAlignment=HorizontalAlignment.Stretch };
    private readonly DispatcherTimer pulse=new(){ Interval=TimeSpan.FromSeconds(2) };
    private readonly TextBlock status=Text("Loading…",13,"Dim",true);
    private readonly TextBlock error=Text("",13,"Red");
    private const int PageSize=10;
    private int appsPage,sitesPage;
    private bool busy;
    private Action<ActivityStore>? queuedEdit;
    private int revision;
    internal UsageReport? Report { get; private set; }

    public UsageView(ActivityTracker tracker,Func<bool> confirm)
    {
        this.tracker=tracker;
        clear=Link("Clear usage",()=>{if(confirm())_=Refresh(db=>db.ClearUsage());});
        range.Width=158;
        range.SelectionChanged+=(_,_)=>{appsPage=sitesPage=0;revision++;_=Refresh();};
        filter.TextChanged+=(_,_)=>{appsPage=sitesPage=0;Render();};
        var search=new Grid();
        search.Children.Add(filter);
        var placeholder=Text("Find an app or domain",13,"Muted").Space(l:14);
        placeholder.IsHitTestVisible=false;
        search.Children.Add(placeholder);
        filter.TextChanged+=(_,_)=>placeholder.Visibility=filter.Text.Length==0?Visibility.Visible:Visibility.Hidden;
        recording.IsEnabled=clear.IsEnabled=false;
        recording.Click+=(_,_)=>{if(Report is {} current) _=Refresh(db=>db.SetEnabled(!current.Enabled));};
        Children.Add(Pair(search.Space(r:10),Row(range.Space(r:14),status.Space(r:10),recording)).Space(b:11));
        error.Visibility=Visibility.Collapsed;
        Children.Add(error.Space(b:10));
        Children.Add(list);
        Children.Add(Pair(Text("Browsing time is included in app time. Only app names and domains are saved locally, including accessible private tabs.",
            11.5,"Dim"),clear.Space(l:12)).Space(2,10,0,0));
        pulse.Tick+=async (_,_)=>{if(IsVisible)await Refresh();};
        Loaded+=async (_,_)=>{pulse.Start();await Refresh();};
        Unloaded+=(_,_)=>pulse.Stop();
    }

    private async Task Refresh(Action<ActivityStore>? edit=null)
    {
        if(edit!=null) recording.IsEnabled=clear.IsEnabled=false;
        if(busy)
        {
            if(edit!=null) queuedEdit=edit;
            return;
        }
        busy=true;
        int token=revision;
        try
        {
            var today=DateOnly.FromDateTime(DateTime.Today);
            var (first,last)=range.SelectedIndex switch
            {
                1=>(today.AddDays(-1),today.AddDays(-1)),
                2=>(today.AddDays(-6),today),
                3=>(today.AddDays(-29),today),
                4=>(DateOnly.MinValue,DateOnly.MaxValue),
                _=>(today,today)
            };
            var snapshot=await tracker.Read(db=>{edit?.Invoke(db);return db.Usage(first,last);});
            if(token!=revision)return;
            bool redraw=Report==null || !Report.Apps.SequenceEqual(snapshot.Apps) ||
                !Report.Sites.SequenceEqual(snapshot.Sites) || Report.Enabled!=snapshot.Enabled;
            Report=snapshot;
            recording.Content=snapshot.Enabled?"Pause":"Resume";
            status.Text=snapshot.Enabled?"●  Recording":"Paused";
            status.Foreground=Brush(snapshot.Enabled?"Green":"Amber");
            if(tracker.SampleError) ShowError();
            else error.Visibility=Visibility.Collapsed;
            if(redraw)Render();
        }
        catch(Exception) { ShowError(); }
        finally
        {
            busy=false;
            recording.IsEnabled=clear.IsEnabled=Report!=null;
            if(queuedEdit!=null || token!=revision)
            {
                var next=queuedEdit;
                queuedEdit=null;
                _=Refresh(next);
            }
        }
    }

    private void ShowError()
    {
        status.Text="Unavailable";
        status.Foreground=Brush("Amber");
        error.Text="Usage recording is unavailable. Lock enforcement continues independently.";
        error.Visibility=Visibility.Visible;
    }

    private static string Display(UsageRow row)=>row.Kind==UsageKind.Application ?
        ForegroundTarget.AppName(row.Name):row.Name;
    private static string Duration(long ms)=>ms is >0 and <1000?"<1s":TimerView.Time(ms);
    private static Border Badge(UsageRow row,int index)
    {
        string title=Display(row);
        string? preset=row.Name switch
        {
            "telegram.exe" or "web.telegram.org"=>"Telegram",
            "x.com" or "twitter.com"=>"X / Twitter",
            "youtube.com"=>"YouTube Shorts",
            "whatsapp.exe" or "whatsapp.root.exe" or "whatsappnative.exe" or "web.whatsapp.com"=>"WhatsApp",
            "instagram.com"=>"Instagram",
            "facebook.exe" or "facebook.com" or "fb.com"=>"Facebook",
            "tiktok.exe" or "tiktok.com"=>"TikTok",
            "reddit.exe" or "reddit.com"=>"Reddit",
            "snapchat.exe" or "snapchat.com"=>"Snapchat",
            "linkedin.exe" or "linkedin.com"=>"LinkedIn",
            "amazon.exe" or "amazon.com" or "ebay.com" or "walmart.com" or "aliexpress.com"=>"Shopping",
            _=>null
        };
        if(preset!=null)return Logo(preset);
        string accent=index%3==0?"Accent":index%3==1?"Green":"Amber";
        var icon=Surface(Center(Text(title.Length>0?
            System.Globalization.StringInfo.GetNextTextElement(title).ToUpperInvariant():"?",13.5,accent,true)),0,"Hover",8);
        icon.Width=icon.Height=28;
        return icon;
    }

    private void Render()
    {
        if(Report==null)return;
        list.Content=Columns(14,Group(true,Report.Apps),Group(false,Report.Sites));
    }

    private Border Group(bool apps,UsageRow[] source)
    {
        string color=apps?"Accent":"Green";
        var heading=Row(Glyph(apps?"\uECAA":"\uE774",16,color).Space(r:8),H(apps?"Apps":"Websites"));
        var section=Stack(Pair(heading,Tag(source.Length.ToString(),color)),
            Text(Duration(source.Sum(x=>x.Milliseconds)),21,"Ink",true).Space(t:7,b:2),
            Text(apps?"Total foreground time":"Time on identifiable domains",12,"Dim").Space(b:10));
        string query=filter.Text.Trim();
        var rows=source.Where(x=>x.Name.Contains(query,StringComparison.OrdinalIgnoreCase) ||
            Display(x).Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();
        int maxPage=Math.Max(0,(rows.Length-1)/PageSize);
        int page=Math.Min(maxPage,apps?appsPage:sitesPage);
        if(rows.Length==0)
        {
            section.Children.Add(Line());
            section.Children.Add(Text(query.Length>0?"No matches.":apps?
                "Open an app to start seeing foreground time here.":
                "Visit a site in Chrome, Edge, Firefox or another supported browser. The address bar must be accessible.",14,"Dim").Space(t:18,b:18));
        }
        foreach(var row in rows.Skip(page*PageSize).Take(PageSize))
        {
            section.Children.Add(Line());
            var name=Text(Display(row),13,"Ink",true);
            name.TextWrapping=TextWrapping.NoWrap;
            name.TextTrimming=TextTrimming.CharacterEllipsis;
            name.ToolTip=row.Name;
            var rail=new Grid{Height=3.5,Background=Brush("Line")};
            double share=(double)row.Milliseconds/source[0].Milliseconds;
            rail.ColumnDefinitions.Add(new(){Width=new(share,GridUnitType.Star)});
            rail.ColumnDefinitions.Add(new(){Width=new(Math.Max(0,1-share),GridUnitType.Star)});
            rail.Children.Add(new Border { Background=Brush(apps?"Primary":"Green"),CornerRadius=new(2) });
            var line=new DockPanel();
            line.Children.Add(Badge(row,row.Name[0]).Space(r:10));
            line.Children.Add(Stack(Pair(name,Text(Duration(row.Milliseconds),12,"Dim",true).Space(l:5)),rail.Space(t:5)));
            section.Children.Add(line.Space(t:7,b:7));
        }
        if(maxPage>0)
        {
            void Go(int target) { if(apps)appsPage=target;else sitesPage=target;Render(); }
            var back=Btn("Previous",()=>Go(page-1));
            var next=Btn("Next",()=>Go(page+1));
            back.IsEnabled=page>0;next.IsEnabled=page<maxPage;
            section.Children.Add(Center(Row(back,Text($"{page+1} / {maxPage+1}",13,"Dim").Space(l:12,r:12),next)).Space(t:8));
        }
        return Surface(section);
    }
}
