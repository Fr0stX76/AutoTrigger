using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AutoTrigger.Core.Logging;
using AutoTrigger.Core.Model;

namespace AutoTrigger.Core.Engine
{
    public sealed partial class TriggerEngine : IDisposable
    {
        private const int MaxQueryAttempts = 3;

        private readonly IProcessSystem _processes;
        private readonly IEngineScheduler _scheduler;
        private readonly Func<ProfileAction, CancellationToken, Task<ActionOutcome>> _execute;
        private readonly IForegroundSource _foreground;

        private readonly Dictionary<Guid, AppState> _apps = new Dictionary<Guid, AppState>();
        private readonly Dictionary<int, KnownProcess> _known = new Dictionary<int, KnownProcess>();
        private readonly List<ProcessEntry> _scan = new List<ProcessEntry>(512);
        private Dictionary<string, List<IndexEntry>> _index = new Dictionary<string, List<IndexEntry>>(StringComparer.OrdinalIgnoreCase);

        private volatile AppSettings _settings;
        private IDisposable _pollTimer;
        private IDisposable _focusTimer;
        private int _generation;
        private bool _running;
        private bool _paused;
        private bool _stopped;
        private bool _rebaseline;
        private int _snapshotErrors;
        private AppState _focusApp;
        // The application in front for the Status page: AutoTrigger's own window does not take it away, so it is
        // still the one left to come and look at the page. The focus events keep following the real focus.
        private AppState _frontApp;
        private bool _publishSoon;
        private volatile EngineSnapshot _snapshot = EngineSnapshot.Empty;

        public TriggerEngine(AppSettings settings, IProcessSystem processes, IEngineScheduler scheduler,
            Func<ProfileAction, CancellationToken, Task<ActionOutcome>> execute, IForegroundSource foreground)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _processes = processes ?? throw new ArgumentNullException(nameof(processes));
            _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _foreground = foreground;
        }

        public event Action StateChanged;

        public EngineSnapshot Snapshot => _snapshot;

        public AppSettings Settings => _settings;

        public void Start(bool paused = false) => _scheduler.Post(() => StartCore(paused));

        public void SetPaused(bool paused) => _scheduler.Post(() => SetPausedCore(paused));

        public void UpdateSettings(AppSettings settings)
        {
            if (settings == null)
                throw new ArgumentNullException(nameof(settings));
            _scheduler.Post(() => UpdateSettingsCore(settings));
        }

        public void Dispose()
        {
            if (_scheduler is EngineLoop loop && loop.IsEngineThread)
            {
                StopCore();
                return;
            }
            using (var done = new ManualResetEventSlim(false))
            {
                _scheduler.Post(() =>
                {
                    StopCore();
                    done.Set();
                });
                done.Wait(TimeSpan.FromSeconds(2));
            }
        }

        private void StartCore(bool paused)
        {
            if (_running || _stopped)
                return;
            _running = true;
            _paused = paused;
            RebuildIndex();
            _rebaseline = true;
            Poll();
            _focusApp = ResolveForeground(false, out _, out _focusProgram, out int pid);
            if (pid != OwnProcessId)
                _frontApp = _focusApp;
            if (_foreground != null)
                _foreground.Changed += OnForegroundChanged;
            SchedulePoll();
            int disabled = _settings.Applications.Count(a => !a.Enabled);
            string apps = CountText.Of(_settings.Applications.Count, "application");
            if (disabled > 0)
                apps += $" ({disabled} disabled)";
            Log.Info($"Monitoring started: {apps}, {CountText.Of(_settings.Profiles.Count, "profile")}, program starts checked every {_settings.StartPollMs} ms");
            if (_paused)
                Log.Info("Monitoring paused (kept from the last session)");
            Publish();
        }

        private void SetPausedCore(bool paused)
        {
            if (_stopped || _paused == paused)
                return;
            if (!paused && _running)
                Poll();
            _paused = paused;
            if (paused)
            {
                _focusTimer?.Dispose();
                _focusTimer = null;
                foreach (AppState app in _apps.Values)
                {
                    CancelRuns(app, true, "monitoring paused");
                    if (StopReopenWait(app))
                        Log.Info($"{app.Name}: monitoring paused while waiting for it to reopen; Closed is not run");
                }
                Log.Info("Monitoring paused");
            }
            else
            {
                foreach (AppState app in _apps.Values)
                {
                    if (app.Processes.Count > 0 && app.Restart == null && !app.Ignored)
                    {
                        app.Ignored = true;
                        Log.Info($"{app.Name} is running: ignored until it closes");
                    }
                }
                _focusApp = ResolveForeground(false, out _, out _focusProgram, out int pid);
                if (pid != OwnProcessId)
                    _frontApp = _focusApp;
                Log.Info("Monitoring resumed");
            }
            Publish();
        }

