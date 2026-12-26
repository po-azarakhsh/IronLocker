using System.Diagnostics;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace IronLock.App;

public partial class App : Application
{
    private Mutex? single;
    private EventWaitHandle? reopen;
    private RegisteredWaitHandle? listener;
    private Forms.NotifyIcon? tray;
    private PipeClientService? client;
    private MainWindow? desktop;
    private static string Preferences => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"IronLock","theme.txt");
    public static bool Light { get; private set; }

    public static void Theme(bool light,bool save = true)
    {
        Light = light;
        Current.Resources.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri($"Themes/Glass{(light?"Light":"Dark")}.xaml",UriKind.Relative) };
        foreach (Window w in Current.Windows) DwmGlassHelper.Apply(w,w != Current.MainWindow);
        if (save)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Preferences)!);
            File.WriteAllText(Preferences,light?"light":"dark");
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool test = e.Args.Contains("--self-test"), local = test || e.Args.Contains("--local-dev");
        var instance = @"Local\IronLock.UI" + (test ? Process.GetCurrentProcess().Id.ToString() : local ? ".Demo" : "");
        single = new Mutex(true,instance,out var first);
        reopen = new EventWaitHandle(false,EventResetMode.AutoReset,instance+".Open");
        if (!first) { reopen.Set(); Shutdown(); return; }
        try
        {
            if (!test && File.Exists(Preferences) && File.ReadAllText(Preferences) == "light") Theme(true,false);
            client = new(local);
            var main = desktop = new MainWindow(client,test);
            MainWindow = main;
            if (test) { main.Loaded += async (_,_) => await main.SelfTest(); main.Show(); return; }
            void Show()
            {
                main.Show();
                if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
                main.Activate();
            }
            listener = ThreadPool.RegisterWaitForSingleObject(reopen,(_,_)=>Dispatcher.BeginInvoke(Show),null,-1,false);
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Open IronLock",null,(_,_) => Show());
            menu.Items.Add("Exit tray",null,(_,_) => Shutdown());
            tray = new Forms.NotifyIcon
            {
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
                Text = local ? "IronLock · Simulation" : InstallMode.User ? "IronLock · This account" : "IronLock", Visible = true, ContextMenuStrip=menu
            };
            tray.DoubleClick += (_,_) => Show();
            if (!e.Args.Contains("--tray")) Show();
        }
        catch (Exception ex)
        {
            if (test) File.WriteAllText("self-test-failure.log",ex.ToString());
            else MessageBox.Show(ex.Message,"IronLock");
            Shutdown(1);
        }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        desktop?.StopTracking();
        tray?.Dispose();
        listener?.Unregister(null);
        reopen?.Dispose();
        single?.Dispose();
        client?.Dispose();
        base.OnExit(e);
    }
}
