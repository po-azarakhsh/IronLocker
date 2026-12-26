# IronLock — Codebase Architecture & Engineering Review

> **Reviewed & updated snapshot:** `1.6.1` (Desktop) / `1.4.0` (Tracking) / `1.3.0` (Shared & Service) · Target `.NET 8 (net8.0-windows, C# 12, win-x64)`
> **Test health:** `177 / 177` xUnit tests passing (`dotnet test IronLock.sln -c Release`) + WPF/Pipe `--self-test` exit `0`.

---

## 1. Executive Summary

**IronLock** is a Windows 10/11 x64 focus blocker, enforcement service, stopwatch/category timer, and local foreground usage tracker built as a clean, low-dependency .NET 8 solution (~7.5k LOC across 64 source/test files).

Its defining architectural principle is **strict privilege and data separation** across two cooperating local executables and two completely isolated SQLite databases:

1. **Enforcement Plane (`IronLock.Service.exe`, `LocalSystem`)** — Authoritative state machine for locks, schedules, daily caps, passes, and OS-level enforcement (process termination, Chromium/Firefox HKLM policies, fenced Windows `hosts` rewriting). Stores data in `%ProgramData%\IronLock\state.db`.
2. **Interactive Desktop & Personal Tracking Plane (`IronLock.App.exe`, `asInvoker`)** — Code-first WPF dashboard + WinForms system tray app. Communicates with the service over an ACL-hardened, mutually authenticated local Named Pipe (`IronLockIPC`). Independently owns personal Focus/Break stopwatches, custom categories, focus reminders, and foreground app/domain usage in `%LocalAppData%\IronLock\activity.db`.

### Solution Metrics & Project Matrix

| Project | Version | Files | LOC | NuGet Dependencies | Role |
| :--- | :--- | ---: | ---: | :--- | :--- |
| `src/IronLock.Shared` | `1.3.0` | 10 | ~870 | *(none)* | Pure domain models (11 presets incl. Social + Shopping), lock state machine (`Op.StartCustom` ad-hoc per-site locks, unlimited `Frozen` duration, in-place daily cap edits), domain/hosts/process/duration (`10h`/`24h`/`7d`/`30d` units)/schedule engines, JSON-RPC pipe framing (`IronLockIPC` + `IronLockIPC.User`) |
| `src/IronLock.Tracking` | `1.4.0` | 9 | ~1,075 | `Microsoft.Data.Sqlite` `8.0.28` | Per-user SQLite activity store, stopwatch & category state, To Do checklist/archive/hourly reminders/task reports, immutable daily/period history, overlap recovery, usage aggregation |
| `src/IronLock.Service` | `1.3.0` | 7 | ~800 | `Microsoft.Data.Sqlite`, `Hosting.WindowsServices`, `System.Management` | `LocalSystem` Windows service & `--user` non-admin worker, Named Pipe server, SQLite state repo, process/policy/hosts enforcers (with empty parent registry cleanup & hosts ACL preservation) |
| `src/IronLock.App` | `1.6.1` | 35 | ~5,150 | `CommunityToolkit.Mvvm` `8.4.0` | WPF desktop client (compact zero-scroll layout, Dashboard `Customize` per-site locks card + `CustomLockStore`, `Tasks` workspace, 6 Glassmorphism themes + `Custom Glass`, Drag & Drop preset ordering, Daily Cap `BudgetMeter`, In-App GitHub Updates, `InstallMode.User` support), tray host, Win32/UIA/DWM integrations, `--self-test` smoke suite |
| `tests/IronLock.Shared.Tests` | `1.3.0` | 14 | ~1,910 | `xunit` `2.9.3`, `Microsoft.NET.Test.Sdk` | Unit and integration tests for `Shared`, `Tracking`, `Service`, and `App` internals (`177` tests) |
| **Total** | — | **75** | **~9,805** | — | — |

> **Version strategy (`1.3.0` vs `1.6.1`):** `Directory.Build.props` pins `<Version>1.3.0</Version>` and `<Deterministic>true</Deterministic>` for `IronLock.Shared` and `IronLock.Service`; `IronLock.App` and `installer/IronLock.iss` are `1.6.1` (`IronLock.Tracking` is `1.4.0`). Inno Setup offers both **Full protection (administrator)** (installing `IronLockService` with SHA-256 `KeepService` preservation) and **This account only (no administrator)** (per-user install writing `mode.txt = user`).

---

## 2. System Architecture

