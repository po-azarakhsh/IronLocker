using IronLock.Tracking;
using Microsoft.Data.Sqlite;

namespace IronLock.Shared.Tests;

public sealed class TimerCategoryTests
{
    private const long Minute=60_000;
    private static readonly DateOnly Day=new(2026,12,25);
    private static Moment At(int minutes)=>new(
        new DateTimeOffset(2026,12,25,0,0,0,TimeSpan.Zero).AddMinutes(minutes),
        (1440+minutes)*Minute,"boot");
    private static TimerHistory Topic(TimerReport report,long id,int minute)=>
        report.CategoriesAt(At(minute)).Single(c=>c.Category.Id==id).History;

    [Fact]
    public void FourHoursThenAnotherTopicWithoutBreakOrLostReminder()
    {
        using var store=new ActivityStore(":memory:");
        store.SetReminder(new(50),At(0));
        long first=store.CreateCategory("Nonlinear Dynamics",null,At(0)).SelectedCategoryId;
        var start=store.Switch(TimerAction.StartFocus,null,At(0));
        Assert.Equal(200,store.PollReminder(At(239)));
        var changed=store.CreateCategory("برنامه‌نویسی",start.Active!.Id,At(240));
        long second=changed.SelectedCategoryId;
        Assert.Equal(TimerKind.Focus,changed.Active!.Kind);
        Assert.Null(changed.Break);
        Assert.Equal(changed.Rows[1].Stop,changed.Active.Start.Local);
        Assert.Equal(240*Minute,Topic(changed,first,255).On(Day).FocusMs);
        Assert.Equal(15*Minute,Topic(changed,second,255).On(Day).FocusMs);
        Assert.Equal(255*Minute,changed.Active.ContinuousElapsed(At(255)));
        Assert.Null(store.PollReminder(At(249)));
        Assert.Equal(250,store.PollReminder(At(250)));
        var back=store.SelectCategory(first,changed.Active.Id,At(255));
        var rest=store.Switch(TimerAction.StopFocus,back.Active!.Id,At(270));
        Assert.Equal(first,rest.Active!.CategoryId);
        Assert.Equal(new TimerTotals(255*Minute,10*Minute),Topic(rest,first,280).AllTime);
        Assert.Equal(new TimerTotals(270*Minute,10*Minute),rest.HistoryAt(At(280)).AllTime);
    }

    [Fact]
    public void SelectingNextTopicDuringBreakKeepsOldBreakAndRestartsReminders()
    {
        using var store=new ActivityStore(":memory:");
        var start=store.Switch(TimerAction.StartFocus,null,At(0));
        var rest=store.Switch(TimerAction.StopFocus,start.Active!.Id,At(12));
        var next=store.CreateCategory("Writing",rest.Active!.Id,At(15));
        Assert.Equal(rest.Active,next.Active);
        var active=store.Switch(TimerAction.StartFocus,next.Active!.Id,At(20));
        Assert.Equal(next.SelectedCategoryId,active.Active!.CategoryId);
        Assert.Equal(8*Minute,Topic(active,0,40).AllTime.BreakMs);
        Assert.Equal(0,Topic(active,next.SelectedCategoryId,40).AllTime.BreakMs);
        Assert.Null(store.PollReminder(At(49)));
        Assert.Equal(30,store.PollReminder(At(50)));
    }

    [Fact]
    public void TotalsSurviveMidnightPagingRenameAndUsageClearing()
    {
        using var store=new ActivityStore(":memory:");
        var id=store.CreateCategory("Study",null,At(-25)).SelectedCategoryId;
        var report=store.Switch(TimerAction.StartFocus,null,At(-25));
        for(int i=1;i<=21;i++)
            report=store.SelectCategory(i%2==1?0:id,report.Active!.Id,At(i*5));
        store.RenameCategory(id,"دینامیک غیرخطی");
        store.ClearUsage();
        report=store.Timers(1);
        Assert.True(report.Rows.Length>0);
        Assert.Equal("دینامیک غیرخطی",report.Categories.Single(c=>c.Id==id).Name);
        Assert.Equal(25*Minute,Topic(report,id,110).On(Day.AddDays(-1)).FocusMs);
        Assert.Equal(55*Minute,Topic(report,id,110).On(Day).FocusMs);
        var parts=report.CategoriesAt(At(110));
        foreach(int length in new[]{7,30})
        {
            var full=report.HistoryAt(At(110)).Ending(Day,length);
            Assert.Equal(full.Total.FocusMs,parts.Sum(c=>c.History.Ending(Day,length).Total.FocusMs));
            Assert.Equal(135*Minute,full.Total.FocusMs);
        }
    }

    [Fact]
    public void InvalidOrStaleChangesAreAtomic()
    {
        using var store=new ActivityStore(":memory:");
        var topic=store.CreateCategory("  Math  ",null,At(0));
        var active=store.Switch(TimerAction.StartFocus,null,At(0)).Active!;
        foreach(var invalid in new[]{"","   ","MaTh","Uncategorized","Line\nbreak",new string('a',65)})
            Assert.Throws<ArgumentException>(()=>store.CreateCategory(invalid,active.Id,At(1)));
        Assert.Throws<ArgumentException>(()=>store.RenameCategory(0,"Renamed"));
        Assert.Throws<ArgumentException>(()=>store.SelectCategory(869,active.Id,At(1)));
        Assert.Throws<InvalidOperationException>(()=>store.CreateCategory("Stale",null,At(1)));
        var report=store.SelectCategory(topic.SelectedCategoryId,active.Id,At(2));
        Assert.Single(report.Rows);
        Assert.Equal(active,report.Active);
        Assert.Equal(2,report.Categories.Length);
    }

    [Fact]
    public void ExistingLogRemainsUncategorizedAndActiveSelectionSurvivesReopen()
    {
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".db");
        try
        {
            using(var db=new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                db.Open();
                using var cmd=db.CreateCommand();
                cmd.CommandText="""
                    CREATE TABLE timer_sessions(id INTEGER PRIMARY KEY,kind INTEGER NOT NULL,
                        started TEXT NOT NULL,tick INTEGER NOT NULL,boot TEXT NOT NULL,stopped TEXT,elapsed INTEGER);
                    INSERT INTO timer_sessions VALUES(1,0,$stamp,$tick,'boot',NULL,NULL);
                    """;
                cmd.Parameters.AddWithValue("$stamp",At(0).Local.ToString("O"));
                cmd.Parameters.AddWithValue("$tick",At(0).Tick);
                cmd.ExecuteNonQuery();
            }
            using(var store=new ActivityStore(path))
            {
                Assert.Equal(0,store.Timers().Active!.CategoryId);
                store.CreateCategory("Work",1,At(19));
            }
            using var next=new ActivityStore(path);
            var report=next.Timers();
            Assert.Equal(19*Minute,Topic(report,0,28).AllTime.FocusMs);
            Assert.Equal(9*Minute,Topic(report,report.SelectedCategoryId,28).AllTime.FocusMs);
            Assert.Equal(28*Minute,report.Active!.ContinuousElapsed(At(28)));
            Assert.Null(next.PollReminder(At(29)));
            Assert.Equal(30,next.PollReminder(At(30)));
        }
        finally { File.Delete(path); }
    }
}
