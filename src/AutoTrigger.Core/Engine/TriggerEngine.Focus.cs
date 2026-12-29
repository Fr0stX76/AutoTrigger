using System;
using System.Diagnostics;
using AutoTrigger.Core.Logging;
using AutoTrigger.Core.Model;

namespace AutoTrigger.Core.Engine
{
    public sealed partial class TriggerEngine
    {
        private const int EmptyFrameChecks = 3;
        private const int EmptyFrameCheckMs = 500;

        private static readonly int OwnProcessId = CurrentProcessId();

        private int _emptyFrameChecks;
        private string _focusProgram;

        private static int CurrentProcessId()
        {
            using (Process self = Process.GetCurrentProcess())
                return self.Id;
        }

        private void OnForegroundChanged()
        {
            _scheduler.Post(() =>
            {
                if (!_running || _paused)
                    return;
                _focusTimer?.Dispose();
                _emptyFrameChecks = 0;
                // Alt+Tab and splash screens move the focus briefly; only a focus that stays FocusStabilityMs counts.
                _focusTimer = _scheduler.Schedule(_settings.FocusStabilityMs, CheckFocus);
            });
        }

        private void CheckFocus()
        {
            _focusTimer = null;
            if (!_running || _paused)
                return;
            AppState app = ResolveForeground(true, out bool emptyFrame, out string program, out int pid);
            // A Store app frame can get the focus before its app is attached to it.
            if (emptyFrame && _emptyFrameChecks < EmptyFrameChecks)
            {
                _emptyFrameChecks++;
                Log.Detailed("Focus: Windows Store app frame without its app yet; checking again");
                _focusTimer = _scheduler.Schedule(EmptyFrameCheckMs, CheckFocus);
                return;
            }
            _emptyFrameChecks = 0;
            bool frontChanged = pid != OwnProcessId && _frontApp != app;
            if (frontChanged)
                _frontApp = app;
            string previousProgram = _focusProgram;
            _focusProgram = program;
            if (app == _focusApp)
            {
                if (frontChanged)
                    Publish();
                return;
            }
            AppState previous = _focusApp;
            _focusApp = app;
            if (previous != null && IsFollowed(previous))
                Fire(previous, EventKind.LostFocus, string.Empty);
            if (app != null && IsFollowed(app))
                Fire(app, EventKind.GotFocus, string.Empty);
            Log.Detailed($"Focus: {FocusName(previous, previousProgram)} -> {FocusName(app, program)}");
            Publish();
        }

        // A program that is not an application is named by its file, so the log shows what took the focus.
        private static string FocusName(AppState app, string program) => app?.Name ?? program ?? "other program";

        private AppState ResolveForeground(bool pollIfUnknown, out bool emptyFrame, out string program, out int pid)
        {
            emptyFrame = false;
            program = null;
            pid = 0;
            if (_foreground == null)
                return null;
            try
            {
                pid = _foreground.GetForegroundProcessId();
            }
            catch (Exception ex)
            {
                // The window in front can close between two calls; that counts as no focus.
                Log.Detailed("Cannot read the foreground window: " + ex.Message);
                return null;
            }
            if (pid == ForegroundIds.EmptyFrame)
            {
                emptyFrame = true;
                return null;
            }
            if (pid <= 0)
                return null;
            // A new window can get the focus before the next poll has seen its process.
            if (pollIfUnknown && !_known.ContainsKey(pid))
                Poll();
            if (!_known.TryGetValue(pid, out KnownProcess known))
            {
                program = ScannedName(pid);
                return null;
            }
            program = known.ExeName;
            return known.Owner != null && known.Owner.Processes.ContainsKey(pid) ? known.Owner : null;
        }

        // Only applications are kept between polls; any other program is found in the last process list.
        private string ScannedName(int pid)
        {
            foreach (ProcessEntry entry in _scan)
            {
                if (entry.Pid == pid)
                    return entry.ExeName;
            }
            return null;
        }
    }
}
