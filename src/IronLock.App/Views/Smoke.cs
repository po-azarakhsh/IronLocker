using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Controls;

namespace IronLock.App;

public partial class MainWindow
{
    // Local-only functional smoke test. WPF renders its own windows, never the user's desktop.
    internal async Task SelfTest()
    {
        try
        {
            Directory.CreateDirectory("artifacts/preview");
            void Capture(FrameworkElement window, string name)
            {
                window.UpdateLayout();
                var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
                bitmap.Render(window);
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream=File.Create("artifacts/preview/"+name+".png");
                encoder.Save(stream);
            }
            async Task Render(string name)
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Capture(this,name);
            }
            void Modal(string name,Action show,Action<Window>? check=null)
            {
                Exception? error=null;
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                    var w=OwnedWindows.Cast<Window>().Single();
                    try { check?.Invoke(w); Capture(w,name); } catch(Exception ex){error=ex;} finally { w.Close(); }
                }));
                show();
                if (error!=null) throw error;
            }
            Accept(await client.Send(new(Op.Status)),true);
            await Render("dashboard");
            Children<Button>(Body).Single(b=>b.Name=="ToggleMorePresets").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UpdateLayout();
            if(!Children<TextBlock>(Body).Any(t=>t.Text=="Shopping"))
                throw new Exception("More presets did not expand Shopping.");
            Children<Button>(Body).Single(b=>b.Name=="ToggleMorePresets").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UpdateLayout();
            await TestCustomDuration(Render);
            Modal("start",()=>StartDialog(Selected));
            Modal("weekly",()=>StartDialog(Selected,new(Guid.NewGuid(),Selected.Id,79,540,780,new(Pass:new(30)))));
            foreach(int i in new[]{1,2,3,SettingsPage}){Navigate(i);await Render(titles[i]);}
            Navigate(0);
            await Send(new(Op.Start,Selected.Id,Options:new(60,Pass:new(30))));
            var s=state.Sessions.Single();
            Modal("manage",()=>Manage(s));
            await Send(new(Op.Add,s.Id,new(){Sites=["reddit.com","www.linkedin.com"]}));
            await Send(new(Op.Extend,s.Id,Minutes:15));
            await Send(new(Op.PreparePass,s.Id));
            const string linkedIn="www.linkedin.com";
            if(PassAccess.Check([linkedIn],["# 0.0.0.0 "+linkedIn,":: x.com"],_=>[])!=null ||
                PassAccess.Check([linkedIn],[":: "+linkedIn],_=>[])?.Contains("hosts")!=true ||
                PassAccess.Check([linkedIn],[],key=>key==@"Google\Chrome\URLBlocklist"?[linkedIn]:[])?.Contains("Chrome")!=true ||
                PassAccess.Check([linkedIn],[],key=>key.EndsWith(@"\Block")?[DomainNormalizer.Firefox(linkedIn)]:[])?.Contains("Firefox")!=true)
                throw new Exception("Incorrect pass diagnostics.");
            Modal("Pass-selection",()=>ShowPass(Active!),w=>{
                var boxes=Children<CheckBox>(w).ToArray();
                CheckBox Find(string key)=>boxes.Single(b=>b.Content as string==key);
                Find("www.linkedin.com").IsChecked=true;
                foreach(string group in new[]{"Select Telegram","Select WhatsApp"})
                    Children<Button>(w).Single(b=>b.Content as string==group).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(Find("www.linkedin.com").IsChecked!=true || Find("telegram.exe").IsChecked!=true ||
                    Find("whatsapp.root.exe").IsChecked!=true || Find("reddit.com").IsChecked!=false)
                    throw new Exception("Pass group changed unrelated selections.");
                var second=new LockSession { Profile=new(){Name="Other",Sites=["linkedin.com"]} };
                var overlapping=new State { Sessions=[Active!,second] };
                if(PassAccess.Warning(overlapping,Active!,["www.linkedin.com"])?.Contains("Other")!=true ||
                    PassAccess.Warning(state,Active!,["www.linkedin.com"])!=null)
                    throw new Exception("Incorrect warning about an overlapping pass.");
            });
            var activate=new Request(Op.ActivatePass,s.Id,Items:["app:telegram.exe","web.telegram.org"]);
            try { await client.Send(activate); throw new Exception("Premature pass accepted."); }
            catch (InvalidOperationException) { }
            await Task.Delay(10100);
            await Send(activate);
            if (Active!.Effective.Blocks("web.telegram.org") || !Active.Effective.Blocks("x.com")) throw new Exception("Targeting failed.");
            await Render("allowance");
            await Send(new(Op.Relock,s.Id));
            if(Active!.Bank!=0)throw new Exception("Pass was not exhausted.");
            try { await client.Send(new(Op.Cancel,s.Id,Text:"CANCEL")); throw new Exception("Heavy cancellation accepted."); }
            catch (InvalidOperationException) { }
            await TestActivity(Render);
            // Render the actual notification surfaces without displaying desktop alerts.
            void CaptureToast(ToastWindow sample,string previewName)
            {
                var surface=(Border)sample.Content;
                surface.Measure(new Size(sample.Width,double.PositiveInfinity));
                surface.Arrange(new Rect(0,0,sample.Width,Math.Ceiling(surface.DesiredSize.Height)));
                Capture(surface,previewName);
                sample.Close();
            }
            CaptureToast(new ToastWindow(30L),"Focus-reminder");
            CaptureToast(new ToastWindow(new TaskReminderAlert(2,["Review lecture notes","Finish problem set"],60)),"Task-reminder");
            Accept(await client.Send(new(Op.Status)),false);
            var after=state.Sessions.Single();
            if(after.Id!=s.Id || after.Tier!=Tier.Heavy || after.Bank!=0 || !after.Effective.Blocks("x.com"))
                throw new Exception("Timer or usage changed the active lock.");
            try { await client.Send(new(Op.Cancel,s.Id,Text:"CANCEL")); throw new Exception("Heavy cancellation accepted after a break."); }
            catch (InvalidOperationException) { }
            await TestCustomize(Render);
            App.Theme("ocean", false); Navigate(0);
            await Render("ocean");
            App.Custom("dark", "#EC4899", false); Navigate(SettingsPage);
            await Render("custom-theme");
            App.Theme("classic", false); Navigate(0);
            await Render("classic");
            App.Theme("light", false); Navigate(0);
            await Render("light");
            Application.Current.Shutdown(0);
        }
        catch(Exception ex)
        {
            File.WriteAllText("self-test-failure.log",ex.ToString());
            Application.Current.Shutdown(1);
        }
    }

    private static IEnumerable<T> Children<T>(DependencyObject parent) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is T match) yield return match;
            foreach(var nested in Children<T>(child)) yield return nested;
        }
    }

    private async Task TestActivity(Func<string,Task> render)
    {
        if (!test || !client.Local) throw new InvalidOperationException("Simulation required.");
        static async Task Until(Func<bool> ready)
        {
            for(int i=0;i<160;i++)
            {
                if(ready())return;
                await Task.Delay(25);
            }
            throw new Exception("Activity UI did not reach the expected state.");
        }
        void Click(string name)
        {
            UpdateLayout();
            var button=Children<Button>(Body).Single(b=>b.Name==name || b.Content as string==name);
            if(!button.IsEnabled)throw new Exception(name+" was disabled.");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        var now=activity.Now;
        await activity.Read(db=>
        {
            Moment Before(int seconds)=>new(now.Local.AddSeconds(-seconds),now.Tick-1000L*seconds,now.Boot);
            var study=db.CreateCategory("Nonlinear Dynamics",null,now).SelectedCategoryId;
            var code=db.CreateCategory("Programming",null,now).SelectedCategoryId;
            var writing=db.CreateCategory("Writing",null,now).SelectedCategoryId;
            int[] work=[85, 125, 62, 0, 98, 134, 74, 112, 82, 0, 69, 108, 157, 125];
            for(int i=0;i<work.Length;i++)
            {
                if(work[i]==0)continue;
                var day=new DateTimeOffset(now.Local.Date.AddDays(i-work.Length).AddHours(9),now.Local.Offset);
                Moment At(int minutes)=>new(day.AddMinutes(minutes),minutes*60000L,"sample");
                db.SelectCategory(i%2==0?study:writing,null,At(0));
                var focus=db.Switch(TimerAction.StartFocus,null,At(0));
                if(i%3!=0)focus=db.SelectCategory(code,focus.Active!.Id,At(work[i]*2/3));
                var rest=db.Switch(TimerAction.StopFocus,focus.Active!.Id,At(work[i]));
                db.Switch(TimerAction.StopBreak,rest.Active!.Id,At(work[i]+10+i*2));
            }
            db.SelectCategory(study,null,Before(3012));
            var start=db.Switch(TimerAction.StartFocus,null,Before(3012));
            var pause=db.Switch(TimerAction.StopFocus,start.Active!.Id,Before(312));
            db.Switch(TimerAction.StartFocus,pause.Active!.Id,Before(12));
            var oldDone=db.AddTask("Read chapter 3",Before(86400+3600)).Active[0];
            db.SetTaskCompleted(oldDone.Id,true,Before(86400));
            var doneToday=db.AddTask("Organize lab notes",Before(5400)).Active[0];
            db.SetTaskCompleted(doneToday.Id,true,Before(1800));
            db.AddTask("Finish problem set",Before(1200));
            return true;
        });
        // Only the simulation's UI snapshot. No lock commands are sent.
        int[] lockMinutes=[105,160,80,0,180,167,90,145,125,184,130,150,186,174,72];
        var today=DateOnly.FromDateTime(now.Local.Date);
        for(int i=0;i<lockMinutes.Length;i++)
            state.Stats[today.AddDays(i+1-lockMinutes.Length)]=new FocusStats
                { Seconds=60*lockMinutes[i], Attempts=lockMinutes[i]==0 ? 0 : (i*3)%11 };
        var matches=state.Stats.Keys.Where(d=>d!=today.AddDays(-5) && d!=today.AddDays(-11)).ToHashSet();
        activity.SetLockTimes(state.Stats,matches);
        Navigate(TimerPage);
        var timerView=(TimerView)Body.Content;
        await Until(()=>timerView.Report?.Active?.Kind==TimerKind.Focus && timerView.Todo.Snapshot?.Active.Length==1);
        string Value(string name)=>Children<TextBlock>(Body).Single(t=>t.Name==name).Text;
        Children<TextBox>(Body).Single(t=>t.Name=="TodoInput").Text="Review lecture notes";
        Click("AddTodo");
        await Until(()=>timerView.Todo.Snapshot?.Active.Length==2 && Value("TodoPendingTag")=="2 pending");
        await render("Tasks-todo");
        var addedTask=timerView.Todo.Snapshot!.Active.Last();
        Click("CompleteTask"+addedTask.Id);
        await Until(()=>timerView.Todo.Snapshot?.Active.Length==1 && timerView.Todo.Snapshot?.Archived.Length==3);
        Click("TodoModeArchive");
        await Until(()=>Children<Button>(Body).Any(b=>b.Name=="RestoreTask"+addedTask.Id));
        Click("RestoreTask"+addedTask.Id);
        await Until(()=>timerView.Todo.Snapshot?.Active.Length==2);
        Click("TodoModeActive");
        await Until(()=>Children<Button>(Body).Any(b=>b.Name=="CompleteTask"+addedTask.Id));
        Click("CompleteTask"+addedTask.Id);
        await Until(()=>timerView.Todo.Snapshot?.Active.Length==1);
        var hourLater=now with { Tick=now.Tick+60*60000L, Local=now.Local.AddMinutes(60) };
        if(await activity.Read(db=>db.PollTaskReminder(hourLater)) is not { PendingCount:1 })
            throw new Exception("Hourly pending task reminder did not fire.");
        Click("TodoModeReport");
        await Until(()=>Children<TextBlock>(Body).Any(t=>t.Name=="TaskReportCompleted") && Value("TaskReportCompleted")=="3");
        await render("Tasks-report");
        Click("TodoModeActive");
        await Until(()=>Children<TextBox>(Body).Any(t=>t.Name=="TodoInput"));
        await render("Timer");
        if(Value("CategoryAllTime")=="00:00:00")throw new Exception("Missing selected category focus total.");
        Scroller.ScrollToVerticalOffset(780);
        await render("Timer-categories");
        Click("CategoryDetails1");
        await render("Timer-daily");
        Click("CategoryDetails1");
        Scroller.ScrollToTop();
        if(Value("BreakClock")!="00:00:00" || Value("FocusClock")=="00:00:00" ||
            timerView.Report!.Break?.DurationMs!=300000)
            throw new Exception("Starting Focus should clear the break clock and retain the five-minute break.");
        var minutes=Children<TextBox>(Body).Single(t=>t.Name=="FocusReminderMinutes");
        var save=Children<Button>(Body).Single(b=>b.Name=="SaveFocusReminder");
        var toggle=Children<CheckBox>(Body).Single(b=>b.Name=="FocusReminderEnabled");
        if(minutes.Text!="30" || toggle.IsChecked!=true || !Value("FocusReminderStatus").StartsWith("Next in "))
            throw new Exception("Missing live Focus reminder countdown.");
        minutes.Text="0";
        if(save.IsEnabled)throw new Exception("Accepted a zero reminder interval.");
        minutes.Text="۲۷";
        Click("SaveFocusReminder");
        await Until(()=>minutes.IsEnabled && minutes.Text=="27");
        var session=timerView.Report!.Active!;
        var due=session.Start with {Tick=session.Start.Tick+27*60000L,Local=session.Start.Local.AddMinutes(27)};
        if(await activity.Read(db=>db.PollReminder(due))!=27 || await activity.Read(db=>db.PollReminder(due))!=null)
            throw new Exception("Expected exactly one reminder for a 27-minute interval.");
        toggle.IsChecked=false;
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(()=>toggle.IsEnabled && !minutes.IsEnabled && Value("FocusReminderStatus")=="Off");
        toggle.IsChecked=true;
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(()=>minutes.IsEnabled);
        minutes.Text="30";
        Click("SaveFocusReminder");
        await Until(()=>minutes.IsEnabled && !save.IsEnabled);
        if(Value("ProductivityRate")=="—" || Value("TodayLockTime")!=TimerView.Time(lockMinutes[^1]*60000L)
            || Value("MatchedDays")!="6 of 7" || Value("PeriodRate")=="—")
            throw new Exception("Missing lock time or productivity rate.");
        activity.SetLockTimes(null);
        await Until(()=>Value("ProductivityRate")=="—" && Value("TodayLockTime")=="—" && Value("PeriodRate")=="—");
        activity.SetLockTimes(state.Stats,matches);
        await Until(()=>Value("ProductivityRate")!="—");
        if(Children<TextBlock>(Body).Single(t=>t.Name=="BreakAllTime").Text!=TimerView.Time(
            timerView.Report!.HistoryAt(activity.Now).AllTime.BreakMs))
            throw new Exception("Break total differs from recorded history.");
        Click("HistoryTable");
        Scroller.ScrollToVerticalOffset(450);
        await render("Timer-table");
        Click("EarlierDays");
        if(!Children<Button>(Body).Single(b=>b.Name=="LaterDays").IsEnabled)
            throw new Exception("Could not open previous timer history.");
        Click("LaterDays");
        Click("HistoryChart");
        Children<ComboBox>(Body).Single(b=>b.Name=="HistoryLength").SelectedIndex=1;
        await render("Timer-month");
        if(Value("TodayLockTime")!=TimerView.Time(lockMinutes[^1]*60000L) || Value("MatchedDays")!="13 of 30")
            throw new Exception("Changing periods affected today's lock or counted an unmatched day.");
        Children<ComboBox>(Body).Single(b=>b.Name=="HistoryLength").SelectedIndex=0;
        Scroller.ScrollToTop();
        Click("StopFocus");
        await Until(()=>timerView.Report?.Active?.Kind==TimerKind.Break);
        if(Value("FocusClock")!="00:00:00" || timerView.Report!.Focus?.DurationMs is not > 0)
            throw new Exception("Stopping Focus should clear the clock and preserve its recorded duration.");
        if(Value("FocusReminderStatus")!="Starts with Focus")
            throw new Exception("Taking a break did not reset the Focus reminder.");
        Click("NewCategory");
        Children<TextBox>(Body).Single(t=>t.Name=="CategoryName").Text="Reading";
        Click("SaveCategory");
        await Until(()=>timerView.Report!.Categories.Length==5);
        if(timerView.Report!.Active?.CategoryId!=1 || timerView.Report.SelectedCategoryId!=4)
            throw new Exception("Changing category moved the running break.");
        Click("RenameCategory");
        Click("Cancel");
        Click("RenameCategory");
        Children<TextBox>(Body).Single(t=>t.Name=="CategoryName").Text="Reading notes";
        Click("SaveCategory");
        await Until(()=>timerView.Report!.Categories.Any(c=>c.Name=="Reading notes"));
        Click("StartFocus");
        await Until(()=>timerView.Report?.Active?.Kind==TimerKind.Focus);
        if(timerView.Report!.Active!.CategoryId!=4)throw new Exception("Wrong category on start.");
        Children<ComboBox>(Body).Single(c=>c.Name=="TimerCategory").SelectedIndex=1;
        await Until(()=>timerView.Report!.Active?.CategoryId==1);
        if(timerView.Report!.Rows[1].CategoryId!=4 || timerView.Report.Rows[1].Kind!=TimerKind.Focus)
            throw new Exception("Changing category interrupted Focus.");
        Click("StartBreak");
        await Until(()=>timerView.Report?.Active?.Kind==TimerKind.Break);
        await Until(()=>Value("BreakClock")!="00:00:00");
        Click("StopBreak");
        await Until(()=>timerView.Report is { Active:null,More:true });
        if(Value("BreakClock")!="00:00:00" || Value("FocusClock")!="00:00:00" ||
            timerView.Report!.Break?.DurationMs is not >= 1000)
            throw new Exception("Stopping Break should clear both clocks and preserve the break duration.");
        var all=timerView.Report!.HistoryAt(activity.Now).AllTime;
        if(Value("FocusAllTime")!=TimerView.Time(all.FocusMs) || Value("BreakAllTime")!=TimerView.Time(all.BreakMs))
            throw new Exception("Resetting the clocks changed the cumulative totals.");
        var initial=timerView.Report.Rows[0].Id;
        Click("Older");
        await Until(()=>timerView.Report!.Rows[0].Id!=initial);
        if(timerView.Report!.HistoryAt(activity.Now).AllTime!=all)
            throw new Exception("Changing log page affected timer totals.");
        var expectedRate=Value("ProductivityRate");
        var oldSeconds=state.Stats[today].Seconds;
        state.Stats[today].Seconds+=3600;
        activity.SetLockTimes(state.Stats);
        await Until(()=>Value("ProductivityRate")!=expectedRate);
        state.Stats[today].Seconds=oldSeconds;
        activity.SetLockTimes(state.Stats);
        await Until(()=>Value("ProductivityRate")==expectedRate);
        var expectedPeriod=Value("PeriodRate");
        Navigate(3);
        UpdateLayout();
        await Until(()=>Value("AnalyticsRate")==expectedPeriod);
        await render("Analytics");

        await activity.Read(db=>
        {
            var noon=new DateTimeOffset(now.Local.Date.AddHours(12),now.Local.Offset);
            int i=0;
            Moment Next()=>new(noon.AddSeconds(i),1000L*i++,now.Boot);
            void Visit(string app,string? url,int seconds)
            {
                var target=new ForegroundTarget(app,url);
                for(int s=0;s<seconds;s++) db.Observe(Next(),target);
            }
            Visit("codex.exe",null,3425);
            Visit("antigravity.exe",null,1604);
            Visit("msedge.exe","www.youtube.com",539);
            Visit("firefox.exe","youtu.be",61);
            Visit("firefox.exe","github.com",475);
            Visit("chrome.exe","learn.microsoft.com",246);
            db.Observe(Next(),null);
            return true;
        });
        Navigate(UsagePage);
        var usageView=(UsageView)Body.Content;
        await Until(()=>usageView.Report is { Apps.Length:5,Sites.Length:3 });
        if(usageView.Report!.Sites[0]!=new UsageRow(UsageKind.Website,"youtube.com",600000))
            throw new Exception("Cross-browser time was not grouped.");
        await render("Usage");
        Click("Pause");
        await Until(()=>!usageView.Report.Enabled);
        Click("Resume");
        await Until(()=>usageView.Report.Enabled);
        var search=Children<TextBox>(Body).Single();
        search.Text="YouTube";
        UpdateLayout();
        if(Children<TextBlock>(Body).Any(t=>t.Text=="Codex") || !Children<TextBlock>(Body).Any(t=>t.Text=="youtube.com"))
            throw new Exception("Usage filter did not match the domain.");
        search.Clear();
        Children<ComboBox>(Body).Single().SelectedIndex=1;
        await Until(()=>usageView.Report.Apps.Length==0);
        App.Theme(true,false);
        Width=MinWidth;
        Height=MinHeight;
        Navigate(UsagePage);
        await Until(()=>((UsageView)Body.Content).Report?.Apps.Length==5);
        await render("Usage-compact");
        Navigate(TimerPage);
        var log=(TimerView)Body.Content;
        await Until(()=>log.Report is {Active:null,More:true});
        await render("Timer-compact");
        Children<ComboBox>(Body).Single(b=>b.Name=="HistoryLength").SelectedIndex=1;
        Scroller.ScrollToVerticalOffset(320);
        await render("Timer-month-compact");
        Width=1180;
        Height=Math.Min(800,MaxHeight);
    }

    private async Task TestCustomize(Func<string,Task> render)
    {
        if (!test || !client.Local) throw new InvalidOperationException("Simulation required.");
        int profilesBefore = state.Profiles.Count;
        Navigate(0);
        UpdateLayout();
        Children<TextBox>(Body).Single(t => t.Name == "CustomizeSites").Text = "x1.example.com";
        Children<ComboBox>(Body).Single(c => c.Name == "CustomizeTier").SelectedIndex = (int)Tier.Heavy;
        Children<DurationInput>(Body).Single(d => d.Name == "CustomizeDuration").Text = "24h";
        Children<Button>(Body).Single(b => b.Name == "CustomizeAdd").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        UpdateLayout();

        Children<TextBox>(Body).Single(t => t.Name == "CustomizeSites").Text = "x2.example.com, x3.example.com";
        Children<TextBox>(Body).Single(t => t.Name == "CustomizeLabel").Text = "Long Frozen";
        Children<ComboBox>(Body).Single(c => c.Name == "CustomizeTier").SelectedIndex = (int)Tier.Frozen;
        Children<DurationInput>(Body).Single(d => d.Name == "CustomizeDuration").Text = "30d";
        Children<Button>(Body).Single(b => b.Name == "CustomizeAdd").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        UpdateLayout();
        if (customRules.Count != 2) throw new Exception("Customize did not save both rules.");
        Scroller.ScrollToVerticalOffset(420);
        await render("dashboard-customize");

        Children<Button>(Body).Single(b => b.Name == "LockCustomRule0").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (int i = 0; i < 80 && !state.Sessions.Any(s => s.Source == customRules[0].Id); i++) await Task.Delay(25);
        var heavy = state.Sessions.SingleOrDefault(s => s.Source == customRules[0].Id)
            ?? throw new Exception("Heavy custom lock did not start.");
        if (heavy.Tier != Tier.Heavy || heavy.Duration != 86400)
            throw new Exception("Heavy custom lock duration or tier mismatch.");

        Exception? frozenError = null;
        _ = Dispatcher.InvokeAsync(async () =>
        {
            Window? dialog = null;
            try
            {
                for (int i = 0; i < 80 && OwnedWindows.Count == 0; i++) await Task.Delay(25);
                dialog = OwnedWindows.Cast<Window>().Single();
                Children<TextBox>(dialog).Single(t => t.Name == "FrozenConfirmInput").Text = "LOCK";
                Children<Button>(dialog).Single(b => b.Name == "ConfirmFrozenLock").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int i = 0; i < 80 && dialog.IsVisible; i++) await Task.Delay(25);
                if (dialog.IsVisible) throw new Exception("Frozen confirmation dialog did not close.");
            }
            catch (Exception ex) { frozenError = ex; dialog?.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        UpdateLayout();
        Children<Button>(Body).Single(b => b.Name == "LockCustomRule1").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (int i = 0; i < 120 && frozenError == null && !state.Sessions.Any(s => s.Source == customRules[1].Id); i++) await Task.Delay(25);
        if (frozenError != null) throw frozenError;
        var frozen = state.Sessions.SingleOrDefault(s => s.Source == customRules[1].Id)
            ?? throw new Exception("30-day Frozen custom lock did not start.");
        if (frozen.Tier != Tier.Frozen || frozen.Duration != 30 * 86400)
            throw new Exception("Frozen custom lock duration or tier mismatch.");
        if (state.Profiles.Count != profilesBefore)
            throw new Exception("Custom locks altered saved profiles.");
        UpdateLayout();
        Scroller.ScrollToVerticalOffset(420);
        await render("dashboard-customize-locked");
        Scroller.ScrollToTop();
    }

    private async Task TestCustomDuration(Func<string,Task> render)
    {
        if (!test || !client.Local) throw new InvalidOperationException("Simulation required.");
        var input=Children<DurationInput>(Body).Single(x=>x.Name=="MainDuration");
        input.Text="۳۷";
        await render("custom-duration");
        if (!Children<TextBlock>(Body).Any(t=>t.Text=="00:37:00"))
            throw new Exception("Timer preview did not follow Persian input.");

        Exception? error=null;
        _=Dispatcher.InvokeAsync(async ()=>{
            Window? dialog=null;
            try
            {
                dialog=OwnedWindows.Cast<Window>().Single();
                if(Children<DurationInput>(dialog).Single().Seconds!=2220)
                    throw new Exception("Custom time was lost in the confirmation dialog.");
                Children<ComboBox>(dialog).Single(x=>x.Name=="LockStrength").SelectedIndex=0;
                Children<Button>(dialog).Single(x=>x.Name=="ConfirmLock").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for(int i=0;i<100 && dialog.IsVisible;i++) await Task.Delay(50);
                if(dialog.IsVisible) throw new Exception("Could not confirm the duration.");
            }
            catch(Exception ex) { error=ex; dialog?.Close(); }
        },DispatcherPriority.ApplicationIdle);
        StartDialog(Selected);
        if(error!=null) throw error;
        if(Active is not { Duration:2220,Tier:Tier.Standard } started)
            throw new Exception("Custom duration did not reach the service.");
        UpdateLayout();
        Children<DurationInput>(Body).Single(x=>x.Name=="ExtendDuration").Text="۰٫۵";
        Children<Button>(Body).Single(b=>b.Content as string=="Extend").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for(int i=0;i<100 && Active?.Duration!=2250;i++) await Task.Delay(50);
        if(Active?.Duration!=2250) throw new Exception("Custom extension did not reach the service.");
        durationText="60";
        await Send(new(Op.Cancel,started.Id,Text:"CANCEL"));
    }
}
