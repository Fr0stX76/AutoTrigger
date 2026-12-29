using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrigger.Core.Displays;
using AutoTrigger.Core.Json;

namespace AutoTrigger.Core.Model
{
    public static partial class SettingsJson
    {
        private const double MaxDisplaySize = 65535;

        private static readonly int[] ColorDepths = { 6, 8, 10, 12, 16 };

        private static void ReadActions(JsonValue profile, string at, string key, List<ProfileAction> target, Reader read)
        {
            foreach ((JsonValue item, string place) in read.Objects(profile, at, key))
                target.Add(ReadAction(item, place, read));
        }

        // An action copied or pasted inside AutoTrigger: nothing to report.
        public static ProfileAction ReadAction(JsonValue json) => ReadAction(json, string.Empty, new Reader(null));

        private static ProfileAction ReadAction(JsonValue json, string at, Reader read)
        {
            string type = read.Text(json, at, "type", string.Empty);
            ProfileAction action;
            switch (type)
            {
                case RunProgramAction.TypeName:
                    action = new RunProgramAction
                    {
                        Path = read.Text(json, at, "path", string.Empty),
                        Arguments = read.Text(json, at, "arguments", string.Empty),
                        HoldNext = read.Flag(json, at, "holdNext", false),
                        HideConsole = read.Flag(json, at, "hideConsole", false),
                        SkipIfRunning = read.Flag(json, at, "skipIfRunning", false),
                        HoldCapSec = (int)read.Number(json, at, "holdCapSec", RunProgramAction.DefaultHoldCapSec,
                            RunProgramAction.MinHoldCapSec, RunProgramAction.MaxHoldCapSec),
                    };
                    break;
                case CloseProgramAction.TypeName:
                    action = new CloseProgramAction
                    {
                        Target = read.Text(json, at, "target", string.Empty),
                        Force = read.Flag(json, at, "force", false),
                        ForceAfterSec = (int)read.Number(json, at, "forceAfterSec", CloseProgramAction.DefaultForceAfterSec,
                            0, CloseProgramAction.MaxForceAfterSec),
                    };
                    break;
                case BringToFrontAction.TypeName:
                    var bring = new BringToFrontAction
                    {
                        Target = read.Text(json, at, "target", string.Empty),
                        AfterStartSec = (int)read.Number(json, at, "afterStartSec", BringToFrontAction.DefaultAfterStartSec,
                            BringToFrontAction.MinAfterStartSec, BringToFrontAction.MaxAfterStartSec),
                        WaitSec = (int)read.Number(json, at, "waitSec", BringToFrontAction.DefaultWaitSec,
                            BringToFrontAction.MinWaitSec, BringToFrontAction.MaxWaitSec),
                    };
                    // The wait counts from the start of the action, so a shorter one would always end too soon.
                    if (bring.WaitSec < bring.AfterStartSec)
                    {
                        read.Errors.Add($"settings.json: {Reader.Place(at, "waitSec")} {bring.WaitSec} is shorter than "
                            + $"afterStartSec {bring.AfterStartSec}; {bring.AfterStartSec} is used.");
                        bring.WaitSec = bring.AfterStartSec;
                    }
                    action = bring;
                    break;
                case IncludeProfileAction.TypeName:
                    action = new IncludeProfileAction { ProfileId = read.Reference(json, at, "profileId") };
                    break;
                case DisplayAction.TypeName:
                    action = ReadDisplayAction(json, at, read);
                    break;
                case WindowsSettingsAction.TypeName:
                case WindowsSettingsAction.AudioTypeName:
                case WindowsSettingsAction.PowerPlanTypeName:
                case WindowsSettingsAction.ScreenSaverTypeName:
                    action = ReadWindowsSettings(json, at, type, read);
                    break;
                case PressHotkeyAction.TypeName:
                    action = new PressHotkeyAction { Keys = ReadKeys(json, at, read) };
                    break;
                default:
                    // Kept as is so that a newer version finds it again, but this version does not run it.
                    read.Error(Reader.Place(at, "type"), json["type"], "is not an action this version runs; the action is kept as is but not run.");
                    return new UnknownAction(type, json) { DelayMs = ReadDelay(json, at, read) };
            }
            action.DelayMs = ReadDelay(json, at, read);
            if (action.CanBeNamed)
                action.Name = read.Text(json, at, "name", string.Empty);
            return action;
        }

        private static int ReadDelay(JsonValue json, string at, Reader read) =>
            (int)read.Number(json, at, "delayMs", 0, 0, ProfileAction.MaxDelayMs);

