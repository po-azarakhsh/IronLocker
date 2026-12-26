using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace IronLock.App;

// Runs on a separate sampling task. It never sets focus, sends input or closes tabs.
internal sealed class ForegroundReader
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int capacity);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string className,string? title);

    private Task<string?>? pending;
    private IntPtr cachedWindow;
    private int cachedPid;
    private AutomationElement? cachedBar;

    public async Task<ForegroundTarget?> ReadAsync()
    {
        try
        {
            var window=GetForegroundWindow();
            if (window==IntPtr.Zero || IsIconic(window)) return null;
            GetWindowThreadProcessId(window,out int pid);
            if (pid<=0) return null;
            var cls=new StringBuilder(128);
            GetClassName(window,cls,cls.Capacity);
            if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return null;
            if (cls.ToString()=="ApplicationFrameWindow")
            {
                var app=FindWindowEx(window,IntPtr.Zero,"Windows.UI.Core.CoreWindow",null);
                if (app!=IntPtr.Zero) GetWindowThreadProcessId(app,out pid);
            }
            using var process=Process.GetProcessById(pid);
            var exe=process.ProcessName+".exe";
            if(exe.ToLowerInvariant() is "lockapp.exe" or "logonui.exe" or "winlogon.exe" or "dwm.exe" or "consent.exe")
                return null;
            string? domain=null;
            if(BrowserSupport.IsBrowser(exe) && pending is not { IsCompleted:false })
            {
                // Inaccessible or hung browser controls must not stall application accounting.
                pending=Task.Run(()=>ReadSite(window,pid));
                if (await Task.WhenAny(pending,Task.Delay(650))==pending) domain=await pending;
            }
            return window==GetForegroundWindow() ? new(exe,domain) : null;
        }
        catch (Exception) { return null; } // Windows can disappear during a sample.
    }

    internal static bool IsToolbarControl(AutomationElement root,AutomationElement edit)
    {
        var walker=TreeWalker.ControlViewWalker;
        for(var i=0;i<32;i++)
        {
            var parent=walker.GetParent(edit);
            if (parent==null || parent.Current.ControlType==ControlType.Document) return false;
            if (Automation.Compare(parent,root)) return true;
            edit=parent;
        }
        return false;
    }

    internal static AutomationElement? FindBar(AutomationElement root)
    {
        // Search only the browser's own controls. Do not descend into web documents,
        // which may contain a very large tree of unrelated or sensitive form fields.
        var walker=TreeWalker.ControlViewWalker;
        var queue=new Queue<AutomationElement>();
        queue.Enqueue(root);
        int examined=0;
        while(queue.TryDequeue(out var parent) && examined<320)
        {
            for(var item=walker.GetFirstChild(parent); item!=null && examined++<320;item=walker.GetNextSibling(item))
            {
                var type=item.Current.ControlType;
                if(type==ControlType.Document || type==ControlType.TabItem || type==ControlType.ListItem) continue;
                if(type==ControlType.Edit || type==ControlType.ComboBox)
                {
                    if(BrowserSupport.AddressBar(item.Current.AutomationId,item.Current.ClassName,
                           item.Current.Name,item.Current.AcceleratorKey) &&
                       item.TryGetCurrentPattern(ValuePattern.Pattern,out _) && IsToolbarControl(root,item))
                        return item;
                }
                if(type!=ControlType.Button && type!=ControlType.Text && type!=ControlType.Image &&
                   type!=ControlType.Edit) queue.Enqueue(item);
            }
        }
        return null;
    }

    internal string? ReadSite(IntPtr window,int pid)
    {
        try
        {
            if(cachedWindow!=window || cachedPid!=pid)
            {
                cachedWindow=window;
                cachedPid=pid;
                cachedBar=null;
            }
            var root=AutomationElement.FromHandle(window);
            cachedBar??=FindBar(root);
            if (cachedBar!=null)
            {
                if(cachedBar.Current.HasKeyboardFocus) return null;
                if(!cachedBar.Current.IsOffscreen && cachedBar.TryGetCurrentPattern(ValuePattern.Pattern,out var pattern))
                    return ForegroundTarget.Site(((ValuePattern)pattern).Current.Value);
                cachedBar=null;
            }
            // Some browsers expose only a document URL, especially in fullscreen.
            var doc=root.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Document));
            if(doc!=null && !doc.Current.IsOffscreen && doc.TryGetCurrentPattern(ValuePattern.Pattern,out var value))
            {
                var address=((ValuePattern)value).Current.Value;
                if (address.StartsWith("https://",StringComparison.OrdinalIgnoreCase) ||
                    address.StartsWith("http://",StringComparison.OrdinalIgnoreCase))
                    return ForegroundTarget.Site(address);
            }
        }
        catch (Exception) { cachedBar=null; }
        return null;
    }
}
