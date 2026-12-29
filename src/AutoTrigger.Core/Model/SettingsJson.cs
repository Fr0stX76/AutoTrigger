using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AutoTrigger.Core.Displays;
using AutoTrigger.Core.Json;
using AutoTrigger.Core.Logging;

namespace AutoTrigger.Core.Model
{
    public static partial class SettingsJson
    {
        private const double MaxWindowSize = 20000;

        // Errors: a setting asked for is not applied (a value replaced by a default, an action that does not
        // run). Warnings: everything is applied, but something is worth knowing (a file from a newer version).
        public static AppSettings Read(JsonValue root, List<string> warnings, List<string> errors = null)
        {
            if (root == null || root.Kind != JsonKind.Object)
                throw new FormatException("The settings file does not contain a JSON object.");
            warnings = warnings ?? new List<string>();
            var read = new Reader(errors);

            int schema = (int)read.Number(root, string.Empty, "schemaVersion", AppSettings.CurrentSchemaVersion, 1, int.MaxValue);
            if (schema > AppSettings.CurrentSchemaVersion)
                warnings.Add($"settings.json was written by a newer version (schema {schema}); unknown parts are ignored.");

            AppSettings settings = ReadPreferences(root, read);
            ReadApplications(root, settings, read);
            ReadProfiles(root, settings, read);
            ReadDisplays(root, settings, read);
            RepairDuplicateIds(settings, warnings);
            RepairLaunches(settings, read.Errors);
            return settings;
        }

        private static AppSettings ReadPreferences(JsonValue root, Reader read)
        {
            string at = string.Empty;
            var settings = new AppSettings
            {
                StartMinimized = read.Flag(root, at, "startMinimized", false),
                CloseToTray = read.Flag(root, at, "closeToTray", false),
                Theme = ParseTheme(read.Choice(root, at, "theme", "auto", "auto", "light", "dark")),
                Language = ReadLanguage(root, read),
                FocusStabilityMs = (int)read.Number(root, at, "focusStabilityMs", AppSettings.DefaultFocusStabilityMs,
                    AppSettings.MinFocusStabilityMs, AppSettings.MaxFocusStabilityMs),
                StartPollMs = (int)read.Number(root, at, "startPollMs", AppSettings.DefaultStartPollMs,
                    AppSettings.MinStartPollMs, AppSettings.MaxStartPollMs),
                LogLevel = ReadLogLevel(root, read),
                MonitoringPaused = read.Flag(root, at, "paused", false),
                CheckForUpdates = read.Flag(root, at, "checkForUpdates", true),
                UpdateCheckHours = (int)read.Number(root, at, "updateCheckHours", AppSettings.DefaultUpdateCheckHours,
                    AppSettings.MinUpdateCheckHours, AppSettings.MaxUpdateCheckHours),
                ShowHelp = read.Flag(root, at, "showHelp", true),
            };
            JsonValue window = read.Object(root, at, "window");
            if (window != null)
            {
                settings.WindowWidth = read.Number(window, "window", "width", 0, 0, MaxWindowSize);
                settings.WindowHeight = read.Number(window, "window", "height", 0, 0, MaxWindowSize);
                settings.ProfilesShown = ReadProfileFilter(window, read);
            }
            return settings;
        }

        private static LogLevel ReadLogLevel(JsonValue root, Reader read)
        {
            JsonValue value = root["logLevel"];
            if (value == null || value.Kind == JsonKind.Null)
                return LogLevel.Error;
            if (value.Kind == JsonKind.String && Log.TryParseLevel(value.AsString(), out LogLevel level))
                return level;
            read.Error("logLevel", value, "is not a log level; errors is used.");
            return LogLevel.Error;
        }

        // Only the shape of a language code is checked; a code AutoTrigger does not have falls back when used.
        private static string ReadLanguage(JsonValue root, Reader read)
        {
            string code = read.Text(root, string.Empty, "language", string.Empty).Trim();
            if (code.Length <= 16 && code.All(c => c < 128 && (char.IsLetter(c) || c == '-')))
                return code;
            read.Error("language", root["language"], "is not a language code; the Windows setting is used.");
            return string.Empty;
        }

        private static ProfileFilter ReadProfileFilter(JsonValue window, Reader read)
        {
            switch (read.Choice(window, "window", "profileFilter", "all", "all", "ungrouped", "group"))
            {
                case "ungrouped":
                    return ProfileFilter.Ungrouped;
                case "group":
                    ProfileFilter group = ProfileFilter.Of(read.Text(window, "window", "profileGroup", string.Empty));
                    if (group.IsGroup)
                        return group;
                    read.Error("window.profileGroup", window["profileGroup"], "is not a group name; all is used.");
                    return ProfileFilter.All;
                default:
                    return ProfileFilter.All;
            }
        }

        private static string ProfileFilterToText(ProfileFilter filter) =>
            filter == null || filter.IsAll ? "all" : filter.IsUngrouped ? "ungrouped" : "group";

