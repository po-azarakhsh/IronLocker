using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using static IronLock.App.Ui;

namespace IronLock.App;

internal sealed class FocusReminderView : Border
{
    private readonly ActivityTracker tracker;
    private readonly CheckBox enabled;
    private readonly TextBox minutes = Field();
    private readonly TextBlock status = Text("",13,"Dim");
    private readonly Button save;
    private FocusReminderSettings settings;
    private long? elapsed;
    private bool saving, failed;

    public FocusReminderView(ActivityTracker tracker, FocusReminderSettings settings)
    {
        this.tracker = tracker;
        this.settings = settings;
        enabled = Toggle("Focus reminder",settings.Enabled);
        enabled.Name = "FocusReminderEnabled";
        enabled.ToolTip = "Repeat during a single Focus session. Taking a break resets the interval.";
        minutes.Name = "FocusReminderMinutes";
        AutomationProperties.SetName(minutes,"Minutes between Focus reminders");
        minutes.Text = settings.Minutes.ToString(CultureInfo.InvariantCulture);
        minutes.TextAlignment = TextAlignment.Center;
        minutes.Height = 28;
        minutes.Width = 74;
        minutes.FontSize = 12.5;
        minutes.FontWeight = FontWeights.SemiBold;
        minutes.GotKeyboardFocus += (_,_) => minutes.SelectAll();
        minutes.TextChanged += (_,_) => { failed=false; Refresh(); };
        minutes.KeyDown += (_,e) =>
        {
            if(e.Key==Key.Enter && !saving) { e.Handled=true; _=Save(); }
        };
        save = Btn("Save",()=>_=Save(),true);
        save.Name = "SaveFocusReminder";
        save.Padding = new(11,4,11,4);
        enabled.Click += (_,_) => _=Save();
        status.Name = "FocusReminderStatus";
        status.VerticalAlignment = VerticalAlignment.Center;
        var editor = Row(enabled.Space(r:16),Text("Every",12,"Dim").Space(r:6),minutes,
            Text("min",12,"Dim").Space(l:6,r:10),save);
        Child = Pair(editor,status);
        Background=Brush("Card");
        BorderBrush=Brush("Rim");
        BorderThickness=new(1);
        Padding=new(14,7,14,7);
        CornerRadius=new(12);
        Refresh();
    }

    private int Minutes => int.TryParse(LockDuration.NormalizeDigits(minutes.Text.Trim()),
        NumberStyles.None,CultureInfo.InvariantCulture,out var value) && value>0 ? value : 0;

    private async Task Save()
    {
        if(saving)return;
        bool on=enabled.IsChecked==true;
        var next=new FocusReminderSettings(on?Minutes:settings.Minutes,on);
        if(next.Minutes==0 || settings==next)return;
        saving=true;
        failed=false;
        Refresh();
        try
        {
            await tracker.Read(db=>{ db.SetReminder(next,tracker.Now); return true; });
            settings=next;
            minutes.Text=next.Minutes.ToString(CultureInfo.InvariantCulture);
        }
        catch(Exception)
        {
            enabled.IsChecked=settings.Enabled;
            failed=true;
        }
        finally { saving=false; Refresh(); }
    }

    public void Update(long? focusMs)
    {
        if(elapsed==focusMs)return;
        elapsed=focusMs;
        Refresh();
    }

    private void Refresh()
    {
        bool on=enabled.IsChecked==true;
        bool valid=Minutes>0;
        bool changed=Minutes!=settings.Minutes;
        enabled.IsEnabled=!saving;
        minutes.IsEnabled=on && !saving;
        save.IsEnabled=on && !saving && valid && changed;
        status.Foreground=Brush(failed || !valid ? "Amber" : "Dim");
        status.Text=saving?"Saving…":failed?"Could not save. Try again.":
            !on?"Off":!valid?"Enter whole minutes above 0":changed?"Save to apply":
            elapsed is long ms ? "Next in "+TimerView.Time(settings.UntilNext(ms)+999) : "Starts with Focus";
    }
}
