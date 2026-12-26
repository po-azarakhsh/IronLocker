using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace IronLock.Service;

internal sealed class StateRepository : IDisposable
{
    private static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "IronLock");
    internal static readonly string UserRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IronLock", "service");
    private readonly SqliteConnection db;
    public readonly string Boot;

    public static void Provision(SecurityIdentifier owner)
    {
        var acl = new DirectorySecurity();
        acl.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        acl.SetAccessRuleProtection(true, false);
        foreach (var sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
            acl.AddAccessRule(new(new SecurityIdentifier(sid, null), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        var dir = new DirectoryInfo(Root);
        if (!dir.Exists) dir.Create(acl);
        CheckRoot();
        dir.SetAccessControl(acl);
        using var key = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\IronLock");
        if (key.GetValue("Owner") is not string)
            key.SetValue("Owner",owner.Value);
    }

    private static void CheckRoot()
    {
        var dir = new DirectoryInfo(Root);
        if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("IronLock requires a protected ProgramData folder.");
        var security = dir.GetAccessControl();
        var owner = (SecurityIdentifier)security.GetOwner(typeof(SecurityIdentifier))!;
        if (!owner.IsWellKnown(WellKnownSidType.LocalSystemSid) && !owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid))
            throw new UnauthorizedAccessException("Unexpected data directory owner.");
        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            var sid = (SecurityIdentifier)rule.IdentityReference;
            if (rule.AccessControlType == AccessControlType.Allow &&
                (rule.FileSystemRights & (FileSystemRights.Write | FileSystemRights.Modify & ~FileSystemRights.ReadAndExecute |
                  FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership)) != 0 &&
                !sid.IsWellKnown(WellKnownSidType.LocalSystemSid) && !sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid))
                throw new UnauthorizedAccessException("Unsafe ProgramData permissions.");
        }
    }

    public StateRepository(bool simulation, bool userMode = false)
    {
        string data = simulation ? ":memory:" : Path.Combine(userMode ? UserRoot : Root, "state.db");
        if (simulation) Boot = "simulation";
        else if (userMode)
        {
            Directory.CreateDirectory(UserRoot);
            using var key = Registry.CurrentUser.CreateSubKey(@"SOFTWARE\IronLock\Boot", true, RegistryOptions.Volatile);
            Boot = (string?)key.GetValue("Id") ?? Guid.NewGuid().ToString();
            key.SetValue("Id", Boot);
        }
        else
        {
            CheckRoot();
            using var key = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\IronLock\Boot", true, RegistryOptions.Volatile);
            Boot = (string?)key.GetValue("Id") ?? Guid.NewGuid().ToString();
            key.SetValue("Id", Boot);
        }
        db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = data, Pooling = false
        }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA synchronous=FULL; CREATE TABLE IF NOT EXISTS documents (id TEXT PRIMARY KEY, body TEXT NOT NULL)";
        cmd.ExecuteNonQuery();
    }

    public State LoadForEnforcement()
    {
        var state = Load<State>("state");
        int version = Load<int>("presetVersion");
        if (version >= 2) return state;

        // A running lock owns its snapshot, including any pass or additions.
        // Upgrade only saved profiles. Writing the marker last makes retries safe
        // and lets users remove the new rule later without it coming back.
        bool changed = false;
        for (int i = 0; i < state.Profiles.Count; i++)
        {
            var profile = state.Profiles[i];
            var updated = profile;
            if (version < 1) updated = BuiltInPresets.UpgradeWhatsApp(updated);
            if (version < 2) updated = BuiltInPresets.UpgradeDefaultPresets(updated);
            if (ReferenceEquals(profile, updated)) continue;
            state.Profiles[i] = updated;
            changed = true;
        }
        if (changed) Save("state", state);
        Save("presetVersion", 2);
        return state;
    }

    public T Load<T>(string key) where T : new()
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT body FROM documents WHERE id=$key";
        cmd.Parameters.AddWithValue("$key", key);
        if (cmd.ExecuteScalar() is not string json) return new();
        return JsonSerializer.Deserialize<T>(json, PipeProtocol.Json) ?? throw new InvalidDataException("Invalid IronLock database.");
    }

    public void Save<T>(string key, T data)
    {
        lock (db)
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = "INSERT OR REPLACE INTO documents(id,body) VALUES($key,$body)";
            cmd.Parameters.AddWithValue("$key",key);
            cmd.Parameters.AddWithValue("$body",JsonSerializer.Serialize(data, PipeProtocol.Json));
            cmd.ExecuteNonQuery();
        }
    }
    public void Dispose() => db.Dispose();
}
