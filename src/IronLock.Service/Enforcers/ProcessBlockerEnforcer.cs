using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace IronLock.Service;

internal sealed class ProcessBlockerEnforcer : IDisposable
{
    private readonly SecurityIdentifier owner;
    private ManagementEventWatcher? events;
    private int signaled;
    private readonly Dictionary<string,(DateTime Stamp, AppRule Info)> cache = new(StringComparer.OrdinalIgnoreCase);
    public bool Signaled => Interlocked.Exchange(ref signaled,0) > 0;

    [DllImport("advapi32.dll",SetLastError=true)]
    private static extern bool OpenProcessToken(IntPtr process, int access, out SafeAccessTokenHandle token);
    [DllImport("advapi32.dll")]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int kind, out int value, int size, out int used);
    [DllImport("kernel32.dll")]
    private static extern bool IsProcessCritical(IntPtr handle,out bool critical);
    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(IntPtr window, out int pid);

    public static SecurityIdentifier DesktopUser()
    {
        GetWindowThreadProcessId(GetShellWindow(),out var pid);
        using var shell = Process.GetProcessById(pid);
        if (pid == 0 || !OpenProcessToken(shell.Handle, 8, out var token))
            throw new InvalidOperationException("Install from the signed-in Windows desktop.");
        using (token)
        using (var user = new WindowsIdentity(token.DangerousGetHandle()))
            return user.User!;
    }

    public ProcessBlockerEnforcer(SecurityIdentifier owner)
    {
        this.owner = owner;
        try
        {
            events = new("SELECT ProcessID FROM Win32_ProcessStartTrace");
            events.EventArrived += (_,_) => Interlocked.Exchange(ref signaled,1);
            events.Start();
        }
        catch (Exception) { events?.Dispose(); events = null; } // polling still runs
    }

    public void Scan(AppRule[] rules, Action<AppRule,Action> enforce)
    {
        if (rules.Length == 0) return;
        if (cache.Count > 2048) cache.Clear();
        bool needHash = rules.Any(x => x.Hash != null);
        foreach (var process in Process.GetProcesses())
        using (process)
        {
            try
            {
                if (process.SessionId == 0 || !ProcessFingerprintMatcher.Safe(new(process.ProcessName + ".exe"))) continue;
                // Pin the process handle before inspecting it. Skip other accounts, elevated
                // processes, critical services and system executables, including renamed browsers.
                if (!OpenProcessToken(process.Handle, 10, out var token)) continue;
                using (token)
                using (var identity = new WindowsIdentity(token.DangerousGetHandle()))
                {
                    if (identity.User != owner || !GetTokenInformation(token,20,out int elevated,4,out _) || elevated != 0 ||
                        !IsProcessCritical(process.Handle,out bool critical) || critical) continue;
                    string? path = process.MainModule?.FileName;
                    if (path == null || path.StartsWith(@"\\") || !ProcessFingerprintMatcher.Safe(new(Path.GetFileName(path),path))) continue;
                    var info = WindowsIdentity.RunImpersonated(token, () =>
                    {
                        var stamp = File.GetLastWriteTimeUtc(path);
                        if (cache.TryGetValue(path,out var found) && found.Stamp == stamp && (!needHash || found.Info.Hash != null))
                            return found.Info;
                        var item = ProcessFingerprintMatcher.Inspect(path,needHash);
                        cache[path] = (stamp,item);
                        return item;
                    });
                    var rule = rules.FirstOrDefault(r => ProcessFingerprintMatcher.Matches(r,info));
                    if (rule == null || process.HasExited) continue;
                    // Inspect children independently. A blocked launcher may have opened a browser.
                    enforce(rule,process.Kill);
                }
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException
                or IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException) { }
        }
    }
    public void Dispose() => events?.Dispose();
}
