using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace IronLock.App;

internal sealed class PipeClientService : IDisposable
{
    private readonly string name = PipeProtocol.Name;
    private readonly SemaphoreSlim mutex = new(1);
    private readonly Process? simulation;
    private long id;
    public bool Local => simulation != null;

    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int pid);
    [DllImport("advapi32.dll", CharSet=CharSet.Unicode)]
    private static extern IntPtr OpenSCManager(string? machine, string? database, int access);
    [DllImport("advapi32.dll", CharSet=CharSet.Unicode)]
    private static extern IntPtr OpenService(IntPtr manager, string name, int access);
    [DllImport("advapi32.dll")]
    private static extern bool QueryServiceStatusEx(IntPtr handle, int level, [Out] int[] buffer, int size, out int bytes);
    [DllImport("advapi32.dll")]
    private static extern bool CloseServiceHandle(IntPtr handle);

    private static int ServicePid()
    {
        var manager = OpenSCManager(null,null,1);
        if (manager == IntPtr.Zero) return 0;
        var service = OpenService(manager,"IronLockService",4);
        try
        {
            int[] status = new int[9];
            return service != IntPtr.Zero && QueryServiceStatusEx(service,0,status,36,out _) ? status[7] : 0;
        }
        finally
        {
            if (service != IntPtr.Zero) CloseServiceHandle(service);
            CloseServiceHandle(manager);
        }
    }

    public PipeClientService(bool local)
    {
        if (!local) return;
        var nonce = Guid.NewGuid().ToString("N");
        name += nonce;
        const string exe = "IronLock.Service.exe";
        var path = Path.Combine(AppContext.BaseDirectory,exe);
        if (!File.Exists(path))
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            path = Path.GetFullPath(Path.Combine(folder.FullName,@"..\..\..\..\IronLock.Service\bin",
                folder.Parent!.Name, folder.Name,exe));
        }
        var start = new ProcessStartInfo(path,$"--local-dev {Environment.ProcessId} {nonce}")
            { CreateNoWindow=true, UseShellExecute=false };
        start.Environment["DOTNET_ROLL_FORWARD"] = "Major";
        simulation = Process.Start(start) ?? throw new IOException("Build the service before starting the simulation.");
    }

    public async Task<State> Send(Request request)
    {
        await mutex.WaitAsync();
        try
        {
            using var timeout = new CancellationTokenSource(7000);
            var ct = timeout.Token;
            await using var pipe = new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous,
                TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(Local ? 5000 : 1200,ct);
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out var pid) || pid <= 0 || pid != (simulation?.Id ?? ServicePid()))
                throw new IOException("IronLock could not verify the service.");
            await PipeProtocol.Write(pipe,new Call(request,++id),ct);
            var reply = await PipeProtocol.Read<Response>(pipe,32*1024*1024,ct);
            await pipe.WriteAsync(new byte[1],ct);
            if (reply.Id != id) throw new IOException("Invalid service reply.");
            return reply.Result ?? throw new InvalidOperationException(reply.Error);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            throw new IOException(Local ? "Simulation could not start." : "Service offline. Run IronLock Setup to install or repair it.");
        }
        finally { mutex.Release(); }
    }

    public void Dispose()
    {
        if (simulation is { HasExited:false }) simulation.Kill();
        simulation?.Dispose();
    }
}
