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
            void Capture(Window window, string name)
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
            void Modal(string name,Action show)
            {
                Exception? error=null;
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                    var w=OwnedWindows.Cast<Window>().Single();
                    try { Capture(w,name); } catch(Exception ex){error=ex;} finally { w.Close(); }
                }));
                show();
                if (error!=null) throw error;
            }
            Accept(await client.Send(new(Op.Status)),true);
            await Render("dashboard");
            await TestCustomDuration(Render);
            Modal("start",()=>StartDialog(Selected));
            Modal("weekly",()=>StartDialog(Selected,new(Guid.NewGuid(),Selected.Id,79,540,780,new(Pass:new(30)))));
            foreach(int i in new[]{1,2,3,SettingsPage}){Navigate(i);await Render(titles[i]);}
            Navigate(0);
            await Send(new(Op.Start,Selected.Id,Options:new(60,Pass:new(30))));
            var s=state.Sessions.Single();
            Modal("manage",()=>Manage(s));
            await Send(new(Op.Add,s.Id,new(){Sites=["reddit.com"]}));
            await Send(new(Op.Extend,s.Id,Minutes:15));
            await Send(new(Op.PreparePass,s.Id));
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
            Accept(await client.Send(new(Op.Status)),false);
            var after=state.Sessions.Single();
            if(after.Id!=s.Id || after.Tier!=Tier.Heavy || after.Bank!=0 || !after.Effective.Blocks("x.com"))
                throw new Exception("Timer or usage changed the active lock.");
            try { await client.Send(new(Op.Cancel,s.Id,Text:"CANCEL")); throw new Exception("Heavy cancellation accepted after a break."); }
            catch (InvalidOperationException) { }
            App.Theme(true,false); Navigate(0);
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
            var start=db.Switch(TimerAction.StartFocus,null,Before(3012));
            var pause=db.Switch(TimerAction.StopFocus,start.Active!.Id,Before(312));
            db.Switch(TimerAction.StartFocus,pause.Active!.Id,Before(12));
            return true;
        });
        Navigate(TimerPage);
        var timerView=(TimerView)Body.Content;
        await Until(()=>timerView.Report?.Active?.Kind==TimerKind.Focus);
        await render("Timer");
        Click("StopFocus");
        await Until(()=>timerView.Report?.Active?.Kind==TimerKind.Break);
        Click("StartFocus");
        await Until(()=>timerView.Report?.Active?.Kind==TimerKind.Focus);
        Click("StartBreak");
        await Until(()=>timerView.Report?.Active?.Kind==TimerKind.Break);
        Click("StopBreak");
        await Until(()=>timerView.Report is { Active:null,Rows.Length:6 });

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
        await Until(()=>log.Report is {Active:null,Rows.Length:6});
        await render("Timer-compact");
        Width=1180;
        Height=Math.Min(800,MaxHeight);
    }

    private async Task TestCustomDuration(Func<string,Task> render)
    {
        if (!test || !client.Local) throw new InvalidOperationException("Simulation required.");
        var input=Children<DurationInput>(Body).Single();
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
        Children<DurationInput>(Body).Single().Text="۰٫۵";
        Children<Button>(Body).Single(b=>b.Content as string=="Extend").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for(int i=0;i<100 && Active?.Duration!=2250;i++) await Task.Delay(50);
        if(Active?.Duration!=2250) throw new Exception("Custom extension did not reach the service.");
        durationText="60";
        await Send(new(Op.Cancel,started.Id,Text:"CANCEL"));
    }
}