        private static WindowsSettingsAction ReadWindowsSettings(JsonValue json, string at, string type, Reader read)
        {
            return new WindowsSettingsAction
            {
                PlaybackDevice = read.Text(json, at, "playbackDevice", string.Empty),
                RecordDevice = read.Text(json, at, "recordDevice", string.Empty),
                PlaybackName = read.Text(json, at, "playbackName", string.Empty),
                RecordName = read.Text(json, at, "recordName", string.Empty),
                PlanId = read.Reference(json, at, "planId"),
                PlanName = read.Text(json, at, "planName", string.Empty),
                ScreenSaverOn = type == WindowsSettingsAction.ScreenSaverTypeName
                    ? read.Flag(json, at, "on", true)
                    : ParseOnOff(read.Choice(json, at, "screenSaver", "unchanged", "on", "off", "unchanged")),
            };
        }

        private static string OnOffText(bool? on) => on == null ? "unchanged" : on.Value ? "on" : "off";

        private static bool? ParseOnOff(string text)
        {
            switch (text)
            {
                case "on": return true;
                case "off": return false;
                default: return null;
            }
        }

        // A key code out of range means no key, never the nearest code.
        private static KeyCombination ReadKeys(JsonValue json, string at, Reader read)
        {
            return new KeyCombination
            {
                Ctrl = read.Flag(json, at, "ctrl", false),
                Alt = read.Flag(json, at, "alt", false),
                Shift = read.Flag(json, at, "shift", false),
                Key = (int)read.Number(json, at, "key", 0, 0, 255, nearest: false),
            };
        }

        private static JsonValue WriteKeys(JsonValue json, KeyCombination keys)
        {
            keys = keys ?? new KeyCombination();
            return json.Set("keys", KeyNames.Combination(keys))
                .Set("ctrl", keys.Ctrl)
                .Set("alt", keys.Alt)
                .Set("shift", keys.Shift)
                .Set("key", keys.Key);
        }

        private static KeyCombination ReadShortcut(JsonValue profile, string at, string name, Reader read)
        {
            JsonValue shortcut = read.Object(profile, at, name);
            if (shortcut == null)
                return null;
            KeyCombination keys = ReadKeys(shortcut, Reader.Place(at, name), read);
            return keys.IsSet ? keys : null;
        }

        private static JsonValue WriteShortcut(KeyCombination keys) =>
            keys == null || !keys.IsSet ? JsonValue.Null : WriteKeys(JsonValue.NewObject(), keys);

        private static DisplayAction ReadDisplayAction(JsonValue json, string at, Reader read)
        {
            var display = new DisplayAction
            {
                DisplayId = read.Reference(json, at, "displayId"),
                Hdr = ParseHdr(read.Choice(json, at, "hdr", "unchanged", "on", "off", "unchanged")),
                ColorDepthBpc = ReadColorDepth(json, at, read),
                ColorFormat = read.Choice(json, at, "colorFormat", string.Empty, ColorSetting.Formats),
                DynamicRange = read.Choice(json, at, "dynamicRange", string.Empty, ColorSetting.Ranges),
            };
            JsonValue resolution = read.Object(json, at, "resolution");
            if (resolution != null)
            {
                string place = Reader.Place(at, "resolution");
                display.Width = (int)read.Number(resolution, place, "width", 0, 0, MaxDisplaySize);
                display.Height = (int)read.Number(resolution, place, "height", 0, 0, MaxDisplaySize);
            }
            ReadRefresh(json, at, display, read);
            return display;
        }

        // 0 leaves the color depth unchanged.
        private static int ReadColorDepth(JsonValue json, string at, Reader read)
        {
            JsonValue value = json["colorDepthBpc"];
            if (value == null || value.Kind == JsonKind.Null)
                return 0;
            double bpc = Reader.ParseNumber(value);
            if (bpc == 0 || (ColorDepths.Contains((int)bpc) && bpc == Math.Floor(bpc)))
                return (int)bpc;
            read.Error(Reader.Place(at, "colorDepthBpc"), value, "is not 0, 6, 8, 10, 12 or 16; 0 is used.");
            return 0;
        }

        private static void ReadRefresh(JsonValue json, string at, DisplayAction display, Reader read)
        {
            JsonValue refresh = json["refresh"];
            if (refresh != null && refresh.Kind == JsonKind.String && refresh.AsString() == "max")
            {
                display.RefreshMax = true;
                return;
            }
            if (refresh != null && refresh.Kind == JsonKind.Object)
            {
                string place = Reader.Place(at, "refresh");
                display.RefreshNumerator = (uint)read.Number(refresh, place, "numerator", 0, 0, uint.MaxValue);
                display.RefreshDenominator = (uint)read.Number(refresh, place, "denominator", 1, 1, uint.MaxValue);
                return;
            }
            if (refresh != null && refresh.Kind != JsonKind.Null)
                read.Error(Reader.Place(at, "refresh"), refresh, "is not max or a refresh rate; the refresh rate is left unchanged.");
            double hz = read.Number(json, at, "refreshHz", 0, 0, 1000);
            if (hz > 0)
            {
                display.RefreshNumerator = (uint)Math.Round(hz * 1000);
                display.RefreshDenominator = 1000;
            }
        }

