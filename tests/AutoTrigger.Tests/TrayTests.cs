using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AutoTrigger.Core.Engine;
using AutoTrigger.Core.Json;
using AutoTrigger.Core.Logging;
using AutoTrigger.Core.Model;
using AutoTrigger.Core.Text;

namespace AutoTrigger.Tests
{
    public static partial class Runner
    {
        private static void TrayBadgePriority()
        {
            Eq(TrayBadge.None, TrayStatus.BadgeFor(false, false, 0, false), "nothing to show");
            Eq(TrayBadge.Open, TrayStatus.BadgeFor(false, false, 1, true), "an open application before an update");
            Eq(TrayBadge.Error, TrayStatus.BadgeFor(true, false, 2, true), "an error before everything");
            Eq(TrayBadge.Update, TrayStatus.BadgeFor(false, false, 0, true), "an update alone");
            Eq(TrayBadge.Update, TrayStatus.BadgeFor(false, true, 1, true), "paused: nothing is open");
            Eq(TrayBadge.None, TrayStatus.BadgeFor(false, true, 1, false), "paused with an open application");
            Eq(TrayBadge.Error, TrayStatus.BadgeFor(true, true, 0, false), "paused: the error stays");
        }

        private static void TrayToolTipOrderAndLength()
        {
            Func<int, string> others = n => "Others: " + n;
            Eq("AutoTrigger v2.0.0", TrayStatus.ToolTip("AutoTrigger v2.0.0", null, Array.Empty<string>(), others),
                "the name alone");
            Eq("AutoTrigger v2.0.0 \u00B7 Update 2.0.1\nDays Gone \u00B7 Error\nHandBrake \u00B7 Running",
                TrayStatus.ToolTip("AutoTrigger v2.0.0", "Update 2.0.1", new[] { "Days Gone \u00B7 Error", "HandBrake \u00B7 Running" },
                    others),
                "the name and the update on the first line, then one line per application");
            string shortened = TrayStatus.ToolTip("AutoTrigger", "Update",
                new[] { "Days Gone \u00B7 Error", "HandBrake \u00B7 Running", "Crisis Core \u00B7 Running" }, others, 50);
            Eq("AutoTrigger \u00B7 Update\nDays Gone \u00B7 Error\nOthers: 2", shortened,
                "lines dropped from the end and counted");
            string none = TrayStatus.ToolTip("AutoTrigger", null, new[] { new string('a', 140) }, others);
            Eq("AutoTrigger\nOthers: 1", none, "a line too long for the tooltip is counted");
            string cut = TrayStatus.ToolTip(new string('a', 150), null, Array.Empty<string>(), others);
            Eq(TrayStatus.MaxToolTipLength, cut.Length, "cut to the length Windows keeps");
            Check(cut.EndsWith("\u2026", StringComparison.Ordinal), "cut with an ellipsis");
        }

        private static void ErrorMarkCentered()
        {
            for (int diameter = 12; diameter <= 48; diameter++)
            {
                ErrorMark mark = ErrorMark.For(diameter);
                double half = diameter / 2.0;
                Eq(diameter, 2 * mark.Left + mark.Width, "centered across a dot of " + diameter + " px");
                Eq(diameter, 2 * mark.Top + mark.Height, "centered down a dot of " + diameter + " px");
                Check(mark.Width >= 2 && mark.Gap >= 1 && mark.Bar > mark.Width, "proportions in a dot of " + diameter + " px");
                Check(Math.Pow(half - mark.Left, 2) + Math.Pow(half - mark.Top, 2) <= half * half,
                    "inside a dot of " + diameter + " px");
            }
            ErrorMark tray = ErrorMark.For(20);
            Eq("8 3 4 8 2", $"{tray.Left} {tray.Top} {tray.Width} {tray.Bar} {tray.Gap}", "the dot of a 40 px tray icon");
        }

        private static void TrayToolTipLines()
        {
            Guid game = Guid.NewGuid();
            Guid chat = Guid.NewGuid();
            var errors = new[] { Pair(game, "Days Gone"), Pair(ErrorSummary.AutoTrigger, "AutoTrigger") };
            var open = new[] { Pair(chat, "Discord"), Pair(game, "Days Gone") };
            Eq("Days Gone \u00B7 Error|AutoTrigger \u00B7 Error|Discord \u00B7 Running",
                string.Join("|", TrayStatus.Lines(errors, open, false, "Error", "Running")),
                "errors first, then the open applications; an open application with an error says only error");
            Eq("Days Gone \u00B7 Error|AutoTrigger \u00B7 Error", string.Join("|", TrayStatus.Lines(errors, open, true, "Error", "Running")),
                "paused: nothing is open, the errors stay");
            Eq(0, TrayStatus.Lines(Array.Empty<KeyValuePair<Guid, string>>(), open, true, "Error", "Running").Count,
                "paused without an error: no line");
        }

