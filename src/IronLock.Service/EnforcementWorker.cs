using System.Diagnostics;
using System.Security.Principal;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IronLock.Service;

internal sealed record ServerSettings(SecurityIdentifier Owner, int Parent, string Pipe, bool UserMode = false)
{
    public bool Simulation => Parent > 0;
    public bool Machine => !Simulation && !UserMode;
}

internal sealed class EnforcementWorker(ServerSettings settings, IHostApplicationLifetime lifetime,
    ILogger<EnforcementWorker> logger) : BackgroundService
{
    private readonly object gate = new();
    private StateRepository repo = null!;
    private State state = null!;
    private HashSet<Guid> foreground = [];
    private long reported, saved;
    private bool dirty = true;

    private void Save()
    {
        repo.Save("state",state);
        saved = Environment.TickCount64;
    }

    private void Tick()
    {
        long now = Environment.TickCount64;
        if (LockTimerStateMachine.Advance(state,now,repo.Boot,DateTime.Now, now - reported <= 2200 ? foreground : null))
        {
            dirty = true;
            Save();
        }
        if (now - saved >= 15000 && state.Sessions.Count + state.Budgets.Count > 0) Save();
    }

    private State Command(Request r)
    {
        lock (gate)
        {
            Tick();
            if (r.Method == Op.Foreground)
            {
                foreground = state.Budgets.Where(b => r.Items?.Contains(b.ProfileId.ToString()) == true).Select(b=>b.ProfileId).ToHashSet();
                reported = Environment.TickCount64;
            }
            else if (r.Method != Op.Status)
            {
                var copy = PipeProtocol.Copy(state);
                LockTimerStateMachine.Apply(copy,r,DateTime.Now);
                repo.Save("state",copy);
                state = copy;
                dirty = true;
            }
            return PipeProtocol.Copy(state);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        try
        {
            using var db = new StateRepository(settings.Simulation, settings.UserMode);
            repo = db;
            state = db.LoadForEnforcement();
            using var hosts = settings.Machine ? new HostsFileEnforcer(db) : null;
            using var processes = settings.Simulation ? null : new ProcessBlockerEnforcer(settings.Owner);
            var policy = settings.Machine ? new BrowserPolicyEnforcer(db) : null;
            using var parent = settings.Simulation ? Process.GetProcessById(settings.Parent) : null;
            var server = new NamedPipeServer(settings.Pipe,settings.Owner);
            using var ipc = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            var pipe = server.Serve(Command,ipc.Token);
            long refreshed = -3000, scanned = -400;
            EnforcementPlan plan = new([],[],[],[]);
            try
            {
                while (!stoppingToken.IsCancellationRequested && !pipe.IsCompleted)
                {
                    if (parent?.HasExited == true) { lifetime.StopApplication(); break; }
                    bool changed;
                    lock (gate)
                    {
                        Tick();
                        changed = dirty;
                        if (dirty)
                        {
                            plan = EnforcementPlan.From(state.Sessions.Select(x => x.Effective));
                            dirty = false;
                        }
                    }
                    long now = Environment.TickCount64;
                    if (settings.Machine && (changed || now-refreshed >= 3000 || hosts!.Dirty))
                    {
                        List<string> errors = [];
                        try { policy!.Apply(plan); } catch (Exception ex) { errors.Add(ex.Message); }
                        try { hosts!.Apply(plan.Hosts); } catch (Exception ex) { errors.Add("Hosts: " + ex.Message); }
                        lock (gate) state.Health = string.Join(" · ", errors);
                        refreshed = now;
                    }
                    if (processes != null && (changed || now-scanned >= 400 || processes.Signaled))
                    {
                        processes.Scan(plan.Apps, (rule,terminate) => {
                            lock (gate)
                            {
                                Tick();
                                // A pass or expiry may have arrived during a slow fingerprint read.
                                if (dirty) return;
                                var session = state.Sessions.Find(s => s.Effective.Apps.Contains(rule));
                                if (session == null) return;
                                terminate();
                                var item = Path.GetFileNameWithoutExtension(rule.Name);
                                LockTimerStateMachine.Deflect(state, DateTime.Now, item);
                                var left = TimeSpan.FromSeconds(session.Remaining);
                                state.Notice += $" · {(int)left.TotalHours:D2}:{left.Minutes:D2}:{left.Seconds:D2} remaining";
                            }
                        });
                        scanned = now;
                    }
                    await Task.Delay(100,stoppingToken);
                }
            }
            finally
            {
                ipc.Cancel();
                await pipe;
                lock (gate) Save();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            logger.LogError(ex, "IronLock service stopped");
            Environment.ExitCode = 1;
            lifetime.StopApplication();
        }
    }
}