        private void UpdateSettingsCore(AppSettings settings)
        {
            if (_stopped)
                return;
            if (_running)
                Poll();
            _settings = settings;
            RebuildIndex();

            foreach (AppState app in _apps.Values.ToList())
            {
                AppEntry entry = settings.FindApplication(app.Entry.Id);
                if (entry == null)
                {
                    DropApp(app);
                    continue;
                }
                app.Entry = entry;
                if (!entry.Enabled && StopReopenWait(app))
                    Log.Info($"{app.Name}: turned off while waiting for it to reopen; Closed is not run");
            }

            foreach (KnownProcess known in _known.Values.ToList())
            {
                if (known.Owner == null)
                {
                    _known.Remove(known.Pid);
                    continue;
                }
                AppEntry match = known.Path == null ? null : Match(known.ExeName, known.Path);
                if (match == null || match.Id != known.Owner.Entry.Id)
                {
                    _known.Remove(known.Pid);
                    DetachProcess(known.Owner, known.Pid);
                }
            }
            if (_running)
            {
                // Programs that a new or changed entry now matches were already running before this change.
                _rebaseline = true;
                Poll();
            }
            Log.Info("Settings updated");
            Publish();
        }

        private void StopCore()
        {
            if (_stopped)
                return;
            _stopped = true;
            _running = false;
            if (_foreground != null)
                _foreground.Changed -= OnForegroundChanged;
            _pollTimer?.Dispose();
            _pollTimer = null;
            _focusTimer?.Dispose();
            _focusTimer = null;
            StopManualRuns();
            foreach (AppState app in _apps.Values)
            {
                CancelRuns(app, true, "AutoTrigger is closing");
                EndRestart(app);
                StopReopenWait(app);
                foreach (TrackedProcess p in app.Processes.Values)
                    p.Watch?.Dispose();
                app.Processes.Clear();
            }
            _known.Clear();
            Log.Info("Monitoring stopped");
        }

        private void RebuildIndex()
        {
            var index = new Dictionary<string, List<IndexEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (AppEntry entry in _settings.Applications)
            {
                if (!entry.Enabled)
                    continue;
                string key = PathMatcher.FileNameKey(entry.Path);
                if (key.Length == 0)
                    continue;
                if (!index.TryGetValue(key, out List<IndexEntry> list))
                    index[key] = list = new List<IndexEntry>();
                list.Add(new IndexEntry { Entry = entry, NormalizedPath = PathMatcher.Normalize(entry.Path) });
            }
            _index = index;
        }

        private void SchedulePoll()
        {
            _pollTimer = _scheduler.Schedule(_settings.StartPollMs, () =>
            {
                _pollTimer = null;
                if (!_running)
                    return;
                try
                {
                    Poll();
                }
                finally
                {
                    // An unexpected error in one pass, logged by EngineLoop, must not stop the detection.
                    SchedulePoll();
                }
            });
        }

        private void Poll()
        {
            try
            {
                _processes.Snapshot(_scan);
                _snapshotErrors = 0;
            }
            catch (Exception ex)
            {
                // Logged once until the list can be read again, so a lasting failure does not flood the log.
                if (_snapshotErrors++ == 0)
                    Log.Error("Cannot list the running programs", ex);
                return;
            }

            bool baseline = _rebaseline;
            _rebaseline = false;
            int generation = ++_generation;
            foreach (ProcessEntry entry in _scan)
            {
                _known.TryGetValue(entry.Pid, out KnownProcess known);
                if (known != null)
                    known.Seen = generation;
                if (string.IsNullOrEmpty(entry.ExeName))
                    continue;
                if (known != null)
                {
                    // A pid that shows another exe name was reused by a new process.
                    if (string.Equals(known.ExeName, entry.ExeName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!known.Resolved)
                            Resolve(known, baseline);
                        continue;
                    }
                    Forget(known);
                }
                if (!_index.ContainsKey(entry.ExeName))
                    continue;
                known = new KnownProcess { Pid = entry.Pid, ExeName = entry.ExeName, Seen = generation };
                _known[entry.Pid] = known;
                Resolve(known, baseline);
            }

            List<KnownProcess> gone = null;
            foreach (KnownProcess known in _known.Values)
            {
                if (known.Seen != generation)
                    (gone ?? (gone = new List<KnownProcess>())).Add(known);
            }
            if (gone != null)
            {
                foreach (KnownProcess known in gone)
                    Forget(known);
            }
        }

