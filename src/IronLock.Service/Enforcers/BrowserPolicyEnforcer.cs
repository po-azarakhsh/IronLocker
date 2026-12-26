using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace IronLock.Service;

internal sealed class PolicyBackup
{
    public bool Existed { get; set; }
    public Dictionary<string,string> Original { get; set; } = [];
    public Dictionary<string,string> Owned { get; set; } = [];
}

internal interface IPolicyKey : IDisposable
{
    string[] GetValueNames();
    object? GetValue(string name);
    void SetValue(string name, string value);
    void DeleteValue(string name);
    int ValueCount { get; }
    int SubKeyCount { get; }
}

internal interface IPolicyRegistry
{
    IPolicyKey? OpenSubKey(string path);
    IPolicyKey CreateSubKey(string path);
    void DeleteSubKey(string path);
}

internal sealed class WindowsPolicyRegistry : IPolicyRegistry
{
    public static readonly WindowsPolicyRegistry Instance = new();
    public IPolicyKey? OpenSubKey(string path) => Registry.LocalMachine.OpenSubKey(path) is {} k ? new Key(k) : null;
    public IPolicyKey CreateSubKey(string path) => new Key(Registry.LocalMachine.CreateSubKey(path));
    public void DeleteSubKey(string path) => Registry.LocalMachine.DeleteSubKey(path, false);

    private sealed class Key(RegistryKey inner) : IPolicyKey
    {
        public string[] GetValueNames() => inner.GetValueNames();
        public object? GetValue(string name) => inner.GetValue(name);
        public void SetValue(string name, string value) => inner.SetValue(name, value);
        public void DeleteValue(string name) => inner.DeleteValue(name, false);
        public int ValueCount => inner.ValueCount;
        public int SubKeyCount => inner.SubKeyCount;
        public void Dispose() => inner.Dispose();
    }
}

internal sealed class BrowserPolicyEnforcer(StateRepository repo, IPolicyRegistry registry, Action? notify)
{
    private readonly Dictionary<string, PolicyBackup> backups = repo.Load<Dictionary<string,PolicyBackup>>("policies");
    private const string Policies = @"SOFTWARE\Policies\";
    private static readonly string[] Chromium = [@"Google\Chrome", @"Microsoft\Edge", @"BraveSoftware\Brave", "Vivaldi", @"Opera Software\Opera"];

