using Microsoft.Win32;

namespace IronLock.App;

// All file access and UI Automation are kept off the WPF and lock IPC paths.
internal sealed class ActivityTracker : IDisposable
{
    private readonly CancellationTokenSource stop=new();
    private readonly Task<ActivityStore> store;
    private readonly bool subscribed;
    private volatile bool locked;
    private volatile string boot="";
    private volatile bool sampleError;
    public bool SampleError => sampleError;
    public string Boot { set => boot=value; }
    public Moment Now => Moment.Now(boot);

    public ActivityTracker(bool local)
    {
        store=Task.Run(()=>
        {
            if(local) return new ActivityStore(":memory:");
            var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"IronLock");
            Directory.CreateDirectory(root);
            return new ActivityStore(Path.Combine(root,"activity.db"));
        });
        if(!local)
        {
            try
            {
                SystemEvents.SessionSwitch+=SessionChanged;
                subscribed=true;
            }
            catch(Exception) { sampleError=true; return; }
            var ct=stop.Token;
            _=Task.Run(()=>Collect(ct));
        }
    }

    private void SessionChanged(object sender,SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or
            SessionSwitchReason.RemoteDisconnect or SessionSwitchReason.SessionLogoff) locked=true;
        if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or
            SessionSwitchReason.RemoteConnect or SessionSwitchReason.SessionLogon) locked=false;
    }

    private async Task Collect(CancellationToken ct)
    {
        var reader=new ForegroundReader();
        using var clock=new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            var db=await store.ConfigureAwait(false);
            while(await clock.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                var generation=db.Generation;
                if(!db.Enabled) continue;
                try
                {
                    var moment=Now;
                    var target=locked?null:await reader.ReadAsync().ConfigureAwait(false);
                    if(!ct.IsCancellationRequested) db.Observe(moment,locked?null:target,generation);
                    sampleError=false;
                }
                catch(Exception) { sampleError=true; }
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested) { }
        catch(Exception) { sampleError=true; }
    }

    public async Task<T> Read<T>(Func<ActivityStore,T> operation)
    {
        var db=await store.ConfigureAwait(false);
        return await Task.Run(()=>operation(db)).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if(subscribed) SystemEvents.SessionSwitch-=SessionChanged;
        stop.Cancel();
        static void Close(Task<ActivityStore> task)
        {
            try { if(task.IsCompletedSuccessfully) task.Result.Dispose(); }
            catch(Exception) { /* A local storage failure must not block desktop shutdown. */ }
        }
        if(store.IsCompleted)Close(store);
        else _=store.ContinueWith(Close,TaskScheduler.Default);
        stop.Dispose();
    }
}