        private void Forget(KnownProcess known)
        {
            _known.Remove(known.Pid);
            if (known.Owner != null)
                ProcessExited(known.Owner, known.Pid, known.CreationTime);
        }

        private void Resolve(KnownProcess known, bool baseline)
        {
            ProcessDetails details = null;
            try
            {
                details = _processes.Query(known.Pid);
            }
            catch (Exception ex)
            {
                // Protected or exiting processes cannot be queried; it counts as one attempt.
                Log.Detailed($"{known.ExeName} (pid {known.Pid}): cannot be read ({ex.Message})");
            }
            if (details == null || string.IsNullOrEmpty(details.Path))
            {
                // The path of a process that has just started is sometimes not readable yet; after a few polls it is given up.
                if (++known.Attempts >= MaxQueryAttempts)
                {
                    known.Resolved = true;
                    Log.Detailed($"{known.ExeName} (pid {known.Pid}): its path cannot be read; ignored");
                }
                return;
            }

            known.Resolved = true;
            known.Path = details.Path;
            known.CreationTime = details.CreationTime;
            AppEntry entry = Match(known.ExeName, details.Path);
            if (entry == null)
            {
                Log.Detailed($"{known.ExeName} (pid {known.Pid}) at {details.Path}: not a watched application");
                return;
            }
            AppState app = GetState(entry);
            known.Owner = app;
            AddProcess(app, known, baseline);
        }

        private AppEntry Match(string exeName, string path)
        {
            if (!_index.TryGetValue(exeName, out List<IndexEntry> candidates))
                return null;
            string normalized = PathMatcher.Normalize(path);
            foreach (IndexEntry c in candidates)
            {
                if (!c.Entry.MatchByFileName && string.Equals(c.NormalizedPath, normalized, StringComparison.OrdinalIgnoreCase))
                    return c.Entry;
            }
            foreach (IndexEntry c in candidates)
            {
                if (c.Entry.MatchByFileName)
                    return c.Entry;
            }
            return null;
        }

        private AppState GetState(AppEntry entry)
        {
            if (!_apps.TryGetValue(entry.Id, out AppState app))
                _apps[entry.Id] = app = new AppState { Entry = entry };
            return app;
        }

        private void AddProcess(AppState app, KnownProcess known, bool baseline)
        {
            if (app.Processes.TryGetValue(known.Pid, out TrackedProcess old))
                old.Watch?.Dispose();
            var tracked = new TrackedProcess { Pid = known.Pid, CreationTime = known.CreationTime };
            bool wasRunning = app.Processes.Count > 0;
            app.Processes[tracked.Pid] = tracked;
            tracked.Watch = WatchExit(app, tracked);

            if (wasRunning)
            {
                Log.Detailed($"{app.Name}: one more process, pid {tracked.Pid} ({app.Processes.Count} in all)");
                Publish();
                return;
            }

            if (app.Restart != null && app.Restart.Relaunching)
            {
                Log.Info($"{app.Name}: Restart app, running again, pid {tracked.Pid}");
                EndRestart(app);
                // A launcher may close and reopen a game started without it, as at its first start.
                app.StartedAtMs = _scheduler.NowMs;
                Publish();
                return;
            }

            if (app.ReopenWait != null)
            {
                Reopened(app, known.Path, tracked.Pid);
                return;
            }

            // Started is not fired late for a program that was already running: it would change displays or audio
            // in the middle of a session, and its Closed would have no matching Started.
            if (baseline || _paused)
            {
                app.Ignored = true;
                app.OpenedAt = OpenedAt(tracked.CreationTime);
                app.Pass = null;
                app.PendingLaunch = null;
                Log.Info(baseline
                    ? $"{app.Name} was already running: ignored until it closes"
                    : $"{app.Name} started while monitoring is paused: ignored until it closes");
                Publish();
                return;
            }

            app.Ignored = false;
            app.RestartDone = false;
            app.LaunchPath = known.Path;
            app.LaunchPid = tracked.Pid;
            app.StartedAtMs = _scheduler.NowMs;
            app.OpenedAt = DateTime.UtcNow;
            // The run of a Launch button or desktop shortcut that started it is the last one with actions so far.
            app.Pass = app.PendingLaunch;
            app.PendingLaunch = null;
            Fire(app, EventKind.Started, $", pid {tracked.Pid}{SeenAfter(tracked.CreationTime)}");
        }