```mermaid
flowchart TB
    subgraph UserSession["Interactive User Session (asInvoker)"]
        UI["IronLock.App (WPF UI + WinForms Tray)"]
        PipeCli["PipeClientService (SCM PID check + SemaphoreSlim)"]
        Sweeper["BrowserTabSweeper (UIA active tab close + budget check)"]
        Scanner["InstalledAppScanner (Running, .lnk, MSIX, PE+SHA256)"]
        PassCheck["PassAccess (Overlap warnings + local hosts/registry verify)"]
        Tracker["ActivityTracker + ForegroundReader (1s PeriodicTimer + UIA BFS)"]
        TrackingLib["IronLock.Tracking (ActivityStore)"]
        ActDB[("%LocalAppData%\IronLock\activity.db (WAL)")]

        UI --> PipeCli
        UI --> Sweeper
        UI --> Scanner
        UI --> PassCheck
        UI --> Tracker
        Tracker --> TrackingLib
        TrackingLib --> ActDB
    end

    subgraph IPC["Local IPC Boundary"]
        Pipe["Named Pipe: IronLockIPC (JSON-RPC 2.0, 4B LE length-prefixed, ACL: LocalSystem + Owner SID, Deny Network)"]
    end

    subgraph SystemSession["Session 0 Windows Service (LocalSystem)"]
        PipeSrv["NamedPipeServer (FirstPipeInstance, 10s timeout, 1B ACK)"]
        Worker["EnforcementWorker (100ms loop, copy-on-write state lock)"]
        SharedLib["IronLock.Shared (LockTimerStateMachine, EnforcementPlan)"]
        Repo["StateRepository (ProgramData DACL + Volatile Boot Key)"]
        StateDB[("%ProgramData%\IronLock\state.db (synchronous=FULL)")]

        ProcEnf["ProcessBlockerEnforcer (WMI Win32_ProcessStartTrace + 400ms scan)"]
        PolEnf["BrowserPolicyEnforcer (HKLM URLBlocklist/Allowlist + Firefox WebsiteFilter)"]
        HostsEnf["HostsFileEnforcer (FileSystemWatcher + atomic fenced hosts + DNS flush)"]

        PipeSrv --> Worker
        Worker --> SharedLib
        Worker --> Repo
        Repo --> StateDB
        Worker --> ProcEnf
        Worker --> PolEnf
        Worker --> HostsEnf
    end

    PipeCli <--> Pipe
    Pipe <--> PipeSrv
```

### Project Dependency Graph

```mermaid
flowchart LR
    App["IronLock.App (1.5.0)"] --> Shared["IronLock.Shared (1.2.0)"]
    App --> Tracking["IronLock.Tracking (1.4.0)"]
    Service["IronLock.Service (1.2.0)"] --> Shared
    Tests["IronLock.Shared.Tests"] --> Shared
    Tests --> Service
    Tests --> Tracking
    Tests --> App
```

Note that `IronLock.Tracking` has **zero reference** to `IronLock.Shared` or `IronLock.Service`. Personal productivity timers and usage history cannot read or mutate lock enforcement state.

---

## 3. Repository & File Map