        private static void ReadApplications(JsonValue root, AppSettings settings, Reader read)
        {
            foreach ((JsonValue app, string at) in read.Objects(root, string.Empty, "applications"))
            {
                settings.Applications.Add(new AppEntry
                {
                    Id = read.OwnId(app, at, "id"),
                    Name = read.Text(app, at, "name", string.Empty),
                    Path = read.Text(app, at, "path", string.Empty),
                    MatchByFileName = read.Choice(app, at, "matchBy", "path", "path", "fileName") == "fileName",
                    ProfileId = read.Reference(app, at, "profileId"),
                    Enabled = read.Flag(app, at, "enabled", true),
                    Launch = ParseLaunch(read.Choice(app, at, "launch", "program", "none", "program", "profile")),
                    LaunchProfileId = read.Reference(app, at, "launchProfileId"),
                    CustomIcon = read.Flag(app, at, "customIcon", false),
                    WaitForReopen = read.Flag(app, at, "waitForReopen", false),
                    ReopenWaitSec = (int)read.Number(app, at, "reopenWaitSec", AppEntry.DefaultReopenWaitSec,
                        AppEntry.MinReopenWaitSec, AppEntry.MaxReopenWaitSec),
                    ShowAsOpen = read.Flag(app, at, "showAsOpen", true),
                });
            }
        }

        // A launch profile that is gone launches nothing, rather than a profile the user did not choose.
        private static void RepairLaunches(AppSettings settings, List<string> errors)
        {
            foreach (AppEntry app in settings.Applications)
            {
                if (app.Launch != LaunchKind.Profile)
                    continue;
                if (app.LaunchProfileId != Guid.Empty && settings.FindProfile(app.LaunchProfileId) != null)
                    continue;
                app.Launch = LaunchKind.None;
                app.LaunchProfileId = Guid.Empty;
                errors.Add($"Application '{app.DisplayName}': the profile it launches does not exist; it now launches nothing.");
            }
        }

        private static LaunchKind ParseLaunch(string text)
        {
            switch (text)
            {
                case "none": return LaunchKind.None;
                case "profile": return LaunchKind.Profile;
                default: return LaunchKind.Program;
            }
        }

        private static string LaunchToText(LaunchKind launch)
        {
            switch (launch)
            {
                case LaunchKind.None: return "none";
                case LaunchKind.Profile: return "profile";
                default: return "program";
            }
        }

        private static void ReadProfiles(JsonValue root, AppSettings settings, Reader read)
        {
            foreach ((JsonValue item, string at) in read.Objects(root, string.Empty, "profiles"))
            {
                var profile = new Profile
                {
                    Id = read.OwnId(item, at, "id"),
                    Name = read.Text(item, at, "name", string.Empty),
                    Group = read.Text(item, at, "group", string.Empty),
                    RestartApp = read.Flag(item, at, "restartApp", false),
                    Shortcut = ReadShortcut(item, at, "shortcut", read),
                    ClosedShortcut = ReadShortcut(item, at, "closedShortcut", read),
                };
                ReadActions(item, at, "onStart", profile.OnStart, read);
                ReadActions(item, at, "onClose", profile.OnClose, read);
                ReadActions(item, at, "onFocus", profile.OnFocus, read);
                ReadActions(item, at, "onFocusLost", profile.OnBlur, read);
                settings.Profiles.Add(profile);
            }
            ProfileGroups.Normalize(settings.Profiles);
        }

        private static void ReadDisplays(JsonValue root, AppSettings settings, Reader read)
        {
            foreach ((JsonValue display, string at) in read.Objects(root, string.Empty, "displays"))
            {
                settings.Displays.Add(new DisplayEntry
                {
                    Id = read.OwnId(display, at, "id"),
                    LegacyUid = (long)read.Number(display, at, "legacyUid", -1, -1, long.MaxValue),
                    DevicePath = read.Text(display, at, "devicePath", string.Empty),
                    FriendlyName = read.Text(display, at, "friendlyName", string.Empty),
                    Managed = read.Flag(display, at, "managed", true),
                    Known = ReadCapabilities(read.Object(display, at, "known"), Reader.Place(at, "known"), read),
                });
            }
        }

        private static void RepairDuplicateIds(AppSettings settings, List<string> warnings)
        {
            var seen = new HashSet<Guid>();
            foreach (AppEntry app in settings.Applications)
            {
                if (seen.Add(app.Id))
                    continue;
                app.Id = Guid.NewGuid();
                warnings.Add($"Application '{app.Name}' had the same id as another application; it was given a new id.");
            }

            seen.Clear();
            foreach (Profile profile in settings.Profiles)
            {
                if (seen.Add(profile.Id))
                    continue;
                profile.Id = Guid.NewGuid();
                warnings.Add($"Profile '{profile.Name}' had the same id as another profile; it was given a new id.");
            }

            seen.Clear();
            foreach (DisplayEntry display in settings.Displays)
            {
                if (seen.Add(display.Id))
                    continue;
                display.Id = Guid.NewGuid();
                warnings.Add($"Display '{display.FriendlyName}' had the same id as another display; it was given a new id.");
            }
        }