        private static KeyValuePair<Guid, string> Pair(Guid id, string name) => new KeyValuePair<Guid, string>(id, name);

        private static void ErrorSummaryRules()
        {
            Guid game = Guid.NewGuid();
            Guid editor = Guid.NewGuid();
            var errors = new ErrorSummary();
            Check(!errors.HasErrors, "empty at first");
            errors.Add(game, "Days Gone", "Started \u00B7 HDR VRR \u00B7 Turn on HDR");
            errors.Add(ErrorSummary.AutoTrigger, "AutoTrigger", null);
            Eq(2, errors.Sources.Count, "one line per source");
            Eq(ErrorSummary.AutoTrigger, errors.Sources[0].Id, "the most recent first");
            Eq(0, errors.Sources[0].Lines.Count, "an error without an action adds no action line");
            errors.Add(game, "Days Gone", "Started \u00B7 HDR VRR \u00B7 Turn on HDR");
            errors.Add(game, "Days Gone", "Keyboard shortcut (Started) \u00B7 HDR VRR \u00B7 Turn on HDR");
            Eq(game, errors.Sources[0].Id, "a new error moves its source to the top");
            Eq(2, errors.Sources[0].Lines.Count, "an action line is not listed twice");
            Check(errors.HasError(game) && !errors.HasError(editor), "only sources with an error");
            Check(!errors.Clear(editor), "clearing a source without an error changes nothing");
            Check(errors.Clear(game), "Clear removes the line of a source");
            Check(!errors.HasError(game) && errors.HasErrors, "the other sources stay");
            errors.Add(game, "Days Gone", "Closed \u00B7 Days Gone Close \u00B7 Turn off HDR");
            Eq(1, errors.Sources[0].Lines.Count, "after Clear, a new error starts a new line");
            errors.Clear(game);
            errors.Clear(ErrorSummary.AutoTrigger);
            Check(!errors.HasErrors, "nothing left: no red dot");
        }

        private static void ErrorLines()
        {
            AppSettings s = NewSettings();
            Profile profile = AddProfile(s, "HDR VRR");
            AppEntry app = AddApp(s, "Days Gone", GameExe, profile);
            var action = new RunProgramAction { Path = "/tools/hdr.exe" };
            Func<EventKind, string> eventName = kind => kind == EventKind.Closed ? "Closed" : "Started";
            Func<string, string> profileName = name => name.Length == 0 ? "(unnamed)" : name;
            Func<ProfileAction, string> actionName = a => "Turn on HDR";
            string Line(ErrorOwner owner) => ErrorSummary.LineOf(owner, eventName, profileName, actionName);

            Eq("Started \u00B7 HDR VRR \u00B7 Turn on HDR",
                Line(new ErrorOwner(app.Id, EventKind.Started, RunOrigin.Event, "HDR VRR", action)), "event, profile, action");
            Eq("Closed \u00B7 (unnamed) \u00B7 Turn on HDR",
                Line(new ErrorOwner(app.Id, EventKind.Closed, RunOrigin.CommandLine, string.Empty, action)),
                "the command line names the event; an unnamed profile is named so");
            Eq(Texts.KeyboardShortcutClosed + " \u00B7 HDR VRR \u00B7 Turn on HDR",
                Line(new ErrorOwner(Guid.Empty, EventKind.Closed, RunOrigin.KeyboardShortcut, "HDR VRR", action)),
                "a keyboard shortcut names its event");
            Eq(Texts.LaunchButton + " \u00B7 Days Gone.exe", Line(ErrorOwner.ForLaunch(app.Id, "Days Gone.exe")),
                "a Launch button that runs no profile names its program");
            Eq(Texts.LaunchButton, Line(ErrorOwner.ForLaunch(app.Id, null)), "and nothing more without one");
            Eq("Started \u00B7 HDR VRR \u00B7 " + Texts.RestartApp,
                Line(new ErrorOwner(app.Id, EventKind.Started, RunOrigin.Event, "HDR VRR", null, Texts.RestartApp)),
                "a step that is not an action is named");

            var errors = new ErrorSummary();
            errors.Add(new ErrorOwner(app.Id, EventKind.Started, RunOrigin.Event, "HDR VRR", action), s.Applications,
                eventName, profileName, actionName);
            Eq(app.Id, errors.Sources[0].Id, "an action of an application goes to its line");
            Eq("Days Gone", errors.Sources[0].Name, "named after the application");
            errors.Add(null, s.Applications, eventName, profileName, actionName);
            Check(errors.Sources[0].Id == ErrorSummary.AutoTrigger && errors.Sources[0].Lines.Count == 0,
                "an error without an owner goes to the AutoTrigger line, without an action line");
            errors.Add(new ErrorOwner(Guid.NewGuid(), EventKind.Started, RunOrigin.Event, "HDR VRR", action), s.Applications,
                eventName, profileName, actionName);
            Check(errors.Sources[0].Id == ErrorSummary.AutoTrigger && errors.Sources[0].Lines.Count == 1,
                "an application deleted since: the AutoTrigger line");

            app.Name = "Days Gone Remastered";
            errors.Rename(s.Applications);
            Eq("Days Gone Remastered", errors.Sources[1].Name, "renamed: the new name");
            s.Applications.Remove(app);
            errors.Rename(s.Applications);
            Eq("Days Gone Remastered", errors.Sources[1].Name, "deleted: its last name stays");
        }

