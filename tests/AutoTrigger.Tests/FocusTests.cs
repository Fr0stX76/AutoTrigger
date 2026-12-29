using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using AutoTrigger.Core.Engine;
using AutoTrigger.Core.Json;
using AutoTrigger.Core.Logging;
using AutoTrigger.Core.Model;

namespace AutoTrigger.Tests
{
    public sealed class FakeWindowFocus : IWindowFocus
    {
        private readonly object _lock = new object();
        private int _checks;
        public readonly Dictionary<int, IntPtr> Windows = new Dictionary<int, IntPtr>();
        public readonly List<int> Asked = new List<int>();
        public readonly List<string> Calls = new List<string>();
        public IntPtr Front;
        public int HiddenChecks;
        public bool AcceptPlain = true;
        public bool AcceptAlt = true;
        public bool AcceptedButStaysBehind;
        public bool Announces = true;
        public bool TripTakesFront = true;
        public bool TripAnnounced = true;
        public bool TripLosesFront;
        public bool TripMinimizes;
        public bool RestoreAnnounced = true;
        public bool RestoreFails;
        public bool Minimized;
        public int ForegroundPid;
        private int _notifications;

        public int Notifications
        {
            get
            {
                lock (_lock)
                    return _notifications;
            }
        }

        public IntPtr MainWindow(int pid)
        {
            lock (_lock)
            {
                Asked.Add(pid);
                if (_checks++ < HiddenChecks)
                    return IntPtr.Zero;
                return Windows.TryGetValue(pid, out IntPtr window) ? window : IntPtr.Zero;
            }
        }

        public bool IsInFront(IntPtr window)
        {
            lock (_lock)
                return Front == window;
        }

        public int FrontProcess()
        {
            lock (_lock)
            {
                if (ForegroundPid != 0)
                    return ForegroundPid;
                foreach (KeyValuePair<int, IntPtr> window in Windows)
                {
                    if (Front != IntPtr.Zero && window.Value == Front)
                        return window.Key;
                }
                return 0;
            }
        }

        public bool IsMinimized(IntPtr window)
        {
            lock (_lock)
                return Minimized;
        }

        public bool BringToFront(IntPtr window, bool withAlt)
        {
            lock (_lock)
            {
                Calls.Add(withAlt ? "alt" : "plain");
                bool accepted = (withAlt ? AcceptAlt : AcceptPlain) && !(Minimized && RestoreFails);
                if (accepted && !(AcceptedButStaysBehind && !withAlt))
                {
                    Front = window;
                    if (Announces || (Minimized && RestoreAnnounced))
                        _notifications++;
                    Minimized = false;
                }
                return accepted;
            }
        }

        public bool RoundTrip(IntPtr window)
        {
            lock (_lock)
            {
                Calls.Add("trip");
                if (!TripTakesFront)
                    return false;
                if (TripAnnounced)
                    _notifications++;
                if (TripMinimizes)
                {
                    Minimized = true;
                    Front = new IntPtr(999);
                    return false;
                }
                Front = TripLosesFront ? new IntPtr(999) : window;
                return !TripLosesFront;
            }
        }
    }

    public static partial class Runner
    {
        private const int TestSecondMs = 20;

        private static ActionExecutor FocusExecutor(FakeProcessSystem procs, FakeWindowFocus focus, IKeyboard keyboard = null)
        {
            var executor = new ActionExecutor(procs, null, null, null, keyboard, null, focus);
            executor.Timing = new FocusTiming
            {
                SecondMs = TestSecondMs,
                WindowPollMs = 5,
                InFrontWaitMs = 20,
                InFrontPollMs = 1,
                AnnounceWaitMs = 20,
                MinimizeWaitMs = 20,
            };
            return executor;
        }

        private static ActionOutcome Bring(FakeProcessSystem procs, FakeWindowFocus focus, string target, int waitSec = 1,
            int afterStartSec = BringToFrontAction.DefaultAfterStartSec)
        {
            using (ActionExecutor executor = FocusExecutor(procs, focus))
            {
                var action = new BringToFrontAction { Target = target, AfterStartSec = afterStartSec, WaitSec = waitSec };
                return executor.ExecuteAsync(action).Result;
            }
        }

