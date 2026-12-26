using System.Runtime.InteropServices;
using System.Security.AccessControl;

namespace IronLock.Service;

internal sealed class HostsFileEnforcer : IDisposable
{
    private static readonly string FilePath = Path.Combine(Environment.SystemDirectory,@"drivers\etc\hosts");
    private readonly FileSystemWatcher watch = new(Path.GetDirectoryName(FilePath)!, "hosts");
    private readonly StateRepository repo;
    private bool managed;
    private int dirty = 1;
    public bool Dirty => Interlocked.Exchange(ref dirty, 0) != 0;

    [DllImport("dnsapi.dll")]
    private static extern bool DnsFlushResolverCache();

    public HostsFileEnforcer(StateRepository repo)
    {
        this.repo = repo;
        managed = repo.Load<bool>("hosts-managed");
        watch.Changed += Changed;
        watch.Renamed += Changed;
        watch.Created += Changed;
        watch.Deleted += Changed;
        watch.EnableRaisingEvents = true;
    }

    private void Changed(object sender, FileSystemEventArgs e) => Interlocked.Exchange(ref dirty,1);

    public void Apply(string[] hosts)
    {
        if (hosts.Length == 0 && !managed) return;
        bool exists = File.Exists(FilePath);
        if (exists && File.GetAttributes(FilePath).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Refusing to replace a redirected hosts file.");
        byte[] old = exists ? File.ReadAllBytes(FilePath) : [];
        if (!managed)
        {
            if (old.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(HostsFileRewriter.Start)) >= 0)
                throw new IOException("An unowned IronLock hosts section already exists.");
            repo.Save("hosts-managed",true);
            managed = true;
        }
        var bytes = HostsFileRewriter.Rewrite(old,hosts);
        if (!old.AsSpan().SequenceEqual(bytes))
        {
            Replace(FilePath,exists,old,bytes);
            DnsFlushResolverCache();
        }
        if (hosts.Length == 0)
        {
            repo.Save("hosts-managed",false);
            managed = false;
        }
    }

    internal static void Replace(string path, bool exists, byte[] old, byte[] bytes)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                f.Write(bytes);
                f.Flush(true);
            }
            if (exists)
            {
                var original = File.GetAttributes(path);
                var security = new FileInfo(path).GetAccessControl(AccessControlSections.Access);
                if (original.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("Refusing to replace a redirected hosts file.");
                if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(old))
                    throw new IOException("Concurrent hosts update. Retrying.");
                Commit(temp,path,original);
                new FileInfo(path).SetAccessControl(security);
            }
            else File.Move(temp,path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static void Commit(string temp, string path, FileAttributes original)
    {
        // Windows denies replacement of a read-only destination even for SYSTEM.
        // Keep the original DACL and limit the attribute change to the actual swap.
        var backup = temp + ".previous";
        bool readOnly = original.HasFlag(FileAttributes.ReadOnly);
        if (readOnly) File.SetAttributes(path,original & ~FileAttributes.ReadOnly);
        try
        {
            File.Replace(temp,path,backup);
        }
        catch
        {
            if (!File.Exists(path) && File.Exists(backup)) File.Move(backup,path);
            throw;
        }
        finally
        {
            if (File.Exists(path))
            {
                var current = File.GetAttributes(path);
                if (!current.HasFlag(FileAttributes.ReparsePoint) && current != original)
                    File.SetAttributes(path,original);
            }
        }
        if (File.Exists(backup)) File.Delete(backup);
    }
    public void Dispose() => watch.Dispose();
}