        public static JsonValue Write(AppSettings settings)
        {
            return JsonValue.NewObject()
                .Set("schemaVersion", AppSettings.CurrentSchemaVersion)
                .Set("startMinimized", settings.StartMinimized)
                .Set("closeToTray", settings.CloseToTray)
                .Set("theme", ThemeToText(settings.Theme))
                .Set("language", settings.Language ?? string.Empty)
                .Set("focusStabilityMs", settings.FocusStabilityMs)
                .Set("startPollMs", settings.StartPollMs)
                .Set("logLevel", Log.LevelToText(settings.LogLevel))
                .Set("paused", settings.MonitoringPaused)
                .Set("checkForUpdates", settings.CheckForUpdates)
                .Set("updateCheckHours", settings.UpdateCheckHours)
                .Set("showHelp", settings.ShowHelp)
                .Set("window", JsonValue.NewObject()
                    .Set("width", Math.Round(settings.WindowWidth))
                    .Set("height", Math.Round(settings.WindowHeight))
                    .Set("profileFilter", ProfileFilterToText(settings.ProfilesShown))
                    .Set("profileGroup", settings.ProfilesShown?.IsGroup == true ? settings.ProfilesShown.Group : string.Empty))
                .Set("applications", WriteApplications(settings.Applications))
                .Set("profiles", WriteProfiles(settings.Profiles))
                .Set("displays", WriteDisplays(settings.Displays));
        }

        private static JsonValue WriteApplications(List<AppEntry> applications)
        {
            var list = JsonValue.NewArray();
            foreach (AppEntry app in applications)
            {
                list.Add(JsonValue.NewObject()
                    .Set("id", app.Id.ToString("D"))
                    .Set("name", app.Name ?? string.Empty)
                    .Set("path", app.Path ?? string.Empty)
                    .Set("matchBy", app.MatchByFileName ? "fileName" : "path")
                    .Set("profileId", GuidValue(app.ProfileId))
                    .Set("enabled", app.Enabled)
                    .Set("launch", LaunchToText(app.Launch))
                    .Set("launchProfileId", GuidValue(app.Launch == LaunchKind.Profile ? app.LaunchProfileId : Guid.Empty))
                    .Set("customIcon", app.CustomIcon)
                    .Set("waitForReopen", app.WaitForReopen)
                    .Set("reopenWaitSec", app.ReopenWaitSec)
                    .Set("showAsOpen", app.ShowAsOpen));
            }
            return list;
        }

        private static JsonValue WriteProfiles(List<Profile> profiles)
        {
            var list = JsonValue.NewArray();
            foreach (Profile profile in profiles)
            {
                list.Add(JsonValue.NewObject()
                    .Set("id", profile.Id.ToString("D"))
                    .Set("name", profile.Name ?? string.Empty)
                    .Set("group", ProfileGroups.Clean(profile.Group))
                    .Set("restartApp", profile.RestartApp)
                    .Set("shortcut", WriteShortcut(profile.Shortcut))
                    .Set("closedShortcut", WriteShortcut(profile.ClosedShortcut))
                    .Set("onStart", WriteActions(profile.OnStart))
                    .Set("onClose", WriteActions(profile.OnClose))
                    .Set("onFocus", WriteActions(profile.OnFocus))
                    .Set("onFocusLost", WriteActions(profile.OnBlur)));
            }
            return list;
        }

        private static JsonValue WriteDisplays(List<DisplayEntry> displays)
        {
            var list = JsonValue.NewArray();
            foreach (DisplayEntry display in displays)
            {
                list.Add(JsonValue.NewObject()
                    .Set("id", display.Id.ToString("D"))
                    .Set("legacyUid", display.LegacyUid)
                    .Set("devicePath", display.DevicePath ?? string.Empty)
                    .Set("friendlyName", display.FriendlyName ?? string.Empty)
                    .Set("managed", display.Managed)
                    .Set("known", WriteCapabilities(display.Known)));
            }
            return list;
        }

        private static JsonValue GuidValue(Guid id) => id == Guid.Empty ? JsonValue.Null : JsonValue.FromString(id.ToString("D"));

        private static ThemeMode ParseTheme(string text)
        {
            switch (text)
            {
                case "light": return ThemeMode.Light;
                case "dark": return ThemeMode.Dark;
                default: return ThemeMode.Auto;
            }
        }

        private static string ThemeToText(ThemeMode mode)
        {
            switch (mode)
            {
                case ThemeMode.Light: return "light";
                case ThemeMode.Dark: return "dark";
                default: return "auto";
            }
        }
    }
}