        private static long StartedSecAgo(double seconds) => DateTime.UtcNow.ToFileTimeUtc() - (long)(seconds * TestSecondMs * 10000);

        private static void BringToFrontStopped()
        {
            var procs = new FakeProcessSystem(new FakeScheduler());
            var focus = new FakeWindowFocus();
            var action = new BringToFrontAction { Target = "Missing.exe", AfterStartSec = 1, WaitSec = 120 };
            var clock = Stopwatch.StartNew();
            using (ActionExecutor executor = FocusExecutor(procs, focus))
            using (var cancel = new CancellationTokenSource(100))
            {
                ActionOutcome outcome = executor.ExecuteAsync(action, cancel.Token).Result;
                Check(outcome.Result == ActionResult.Cancelled && outcome.ByRun && clock.ElapsedMilliseconds < 120 * TestSecondMs,
                    "its run cancelled: it stops waiting at once: " + outcome.Message + ", " + clock.ElapsedMilliseconds + " ms");
            }

            ActionExecutor closing = FocusExecutor(procs, focus);
            int looked = procs.SnapshotCount;
            System.Threading.Tasks.Task<ActionOutcome> waiting = closing.ExecuteAsync(action);
            SpinWait.SpinUntil(() => procs.SnapshotCount > looked, 5000);
            closing.Dispose();
            ActionOutcome closed = waiting.Result;
            Check(closed.Result == ActionResult.Cancelled && !closed.ByRun && closed.Message == "AutoTrigger is closing",
                "AutoTrigger closing: said so: " + closed.Message);

            FakeProc game = procs.Launch("/apps/notepad.exe");
            game.Creation = StartedSecAgo(0);
            focus = new FakeWindowFocus();
            focus.Windows[game.Pid] = new IntPtr(42);
            procs.AfterQuery = p =>
            {
                if (p == game)
                    procs.Exit(game);
            };
            ActionOutcome early = Bring(procs, focus, "notepad", 30, 60);
            procs.AfterQuery = null;
            Check(early.Result == ActionResult.Failed && early.Message == "notepad.exe was no longer running when the 30 s wait ended",
                "closed while it was waited for: said so: " + early.Message);
        }

        private static void BringToFrontStoppedInQueue()
        {
            var procs = new FakeProcessSystem(new FakeScheduler());
            FakeProc game = procs.Launch("/games/Days Gone/DaysGone.exe");
            var focus = new FakeWindowFocus();
            focus.Windows[game.Pid] = new IntPtr(42);
            using (var gate = new ManualResetEventSlim(false))
            using (var cancel = new CancellationTokenSource())
            using (ActionExecutor executor = FocusExecutor(procs, focus, new FakeKeyboard { Gate = gate }))
            {
                System.Threading.Tasks.Task<ActionOutcome> keys = executor.ExecuteAsync(
                    new PressHotkeyAction { Keys = new KeyCombination { Ctrl = true, Key = 0x31 } });
                Thread.Sleep(200);
                System.Threading.Tasks.Task<ActionOutcome> front = executor.ExecuteAsync(new BringToFrontAction { Target = "DaysGone" }, cancel.Token);
                Thread.Sleep(300);
                cancel.Cancel();
                gate.Set();
                ActionOutcome outcome = front.Result;
                Check(outcome.Result == ActionResult.Cancelled && outcome.ByRun,
                    "cancelled while it waits its turn in the ordered queue: stopped: " + outcome.Message);
                Eq(IntPtr.Zero, focus.Front, "nothing is brought to the front");
                Check(keys.Result.Result == ActionResult.Succeeded, "the keys before it are sent");
            }
        }

