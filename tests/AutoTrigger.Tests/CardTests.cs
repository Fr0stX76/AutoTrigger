using System;
using System.Diagnostics;
using System.Linq;
using AutoTrigger.Core.Engine;
using AutoTrigger.Core.Model;
using AutoTrigger.Core.Text;

namespace AutoTrigger.Tests
{
    public static partial class Runner
    {
        private static AppStatus StatusOf(FastRig rig, AppEntry app) => rig.Engine.Snapshot.Apps.Single(a => a.Id == app.Id);

        private static void CardPassCounts()
        {
            AppSettings s = NewSettings();
            Profile hdr = AddProfile(s, "HDR VRR");
            hdr.OnStart.Add(Run("/tools/b.exe", 0));
            hdr.OnStart.Add(Run("/tools/c.exe", 0));
            Profile profile = AddProfile(s, "Days Gone Close");
            profile.OnStart.Add(Run("/tools/a.exe", 0));
            profile.OnStart.Add(new IncludeProfileAction { ProfileId = hdr.Id });
            profile.OnStart.Add(Run("/tools/block-d.exe", 0));
            AppEntry app = AddApp(s, "Days Gone", GameExe, profile);
            var rig = new FastRig(s);
            rig.Engine.Start();
            rig.Sched.Advance(10);
            DateTime before = DateTime.UtcNow;
            rig.Ps.Launch(GameExe);
            rig.Sched.Advance(1500);
            AppStatus status = StatusOf(rig, app);
            Check(status.Running, "the application is open");
            Check(status.OpenedAt >= before.AddSeconds(-1) && status.OpenedAt <= DateTime.UtcNow.AddSeconds(1), "opened when detected");
            Check(status.Pass != null, "its Started run is followed");
            Eq(4, status.Pass.Total, "total once the referenced profile is inserted");
            Eq(3, status.Pass.Done, "three actions done");
            Eq(3, status.Pass.Succeeded, "three succeeded");
            Check(status.Pass.Current is RunProgramAction current && current.Path == "/tools/block-d.exe", "the action running");
            Check(!status.Pass.Finished, "not over");
            rig.Blocked["block-d"].SetResult(ActionOutcome.Failure("HDR could not be turned on"));
            rig.Sched.Advance(100);
            status = StatusOf(rig, app);
            Check(status.Pass.Finished, "over");
            Eq(4, status.Pass.Done, "all done");
            Eq(3, status.Pass.Succeeded, "succeeded");
            Eq(1, status.Pass.Failed, "an action logged as an error is a failure");
            Eq(null, status.Pass.Current, "no action running once over");
            rig.Stop();
        }

        private static void CardSkipsAndCancels()
        {
            AppSettings s = NewSettings();
            Profile profile = AddProfile(s, "Game");
            profile.OnStart.Add(Run("/tools/block-quiet.exe", 0));
            profile.OnStart.Add(Run("/tools/block-loud.exe", 0));
            profile.OnStart.Add(Run("/tools/block-last.exe", 0));
            profile.OnStart.Add(Run("/tools/never.exe", 0));
            AppEntry app = AddApp(s, "Days Gone", GameExe, profile);
            var rig = new FastRig(s);
            rig.Engine.Start();
            rig.Sched.Advance(10);
            rig.Ps.Launch(GameExe);
            rig.Sched.Advance(1500);
            rig.Blocked["block-quiet"].SetResult(ActionOutcome.SkipQuietly("already done"));
            rig.Sched.Advance(100);
            rig.Blocked["block-loud"].SetResult(ActionOutcome.Skip("the device is missing"));
            rig.Sched.Advance(100);
            rig.Engine.SetPaused(true);
            rig.Sched.Advance(100);
            rig.Blocked["block-last"].SetResult(ActionOutcome.CancelledByRun());
            rig.Sched.Advance(100);
            AppStatus status = StatusOf(rig, app);
            Eq(1, status.Pass.Succeeded, "a skip with nothing to do succeeded");
            Eq(1, status.Pass.Failed, "a skip logged as an error failed");
            Check(status.Pass.Finished, "a cancelled run is over");
            Eq(2, status.Pass.Succeeded + status.Pass.Failed, "a cancelled action counts as neither");
            rig.Stop();
        }

        private static void CardOpenTimeKept()
        {
            AppSettings s = NewSettings();
            Profile profile = AddProfile(s, "Game");
            profile.OnStart.Add(Run("/tools/a.exe", 0));
            AppEntry app = AddApp(s, "Days Gone", GameExe, profile);
            app.WaitForReopen = true;
            app.ReopenWaitSec = 10;
            AppEntry other = AddApp(s, "Other", OtherGameExe, null);
            FakeProc already = null;
            var rig = new FastRig(s);
            already = rig.Ps.Launch(OtherGameExe);
            rig.Engine.Start();
            rig.Sched.Advance(10);
            AppStatus otherStatus = StatusOf(rig, other);
            Check(otherStatus.Running && otherStatus.Ignored, "already running at the start");
            Eq(DateTime.FromFileTimeUtc(already.Creation), otherStatus.OpenedAt, "opened when its process started");
            Eq(null, otherStatus.Pass, "no run followed");

            FakeProc first = rig.Ps.Launch(GameExe);
            rig.Sched.Advance(1500);
            DateTime opened = StatusOf(rig, app).OpenedAt;
            rig.Ps.Exit(first);
            rig.Sched.Advance(1000);
            Check(!StatusOf(rig, app).Running, "gone while it is awaited");
            rig.Ps.Launch(GameExe);
            rig.Sched.Advance(1500);
            AppStatus status = StatusOf(rig, app);
            Eq(opened, status.OpenedAt, "reopened: the same opening time");
            Check(status.Pass != null && status.Pass.Finished && status.Pass.Total == 1, "and the same run");
            rig.Stop();
        }