        private static DateTime OpenedAt(long creationTime) =>
            creationTime > 0 ? DateTime.FromFileTimeUtc(creationTime) : DateTime.UtcNow;

        private static string SeenAfter(long creationTime)
        {
            if (creationTime <= 0)
                return string.Empty;
            long ms = (DateTime.UtcNow.ToFileTimeUtc() - creationTime) / 10000;
            return ms >= 0 && ms < 60000 ? $", seen {ms} ms after its start" : string.Empty;
        }

        private IDisposable WatchExit(AppState app, TrackedProcess tracked)
        {
            try
            {
                return _processes.WatchExit(tracked.Pid, tracked.CreationTime,
                    () => _scheduler.Post(() => ProcessExited(app, tracked.Pid, tracked.CreationTime)));
            }
            catch (Exception ex)
            {
                // Any failure here only makes the exit known at the next poll instead of at once.
                Log.Detailed($"{app.Name}: pid {tracked.Pid} cannot be watched ({ex.Message}); its exit is seen by the regular check");
                return null;
            }
        }

        private void ProcessExited(AppState app, int pid, long creationTime)
        {
            if (!RemoveProcess(app, pid, creationTime))
                return;
            if (app.Processes.Count > 0)
            {
                Log.Detailed($"{app.Name}: pid {pid} ended ({app.Processes.Count} still running)");
                Publish();
                return;
            }

            if (_focusApp == app)
                _focusApp = null;
            if (_frontApp == app)
                _frontApp = null;

            if (app.Restart != null)
            {
                RestartClosed(app);
            }
            else if (app.Ignored)
            {
                app.Ignored = false;
                Log.Info($"{app.Name} closed (it was ignored); its next start will be followed");
            }
            else if (_paused || !_running)
            {
                Log.Info($"{app.Name} closed while monitoring is paused: no actions");
            }
            else if (ClosedSoon(app, out long afterMs))
            {
                BeginReopenWait(app, afterMs);
            }
            else
            {
                Fire(app, EventKind.Closed, string.Empty);
                return;
            }
            Publish();
        }

        private bool RemoveProcess(AppState app, int pid, long creationTime)
        {
            // The creation time tells the tracked process from a newer one that reuses its pid.
            if (!app.Processes.TryGetValue(pid, out TrackedProcess tracked) || tracked.CreationTime != creationTime)
                return false;
            app.Processes.Remove(pid);
            tracked.Watch?.Dispose();
            if (_known.TryGetValue(pid, out KnownProcess known) && known.Owner == app && known.CreationTime == creationTime)
                _known.Remove(pid);
            return true;
        }

        private void DetachProcess(AppState app, int pid)
        {
            if (!app.Processes.TryGetValue(pid, out TrackedProcess tracked))
                return;
            app.Processes.Remove(pid);
            tracked.Watch?.Dispose();
            if (app.Processes.Count == 0)
            {
                CancelRuns(app, true, "application settings changed");
                EndRestart(app);
                app.Ignored = false;
                if (_focusApp == app)
                    _focusApp = null;
                if (_frontApp == app)
                    _frontApp = null;
            }
        }

        private void DropApp(AppState app)
        {
            CancelRuns(app, true, "application removed");
            EndRestart(app);
            StopReopenWait(app);
            foreach (TrackedProcess p in app.Processes.Values)
                p.Watch?.Dispose();
            app.Processes.Clear();
            foreach (KnownProcess known in _known.Values.Where(k => k.Owner == app).ToList())
                _known.Remove(known.Pid);
            if (_focusApp == app)
                _focusApp = null;
            if (_frontApp == app)
                _frontApp = null;
            _apps.Remove(app.Entry.Id);
        }

        // A focus change with nothing to run comes with every Alt+Tab: a step, not an event of the session.
        private static void LogEvent(bool lifecycle, bool hasActions, string line)
        {
            if (lifecycle || hasActions)
                Log.Info(line);
            else
                Log.Detailed(line);
        }

        private static bool IsFollowed(AppState app) => !app.Ignored && app.Restart == null && app.Processes.Count > 0;