        private static void BringToFrontAfterStart()
        {
            var procs = new FakeProcessSystem(new FakeScheduler());
            FakeProc game = procs.Launch("/games/Days Gone/DaysGone.exe");
            game.Creation = StartedSecAgo(0);
            var focus = new FakeWindowFocus();
            focus.Windows[game.Pid] = new IntPtr(42);
            var clock = Stopwatch.StartNew();
            ActionOutcome outcome = Bring(procs, focus, "DaysGone", 5, 1);
            Check(outcome.Result == ActionResult.Succeeded, "brought to the front once it has run 1 s: " + outcome.Message);
            Check(clock.ElapsedMilliseconds >= TestSecondMs - 1 && clock.ElapsedMilliseconds < 50 * TestSecondMs,
                "waited until it had run 1 s: " + clock.ElapsedMilliseconds + " ms");

            focus = new FakeWindowFocus();
            focus.Windows[game.Pid] = new IntPtr(42);
            game.Creation = StartedSecAgo(90);
            clock.Restart();
            outcome = Bring(procs, focus, "DaysGone", 60, 60);
            Check(outcome.Result == ActionResult.Succeeded && clock.ElapsedMilliseconds < 50 * TestSecondMs,
                "already running long enough: at once: " + clock.ElapsedMilliseconds + " ms");

            FakeProc newer = procs.Launch("/games/Days Gone/DaysGone.exe");
            newer.Creation = StartedSecAgo(2);
            focus = new FakeWindowFocus();
            focus.Windows[game.Pid] = new IntPtr(42);
            focus.Windows[newer.Pid] = new IntPtr(43);
            Bring(procs, focus, "DaysGone", 5, 1);
            Eq(new IntPtr(43), focus.Front, "two instances: the newest one is brought to the front");

            focus = new FakeWindowFocus();
            focus.Windows[game.Pid] = new IntPtr(42);
            focus.Windows[newer.Pid] = IntPtr.Zero;
            Bring(procs, focus, "DaysGone", 5, 1);
            Eq(new IntPtr(42), focus.Front, "the newest instance without a window: the one with a window");
            procs.Exit(newer);

            game.Creation = StartedSecAgo(0);
            focus = new FakeWindowFocus();
            focus.Windows[game.Pid] = new IntPtr(42);
            clock.Restart();
            outcome = Bring(procs, focus, "DaysGone", 1, 5);
            Check(outcome.Result == ActionResult.Failed
                && outcome.Message == "DaysGone.exe had not been running for 5 s when the 1 s wait ended",
                "the wait ends first: an error: " + outcome.Message);
            Eq(IntPtr.Zero, focus.Front, "the wait ends first: nothing is brought to the front");

            FakeProc hidden = procs.Launch("/games/Hidden/Hidden.exe");
            hidden.Readable = false;
            focus = new FakeWindowFocus();
            focus.Windows[hidden.Pid] = new IntPtr(7);
            clock.Restart();
            outcome = Bring(procs, focus, "Hidden", 5, 1);
            Check(outcome.Result == ActionResult.Succeeded && clock.ElapsedMilliseconds >= TestSecondMs - 1,
                "start time unreadable: counted from when the action first saw it: " + clock.ElapsedMilliseconds + " ms");
        }

        private static void BringToFront()
        {
            var procs = new FakeProcessSystem(new FakeScheduler());
            FakeProc game = procs.Launch("/games/Days Gone/DaysGone.exe");
            var focus = new FakeWindowFocus();
            focus.Windows[game.Pid] = new IntPtr(42);

            ActionOutcome outcome = Bring(procs, focus, "DaysGone");
            Check(outcome.Result == ActionResult.Succeeded && outcome.Message == "DaysGone.exe brought to the front",
                "brought to the front: " + outcome.Message);
            Eq("plain", string.Join(",", focus.Calls), "a key that does nothing is tried first");
            Eq(new IntPtr(42), focus.Front, "the game's window is in front");

            focus.Calls.Clear();
            outcome = Bring(procs, focus, "DaysGone.exe");
            Check(outcome.Result == ActionResult.Skipped && outcome.Quiet, "already in front: a quiet skip");
            Eq(0, focus.Calls.Count, "already in front: nothing is sent");

            focus.Front = new IntPtr(77);
            focus.ForegroundPid = game.Pid;
            outcome = Bring(procs, focus, "DaysGone");
            Check(outcome.Result == ActionResult.Skipped && outcome.Quiet && focus.Front == new IntPtr(77),
                "another window of the program in front: left in front: " + outcome.Message);

            focus = new FakeWindowFocus { AcceptPlain = false };
            focus.Windows[game.Pid] = new IntPtr(42);
            outcome = Bring(procs, focus, "DaysGone");
            Check(outcome.Result == ActionResult.Succeeded && outcome.Message.EndsWith(", with Alt", StringComparison.Ordinal),
                "refused without Alt: Alt is tried next: " + outcome.Message);
            Eq("plain,alt", string.Join(",", focus.Calls), "then Alt");

            focus = new FakeWindowFocus { AcceptedButStaysBehind = true };
            focus.Windows[game.Pid] = new IntPtr(42);
            outcome = Bring(procs, focus, "DaysGone");
            Check(outcome.Result == ActionResult.Succeeded && focus.Calls.Count == 2,
                "accepted but still behind: Alt is tried next");

            focus = new FakeWindowFocus { AcceptPlain = false, AcceptAlt = false };
            focus.Windows[game.Pid] = new IntPtr(42);
            outcome = Bring(procs, focus, "DaysGone");
            Check(outcome.Result == ActionResult.Failed && outcome.Message.Contains("did not let AutoTrigger bring DaysGone.exe"),
                "refused both ways: an error: " + outcome.Message);
        }

