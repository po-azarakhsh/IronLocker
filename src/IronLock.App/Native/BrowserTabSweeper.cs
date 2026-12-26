using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace IronLock.App;

internal static class BrowserTabSweeper
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd,StringBuilder name,int capacity);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string className,string? title);

    private static PropertyCondition Is(ControlType type) => new(AutomationElement.ControlTypeProperty,type);

    internal static bool IsSupportedBrowser(string exe) => BrowserSupport.IsBrowser(exe);

    // Bounded BFS over browser chrome only. Never descend into web documents.
    private static AutomationElement[] FindChromeTabs(AutomationElement root)
    {
        var walker=TreeWalker.ControlViewWalker;
        var queue=new Queue<AutomationElement>();
        var tabs=new List<AutomationElement>();
        queue.Enqueue(root);
        int examined=0;
        while(queue.TryDequeue(out var parent) && examined<640)
        {
            for(var item=walker.GetFirstChild(parent); item!=null && examined++<640; item=walker.GetNextSibling(item))
            {
                var type=item.Current.ControlType;
                if(type==ControlType.Document || type==ControlType.ListItem) continue;
                if(type==ControlType.TabItem)
                {
                    if(!item.Current.IsOffscreen && ForegroundReader.IsToolbarControl(root,item))
                        tabs.Add(item);
                    continue;
                }
                if(type!=ControlType.Button && type!=ControlType.Text && type!=ControlType.Image &&
                   type!=ControlType.Edit) queue.Enqueue(item);
            }
        }
        return tabs.ToArray();
    }

    // No global keystrokes: invoke only a verified selected tab's own Close button.
    private static bool Close(AutomationElement root, IntPtr hwnd, AutomationElement bar, string before,
        Func<bool> stillBlocked)
    {
        var tabs = FindChromeTabs(root);
        if (tabs.Length < 2) return false;
        var tab = tabs.SingleOrDefault(t=>t.TryGetCurrentPattern(SelectionItemPattern.Pattern,out var p) &&
            ((SelectionItemPattern)p).Current.IsSelected);
        if (tab == null || !tabs.Any(other=>other != tab && other.Current.ClassName == tab.Current.ClassName)) return false;
        var close = tab.FindAll(TreeScope.Descendants,Is(ControlType.Button)).Cast<AutomationElement>()
            .FirstOrDefault(x=>x.Current.Name is "Close tab" or "Close" or "بستن زبانه" || x.Current.AutomationId == "TabCloseButton");
        if (close == null || !close.TryGetCurrentPattern(InvokePattern.Pattern,out var invoke) ||
            bar.Current.HasKeyboardFocus || ((ValuePattern)bar.GetCurrentPattern(ValuePattern.Pattern)).Current.Value != before ||
            GetForegroundWindow() != hwnd || !stillBlocked()) return false;
        ((InvokePattern)invoke).Invoke();
        return true;
    }

    public static (string[] Profiles,bool Closed) Observe(State state,Func<State> latest)
    {
        List<string> profiles = [];
        bool closed = false;
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return ([],false);
            GetWindowThreadProcessId(hwnd,out int pid);
            if (pid == Environment.ProcessId || pid == 0) return ([],false);
            var cls = new StringBuilder(128);
            GetClassName(hwnd,cls,cls.Capacity);
            if (cls.ToString() == "ApplicationFrameWindow")
            {
                var appWindow = FindWindowEx(hwnd,IntPtr.Zero,"Windows.UI.Core.CoreWindow",null);
                if (appWindow != IntPtr.Zero) GetWindowThreadProcessId(appWindow,out pid);
            }
            using var process = Process.GetProcessById(pid);
            string exe = process.ProcessName + ".exe";
            bool browser = IsSupportedBrowser(exe);
            string? address = null;
            if (browser)
            {
                var root = AutomationElement.FromHandle(hwnd);
                var bar = ForegroundReader.FindBar(root);
                if (bar == null || bar.Current.IsOffscreen || bar.Current.HasKeyboardFocus ||
                    !bar.TryGetCurrentPattern(ValuePattern.Pattern,out var value)) return ([],false);
                string raw = ((ValuePattern)value).Current.Value;
                if (raw.Length == 0 || raw.Contains(' ')) return ([],false);
                address = DomainNormalizer.Normalize(raw.Split('?','#')[0]);
                // UI Automation can take longer than a pass activation or expiry.
                bool Blocked(State snapshot)=>snapshot.Sessions.Any(x=>x.Effective.Blocks(address));
                if (Blocked(state)) closed = Close(root,hwnd,bar,raw,()=>Blocked(latest()));
            }
            AppRule? app = null;
            if (!browser && state.Budgets.Count > 0) app = ProcessFingerprintMatcher.Inspect(process.MainModule!.FileName,false);
            foreach (var b in state.Budgets)
            {
                var p = state.Profiles.First(x=>x.Id == b.ProfileId);
                if ((address != null && p.Blocks(address)) || (app != null && p.Apps.Any(x=>ProcessFingerprintMatcher.Matches(x,app))))
                    profiles.Add(p.Id.ToString());
            }
        }
        catch (Exception) { /* Unavailable, inaccessible or transitioning UI: leave it alone. */ }
        return (profiles.ToArray(),closed);
    }
}
