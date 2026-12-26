using System.Windows.Controls;
using static IronLock.App.Ui;

namespace IronLock.App;

public partial class MainWindow
{
    private AppUpdate.Release? pendingUpdate;
    private string updateStatus = "";

    private async Task CheckForUpdates(TextBlock status, Button action)
    {
        action.IsEnabled = false;
        status.Text = "Checking GitHub for a newer IronLock release…";
        try
        {
            pendingUpdate = await AppUpdate.Check();
            updateStatus = pendingUpdate.Newer
                ? "IronLock " + pendingUpdate.Version + " is available."
                : "This is the latest IronLock release.";
            status.Text = updateStatus;
            action.Content = pendingUpdate.Newer ? "Update IronLock" : "Check for updates";
        }
        catch (Exception ex)
        {
            pendingUpdate = null;
            updateStatus = ex.Message;
            status.Text = updateStatus;
            action.Content = "Check for updates";
            Toast("Could not check for updates.");
        }
        action.IsEnabled = true;
    }

    private async Task InstallUpdate(TextBlock status, Button action)
    {
        if (pendingUpdate == null || !pendingUpdate.Newer)
        {
            await CheckForUpdates(status, action);
            return;
        }
        if (client.Local)
        {
            Toast("Simulation does not install updates.");
            return;
        }
        if (!Confirm("Update IronLock?",
            "IronLock will download version " + pendingUpdate.Version +
            ", verify the SHA-256 hash, then close so Setup can replace the app." +
            (client.UserMode ? "" : " Windows will ask for administrator approval."),
            "Update"))
            return;
        action.IsEnabled = false;
        status.Text = "Downloading IronLock " + pendingUpdate.Version + "…";
        try
        {
            string installer = await AppUpdate.Download(pendingUpdate);
            status.Text = client.UserMode
                ? "Starting Setup for this account."
                : "Starting Setup. Approve the administrator prompt if Windows asks.";
            AppUpdate.Start(installer);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            status.Text = ex.Message;
            Toast("The update could not start.");
            action.IsEnabled = true;
        }
    }
}