        private static void RestartErrorsBelongToTheApplication()
        {
            AppSettings s = NewSettings();
            Profile profile = AddProfile(s, "Game");
            profile.RestartApp = true;
            AppEntry app = AddApp(s, "Days Gone", GameExe, profile);
            var rig = new Rig(s);
            var owners = new List<object>();
            Action<object> onWritten = owners.Add;
            Log.ErrorWritten += onWritten;
            try
            {
                rig.Engine.Start();
                rig.Sched.Advance(10);
                FakeProc game = rig.Ps.Launch(GameExe);
                game.Protected = true;
                rig.Sched.Advance(1100);
                rig.AdvanceUntil(() => owners.OfType<ErrorOwner>().Any());
                var owner = owners.OfType<ErrorOwner>().FirstOrDefault();
                Check(owner != null, "Restart app that cannot end the game logs an error with its owner");
                Check(owner != null && owner.AppId == app.Id && owner.ProfileName == "Game" && owner.Action == null
                    && owner.Step == Texts.RestartApp, "the application, its profile and the step");
            }
            finally
            {
                Log.ErrorWritten -= onWritten;
                rig.Stop();
            }
        }

        private static void NameShownWithoutAName()
        {
            AppSettings s = NewSettings();
            AppEntry app = AddApp(s, string.Empty, GameExe, null);
            Eq(Path.GetFileName(GameExe), app.DisplayName, "no name: the file name of its program");
            app.Name = "Days Gone";
            Eq("Days Gone", app.DisplayName, "its name otherwise");
            app.Name = "  ";
            var rig = new FastRig(s);
            rig.Engine.Start();
            rig.Sched.Advance(10);
            Eq(Path.GetFileName(GameExe), StatusOf(rig, app).Name, "the status page and the tray icon get the same name");
            rig.Stop();
        }

        private static void ShownAsOpenAndHelpSaved()
        {
            var warnings = new List<string>();
            var errors = new List<string>();
            AppSettings old = SettingsJson.Read(JsonValue.Parse(SettingsFixtures.Version160), warnings, errors);
            Check(old.Applications.Count > 0, "applications read");
            Check(old.Applications.TrueForAll(a => a.ShowAsOpen), "missing showAsOpen: shown as open");
            Check(old.ShowHelp, "missing showHelp: help shown");
            Eq(0, errors.Count, "missing values are not errors: " + string.Join(" | ", errors));

            AppSettings s = NewSettings();
            s.ShowHelp = false;
            AddApp(s, "Discord", "C:\\Discord\\Discord.exe", null).ShowAsOpen = false;
            AppSettings back = SettingsJson.Read(JsonValue.Parse(SettingsJson.Write(s).ToJson(true)), warnings, errors);
            Check(!back.ShowHelp, "help turned off is kept");
            Check(!back.Applications[0].ShowAsOpen, "an application not shown as open is kept");
            s.ResetPreferences();
            Check(s.ShowHelp, "Reset to defaults turns help back on");
        }