        private static void BringToFrontRoundTrip()
        {
            var procs = new FakeProcessSystem(new FakeScheduler());
            FakeProc game = procs.Launch("/games/Days Gone/DaysGone.exe");
            FakeWindowFocus NewFocus()
            {
                var made = new FakeWindowFocus { Announces = false };
                made.Windows[game.Pid] = new IntPtr(42);
                return made;
            }

            FakeWindowFocus focus = NewFocus();
            ActionOutcome outcome = Bring(procs, focus, "DaysGone");
            Check(outcome.Result == ActionResult.Succeeded && outcome.Message == "DaysGone.exe brought to the front, with a round trip",
                "not announced: a round trip: " + outcome.Message);
            Eq("plain,trip", string.Join(",", focus.Calls), "the round trip comes after the change Windows did not announce");
            Eq(new IntPtr(42), focus.Front, "the game is in front after the round trip");

            focus = NewFocus();
            focus.AcceptPlain = false;
            outcome = Bring(procs, focus, "DaysGone");
            Check(outcome.Message == "DaysGone.exe brought to the front, with Alt and a round trip",
                "Alt and a round trip: both are named: " + outcome.Message);

            focus = NewFocus();
            focus.TripAnnounced = false;
            outcome = Bring(procs, focus, "DaysGone");
            Check(outcome.Result == ActionResult.Failed
                && outcome.Message == "Windows did not announce DaysGone.exe in front, even after a round trip",
                "still not announced: an error: " + outcome.Message);

            focus = NewFocus();
            focus.TripTakesFront = false;
            outcome = Bring(procs, focus, "DaysGone");
            Check(outcome.Result == ActionResult.Failed && outcome.Message.StartsWith("Windows did not announce", StringComparison.Ordinal),
                "the invisible window cannot take the front: an error, the game stays in front: " + outcome.Message);
            Eq(new IntPtr(42), focus.Front, "the game is still in front");

            focus = NewFocus();
            focus.TripLosesFront = true;
            outcome = Bring(procs, focus, "DaysGone");
            Check(outcome.Result == ActionResult.Failed && outcome.Message == "DaysGone.exe lost the front during a round trip",
                "the front is lost: an error: " + outcome.Message);

            focus = new FakeWindowFocus();
            focus.Windows[game.Pid] = new IntPtr(42);
            Bring(procs, focus, "DaysGone");
            Check(!focus.Calls.Contains("trip"), "announced: no round trip");

            focus = NewFocus();
            focus.TripMinimizes = true;
            outcome = Bring(procs, focus, "DaysGone");
            Check(outcome.Result == ActionResult.Succeeded
                && outcome.Message == "DaysGone.exe brought to the front, with a round trip and a restore",
                "minimized by the round trip: restored: " + outcome.Message);
            Check(!focus.Minimized && focus.Front == new IntPtr(42), "the game is restored and in front");

            focus = NewFocus();
            focus.TripMinimizes = true;
            focus.RestoreFails = true;
            outcome = Bring(procs, focus, "DaysGone");
            Check(outcome.Result == ActionResult.Failed
                && outcome.Message == "DaysGone.exe minimized during a round trip and could not be restored",
                "minimized and not restored: an error: " + outcome.Message);

            focus = NewFocus();
            focus.TripMinimizes = true;
            focus.AcceptPlain = false;
            outcome = Bring(procs, focus, "DaysGone");
            Check(outcome.Message == "DaysGone.exe brought to the front, with Alt, a round trip and a restore",
                "three ways: all named: " + outcome.Message);
        }

