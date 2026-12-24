using System.Diagnostics;
using System.Drawing;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace IronLock.App;

internal static class InstalledAppScanner
{
    public static ImageSource? IconFor(string? path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var icon = Icon.ExtractAssociatedIcon(path);
            if (icon == null) return null;
            var image = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty,BitmapSizeOptions.FromWidthAndHeight(24,24));
            image.Freeze();
            return image;
        }
        catch { return null; }
    }

    public static string[] Running()
    {
        List<string> paths = [];
        foreach (var p in Process.GetProcesses())
        using(p)
        {
            try { if (p.SessionId!=0 && p.MainModule is {} m) paths.Add(m.FileName); }
            catch { /* protected process */ }
        }
        return Filter(paths);
    }

    private static string[] Filter(IEnumerable<string> paths) => paths.Where(p=>p.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)
        && !p.StartsWith(@"\\") && ProcessFingerprintMatcher.Safe(new(Path.GetFileName(p),p)))
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Path.GetFileName,StringComparer.OrdinalIgnoreCase).ToArray();

    public static string[] Installed()
    {
        var results = new List<string>();
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        foreach (var root in new[] { Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms })
        {
            string folder=Environment.GetFolderPath(root);
            if (!Directory.Exists(folder)) continue;
            foreach(string link in Directory.EnumerateFiles(folder,"*.lnk",new EnumerationOptions
                { RecurseSubdirectories=true, IgnoreInaccessible=true, AttributesToSkip=FileAttributes.ReparsePoint }))
            {
                try { results.Add((string)shell.CreateShortcut(link).TargetPath); } catch { }
            }
        }
        // Read registered MSIX package manifests for the current desktop account.
        using var packages = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
            @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
        foreach(string key in packages?.GetSubKeyNames() ?? [])
        {
            try
            {
                using var package=packages!.OpenSubKey(key);
                if (package?.GetValue("PackageRootFolder") is not string root) continue;
                var xml=XDocument.Load(Path.Combine(root,"AppxManifest.xml"));
                foreach(var item in xml.Descendants().Where(x=>x.Name.LocalName=="Application"))
                    if (item.Attribute("Executable")?.Value is {} exe) results.Add(Path.Combine(root,exe));
            }
            catch { }
        }
        return Filter(results);
    }

    public static AppRule[] EnrichAll(AppRule[] rules)
    {
        string[] running=Running();
        return rules.Select(r=>Enrich(r,running)).ToArray();
    }

    private static AppRule Enrich(AppRule rule,string[] running)
    {
        if (rule.Hash != null) return rule;
        var path=running.FirstOrDefault(x=>Path.GetFileName(x).Equals(rule.Name,StringComparison.OrdinalIgnoreCase));
        if (path==null)
        {
            foreach(var folder in new[] { Environment.SpecialFolder.ApplicationData,Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86 })
            {
                var candidate=Path.Combine(Environment.GetFolderPath(folder),
                    rule.Name=="Telegram.exe"?"Telegram Desktop":Path.GetFileNameWithoutExtension(rule.Name),rule.Name);
                if (File.Exists(candidate)) { path=candidate; break; }
            }
        }
        if(path!=null) try { return ProcessFingerprintMatcher.Inspect(path); } catch { }
        return rule;
    }
}