        private static void EngineReportsFailures()
        {
            AppSettings s = NewSettings();
            Profile hdr = AddProfile(s, "HDR VRR");
            hdr.OnStart.Add(Run("/tools/block-hdr.exe", 0));
            Profile profile = AddProfile(s, "Days Gone Close");
            profile.OnStart.Add(new IncludeProfileAction { ProfileId = hdr.Id });
            AppEntry app = AddApp(s, "Days Gone", GameExe, profile);
            var rig = new FastRig(s);
            var owners = new List<object>();
            Action<object> onWritten = owners.Add;
            Log.ErrorWritten += onWritten;
            try
            {
                rig.Engine.Start();
                rig.Sched.Advance(10);
                rig.Ps.Launch(GameExe);
                rig.Sched.Advance(1500);
                rig.Blocked["block-hdr"].SetResult(ActionOutcome.Failure("HDR could not be turned on"));
                rig.Sched.Advance(100);
                Eq(1, owners.Count, "a failed action is logged as an error");
                var first = owners[0] as ErrorOwner;
                Check(first != null, "with what it belongs to");
                Eq(app.Id, first.AppId, "the application of its event");
                Eq(EventKind.Started, first.Kind, "the event");
                Eq(RunOrigin.Event, first.Origin, "run by the event");
                Eq("HDR VRR", first.ProfileName, "the profile that holds the action, a referenced one included");
                Check(first.Action is RunProgramAction, "the action itself");

                rig.Engine.RunProfile(hdr.Id, EventKind.Started, "keyboard shortcut Ctrl+Alt+H");
                rig.Sched.Advance(100);
                rig.Blocked["block-hdr"].SetResult(ActionOutcome.Failure("HDR could not be turned on"));
                rig.Sched.Advance(100);
                var shortcut = (ErrorOwner)owners[1];
                Eq(Guid.Empty, shortcut.AppId, "a keyboard shortcut has no application: the AutoTrigger line");
                Eq(RunOrigin.KeyboardShortcut, shortcut.Origin, "run by a keyboard shortcut");

                rig.Engine.RunProfile(profile.Id, EventKind.Started, "Launch button of Days Gone", null, app.Id);
                rig.Sched.Advance(100);
                rig.Blocked["block-hdr"].SetResult(ActionOutcome.Failure("HDR could not be turned on"));
                rig.Sched.Advance(100);
                var launch = (ErrorOwner)owners[2];
                Eq(app.Id, launch.AppId, "a launch goes to its application");
                Eq(RunOrigin.Launch, launch.Origin, "run by the Launch button");

                rig.Engine.RunProfileNamed("HDR VRR", EventKind.Started, "command line");
                rig.Sched.Advance(100);
                rig.Blocked["block-hdr"].SetResult(ActionOutcome.Failure("HDR could not be turned on"));
                rig.Sched.Advance(100);
                var command = (ErrorOwner)owners[3];
                Eq(Guid.Empty, command.AppId, "the command line has no application");
                Eq(RunOrigin.CommandLine, command.Origin, "run by the command line");

                Log.Error("Settings could not be saved");
                Check(owners.Count == 5 && owners[4] == null, "any other error is AutoTrigger's own");
            }
            finally
            {
                Log.ErrorWritten -= onWritten;
                rig.Stop();
            }
        }

        private static void ErrorsLoggedByAnAction()
        {
            AppSettings s = NewSettings();
            Profile profile = AddProfile(s, "HDR VRR");
            profile.OnStart.Add(new DisplayAction { Hdr = HdrChange.On });
            var rig = new FastRig(s, (action, cancel) =>
            {
                Log.Error("Monitor 1: HDR is not supported; HDR left off");
                Task.Run(() => Log.Error("Monitor 2: HDR is not supported; HDR left off"), cancel).Wait(cancel);
                return Task.FromResult(ActionOutcome.Success("HDR not supported"));
            });
            var owners = new List<object>();
            Action<object> onWritten = owners.Add;
            Log.ErrorWritten += onWritten;
            try
            {
                rig.Engine.Start();
                rig.Sched.Advance(10);
                rig.Engine.RunProfile(profile.Id, EventKind.Started, "keyboard shortcut Ctrl+Alt+H");
                rig.Sched.Advance(100);
                Eq(2, owners.Count, "both errors logged");
                Check(owners.TrueForAll(o => o is ErrorOwner e && e.Action is DisplayAction), "both belong to the action");
                Log.Error("Settings could not be saved");
                Check(owners[2] == null, "after the action, errors are AutoTrigger's own again");
            }
            finally
            {
                Log.ErrorWritten -= onWritten;
                rig.Stop();
            }
        }
    }
}
