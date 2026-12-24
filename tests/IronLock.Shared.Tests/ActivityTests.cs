using IronLock.Tracking;

namespace IronLock.Shared.Tests;

public sealed class ActivityTests
{
    private static readonly DateTimeOffset Origin=new(2026,12,23,10,0,0,TimeSpan.FromHours(3.5));
    private static readonly DateOnly Day=DateOnly.FromDateTime(Origin.Date);
    private static Moment At(long ms)=>new(Origin.AddMilliseconds(ms),5000+ms,"boot-1");

    [Fact]
    public void ClearingIgnoresAnInFlightSampleFromBeforeTheClear()
    {
        using var db=new ActivityStore(":memory:");
        int generation=db.Generation;
        db.ClearUsage();
        db.Observe(At(0),new("chrome.exe","example.com"),generation);
        db.Observe(At(1000),new("Codex.exe",null),db.Generation);
        db.Observe(At(2000),null,db.Generation);
        var result=db.Usage(Day,Day);
        Assert.Empty(result.Sites);
        Assert.Equal("codex.exe",Assert.Single(result.Apps).Name);
    }

    [Fact]
    public void FocusAndBreakSwitchAtOneInstant()
    {
        using var store=new ActivityStore(":memory:");
        var first=store.Switch(TimerAction.StartFocus,null,At(0));
        Assert.Equal(2700000,first.Focus!.Elapsed(At(2700000)));
        var pause=store.Switch(TimerAction.StopFocus,first.Active!.Id,At(2700000));
        Assert.Equal(TimerKind.Break,pause.Active!.Kind);
        Assert.Equal(pause.Focus!.Stop,pause.Break!.Start.Local);
        Assert.Equal(2700000,pause.Focus.DurationMs);
        var resume=store.Switch(TimerAction.StartFocus,pause.Break.Id,At(3000000));
        Assert.Equal(TimerKind.Focus,resume.Active!.Kind);
        Assert.Equal(resume.Break!.Stop,resume.Focus!.Start.Local);
        Assert.Equal(300000,resume.Break.DurationMs);
        Assert.Equal(3,resume.Rows.Length);
        Assert.Single(resume.Rows,s=>s.Stop==null);
        var manual=store.Switch(TimerAction.StartBreak,resume.Active.Id,At(3010000));
        var idle=store.Switch(TimerAction.StopBreak,manual.Active!.Id,At(3020000));
        Assert.Null(idle.Active);
        Assert.Equal(4,idle.Rows.Length);
        Assert.Equal(3020000,idle.Rows.Sum(x=>x.DurationMs));
    }

    [Fact]
    public void RejectsStaleAndDuplicateClicksWithoutEditingHistory()
    {
        using var store=new ActivityStore(":memory:");
        var active=store.Switch(TimerAction.StartFocus,null,At(0)).Active!;
        Assert.Throws<InvalidOperationException>(()=>store.Switch(TimerAction.StartFocus,null,At(100)));
        Assert.Throws<InvalidOperationException>(()=>store.Switch(TimerAction.StopBreak,active.Id,At(200)));
        Assert.Equal(active,Assert.Single(store.Timers().Rows));
    }

    [Fact]
    public void ElapsedIsMonotonicAndFallsBackToWallTimeAcrossBoots()
    {
        var running=new TimerSession(1,TimerKind.Focus,At(0),null,null);
        Assert.Equal(1234,running.Elapsed(At(1234) with {Local=Origin.AddHours(-2)}));
        Assert.Equal(7200000,running.Elapsed(At(1000) with {Local=Origin.AddHours(2),Boot="boot-2"}));
        Assert.Equal(0,running.Elapsed(At(1000) with {Local=Origin.AddHours(-2),Boot=""}));
    }

    [Fact]
    public void HistoryPaginationDoesNotChangeActiveTimer()
    {
        using var store=new ActivityStore(":memory:");
        TimerSession? active=null;
        for(int i=0;i<=ActivityStore.PageSize;i++)
            active=store.Switch(i%2==0?TimerAction.StartFocus:TimerAction.StopFocus,active?.Id,At(i*1000)).Active;
        Assert.True(store.Timers().More);
        var old=store.Timers(1);
        Assert.False(old.More);
        Assert.Equal(1,Assert.Single(old.Rows).Id);
        Assert.Equal(active,old.Active);
    }