        private static void BringToFrontWaits()
        {
            var procs = new FakeProcessSystem(new FakeScheduler());
            FakeProc game = procs.Launch("/games/Days Gone/DaysGone.exe");
            var focus = new FakeWindowFocus { HiddenChecks = 2 };
            focus.Windows[game.Pid] = new IntPtr(7);
            var clock = Stopwatch.StartNew();
            ActionOutcome outcome = Bring(procs, focus, "DaysGone", 60);
            Check(outcome.Result == ActionResult.Succeeded, "a window that appears later is waited for");
            Check(clock.ElapsedMilliseconds >= 2 * 5 - 1 && clock.ElapsedMilliseconds < 60 * TestSecondMs,
                "waited only until the window appeared: " + clock.ElapsedMilliseconds + " ms");

            focus = new FakeWindowFocus();
            clock.Restart();
            outcome = Bring(procs, focus, "DaysGone", 1);
            Check(clock.ElapsedMilliseconds >= TestSecondMs - 1, "no window: waits WaitSec");
            Check(outcome.Result == ActionResult.Failed && outcome.Message == "DaysGone.exe showed no window within 1 s",
                "no window: an error: " + outcome.Message);

            outcome = Bring(procs, new FakeWindowFocus(), "Missing", 1);
            Check(outcome.Result == ActionResult.Failed && outcome.Message == "Missing.exe was not running within 1 s",
                "not running: an error: " + outcome.Message);

            outcome = Bring(procs, new FakeWindowFocus(), "  ");
            Check(outcome.Result == ActionResult.Failed && outcome.Message == "no program set", "no program: an error");

            using (var bare = new ActionExecutor(procs))
            {
                outcome = bare.ExecuteAsync(new BringToFrontAction { Target = "DaysGone" }).Result;
                Check(outcome.Result == ActionResult.Skipped && !outcome.Quiet, "not available: a skip that is reported");
            }
        }

        private static void BringToFrontTarget()
        {
            var procs = new FakeProcessSystem(new FakeScheduler());
            FakeProc other = procs.Launch("/other/Game.exe");
            FakeProc game = procs.Launch("/games/Game.exe");
            var focus = new FakeWindowFocus();
            focus.Windows[other.Pid] = new IntPtr(1);
            focus.Windows[game.Pid] = new IntPtr(2);
            Bring(procs, focus, "/games/Game.exe");
            Check(!focus.Asked.Contains(other.Pid), "a full path: another program with the same name is left alone");
            Eq(new IntPtr(2), focus.Front, "a full path: that program is brought to the front");

            Eq(BringToFrontAction.MinWaitSec, new BringToFrontAction { WaitSec = 0 }.WaitSec, "at least 1 s");
            Eq(BringToFrontAction.MaxWaitSec, new BringToFrontAction { WaitSec = 500 }.WaitSec, "at most 120 s");
            Eq(60, new BringToFrontAction().WaitSec, "60 s of wait by default");
            Eq(15, new BringToFrontAction().AfterStartSec, "15 s after its start by default");
            Eq(BringToFrontAction.MinAfterStartSec, new BringToFrontAction { AfterStartSec = 0 }.AfterStartSec, "at least 1 s after its start");
            Eq(BringToFrontAction.MaxAfterStartSec, new BringToFrontAction { AfterStartSec = 90 }.AfterStartSec, "at most 60 s after its start");
        }

