using System;
using AutoTrigger.Core.Logging;
using AutoTrigger.Core.Model;

namespace AutoTrigger.Core.Engine
{
    public sealed partial class TriggerEngine
    {
        // Some launchers close their game and open it again as it starts. With Wait for it to reopen, a program
        // that closes this soon after it was detected, or after Restart app started it again, gets as long to
        // come back before Closed runs.
        private bool ClosedSoon(AppState app, out long afterMs)
        {
            afterMs = _scheduler.NowMs - app.StartedAtMs;
            return app.Entry.WaitForReopen && afterMs < app.Entry.ReopenWaitSec * 1000L;
        }

        private void BeginReopenWait(AppState app, long afterMs)
        {
            int seconds = app.Entry.ReopenWaitSec;
            IDisposable wait = null;
            wait = _scheduler.Schedule(seconds * 1000, () =>
            {
                if (app.ReopenWait != wait)
                    return;
                app.ReopenWait = null;
                Fire(app, EventKind.Closed, $" (not reopened within {seconds} s)");
            });
            app.ReopenWait = wait;
            Log.Info($"{app.Name} closed {afterMs} ms after it was detected: waiting up to {seconds} s for it to reopen");
        }

        // Back within the wait: the same session goes on, so neither Closed nor a second Started runs.
        private void Reopened(AppState app, string path, int pid)
        {
            StopReopenWait(app);
            app.LaunchPath = path;
            app.LaunchPid = pid;
            Log.Info($"{app.Name} reopened, pid {pid}: same session, Closed and Started are not run");
            // A Started run that ended while the program was gone could not restart it; it does so now.
            Profile profile = _settings.FindProfile(app.Entry.ProfileId);
            if (profile != null && profile.RestartApp && !app.RestartDone && app.LifeRun == null)
            {
                ReadLaunchArguments(app);
                BeginRestart(app);
                return;
            }
            Publish();
        }

        private static bool StopReopenWait(AppState app)
        {
            if (app.ReopenWait == null)
                return false;
            app.ReopenWait.Dispose();
            app.ReopenWait = null;
            return true;
        }
    }
}
