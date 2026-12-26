namespace IronLock.App;

internal static class InstallMode
{
    public static string Marker => Path.Combine(AppContext.BaseDirectory, "mode.txt");

    public static bool User =>
        File.Exists(Marker) && File.ReadAllText(Marker).Trim().Equals("user", StringComparison.OrdinalIgnoreCase);
}