        private static void BringToFrontSaved()
        {
            var front = new BringToFrontAction
            {
                Name = "Days Gone in front", Target = "DaysGone.exe", AfterStartSec = 15, WaitSec = 25, DelayMs = 10000,
            };
            var back = (BringToFrontAction)SettingsJson.ReadAction(SettingsJson.WriteAction(front));
            Eq("Days Gone in front", back.Name, "name saved");
            Eq("DaysGone.exe", back.Target, "program saved");
            Eq(15, back.AfterStartSec, "seconds after its start saved");
            Eq(25, back.WaitSec, "seconds saved");
            Eq(10000, back.DelayMs, "delay saved");

            var warnings = new List<string>();
            var errors = new List<string>();
            AppSettings read = SettingsJson.Read(JsonValue.Parse("{\"profiles\":[{\"name\":\"P\",\"onStart\":["
                + "{\"type\":\"bringToFront\",\"target\":\"DaysGone.exe\",\"waitSec\":500}]}]}"), warnings, errors);
            Eq(BringToFrontAction.MaxWaitSec, ((BringToFrontAction)read.Profiles[0].OnStart[0]).WaitSec,
                "seconds out of range take the nearest limit");
            Check(errors.Contains("settings.json: profiles[0].onStart[0].waitSec 500 is outside 1 to 120; 120 is used."),
                "an out-of-range value is an error: " + string.Join(" | ", errors));

            errors.Clear();
            read = SettingsJson.Read(JsonValue.Parse("{\"profiles\":[{\"name\":\"P\",\"onStart\":["
                + "{\"type\":\"bringToFront\",\"target\":\"DaysGone.exe\",\"afterStartSec\":10,\"waitSec\":5}]}]}"), warnings, errors);
            Eq(10, ((BringToFrontAction)read.Profiles[0].OnStart[0]).WaitSec, "a wait shorter than the time after its start is raised");
            Check(errors.Contains("settings.json: profiles[0].onStart[0].waitSec 5 is shorter than afterStartSec 10; 10 is used."),
                "and that is reported: " + string.Join(" | ", errors));

            read = SettingsJson.Read(JsonValue.Parse("{\"profiles\":[{\"name\":\"P\",\"onStart\":["
                + "{\"type\":\"bringToFront\",\"target\":\"DaysGone.exe\"}]}]}"), warnings, errors);
            Eq(BringToFrontAction.DefaultWaitSec, ((BringToFrontAction)read.Profiles[0].OnStart[0]).WaitSec,
                "missing seconds: 60 s");
            Eq(BringToFrontAction.DefaultAfterStartSec, ((BringToFrontAction)read.Profiles[0].OnStart[0]).AfterStartSec,
                "missing seconds after its start: 15 s");
        }

        private static void FocusLogNamesPrograms()
        {
            var s = NewSettings();
            var p = AddProfile(s, "Game");
            AddApp(s, "Focus Named Game", GameExe, p);
            var rig = new Rig(s);
            FakeProc explorer = rig.Ps.Launch("/windows/explorer.exe");
            rig.Fg.Pid = explorer.Pid;
            rig.Engine.Start();
            rig.Sched.Advance(10);
            FakeProc game = rig.Ps.Launch(GameExe);
            rig.Fg.Set(game.Pid);
            rig.Sched.Advance(400);
            FakeProc steam = rig.Ps.Launch("/steam/steamwebhelper.exe");
            rig.Fg.Set(steam.Pid);
            rig.Sched.Advance(400);
            rig.Ps.Exit(game);
            rig.Sched.Advance(100);
            rig.Stop();
            Check(LogHas("Focus: explorer.exe -> Focus Named Game"), "the program the game took the focus from is named");
            Check(LogHas("Focus: Focus Named Game -> steamwebhelper.exe"), "the program that took the focus is named");
            Check(LogHas("[DETAIL]  Focus Named Game gained focus: profile 'Game', 0 actions"), "a focus change with nothing to run is a detail");
            Check(LogHas("[INFO]    Focus Named Game started, pid "), "a start with nothing to run is still information");
        }

        private static bool LogHas(string text)
        {
            var waited = Stopwatch.StartNew();
            do
            {
                using (var stream = new FileStream(Log.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream))
                {
                    if (reader.ReadToEnd().Contains(text))
                        return true;
                }
                Thread.Sleep(50);
            }
            while (waited.ElapsedMilliseconds < 3000);
            return false;
        }
    }
}
