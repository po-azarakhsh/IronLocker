using CommunityToolkit.Mvvm.ComponentModel;

namespace IronLock.App;

internal sealed partial class DashboardViewModel : ObservableObject
{
    [ObservableProperty] private string focusTime = "0m";
    [ObservableProperty] private string attempts = "0";
    [ObservableProperty] private string streak = "0 days";
    [ObservableProperty] private string connection = "Connecting";
    [ObservableProperty] private string detail = "Checking service";

    public void SetOffline()
    {
        Connection = "Service offline";
        Detail = "Protection unavailable";
    }

    public void Update(State snapshot, bool simulation, bool userMode = false)
    {
        bool ok = string.IsNullOrEmpty(snapshot.Health);
        Connection = simulation ? "Simulation" : ok ? userMode ? "This account" : "Service active" : "Needs attention";
        Detail = simulation ? "Blocking is off" : ok ? userMode ? "Keep the tray running" : "Connected locally" : "Check dashboard";

        var day = DateOnly.FromDateTime(DateTime.Now);
        var stats = snapshot.Stats.GetValueOrDefault(day) ?? new();
        FocusTime = Ui.ShortTime(stats.Seconds);
        Attempts = stats.Attempts.ToString();
        if (stats.Seconds == 0) day = day.AddDays(-1);
        int count = 0;
        while (snapshot.Stats.GetValueOrDefault(day)?.Seconds > 0)
        {
            count++;
            day = day.AddDays(-1);
        }
        Streak = count == 1 ? "1 day" : count + " days";
    }
}
