using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AutoTrigger.Core.Logging;
using AutoTrigger.Core.Model;

namespace AutoTrigger.Core.Engine
{
    public sealed class ActionExecutor : IDisposable
    {
        private const int ClosePollMs = 100;
        public const int KeyHoldMs = 50;
        public const int HeldKeysWaitMs = 1000;

        private readonly IProcessSystem _processes;
        private readonly DisplayActionRunner _displays;
        private readonly WindowsSettingsRunner _windows;
        private readonly IKeyboard _keyboard;
        private readonly SemaphoreSlim _hardware = new SemaphoreSlim(1, 1);
        private readonly CancellationTokenSource _shutdown = new CancellationTokenSource();
        private readonly object _orderLock = new object();
        private readonly int _ownPid;
        private Task _orderTail = Task.FromResult(true);

        public ActionExecutor(IProcessSystem processes, IDisplayHardware displays = null, IAudioHardware audio = null,
            IPowerPlans powerPlans = null, IKeyboard keyboard = null, IScreenSaver screenSaver = null)
        {
            _processes = processes ?? throw new ArgumentNullException(nameof(processes));
            _displays = displays == null ? null : new DisplayActionRunner(displays);
            _windows = new WindowsSettingsRunner(audio, powerPlans, screenSaver);
            _keyboard = keyboard;
            using (Process self = Process.GetCurrentProcess())
                _ownPid = self.Id;
        }

        public Func<IReadOnlyList<DisplayEntry>> DisplayEntries { get; set; }

        public Task<ActionOutcome> ExecuteAsync(ProfileAction action)
        {
            if (_shutdown.IsCancellationRequested)
                return Task.FromResult(ActionOutcome.Cancel("AutoTrigger is closing"));
            switch (action)
            {
                case RunProgramAction run:
                    return Safe(InOrder(() => RunProgram(run)));
                case CloseProgramAction close:
                    return Safe(CloseProgramAsync(close));
                case PressHotkeyAction keys:
                    return Safe(InOrder(() => PressHotkey(keys)));
                case IncludeProfileAction _:
                    return Task.FromResult(ActionOutcome.SkipQuietly("'Reference profile' is resolved before the actions run"));
                case UnknownAction unknown:
                    return Task.FromResult(ActionOutcome.SkipQuietly($"unknown action type '{unknown.TypeName}'"));
                default:
                    if (action.IsHardwareChange)
                        return Safe(Task.Run(() => HardwareAsync(action)));
                    return Task.FromResult(ActionOutcome.Skip($"unsupported action '{action.Type}'"));
            }
        }

        public async Task<T> RunExclusiveAsync<T>(Func<T> work)
        {
            await _hardware.WaitAsync().ConfigureAwait(false);
            try
            {
                return await Task.Run(work).ConfigureAwait(false);
            }
            finally
            {
                _hardware.Release();
            }
        }

        // Run program, close requests and Hotkey keys go out in the order they were asked for, even across runs.
        private Task<T> InOrder<T>(Func<T> work)
        {
            lock (_orderLock)
            {
                Task<T> task = _orderTail.ContinueWith(_ => work(), CancellationToken.None,
                    TaskContinuationOptions.None, TaskScheduler.Default);
                _orderTail = task;
                return task;
            }
        }

        private static async Task<ActionOutcome> Safe(Task<ActionOutcome> task)
        {
            try
            {
                return await task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return ActionOutcome.Cancel("AutoTrigger is closing");
            }
            catch (Exception ex)
            {
                // Any failure becomes a logged outcome; nothing escapes to the engine.
                Log.Detailed("Action error details: " + ex);
                return ActionOutcome.Failure(ex.Message);
            }
        }

        private async Task<ActionOutcome> HardwareAsync(ProfileAction action)
        {
            // One display or Windows settings change at a time, so two profiles never change a monitor half each.
            await _hardware.WaitAsync(_shutdown.Token).ConfigureAwait(false);
            try
            {
                switch (action)
                {
                    case DisplayAction display when _displays != null:
                        return _displays.Run(display, DisplayEntries?.Invoke() ?? new List<DisplayEntry>());
                    case WindowsSettingsAction windows:
                        return _windows.Run(windows);
                    case DisplayAction _:
                        return ActionOutcome.Skip("display changes are not available here");
                    default:
                        return ActionOutcome.Skip($"unsupported action '{action.Type}'");
                }
            }
            finally
            {
                _hardware.Release();
            }
        }