### Root, Build & Installer
- `IronLock.sln` — Visual Studio solution with 4 `src/` projects and 1 `tests/` project.
- `Directory.Build.props` — Shared build properties (`net8.0-windows`, nullable, implicit usings, C# 12, deterministic builds, base version `1.1.1`).
- `build.ps1` — Full CI/release pipeline: `restore` → `build Release` → `test` → single-file ReadyToRun `win-x64` self-contained `publish` → `--self-test` smoke verification → Inno Setup compilation + `artifacts/SHA256SUMS.txt`. Supports `-SkipInstaller`, `-SkipSmoke`, `-DesktopOnly`, `-Compiler`.
- `installer/IronLock.iss` — Dual-mode Inno Setup x64 installer (`AppVersion=1.5.0`, `PrivilegesRequired=lowest` with UAC relaunch via `ShellExecuteW` for **Full protection** and per-user non-admin install for **This account only**). Supports smart service preservation (`KeepService` via SHA-256 + `--wait-ready`), service provisioning/creation with auto-restart recovery (`1s/2s/5s`), Frozen-lock uninstall prompt (`--frozen` exit 20), and safe restoration (`--stop`, `--cleanup`, `sc delete`).
- `scripts/Install-IronLock.ps1` — PowerShell helper downloading the latest release (`po-azarakhsh/IronLocker`) via `gh` or GitHub REST API, verifying `SHA256SUMS.txt`, and launching Setup.
- `installer/BeforeInstall.txt` — Pre-install disclosure shown by the wizard.
- `scripts/MakeIcon.ps1` — Programmatically renders multi-resolution (`16..256px`) `src/IronLock.App/Assets/ironlock.ico` via WPF `DrawingVisual`.

### `src/IronLock.Shared` (Pure Domain Core — 10 files, 718 LOC)
| File | Key Types & Responsibilities |
| :--- | :--- |
| `Models/BlockProfile.cs` | `AppRule`, `BlockProfile` (`MaxRules = 500`, `Normalize()`, `Add()`, `Blocks()`), `Preset`, `BuiltInPresets` (5 presets: Telegram, X/Twitter, YouTube Shorts, WhatsApp incl. `WhatsApp.Root.exe`, Instagram; 3 seed profiles; `UpgradeWhatsApp()` migration helper). |
| `Models/LockSession.cs` | `Tier` (`Standard`, `Heavy`, `Frozen`), `Allowance`, `LockOptions`, `LockSession` (`ActivePass`, `PassLeft`, computed `[JsonIgnore] Effective` profile subtracting `Released` items). |
| `Models/State.cs` | `ScheduleRule`, `AllowanceBudget`, `FocusStats`, `Activity`, `State` (profiles, active sessions, schedules, budgets, per-day stats, 250-entry rolling history, monotonic `Tick`, `Boot`, `Notice`/`NoticeId`, `Health`). |
| `Ipc/PipeProtocol.cs` | Closed 22-command `Op` enum (incl. `Op.StartCustom`), `Request`, JSON-RPC 2.0 `Call`/`Response`, `PipeProtocol` (`Write`/`Read` with 4-byte LE length framing, strict `JsonUnmappedMemberHandling.Disallow`, deep-clone `Copy`). |
| `Engine/LockTimerStateMachine.cs` | Authoritative command processor `Apply(State, Request, DateTime)` and monotonic clock engine `Advance(State, uptime, boot, now, foreground)`. Supports ad-hoc per-site locks (`Op.StartCustom`), unlimited `Frozen` duration (with `LOCK` confirmation and no passes), edit protection, policy capacity ceilings, pass guard/cooldown/net-focus, emergency 120-char challenge + 5-min wait, schedules, and daily budgets. |
| `Engine/DomainNormalizer.cs` | `DomainNormalizer` (`Normalize`, canonical prefix `Matches`, `Firefox` match pattern conversion, related-domain `Suggest`) and `EnforcementPlan.From(IEnumerable<BlockProfile>)` (merges effective profiles, resolves cross-session exceptions, expands hosts subdomains via `ExpandHosts` without doubling existing prefixes, enforces 1,000-rule browser policy cap). |
| `Engine/HostsFileRewriter.cs` | Lossless byte-level (`Encoding.Latin1`) fenced section rewriter (`# === IRONLOCK_START ===` / `# === IRONLOCK_END ===`). Rejects UTF-16 (`\0`) and damaged/duplicate markers without silent modification. |
| `Engine/LockDuration.cs` | `NormalizeDigits` (Persian `\u06F0-\u06F9`, Arabic `\u0660-\u0669`, Arabic decimal `\u066B`), `TryParse` (minutes, decimals, `h:mm`, `h:mm:ss`, and unit suffixes `d`/`h`/`m`/`s` such as `10h`, `24h`, `7d`, `30d`, `2d 12h`), `Format`, `ToSeconds`. |
| `Engine/ProcessFingerprintMatcher.cs` | Protected system process & browser allowlists (`Browsers`, `Protected`), `Safe`, `Validate`, `Inspect` (PE `FileVersionInfo` + optional SHA-256), `Matches` (filename, normalized full path, original PE filename, SHA-256, or PE product name >3 chars). |
| `Engine/ScheduleEvaluator.cs` | `Window(ScheduleRule, DateTime)` (supports overnight ranges wrapping past midnight) and `Protected(ScheduleRule, DateTime)` (locks edits during window and 5 minutes prior). |

### `src/IronLock.Tracking` (Per-User Activity & Timers — 8 files, 775 LOC)
| File | Key Types & Responsibilities |
| :--- | :--- |
| `ActivityStore.cs` | `partial class ActivityStore : IDisposable`. Opens `activity.db` in WAL mode (`synchronous=NORMAL`), creates 6 tables, manages `Timers(page)` with incremental completed-history replay, optimistic-concurrency `Switch(action, expectedActiveId, now)`, `Observe` (re-validates privacy boundary, flushes every 10s), `SetEnabled`, `ClearUsage`, `Usage(from, through)`. |
| `TimerSession.cs` | `TimerKind` (`Focus`, `Break`), `TimerAction`, `Moment(Local, Tick, Boot)`, `TimerSession` (`Elapsed` monotonic-with-reboot-fallback, `ContinuousElapsed = PriorFocusMs + Elapsed`, `Next` state transitions), `TimerReport` (`HistoryAt`, `CategoriesAt`). |
| `TimerCategories.cs` | `TimerCategory` (`Uncategorized` = id `0`, max 64 chars), `CategoryHistory`, `ActivityStore` partial: `CreateCategory`, `RenameCategory`, `SelectCategory`. Switching topics mid-Focus splits the session row atomically and preserves `prior_focus_ms`; switching during Break applies to the next Focus session only. |
| `TimerHistory.cs` | `TimerTotals`, `LockHistory`, `TimerDay`, `TimerPeriod`, immutable `TimerHistory` (`ImmutableDictionary<DateOnly, TimerTotals>`). Splits sessions cleanly across local midnight boundaries while keeping uptime authoritative over clock jumps; computes period productivity rates as ratio of sums across matched overlap days only. |
| `FocusOverlap.cs` | `LockWindow.Reconstruct` (rebuilds merged lock intervals from newest-first service history) and `ActivityStore.OverlapDays` / `RecoverOverlaps` (persists verified overlap dates in `focus_lock_days`; conservative pigeonhole backfill for offline/older dates). |
| `FocusReminders.cs` | `FocusReminderSettings` (default 30 min, enabled) and `ActivityStore` partial: `LoadReminders`, `SetReminder`, non-blocking `PollReminder` (`Monitor.TryEnter(gate)` so WPF UI heartbeat never stalls on SQLite). |
| `TodoTasks.cs` | `TodoTask`, `TaskReminderSettings` (default 60 min, enabled), `TaskReminderAlert`, `TaskDayStats`, `TaskSummary`, `TodoSnapshot`, and `ActivityStore` partial: `todo_tasks` CRUD (`AddTask`, `RenameTask`, `SetTaskCompleted`, `DeleteTask`, `ClearArchivedTasks`), non-blocking hourly `PollTaskReminder` / `TaskReminderNextMs`, period `TaskReport`, and `FormatTaskReportMarkdown` / `FormatTaskReportCsv`. |
| `Usage.cs` | `UsageKind`, `UsageRow`, `UsageReport`, `ForegroundTarget` (`AppName` prettifier, `Site` privacy scrubber collapsing `youtu.be` / `*.youtube.com` → `youtube.com` and stripping paths/queries/userinfo/IPs), internal `UsageAccumulator` (brackets <=3s samples across midnight). |
| `BrowserSupport.cs` | `Executables` (18 browsers, excluding Electron apps like `codex.exe` / `antigravity.exe`) and `AddressBar(...)` heuristic matching AutomationId, `OmniboxViewViews`, shortcuts (`Ctrl+L`, `Alt+D`), and English/Persian names. |

### `src/IronLock.Service` (LocalSystem Windows Service — 7 files, 732 LOC)
| File | Key Types & Responsibilities |
| :--- | :--- |
| `Program.cs` | Entry point routing `--local-dev <pid> <nonce>` (user-space simulation), admin CLI modes (`--stop`, `--wait-ready`, `--provision`, `--frozen`, `--cleanup`), and `LocalSystem` service hosting (`AddWindowsService("IronLockService")`). |
| `EnforcementWorker.cs` | `BackgroundService` owning `StateRepository`, `NamedPipeServer`, and the three enforcers (all `null` in simulation mode). 100ms main loop: advances state machine (`Tick`), checkpoints SQLite every 15s + on transitions, reconciles policies & hosts on change / every 3s / on `HostsFileEnforcer.Dirty`, scans processes on change / every 400ms / on WMI `Signaled`. |
| `Ipc/NamedPipeServer.cs` | Creates `NamedPipeServerStreamAcl` (`FirstPipeInstance`, max 1 instance, Deny `NetworkSid`, Allow `LocalSystem` + `owner` SID). Enforces 256 KB request limit, 10s call timeout, and 1-byte client acknowledgment before `Disconnect()`. |
| `Persistence/StateRepository.cs` | Provisions & validates `%ProgramData%\IronLock` DACL (no reparse point, LocalSystem/Admins only), stores `HKLM\SOFTWARE\IronLock\Owner`, creates volatile `HKLM\SOFTWARE\IronLock\Boot` GUID, manages `state.db` (`documents` KV JSON table, `synchronous=FULL`), runs idempotent `LoadForEnforcement()` preset migration (`presetVersion >= 1`). |
| `Enforcers/BrowserPolicyEnforcer.cs` | Reconciles HKLM policies for 5 Chromium browsers (`URLBlocklist`/`URLAllowlist`) and Firefox (`WebsiteFilter\Block`/`Exceptions`) through an internal `IPolicyRegistry`/`IPolicyKey` seam (`WindowsPolicyRegistry` in production). Write-ahead journals `Original` and `Owned` registry slots in `state.db` (`"policies"`), aborts conflicting pairs when external blocklists exist alongside exceptions, triggers async `WM_SETTINGCHANGE("Policy")` + `RefreshPolicyEx`. |
| `Enforcers/HostsFileEnforcer.cs` | Monitors `%SystemRoot%\System32\drivers\etc\hosts` via `FileSystemWatcher`. Guards against reparse points and unowned `IRONLOCK_START` sections, performs optimistic byte-equality check, writes temp file with `Flush(true)`, clears/restores `ReadOnly` attribute around `File.Replace` with backup rollback and existence-guarded `finally`, calls `DnsFlushResolverCache()`. |
| `Enforcers/ProcessBlockerEnforcer.cs` | Subscribes to WMI `Win32_ProcessStartTrace` (graceful fallback to polling). Scans user-session processes: filters `SessionId != 0`, owner SID match, non-elevated (`TokenElevation == 0`), non-critical (`IsProcessCritical`), non-UNC, non-protected/browser. Impersonates process token (`WindowsIdentity.RunImpersonated`) while inspecting/hashing executable with a 2,048-entry `(path -> LastWriteTimeUtc, AppRule)` cache. Also provides `DesktopUser()` via `GetShellWindow()` for provisioning. |

### `src/IronLock.App` (WPF Client & Native Desktop Layer — 27 files, 3,780 LOC)
- **App Shell & Themes:**
  - `App.xaml` / `App.xaml.cs` — `ShutdownMode="OnExplicitShutdown"`, single-instance `Mutex` + `EventWaitHandle` activation signaling, WinForms `NotifyIcon` tray menu, theme persistence (`%LocalAppData%\IronLock\theme.txt`), `--tray`, `--local-dev`, `--self-test` startup modes.
  - `app.manifest` — `asInvoker`, `PerMonitorV2` DPI awareness.
  - `Themes/GlassDark.xaml`, `GlassLight.xaml`, `GlassOcean.xaml`, `GlassClassic.xaml`, `GlassClassicLight.xaml` — Five translucent Glassmorphism palettes (`Base`, `Rail`, `Card`, `Line`, `Input`, `Ink`, `Dim`, `Muted`, `Hover`, `Selected`, `Accent`, `OnPrimary`, `Green`, `Amber`, `Red`, `Float`, `Glow`, `Specular`, `Rim`, `Primary`, `AmbientGlow`), plus `Custom Glass` (`App.Custom`) tinting Dark or Light Glass bases with any hex accent color and auto-contrast `OnPrimary`.
- **Native Desktop Services (`Native/`):**
  - `PipeClientService.cs` — Serialized (`SemaphoreSlim(1)`) pipe client; spawns child `IronLock.Service.exe --local-dev` in simulation mode; mutually authenticates server PID (`GetNamedPipeServerProcessId` vs SCM `QueryServiceStatusEx` `IronLockService` PID).
  - `ActivityTracker.cs` — Owns async-initialized `ActivityStore` (`:memory:` in simulation, `%LocalAppData%\IronLock\activity.db` in live mode), 1s `PeriodicTimer` foreground collector, `SystemEvents.SessionSwitch` lock/unlock listener, lock-time bridge (`ObserveLocks`, `PastLocks`), and `PollReminder()`.
  - `ForegroundReader.cs` — Resolves UWP `ApplicationFrameWindow` child `CoreWindow`, filters desktop/lock-screen shells, performs bounded 320-node BFS UIA search skipping `ControlType.Document` (with 650ms timeout + per-window bar cache), falls back to fullscreen `Document` `ValuePattern`.
  - `BrowserTabSweeper.cs` — Uses `BrowserSupport.IsBrowser` (all 18 browsers), UWP `ApplicationFrameWindow` resolution, and bounded chrome-only BFS (`ForegroundReader.FindBar` + `FindChromeTabs`, never descending into `ControlType.Document`); safely closes blocked tabs via selected tab's own `InvokePattern` Close button (English/Persian labels + `TabCloseButton`) only when >=2 tabs exist, address bar is unfocused, and re-verified against live state; reports foreground budget matches (`Op.Foreground`).
  - `InstalledAppScanner.cs` — Enumerates running executables, Start Menu `.lnk` targets (`WScript.Shell` with `Marshal.FinalReleaseComObject` cleanup for shell and shortcut RCWs), and MSIX `AppxManifest.xml` entries; extracts and memoizes frozen 24x24 `BitmapSource` icons in a bounded cache; enriches `AppRule`s with PE + SHA-256 fingerprints.
  - `PassAccess.cs` — Pre-activation overlap/duplicate/variant warnings (`Warning`) and post-activation local hosts + HKLM browser policy verification (`Pending`/`Check`).
  - `DwmGlassHelper.cs` — Sets Win11 DWM immersive dark mode (`attr 20`), rounded corners (`attr 33`), and Mica/Acrylic backdrop (`attr 38`, build 22621+).
- **ViewModel & Code-First WPF Views (`ViewModels/`, `Views/`):**
  - `DashboardViewModel.cs` — `CommunityToolkit.Mvvm` `ObservableObject` binding sidebar connection status (`Connection`, `Detail`) and today's dashboard counters (`FocusTime`, `Attempts`, `Streak`).
  - `MainWindow.xaml` & `MainWindow.xaml.cs` — Frameless custom `WindowChrome` shell (left nav rail + scrollable main body), 1s `DispatcherTimer` polling `Op.Status` and `PollReminder()`, manages floating `AllowanceHudWindow` instances, implements Dashboard view (ring, duration presets, quick presets, concurrent lock cards, today's metrics).
  - `Views/Ui.cs` — Fluent code-first UI builder helpers (`Brush`, `Space`, `Text`, `Glyph`, `Stack`, `Row`, `Wrap`, `Pair`, `Columns`, `Surface`, `Line`, `Tag`, `Btn`, `Link`, `Toggle`, `Choice`, `Field`, vector preset `Logo`) + custom-drawn `TimerRing` `FrameworkElement`.
  - `Views/Dialogs.cs` — `partial MainWindow`: modal helper, `Confirm`, `StartDialog` (live lock or weekly schedule), `ExtensionControl`, `Manage`, `Challenge` (paste/drop disabled), `PassDialog`/`ShowPass` (preset group selectors, 10s guard countdown, overlap warnings), `CheckWebPass` (4s local verification loop), plus `AllowanceHudWindow` and `ToastWindow`.
  - `Views/Profiles.cs` — `partial MainWindow`: profile editor (`draft` buffer, add-only mode while locked, preset chips, desktop apps / websites / exceptions + strict study mode tabs, app picker dialog).
  - `Views/Planning.cs` — `partial MainWindow`: `Schedule()` (7-day visual grid + daily usage budgets), `Analytics()` (7-day grouped bar chart + `ProductivityLine` overlay + `CategoryBreakdown` + 250-entry session history), and `Settings()` (theme toggle, protection notes, version).
  - `Views/DurationInput.cs` — Custom `TextBox` wrapping `LockDuration.TryParse`, live preview, Enter-to-submit, LTR flow direction.
  - `Views/TodoListView.cs`, `Views/TimerView.cs`, `Views/TimerCategoryPicker.cs`, `Views/TimerHistoryView.cs`, `Views/CategoryBreakdown.cs`, `Views/FocusReminderView.cs`, `Views/ProductivityLine.cs` — Standalone `Tasks` workspace: `To Do List` card at top (checklist with archive, search/restore, configurable hourly desktop reminder, and `Report` tab with KPIs, daily Created-vs-Completed bar chart, and Markdown/CSV export) followed by the Focus/Break stopwatch cards, category picker, Focus reminder bar, Today productivity strip, 7d/30d stacked-category chart & table, per-category breakdown, and paginated session log.
  - `Views/UsageView.cs` — Standalone `Usage` workspace (2s refresh, date range selector, live search filter, pause/resume, clear usage confirmation, dual Apps/Websites cards with relative share bars and pagination).
  - `Native/CustomLockStore.cs` — Parses, validates, and persists user-defined per-site `Customize` rules (`%LocalAppData%\IronLock\custom-locks.json`) without modifying saved `state.Profiles`.
  - `Views/Customize.cs` — `partial MainWindow`: `Customize` card on `Dashboard` allowing independent per-site/group rules with custom lock strength (`Standard`/`Heavy`/`Frozen`), unlimited `Frozen` duration (`10h`, `24h`, `7d`, `30d`, etc.), individual `Lock` or batch `Lock all`, live ticking countdowns, edit/remove when unlocked, and `Manage` when locked.
  - `Views/Smoke.cs` — `partial MainWindow.SelfTest()`: automated functional + visual verification running in simulation mode, rendering UI preview PNGs to `artifacts/preview/`.

### `tests/IronLock.Shared.Tests` (12 files, 1,513 LOC, 133 passing tests)
- `CoreTests.cs` — Lock authority, tiers, Frozen 24h cap, LinkedIn & Telegram targeted passes, split net-focus monotonic cooldown, reboot recovery, emergency challenge, presets, exceptions, malformed domains, hosts reversibility, non-redundant hosts subdomain expansion, protected processes, overnight schedules, daily budgets.
- `IntegrationTests.cs` — Standard cancellation confirmation, Frozen upgrade revocation, new deposits during pass, overlapping lock precedence, schedule edit protection, sub-second tick recovery, damaged hosts markers, path/product matching, JSON pipe framing.
- `LockDurationTests.cs` — Persian/Arabic/English duration parsing, validation, long extensions, 1-second tick precision, Frozen second-level cap.
- `HostsFileEnforcerTests.cs` — Real temp-file atomic replacement preserving UTF-8 bytes, DACL SDDL, and `ReadOnly` attribute (including failure rollback, concurrent-edit rejection, and non-masking missing-destination `Commit` error propagation).
- `BrowserPolicyEnforcerTests.cs` — In-memory `IPolicyRegistry` coverage for Chromium & Firefox block/allow reconciliation, pre-existing slot preservation, non-reversion of external admin edits, external blocklist + exception conflict skipping, restart journal persistence, subkey retention, and 1,000-slot ceiling.
- `PassAccessTests.cs` — Direct xUnit coverage for `PassAccess.Check` (hosts IPv4/IPv6/comments, Chrome & Firefox policies), `PassAccess.Warning` (overlapping locks, duplicate app fingerprints, related sites, preset variants), and `BrowserTabSweeper.IsSupportedBrowser` / Persian address bar support.
- `TodoTaskTests.cs` — Full checklist lifecycle (add, rename, complete/archive, restore, delete, clear archive), hourly pending-task reminder cadence/baseline/sleep/reset behavior, period reporting metrics, and Markdown/CSV export formatting.
- `WhatsAppTests.cs` — `WhatsApp.Root.exe` preset selection, Store executable matching without hitting `msedgewebview2.exe`, idempotent `LoadForEnforcement()` migration preserving live lock/pass.
- `ActivityTests.cs` — Generation-guarded usage clearing, atomic Focus/Break switches, stale click rejection, reboot fallback, pagination, persistence, cross-browser domain consolidation, sleep-gap dropping, midnight split, URL privacy scrubbing, browser detection.
- `TimerHistoryTests.cs` — Empty periods, live+completed accumulation, millisecond-accurate midnight splits, multi-day spans, independence from log paging/usage recording, reboot continuity, wall-clock jump immunity.
- `TimerCategoryTests.cs` — Mid-Focus topic switching (continuous clock & reminders), Break topic preservation, midnight/paging/rename/clear invariants, atomic validation, legacy DB backward compatibility.
- `FocusReminderTests.cs` — Periodic firing across midnight, continuous Focus only, mid-session interval changes, restart persistence without replaying missed alerts, invalid interval rejection.
- `ProductivityRateTests.cs` — Focus/lock ratio math, period ratio-of-sums, offline/zero/unlocked distinction, overlap-day gating, `LockWindow.Reconstruct` + conservative backfill against pass-only locks, concurrent service lock counting.

---

## 4. Key Data Flows & Protocols

### 4.1 Lock Command Execution & Enforcement Reconciliation

```mermaid
sequenceDiagram
    participant App as IronLock.App (UI)
    participant Pipe as PipeClientService -> NamedPipeServer
    participant Worker as EnforcementWorker
    participant DB as StateRepository (state.db)
    participant Enf as Enforcers (Policy / Hosts / Process)

    App->>Pipe: Request(Op.Start / Op.ActivatePass / ...)
    Pipe->>Worker: Command(request) [under gate lock]
    Worker->>Worker: Tick() via Environment.TickCount64
    Worker->>Worker: copy = PipeProtocol.Copy(state)
    Worker->>Worker: LockTimerStateMachine.Apply(copy, request, DateTime.Now)
    Worker->>DB: Save("state", copy) [synchronous=FULL]
    Worker->>Worker: state = copy; dirty = true
    Worker-->>Pipe: Copy(state)
    Pipe-->>App: Response(State) + 1-byte ACK
    Note over Worker,Enf: Next 100ms loop iteration (outside gate lock)
    Worker->>Worker: plan = EnforcementPlan.From(Effective profiles)
    Worker->>Enf: policy.Apply(plan) + hosts.Apply(plan.Hosts) + processes.Scan(plan.Apps)
```

### 4.2 Targeted Web Pass Activation & Local Verification

1. User clicks **Use pass** → App sends `Op.PreparePass` (starts 10s guard countdown if `Pass.Guard == true`).
2. User picks specific items or preset groups (e.g. **Select Telegram**). `PassAccess.Warning` checks overlapping locks, duplicate app fingerprints, child sites, and missing preset variants before activation.
3. Once `Guard == 0`, App sends `Op.ActivatePass` with `Items` and optional note.
4. Service updates `session.Released`, increments `Uses`, logs activity, and marks `dirty = true`. On the next 100ms cycle, `BrowserPolicyEnforcer` and `HostsFileEnforcer` remove only the released entries (unless another concurrent session still blocks them).
5. In live mode, `MainWindow.CheckWebPass` polls local `hosts` and HKLM browser policy keys (`PassAccess.Pending`) at `350ms`, `650ms`, `1200ms`, `1800ms` (zero network traffic) and displays a toast confirming readiness or flagging any remaining local blocker.
6. `AllowanceHudWindow` floats top-right showing `PassLeft` countdown and a **Re-lock now** (`Op.Relock`) button, flashing a 1-minute warning toast.

### 4.3 Dual SQLite Persistence Schemas

| Database | Location | Pragmas | Schema |
| :--- | :--- | :--- | :--- |
| **Enforcement DB** | `%ProgramData%\IronLock\state.db` (or `:memory:` in `--local-dev`) | `synchronous=FULL` | `documents(id TEXT PRIMARY KEY, body TEXT NOT NULL)` storing JSON documents: `"state"`, `"policies"`, `"hosts-managed"`, `"presetVersion"`. |
| **Activity DB** | `%LocalAppData%\IronLock\activity.db` (or `:memory:` in `--local-dev`) | `journal_mode=WAL`, `synchronous=NORMAL` | `timer_sessions` (with partial unique index `one_active WHERE stopped IS NULL`), `timer_categories`, `timer_session_categories`, `todo_tasks`, `focus_lock_days`, `daily_usage(day, kind, name, ms)`, `preferences(name, value)`. |

---

## 5. Security Model & Core Architectural Invariants

When modifying or extending IronLock, preserve these core invariants:

1. **Closed IPC Command Contract:** Never add an IPC endpoint that accepts arbitrary `State` or `LockSession` mutations from the desktop client. All mutations must go through validated `Op` commands in `LockTimerStateMachine.Apply` on a deep copy (`PipeProtocol.Copy`) and commit to SQLite before replacing in-memory `state`.
2. **Privilege Isolation:** `IronLock.Service` runs as `LocalSystem`. Never trust paths/files without `WindowsIdentity.RunImpersonated(token)` (in `ProcessBlockerEnforcer`) or reparse-point checks (in `StateRepository` and `HostsFileEnforcer`). Never remove `FirstPipeInstance`, `NetworkSid` Deny, or client-side `GetNamedPipeServerProcessId` verification.
3. **Personal Data Separation:** Keep `IronLock.Tracking` independent of `IronLock.Shared` and `IronLock.Service`. Never persist raw URLs, paths, query strings, page titles, or full filesystem paths into `activity.db` (privacy scrubbed at `ForegroundTarget.Site` and re-validated in `ActivityStore.Observe`).
4. **Monotonic Time Authority:** Session durations, passes, cooldowns, and escape waits must always advance via `Environment.TickCount64` + volatile `Boot` ID—never wall-clock differences. Wall time (`DateTime.Now`) is strictly for calendar windows, daily resets, and display timestamps.
5. **Conservative External Policy & Hosts Hygiene:**
   - `BrowserPolicyEnforcer` must always persist its `Owned` journal *before* writing HKLM slots and must never relax an external/enterprise blocklist with an allowlist.
   - `HostsFileRewriter` must preserve exact non-IronLock bytes via Latin1 and refuse damaged markers rather than guessing.
6. **Append-Only Timer Session Log Assumption:** `ActivityStore.Timers()` incrementally folds stopped rows (`WHERE t.id > $after`) into in-memory `completed` and `categoryTotals` caches. Any future feature that deletes, edits, or recategorizes past rows *must* invalidate and rebuild those caches.
7. **Service Binary Determinism for Desktop-Only Upgrades:** Avoid touching `IronLock.Shared` or `IronLock.Service` when making pure desktop/tracking changes so `IronLock.Service.exe` keeps an identical SHA-256 and `build.ps1 -DesktopOnly` / Inno Setup `KeepService` stay functional.

---

## 6. Build, Packaging & Verification Workflow

| Command | Behavior |
| :--- | :--- |
| `dotnet test IronLock.sln -c Release` | Runs all 133 xUnit tests (~1s). |
| `.\build.ps1 -SkipInstaller` | Restores, builds, tests, publishes self-contained single-file ReadyToRun `IronLock.Service.exe` and `IronLock.App.exe` to `artifacts\publish\`, and runs `--self-test`. |
| `.\build.ps1 -DesktopOnly` | Verifies published `IronLock.Service.exe` SHA-256 matches `%ProgramFiles%\IronLock\IronLock.Service.exe`, rebuilds only `IronLock.App.exe`, runs smoke test, and compiles installer. |
| `.\artifacts\publish\IronLock.App.exe --local-dev` | Launches interactive desktop simulation backed by an isolated child `IronLock.Service.exe --local-dev <pid> <nonce>` with private pipe and in-memory SQLite databases (no OS mutations). |
| `.\artifacts\publish\IronLock.App.exe --self-test` | Runs `Smoke.cs` end-to-end simulation and saves 22 UI preview PNGs to `artifacts\preview\` (errors logged to `self-test-failure.log`). |

---

## 7. Code Review Assessment

### Strengths
- **Disciplined modularity & minimalism:** Zero-dependency core (`IronLock.Shared`), tiny footprint (~7.1k LOC total), concise focused files (most under 200 lines), and minimal NuGet surface area.
- **High-caliber Windows systems engineering:** Mutual Named Pipe authentication, volatile boot GUIDs, token-impersonated executable hashing, write-ahead registry policy journaling, atomic read-only-safe `hosts` replacement, and zero-downtime desktop-only upgrades.
- **Mathematically sound edge-case handling:** Sub-second idle tick anchoring (`LockTimerStateMachine.Advance`), midnight splits without millisecond drift (`TimerHistory.Add`), generation-tagged async observation to defeat race conditions after `ClearUsage()`, and a conservative pigeonhole overlap backfill (`FocusOverlap.RecoverOverlaps`).
- **Strong automated verification:** 121 domain/storage tests plus an integrated WPF visual/behavioral smoke harness that exercises the real compiled binary and IPC pipe.

### Resolved Review Findings (Implemented & Verified)

1. **`BrowserTabSweeper` bounded UIA & browser parity** — Replaced unbounded `FindAll(TreeScope.Descendants)` with shared `ForegroundReader.FindBar` (320-node BFS) and `FindChromeTabs` (640-node BFS), both skipping `ControlType.Document`. Switched browser detection to `BrowserSupport.IsBrowser` (18 browsers), added UWP `ApplicationFrameWindow` resolution, and supported Persian tab close labels.
2. **Eliminated redundant subdomain prefix cross-products** — `EnforcementPlan.From` (`ExpandHosts` in `src/IronLock.Shared/Engine/DomainNormalizer.cs`) skips prepending `www.`/`m.`/`mobile.`/`api.`/`web.` when a host already begins with one of those subdomain prefixes (while still expanding single-label apex domains like `web.dev` and `api.ai`).
3. **Removed all `async void` helper methods & hardened concurrent session lookup** — Converted `Challenge`, `PassDialog`, and `Profiles.Add` to `async Task`, converted `Pick` to synchronous `void`, and guarded `Challenge` against concurrent session expiration (`Find` pattern match instead of `.First(...).Challenge!`).
4. **Prevented exception masking in `HostsFileEnforcer.Commit`** — Guarded `File.GetAttributes(path)` in `finally` with `if (File.Exists(path))` and `File.Delete(backup)` with `if (File.Exists(backup))`.
5. **Preserved `TextBox` focus during background heartbeat updates** — `MainWindow.Accept` tracks the rendered viewed-profile lock fingerprint (`viewedProfileLock`) and defers non-forced `Draw()` while typing in a `TextBox` on `Profiles` or `Schedule` unless the viewed profile's lock state actually changes.
6. **Memoized icon extraction & released COM RCWs** — `InstalledAppScanner.IconFor` caches frozen `BitmapSource` icons (bounded at 512 entries) and `Installed()` explicitly releases `WScript.Shell` and every `IWshShortcut` via `Marshal.FinalReleaseComObject`.
7. **Decoupled preset UI from positional indices** — `Ui.Logo`, `MainWindow.Dashboard`, and `UsageView.Badge` now map presets by stable name (`"Telegram"`, `"X / Twitter"`, `"YouTube Shorts"`, `"WhatsApp"`, `"Instagram"`) instead of hardcoded integers `0..4`.
8. **Expanded unit-test coverage** — Introduced `IPolicyRegistry` / `IPolicyKey` in `BrowserPolicyEnforcer.cs`, added `<InternalsVisibleTo Include="IronLock.Shared.Tests" />` to `IronLock.App.csproj`, and added `BrowserPolicyEnforcerTests.cs`, `PassAccessTests.cs`, plus new tests in `CoreTests.cs` and `HostsFileEnforcerTests.cs` (total `133 / 133` passing).
9. **Cleaned stale root artifact** — Removed untracked `self-test-failure.log`.

### Remaining Future Ergonomics & Maintenance Notes
- `MainWindow` still spans 5 partial code-behind files (`MainWindow.xaml.cs`, `Dialogs.cs`, `Profiles.cs`, `Planning.cs`, `Smoke.cs`); larger future UI features could gradually extract dedicated page controls (like `TimerView`/`UsageView`) rather than growing `MainWindow`.
- `Op.SaveBudget` intentionally requires removing and re-adding a daily cap rather than editing in place (avoiding mid-day cap-weakening bypasses).
- `TimerCategories` intentionally supports Create and Rename only to preserve historical log integrity; soft-archiving could be added later if long-lived users accumulate many topics.
- Because `IronLock.Shared` and `IronLock.Service` were modified in this pass, the next release should be a full build (`.\build.ps1`) rather than `-DesktopOnly` so the installed service binary updates cleanly.