    public BrowserPolicyEnforcer(StateRepository repo) : this(repo, WindowsPolicyRegistry.Instance, BroadcastPolicyRefresh) { }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, string lParam,
        uint flags, uint timeout, out IntPtr result);
    [DllImport("userenv.dll")]
    private static extern bool RefreshPolicyEx(bool machine, uint options);

    private static void BroadcastPolicyRefresh() =>
        _ = Task.Run(() => {
            try
            {
                SendMessageTimeout(new(0xffff),0x1a,IntPtr.Zero,"Policy",2,100,out _);
                RefreshPolicyEx(true,0);
            }
            catch { }
        });

    public void Apply(EnforcementPlan plan)
    {
        bool changed = false;
        List<Exception> errors = [];
        void Set(string path, string[] values)
        {
            try { changed |= Reconcile(Policies + path, values); }
            catch (Exception e) { errors.Add(e); }
        }
        foreach (var browser in Chromium)
        {
            Pair(browser + @"\URLBlocklist",browser + @"\URLAllowlist",plan.Block,plan.Allow);
        }
        Pair(@"Mozilla\Firefox\WebsiteFilter\Block",@"Mozilla\Firefox\WebsiteFilter\Exceptions",
            plan.Block.Select(DomainNormalizer.Firefox).ToArray(),plan.Allow.Select(DomainNormalizer.Firefox).ToArray());
        void Pair(string block, string allow, string[] blocked, string[] allowed)
        {
            // Adding exceptions alongside an administrator's blocklist might relax
            // corporate rules. Avoid writing either half of such a pair.
            try
            {
                if (allowed.Length != 0 && HasExternalValues(Policies + block))
                {
                    Set(allow,[]);
                    Set(block,[]);
                    errors.Add(new IOException("Existing managed rules conflict with exceptions for " + block));
                    return;
                }
                Set(block,blocked);
                Set(allow,allowed);
            }
            catch (Exception e) { errors.Add(e); }
        }
        if (changed) notify?.Invoke();
        if (errors.Count > 0) throw new IOException("Browser policy: " + errors[0].Message);
    }

    private bool HasExternalValues(string path)
    {
        using var key = registry.OpenSubKey(path);
        if (key == null) return false;
        backups.TryGetValue(path,out var b);
        return key.GetValueNames().Any(k => b == null || !b.Owned.TryGetValue(k,out var value) ||
            !Equals(key.GetValue(k),value));
    }

    // Append only to free numbered slots. Persist ownership before touching the
    // registry, and never revert another administrator's subsequent edit.
    private bool Reconcile(string path, string[] desired)
    {
        if (desired.Length == 0 && !backups.ContainsKey(path)) return false;
        using var existing = registry.OpenSubKey(path);
        if (!backups.TryGetValue(path, out var b))
        {
            b = new() { Existed = existing != null };
            if (existing != null)
                foreach (string name in existing.GetValueNames())
                    if (existing.GetValue(name) is string v) b.Original[name] = v;
            backups.Add(path,b);
            repo.Save("policies", backups);
        }
        if (existing == null && desired.Length == 0)
        {
            backups.Remove(path);
            repo.Save("policies",backups);
            return false;
        }
        bool changed = false;
        bool remove;
        using (var key = registry.CreateSubKey(path))
        {
            var taken = key.GetValueNames().ToHashSet();
            var missing = desired.ToHashSet();
            bool journalChanged = false;
            foreach (var pair in b.Owned.ToArray())
            {
                var current = key.GetValue(pair.Key);
                if (current is null || Equals(current,pair.Value))
                {
                    if (missing.Remove(pair.Value))
                    {
                        if (current == null) { key.SetValue(pair.Key,pair.Value); changed = true; }
                        taken.Add(pair.Key);
                        continue;
                    }
                    if (current != null) { key.DeleteValue(pair.Key); changed = true; }
                    taken.Remove(pair.Key);
                }
                b.Owned.Remove(pair.Key);
                journalChanged = true;
            }
            foreach (string name in taken)
                if (key.GetValue(name) is string value) missing.Remove(value);
            int i = 1;
            var additions = new Dictionary<string,string>();
            foreach (var v in missing)
            {
                while (taken.Contains(i.ToString()) || b.Original.ContainsKey(i.ToString())) i++;
                if (i > 1000) throw new IOException("Browser list is full.");
                string name = (i++).ToString();
                additions[name] = v;
            }
            foreach (var pair in additions) b.Owned[pair.Key] = pair.Value;
            if (journalChanged || additions.Count > 0) repo.Save("policies",backups);
            foreach (var pair in additions)
            {
                if (key.GetValue(pair.Key) != null) continue;
                key.SetValue(pair.Key,pair.Value);
                changed = true;
            }
            remove = !b.Existed && key.ValueCount == 0 && key.SubKeyCount == 0;
        }
        if (remove)
        {
            registry.DeleteSubKey(path);
            RemoveEmptyParents(path);
        }
        if (desired.Length == 0)
        {
            backups.Remove(path);
            repo.Save("policies",backups);
        }
        return changed;
    }

    private void RemoveEmptyParents(string path)
    {
        // WebsiteFilter and similar containers are created with the block list.
        // Remove empty parents that IronLock created, without touching unrelated policy keys.
        var current = path;
        while (current.Contains('\\'))
        {
            current = current[..current.LastIndexOf('\\')];
            if (current.Equals(Policies.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
                current.Equals(@"SOFTWARE\Policies", StringComparison.OrdinalIgnoreCase)) break;
            using var key = registry.OpenSubKey(current);
            if (key == null || key.ValueCount != 0 || key.SubKeyCount != 0) break;
            registry.DeleteSubKey(current);
        }
    }
}