        private void Fire(AppState app, EventKind kind, string detail)
        {
            string reason = $"{app.Name} {EventNames.Of(kind)}";
            bool lifecycle = kind == EventKind.Started || kind == EventKind.Closed;
            // A new Started or Closed replaces the run still going for the previous one; Closed also ends the focus run.
            if (lifecycle)
            {
                Cancel(ref app.LifeRun, reason);
                if (kind == EventKind.Closed)
                    Cancel(ref app.FocusRun, reason);
            }
            else
            {
                Cancel(ref app.FocusRun, reason);
            }

            Profile profile = _settings.FindProfile(app.Entry.ProfileId);
            if (profile == null)
            {
                LogEvent(lifecycle, false, $"{app.Name} {EventNames.Of(kind)}{detail}: no profile assigned");
                Publish();
                return;
            }

            List<PlannedAction> plan = PlanBuilder.Build(_settings, profile, kind);
            LogEvent(lifecycle, plan.Count > 0,
                $"{app.Name} {EventNames.Of(kind)}{detail}: profile '{profile.Name}', {CountText.Of(plan.Count, "action")}");

            if (kind == EventKind.Started && profile.RestartApp)
                ReadLaunchArguments(app);

            var run = new EventRun(_scheduler, _execute, $"{app.Name} / {EventNames.Of(kind)}", reason, kind, profile, plan,
                r => RunFinished(app, r)) { AppId = app.Entry.Id, Origin = RunOrigin.Event };
            if (lifecycle)
                app.LifeRun = run;
            else
                app.FocusRun = run;
            if (kind == EventKind.Started && run.HasActions)
                FollowPass(app, run);
            Begin(run, AppSource(app));
            Publish();
        }

        private void Cancel(ref EventRun run, string reason)
        {
            run?.Cancel(reason);
            run = null;
            CheckWaiting();
        }

        private void CancelRuns(AppState app, bool all, string reason)
        {
            Cancel(ref app.LifeRun, reason);
            if (all)
                Cancel(ref app.FocusRun, reason);
        }

        private void RunFinished(AppState app, EventRun run)
        {
            if (app.LifeRun == run)
                app.LifeRun = null;
            if (app.FocusRun == run)
                app.FocusRun = null;
            if (run.Kind == EventKind.Started && run.Profile.RestartApp && !app.RestartDone
                && IsFollowed(app) && !_paused && _running)
                BeginRestart(app);
            CheckWaiting();
        }

        private void FollowPass(AppState app, EventRun run)
        {
            app.Pass = run;
            run.Changed = r => PublishSoon();
        }

        // Runs report each action; one status update covers all that happen together.
        private void PublishSoon()
        {
            if (_publishSoon)
                return;
            _publishSoon = true;
            _scheduler.Post(() =>
            {
                _publishSoon = false;
                if (!_stopped)
                    Publish();
            });
        }

        private static PassStatus PassOf(EventRun run) => run == null ? null
            : new PassStatus(run.Total, run.Done, run.Succeeded, run.Failed, run.IsFinished, run.Current);

        private void Publish()
        {
            var apps = new List<AppStatus>(_settings.Applications.Count);
            foreach (AppEntry entry in _settings.Applications)
            {
                _apps.TryGetValue(entry.Id, out AppState state);
                bool running = state != null && state.Processes.Count > 0;
                apps.Add(new AppStatus(entry.Id, entry.DisplayName,
                    running,
                    state != null && state.Ignored,
                    state != null && state == _focusApp,
                    running ? state.OpenedAt : default,
                    running && state == _frontApp,
                    running ? PassOf(state.Pass) : null));
            }

            _snapshot = new EngineSnapshot(_running, _paused, apps);
            try
            {
                StateChanged?.Invoke();
            }
            catch (Exception ex)
            {
                // A failing listener must not break the engine thread.
                Log.Error("Status update failed", ex);
            }
        }

        private sealed class AppState
        {
            public AppEntry Entry;
            public readonly Dictionary<int, TrackedProcess> Processes = new Dictionary<int, TrackedProcess>();
            public bool Ignored;
            public EventRun LifeRun;
            public EventRun FocusRun;
            public bool RestartDone;
            public RestartState Restart;
            public string LaunchPath;
            public int LaunchPid;
            public string LaunchArgs;
            public long StartedAtMs;
            public IDisposable ReopenWait;
            // Kept through Wait for it to reopen and Restart app, which continue the session.
            public DateTime OpenedAt;
            public EventRun Pass;
            // A Launch button or desktop shortcut run waiting for its application to start.
            public EventRun PendingLaunch;

            public string Name => Entry.DisplayName;
        }

        private sealed class TrackedProcess
        {
            public int Pid;
            public long CreationTime;
            public IDisposable Watch;
        }

        private sealed class KnownProcess
        {
            public int Pid;
            public string ExeName;
            public bool Resolved;
            public int Attempts;
            public string Path;
            public long CreationTime;
            public AppState Owner;
            public int Seen;
        }

        private sealed class IndexEntry
        {
            public AppEntry Entry;
            public string NormalizedPath;
        }
    }
}