    [Fact]
    public void RestartPreservesRunningTimeUsageAndPause()
    {
        string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".db");
        try
        {
            using(var store=new ActivityStore(path))
            {
                store.Switch(TimerAction.StartFocus,null,At(0));
                store.Observe(At(1000),new("codex.exe",null));
                store.Observe(At(2000),null);
                store.SetEnabled(false);
            }
            using var next=new ActivityStore(path);
            Assert.False(next.Enabled);
            Assert.Equal(1000,Assert.Single(next.Usage(Day,Day).Apps).Milliseconds);
            Assert.Equal(61000,next.Timers().Active!.Elapsed(At(61000)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void DomainsCombineAcrossBrowsersAndRemainSeparateFromAppTime()
    {
        using var db=new ActivityStore(":memory:");
        db.Observe(At(0),new(@"C:\example\Chrome.exe","https://www.youtube.com/watch?v=private"));
        db.Observe(At(1000),new("msedge.exe","youtu.be/test"));
        db.Observe(At(2300),new("firefox.exe","m.youtube.com"));
        db.Observe(At(3500),new("Codex.exe",null));
        db.Observe(At(5000),new("antigravity.exe",null));
        db.Observe(At(7000),new("codex.exe",null));
        db.Observe(At(8000),null);
        var report=db.Usage(Day,Day);
        Assert.Equal(5,report.Apps.Length);
        Assert.Equal(8000,report.Apps.Sum(a=>a.Milliseconds));
        Assert.Equal(new UsageRow(UsageKind.Application,"codex.exe",2500),report.Apps[0]);
        Assert.Equal(new UsageRow(UsageKind.Website,"youtube.com",3500),Assert.Single(report.Sites));
        Assert.Empty(db.Usage(Day.AddDays(-1),Day.AddDays(-1)).Apps);
    }

    [Fact]
    public void LongGapsLockScreensAndPausesDoNotAccumulateTime()
    {
        using var db=new ActivityStore(":memory:");
        var session=db.Switch(TimerAction.StartBreak,null,At(0)).Active;
        var app=new ForegroundTarget("chrome.exe","example.com");
        db.Observe(At(0),app);
        db.Observe(At(600000),app);
        db.Observe(At(601000),null);
        db.Observe(At(602000),app);
        db.SetEnabled(false);
        db.Observe(At(603000),app);
        db.SetEnabled(true);
        db.Observe(At(604000),app);
        db.Observe(At(605000),app);
        Assert.Equal(2000,Assert.Single(db.Usage(Day,Day).Sites).Milliseconds);
        db.ClearUsage();
        db.Observe(At(606000),app);
        Assert.Empty(db.Usage(Day,Day).Apps);
        Assert.Empty(db.Usage(Day,Day).Sites);
        Assert.Equal(session,db.Timers().Active);
    }

    [Fact]
    public void CreditsTheCorrectLocalDateOnBothSidesOfMidnight()
    {
        using var db=new ActivityStore(":memory:");
        long midnight=14*3600000;
        db.Observe(At(midnight-350),new("firefox.exe","example.com"));
        db.Observe(At(midnight+650),null);
        Assert.Equal(350,Assert.Single(db.Usage(Day,Day).Apps).Milliseconds);
        Assert.Equal(650,Assert.Single(db.Usage(Day.AddDays(1),Day.AddDays(1)).Sites).Milliseconds);
        Assert.Equal(1000,Assert.Single(db.Usage(Day,Day.AddDays(1)).Apps).Milliseconds);
    }

    [Theory]
    [InlineData("https://www.EXAMPLE.com:8443/path?q=secret#fragment","example.com")]
    [InlineData("music.youtube.com/watch","youtube.com")]
    [InlineData("https://youtube.com.example.org","youtube.com.example.org")]
    [InlineData("chrome://newtab",null)]
    [InlineData("https://secret:private@example.com",null)]
    [InlineData("search words",null)]
    [InlineData("file:///C:/Users/document.txt",null)]
    [InlineData("about:blank",null)]
    [InlineData("http://127.0.0.1:1234/",null)]
    public void OnlyDomainsReachStorage(string address,string? expected)
        => Assert.Equal(expected,ForegroundTarget.Site(address));

    [Fact]
    public void IdentifiesBrowserControlsWithoutTreatingElectronAppsAsBrowsers()
    {
        foreach(string name in new[]{"Chrome","MSEdge","brave","firefox","opera","vivaldi","librewolf"})
            Assert.True(BrowserSupport.IsBrowser(name+".exe"));
        Assert.False(BrowserSupport.IsBrowser("Codex.exe"));
        Assert.False(BrowserSupport.IsBrowser("Antigravity.exe"));
        Assert.True(BrowserSupport.AddressBar("urlbar-input","","",""));
        Assert.True(BrowserSupport.AddressBar("","OmniboxViewViews","",""));
        Assert.False(BrowserSupport.AddressBar("","","Search",""));
    }
}