        private static void CardLaunchRun()
        {
            AppSettings s = NewSettings();
            Profile own = AddProfile(s, "No Started actions");
            Profile shortcut = AddProfile(s, "Days Gone shortcut");
            shortcut.OnStart.Add(Run("/tools/hdr.exe", 0));
            shortcut.OnStart.Add(Run("/tools/gsync.exe", 0));
            AppEntry app = AddApp(s, "Days Gone", GameExe, own);
            var rig = new FastRig(s);
            rig.Engine.Start();
            rig.Sched.Advance(10);
            rig.Engine.RunProfile(shortcut.Id, EventKind.Started, "desktop shortcut", null, app.Id);
            rig.Sched.Advance(500);
            Eq(null, StatusOf(rig, app).Pass, "nothing shown before the application starts");
            FakeProc game = rig.Ps.Launch(GameExe);
            rig.Sched.Advance(1500);
            AppStatus status = StatusOf(rig, app);
            Check(status.Pass != null && status.Pass.Total == 2 && status.Pass.Finished, "the shortcut run, the last one with actions");

            own.OnStart.Add(Run("/tools/own.exe", 0));
            rig.Engine.UpdateSettings(s);
            rig.Sched.Advance(100);
            rig.Ps.Exit(game);
            rig.Sched.Advance(1500);
            rig.Engine.RunProfile(shortcut.Id, EventKind.Started, "desktop shortcut", null, app.Id);
            rig.Sched.Advance(500);
            game = rig.Ps.Launch(GameExe);
            rig.Sched.Advance(1500);
            Eq(1, StatusOf(rig, app).Pass.Total, "its own Started run comes later and replaces it");

            own.OnStart.Clear();
            rig.Engine.UpdateSettings(s);
            rig.Sched.Advance(100);
            rig.Ps.Exit(game);
            rig.Sched.Advance(1500);
            rig.Ps.Launch(GameExe);
            rig.Sched.Advance(1500);
            Eq(null, StatusOf(rig, app).Pass, "started on its own: no run of an earlier session");
            rig.Stop();
        }

        private static void CardFrontApplication()
        {
            AppSettings s = NewSettings();
            AppEntry game = AddApp(s, "Days Gone", GameExe, null);
            AppEntry other = AddApp(s, "Other", OtherGameExe, null);
            var rig = new FastRig(s);
            rig.Engine.Start();
            rig.Sched.Advance(10);
            FakeProc g = rig.Ps.Launch(GameExe);
            FakeProc o = rig.Ps.Launch(OtherGameExe);
            rig.Sched.Advance(1500);
            rig.Fg.Set(g.Pid);
            rig.Sched.Advance(500);
            Check(StatusOf(rig, game).InFront && StatusOf(rig, game).HasFocus, "the game in front");
            int self;
            using (Process current = Process.GetCurrentProcess())
                self = current.Id;
            rig.Fg.Set(self);
            rig.Sched.Advance(500);
            Check(!StatusOf(rig, game).HasFocus, "the focus events follow AutoTrigger's own window");
            Check(StatusOf(rig, game).InFront, "the page keeps the game in front");
            rig.Fg.Set(99999);
            rig.Sched.Advance(500);
            Check(!StatusOf(rig, game).InFront && !StatusOf(rig, other).InFront, "another program: none in front");
            rig.Fg.Set(o.Pid);
            rig.Sched.Advance(500);
            Check(StatusOf(rig, other).InFront && !StatusOf(rig, game).InFront, "the other application in front");
            rig.Ps.Exit(o);
            rig.Sched.Advance(1500);
            Check(!StatusOf(rig, other).InFront, "closed: no longer in front");
            rig.Stop();
        }

        private static void CardDuration()
        {
            Eq("0 min", TimeText.Duration(TimeSpan.FromSeconds(40)), "less than a minute");
            Eq("12 min", TimeText.Duration(TimeSpan.FromMinutes(12.9)), "whole minutes");
            Eq("1 h 05 min", TimeText.Duration(TimeSpan.FromMinutes(65)), "hours and minutes");
            Eq("10 h 00 min", TimeText.Duration(TimeSpan.FromHours(10)), "whole hours");
            Eq("0 min", TimeText.Duration(TimeSpan.FromMinutes(-3)), "a clock set back");
        }
    }
}