        private ActionOutcome PressHotkey(PressHotkeyAction action)
        {
            if (_keyboard == null)
                return ActionOutcome.Skip("hotkeys are not available here");
            if (action.Keys == null || !action.Keys.IsSet)
                return ActionOutcome.Failure("no keyboard shortcut set");
            string keys = KeyNames.Readable(action.Keys);
            // Keys still held, such as the shortcut that ran the profile, would mix with the keys sent.
            bool released = _keyboard.WaitForHeldKeys(HeldKeysWaitMs);
            // Windows drops keys sent to a window that runs as administrator (UIPI); say so instead of reporting success.
            if (_keyboard.FrontWindowRunsAsAdmin(out string program))
            {
                string front = program == null ? "the window in front" : $"the window in front ({program})";
                return ActionOutcome.Failure($"{keys} not sent: {front} runs as administrator, and Windows blocks keys sent to it");
            }
            _keyboard.Press(action.Keys, KeyHoldMs);
            return ActionOutcome.Success(released ? keys + " sent"
                : $"{keys} sent while Ctrl, Alt, Shift or Windows was still held down after {HeldKeysWaitMs / 1000} s");
        }

        private ActionOutcome RunProgram(RunProgramAction action)
        {
            string path = ExpandPath(action.Path);
            if (path.Length == 0)
                return ActionOutcome.Failure("no program set");

            // Chosen by the user, so not a skipped action: it is logged as a success, not as a warning.
            // Dropped arguments are mentioned, never written: they may hold a password, and logs are attached to bug
            // reports.
            if (action.SkipIfRunning && IsRunning(path))
                return ActionOutcome.Success(string.IsNullOrWhiteSpace(action.Arguments) ? "already running, not started"
                    : "already running, not started; arguments not sent");

            string folder = ProgramFolder(path);
            // Checked again here: a window program must never be started hidden, even if the setting says so.
            bool hidden = action.HideConsole && ConsoleProgram.Is(path);
            StartedProgram started;
            try
            {
                started = _processes.Start(path, action.Arguments ?? string.Empty, folder, action.HoldNext, hidden);
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException || ex is IOException)
            {
                return ActionOutcome.Failure($"cannot start '{path}': {ex.Message}");
            }

            string how = hidden ? " hidden" : string.Empty;
            if (started == null || started.Pid == 0)
                return ActionOutcome.Success("opened" + how, started?.Exited);
            return ActionOutcome.Success($"started{how}, pid {started.Pid}", started.Exited);
        }

        public static string ExpandPath(string path)
        {
            string cleaned = (path ?? string.Empty).Trim();
            if (cleaned.Length >= 2 && cleaned[0] == '"' && cleaned[cleaned.Length - 1] == '"')
                cleaned = cleaned.Substring(1, cleaned.Length - 2).Trim();
            return Environment.ExpandEnvironmentVariables(cleaned);
        }

