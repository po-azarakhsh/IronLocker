using System.Diagnostics;
using System.Security.Principal;
using System.ServiceProcess;
using IronLock.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Win32;

if (args is ["--local-dev", var pid, var nonce] && int.TryParse(pid, out int parent)
    && parent > 0 && Guid.TryParseExact(nonce,"N",out _))
{
    await Run(new(WindowsIdentity.GetCurrent().User!,parent,PipeProtocol.Name + nonce));
    return 0;
}

if (args is ["--user"] or ["--user-stop"] or ["--user-ready"])
{
    string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IronLock");
    string pidFile = Path.Combine(folder, "user.pid");
    Directory.CreateDirectory(folder);
    if (args[0] == "--user-stop")
    {
        if (File.Exists(pidFile) && int.TryParse(File.ReadAllText(pidFile), out int workerPid))
        {
            try
            {
                using var worker = Process.GetProcessById(workerPid);
                if (!worker.HasExited) worker.Kill(true);
                worker.WaitForExit(5000);
            }
            catch (Exception) { }
        }
        try { File.Delete(pidFile); } catch (Exception) { }
        return 0;
    }
    if (args[0] == "--user-ready")
    {
        using var ready = new System.IO.Pipes.NamedPipeClientStream(".", PipeProtocol.UserName,
            System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification);
        ready.Connect(15000);
        using var timeout = new CancellationTokenSource(5000);
        await PipeProtocol.Write(ready, new Call(new(Op.Status), 1), timeout.Token);
        var reply = await PipeProtocol.Read<Response>(ready, 32 * 1024 * 1024, timeout.Token);
        await ready.WriteAsync(new byte[1], timeout.Token);
        return reply.Result == null ? 1 : 0;
    }
    using var mutex = new Mutex(true, @"Local\IronLock.User." + WindowsIdentity.GetCurrent().User!.Value, out bool first);
    if (!first) return 0;
    File.WriteAllText(pidFile, Environment.ProcessId.ToString());
    try
    {
        await Run(new(WindowsIdentity.GetCurrent().User!, 0, PipeProtocol.UserName, true));
        return Environment.ExitCode;
    }
    finally
    {
        try { File.Delete(pidFile); } catch (Exception) { }
    }
}

using var identity = WindowsIdentity.GetCurrent();
if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
    return 5;
if (args is ["--stop"] or ["--wait-ready"])
{
    using var controller = new ServiceController("IronLockService");
    if (args[0] == "--stop")
    {
        if (controller.Status is not (ServiceControllerStatus.Stopped or ServiceControllerStatus.StopPending))
            controller.Stop();
        controller.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(30));
    }
    else
    {
        controller.WaitForStatus(ServiceControllerStatus.Running,TimeSpan.FromSeconds(30));
        using var ready = new System.IO.Pipes.NamedPipeClientStream(".",PipeProtocol.Name,
            System.IO.Pipes.PipeDirection.InOut,System.IO.Pipes.PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification);
        // The installer may be using a different administrator account. Only
        // the provisioned desktop user can connect to the pipe.
        if ((string?)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\IronLock","Owner",null) == identity.User!.Value)
        {
            ready.Connect(15000);
            using var timeout = new CancellationTokenSource(5000);
            await PipeProtocol.Write(ready,new Call(new(Op.Status),1),timeout.Token);
            var reply = await PipeProtocol.Read<Response>(ready,32*1024*1024,timeout.Token);
            await ready.WriteAsync(new byte[1],timeout.Token);
            if (reply.Result == null) return 1;
        }
    }
    return 0;
}
if (args is ["--provision"])
{
    StateRepository.Provision(ProcessBlockerEnforcer.DesktopUser());
    return 0;
}
if (args is ["--cleanup"] or ["--frozen"])
{
    using var repo = new StateRepository(false);
    var state = repo.Load<State>("state");
    if (args[0] == "--frozen") return state.Sessions.Any(s=>s.Tier == Tier.Frozen) ? 20 : 0;
    using var hosts = new HostsFileEnforcer(repo);
    try { new BrowserPolicyEnforcer(repo).Apply(new([],[],[],[])); }
    finally { hosts.Apply([]); }
    state.Sessions.Clear();
    state.Budgets.Clear();
    state.Schedules.Clear();
    repo.Save("state",state);
    return 0;
}
if (args.Length != 0 || !identity.IsSystem) return 5;
var sid = (string?)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\IronLock","Owner",null)
    ?? throw new InvalidOperationException("Run IronLock Setup first.");
await Run(new(new SecurityIdentifier(sid),0,PipeProtocol.Name));
return Environment.ExitCode;

static async Task Run(ServerSettings settings)
{
    var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
    {
        ContentRootPath = AppContext.BaseDirectory, DisableDefaults = true
    });
    builder.Services.AddLogging();
    builder.Services.AddWindowsService(o => o.ServiceName = "IronLockService");
    builder.Services.AddSingleton(settings);
    builder.Services.AddHostedService<EnforcementWorker>();
    using var host = builder.Build();
    await host.RunAsync();
}
