using Microsoft.Win32;

namespace IronLock.App;

internal static class PassAccess
{
    // A pass removes rules only in the lock it belongs to. Show overlaps before spending it.
    internal static string? Warning(State state,LockSession session,string[] selected)
    {
        if(selected.Length==0)return null;
        var keys=selected.ToHashSet();
        var apps=session.Profile.Apps.Where(a=>keys.Contains(a.Key)).ToArray();
        var sites=session.Profile.Sites.Where(keys.Contains).ToArray();
        foreach(var other in state.Sessions)
        {
            if(other.Id==session.Id)continue;
            var profile=other.Effective;
            var target=sites.FirstOrDefault(profile.Blocks) ??
                apps.FirstOrDefault(a=>profile.Apps.Any(rule=>ProcessFingerprintMatcher.Matches(rule,a)))?.Name;
            if(target!=null)return $"{profile.Name} will still block {target}.";
        }
        var duplicate=session.Profile.Apps.FirstOrDefault(rule=>!keys.Contains(rule.Key) &&
            apps.Any(app=>ProcessFingerprintMatcher.Matches(rule,app)));
        if(duplicate!=null)return $"Another rule may match the same app. Check {duplicate.Name}.";
        var related=session.Profile.Sites.FirstOrDefault(site=>!keys.Contains(site) &&
            sites.Any(parent=>DomainNormalizer.Matches(parent,site)));
        if(related!=null)return $"Also select {related} if you need that address.";
        foreach(var preset in BuiltInPresets.All)
        {
            if(!preset.Apps.Any(a=>keys.Contains(a.Key)))continue;
            var variant=preset.Apps.FirstOrDefault(a=>!keys.Contains(a.Key) && session.Profile.Apps.Any(x=>a.Key==x.Key));
            if(variant!=null)return $"{variant.Name} is still locked. Select {preset.Name} to include all its rules.";
        }
        return null;
    }

    private static readonly (string Name,string Path)[] Browsers=[
        ("Chrome",@"Google\Chrome"),("Edge",@"Microsoft\Edge"),("Brave",@"BraveSoftware\Brave"),
        ("Vivaldi","Vivaldi"),("Opera",@"Opera Software\Opera"),("Firefox",@"Mozilla\Firefox\WebsiteFilter")];

    private static HashSet<string> Rules(string path)
    {
        using var key=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\"+path);
        return key==null?[]:key.GetValueNames().Select(k=>key.GetValue(k)).OfType<string>().ToHashSet();
    }

    // Inspect only local enforcement. Do not visit the user's sites or alter any policies.
    internal static string? Pending(string[] sites)
    {
        try
        {
            var file=Path.Combine(Environment.SystemDirectory,@"drivers\etc\hosts");
            return Check(sites,File.Exists(file)?File.ReadLines(file):[],Rules);
        }
        catch(Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return "Could not verify local browser policies or the Windows hosts file.";
        }
    }

    internal static string? Check(string[] sites,IEnumerable<string> lines,Func<string,HashSet<string>> rules)
    {
        var hosts=sites.Select(s=>s.Split('/')[0]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(string line in lines)
        {
            var fields=line.Split('#',2)[0].Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if(fields.Length<2 || fields[0] is not ("0.0.0.0" or "::" or "127.0.0.1" or "::1"))continue;
            if(fields.Skip(1).FirstOrDefault(hosts.Contains) is {} host)
                return $"The Windows hosts file still blocks {host}.";
        }
        foreach(var (name,path) in Browsers)
        {
            bool firefox=name=="Firefox";
            var blocked=rules(path+(firefox?@"\Block":@"\URLBlocklist"));
            if(blocked.Count==0)continue;
            var allowed=rules(path+(firefox?@"\Exceptions":@"\URLAllowlist"));
            foreach(var site in sites)
            {
                var rule=firefox?DomainNormalizer.Firefox(site):site;
                if(blocked.Contains(rule) && !allowed.Contains(rule))
                    return $"{name} still has a blocking policy for {site.Split('/')[0]}.";
            }
        }
        return null;
    }
}