        public static string ProgramFolder(string path)
        {
            try
            {
                if (!Path.IsPathRooted(path))
                    return null;
                string folder = Path.GetDirectoryName(path);
                return !string.IsNullOrEmpty(folder) && Directory.Exists(folder) ? folder : null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private async Task<ActionOutcome> CloseProgramAsync(CloseProgramAction action)
        {
            CloseRequest request = await InOrder(() => RequestClose(action)).ConfigureAwait(false);
            if (request.Outcome != null)
                return request.Outcome;
            return await FinishCloseAsync(action, request).ConfigureAwait(false);
        }

        private CloseRequest RequestClose(CloseProgramAction action)
        {
            var request = new CloseRequest();
            string target = ExpandPath(action.Target);
            if (target.Length == 0)
            {
                request.Outcome = ActionOutcome.Failure("no program set");
                return request;
            }

            request.ExeName = CloseTargetExeName(target);
            string fullPath = HasFolder(target) ? target : null;
            var running = new List<ProcessEntry>();
            _processes.Snapshot(running);
            foreach (ProcessEntry entry in running)
            {
                if (entry.Pid == _ownPid || !string.Equals(entry.ExeName, request.ExeName, StringComparison.OrdinalIgnoreCase))
                    continue;
                ProcessDetails details = _processes.Query(entry.Pid);
                if (fullPath != null && (details == null || !PathMatcher.SamePath(details.Path, fullPath)))
                    continue;
                request.Instances.Add(details ?? new ProcessDetails { Pid = entry.Pid });
            }

            if (request.Instances.Count == 0)
            {
                request.Outcome = ActionOutcome.Success($"{request.ExeName} was not running");
                return request;
            }

            foreach (ProcessDetails p in request.Instances)
            {
                // WM_CLOSE first, so the program can save and exit on its own; it is ended by force only if asked.
                if (_processes.RequestClose(p.Pid))
                    request.Asked++;
            }
            return request;
        }

        private async Task<ActionOutcome> FinishCloseAsync(CloseProgramAction action, CloseRequest request)
        {
            string exeName = request.ExeName;
            List<ProcessDetails> instances = request.Instances;
            var stopwatch = Stopwatch.StartNew();
            // With Force, the delay is a grace period even when no window could be asked.
            int waitMs = request.Asked > 0 || action.Force ? action.ForceAfterSec * 1000 : 0;
            List<ProcessDetails> remaining = StillRunning(instances);
            while (remaining.Count > 0 && stopwatch.ElapsedMilliseconds < waitMs)
            {
                await Task.Delay(ClosePollMs, _shutdown.Token).ConfigureAwait(false);
                remaining = StillRunning(remaining);
            }

            int closed = instances.Count - remaining.Count;
            if (remaining.Count == 0)
                return ActionOutcome.Success(CountText.Of(closed, "instance") + " closed");

            if (!action.Force)
            {
                string why = request.Asked == 0
                    ? $"{exeName} has no window to close; turn on 'Force' to end it"
                    : $"{CountText.Of(remaining.Count, "instance")} of {exeName} still running after {action.ForceAfterSec} s; 'Force' is off";
                return ActionOutcome.Failure(why);
            }

            var errors = new List<string>();
            foreach (ProcessDetails p in remaining)
            {
                try
                {
                    _processes.Kill(p.Pid, p.CreationTime);
                }
                catch (Win32Exception ex)
                {
                    errors.Add($"pid {p.Pid}: {ex.Message}");
                }
            }
            if (errors.Count > 0)
                return ActionOutcome.Failure($"could not end {exeName} ({string.Join("; ", errors)}). "
                    + "A program run as administrator cannot be ended by AutoTrigger.");
            return ActionOutcome.Success($"{CountText.Of(instances.Count, "instance")} closed, {remaining.Count} forced");
        }

        private List<ProcessDetails> StillRunning(List<ProcessDetails> processes)
        {
            var result = new List<ProcessDetails>();
            foreach (ProcessDetails p in processes)
            {
                if (_processes.IsRunning(p.Pid, p.CreationTime))
                    result.Add(p);
            }
            return result;
        }

        // The program itself is looked for, not its arguments: a launcher already open counts as running.
        private bool IsRunning(string path)
        {
            if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return false;
            string exeName = CloseTargetExeName(path);
            var running = new List<ProcessEntry>();
            _processes.Snapshot(running);
            foreach (ProcessEntry entry in running)
            {
                if (entry.Pid == _ownPid || !string.Equals(entry.ExeName, exeName, StringComparison.OrdinalIgnoreCase))
                    continue;
                ProcessDetails details = _processes.Query(entry.Pid);
                if (details != null && PathMatcher.SamePath(details.Path, path))
                    return true;
            }
            return false;
        }

        public static string CloseTargetExeName(string target)
        {
            string name;
            try
            {
                name = Path.GetFileName(target);
            }
            catch (ArgumentException)
            {
                name = target;
            }
            if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                name += ".exe";
            return name;
        }

        private static bool HasFolder(string target) => target.IndexOf('\\') >= 0 || target.IndexOf('/') >= 0;

        public void Dispose()
        {
            _shutdown.Cancel();
        }

        private sealed class CloseRequest
        {
            public string ExeName;
            public readonly List<ProcessDetails> Instances = new List<ProcessDetails>();
            public int Asked;
            public ActionOutcome Outcome;
        }
    }
}