        private static JsonValue WriteActions(List<ProfileAction> actions)
        {
            var list = JsonValue.NewArray();
            foreach (ProfileAction action in actions)
                list.Add(WriteAction(action));
            return list;
        }

        public static JsonValue WriteAction(ProfileAction action)
        {
            if (action is UnknownAction unknown && unknown.Raw != null)
            {
                if (unknown.Raw.Kind != JsonKind.Object)
                    return unknown.Raw;
                var copy = JsonValue.NewObject();
                foreach (KeyValuePair<string, JsonValue> property in unknown.Raw.Properties)
                    copy.Set(property.Key, property.Value);
                return copy.Set("delayMs", unknown.DelayMs);
            }

            var json = JsonValue.NewObject().Set("type", action.Type).Set("delayMs", action.DelayMs);
            if (action.CanBeNamed)
                json.Set("name", action.Name ?? string.Empty);
            switch (action)
            {
                case RunProgramAction run:
                    json.Set("path", run.Path ?? string.Empty)
                        .Set("arguments", run.Arguments ?? string.Empty)
                        .Set("holdNext", run.HoldNext)
                        .Set("hideConsole", run.HideConsole)
                        .Set("skipIfRunning", run.SkipIfRunning)
                        .Set("holdCapSec", run.HoldCapSec);
                    break;
                case CloseProgramAction close:
                    json.Set("target", close.Target ?? string.Empty)
                        .Set("force", close.Force)
                        .Set("forceAfterSec", close.ForceAfterSec);
                    break;
                case BringToFrontAction front:
                    json.Set("target", front.Target ?? string.Empty)
                        .Set("afterStartSec", front.AfterStartSec)
                        .Set("waitSec", front.WaitSec);
                    break;
                case IncludeProfileAction include:
                    json.Set("profileId", GuidValue(include.ProfileId));
                    break;
                case DisplayAction display:
                    json.Set("displayId", GuidValue(display.DisplayId))
                        .Set("hdr", HdrToText(display.Hdr))
                        .Set("resolution", ResolutionValue(display))
                        .Set("refresh", RefreshValue(display))
                        .Set("colorDepthBpc", display.ColorDepthBpc)
                        .Set("colorFormat", display.ColorFormat ?? string.Empty)
                        .Set("dynamicRange", display.DynamicRange ?? string.Empty);
                    break;
                case WindowsSettingsAction windows:
                    json.Set("playbackDevice", windows.PlaybackDevice ?? string.Empty)
                        .Set("recordDevice", windows.RecordDevice ?? string.Empty)
                        .Set("playbackName", windows.PlaybackName ?? string.Empty)
                        .Set("recordName", windows.RecordName ?? string.Empty)
                        .Set("planId", GuidValue(windows.PlanId))
                        .Set("planName", windows.PlanName ?? string.Empty)
                        .Set("screenSaver", OnOffText(windows.ScreenSaverOn));
                    break;
                case PressHotkeyAction hotkey:
                    WriteKeys(json, hotkey.Keys);
                    break;
            }
            return json;
        }

        private static JsonValue ResolutionValue(DisplayAction display)
        {
            if (display.Width <= 0 || display.Height <= 0)
                return JsonValue.Null;
            return JsonValue.NewObject().Set("width", display.Width).Set("height", display.Height);
        }

        private static JsonValue RefreshValue(DisplayAction display)
        {
            if (display.RefreshMax)
                return JsonValue.FromString("max");
            if (display.RefreshNumerator == 0)
                return JsonValue.Null;
            return JsonValue.NewObject()
                .Set("numerator", (long)display.RefreshNumerator)
                .Set("denominator", (long)Math.Max(1u, display.RefreshDenominator));
        }

        private static string HdrToText(HdrChange hdr) => hdr switch
        {
            HdrChange.On => "on",
            HdrChange.Off => "off",
            _ => "unchanged",
        };

        private static HdrChange ParseHdr(string text)
        {
            switch (text)
            {
                case "on": return HdrChange.On;
                case "off": return HdrChange.Off;
                default: return HdrChange.Unchanged;
            }
        }
    }
}
