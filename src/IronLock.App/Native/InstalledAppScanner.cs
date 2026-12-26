using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace IronLock.App;

internal static class InstalledAppScanner
{
    private static readonly ConcurrentDictionary<string, ImageSource?> Icons = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? IconFor(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (Icons.TryGetValue(path, out var cached)) return cached;
        ImageSource? image = null;
        try
        {
            if (File.Exists(path))
            {
                using var icon = Icon.ExtractAssociatedIcon(path);
                if (icon != null)
                {
                    var bitmap = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(24, 24));
                    bitmap.Freeze();
                    image = bitmap;
                }
            }
        }
        catch { }
        if (Icons.Count >= 512) Icons.Clear();
        Icons[path] = image;
        return image;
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
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        object? shellObj = shellType == null ? null : Activator.CreateInstance(shellType);
        try
        {
            if (shellObj != null)
            {
                dynamic shell = shellObj;
                foreach (var root in new[] { Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms })
                {
                    string folder=Environment.GetFolderPath(root);
                    if (!Directory.Exists(folder)) continue;
                    foreach(string link in Directory.EnumerateFiles(folder,"*.lnk",new EnumerationOptions
                        { RecurseSubdirectories=true, IgnoreInaccessible=true, AttributesToSkip=FileAttributes.ReparsePoint }))
                    {
                        object? shortcut = null;
                        try
                        {
                            shortcut = shell.CreateShortcut(link);
                            results.Add((string)((dynamic)shortcut).TargetPath);
                        }
                        catch { }
                        finally
                        {
                            if (shortcut != null && Marshal.IsComObject(shortcut))
                                Marshal.FinalReleaseComObject(shortcut);
                        }
                    }
                }
            }
        }
        finally
        {
            if (shellObj != null && Marshal.IsComObject(shellObj))
                Marshal.FinalReleaseComObject(shellObj);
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
