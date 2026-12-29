# AutoTrigger architecture

How the code is organized and how to build it, for anyone who maintains it. Comments in the code explain why, not what: Windows and WPF constraints, engine decisions and traps. Names, tests and this page carry the rest.

In short: the engine reads the list of running programs every 500 ms and follows the window in front. When a watched program starts, closes, or gains or loses the focus, the engine picks its profile and runs the actions of that event, one after the other. The window edits the settings and shows what the engine reports, while keyboard shortcuts and the command line ask the engine to run a profile.

## Projects

| Project | Contents |
| --- | --- |
| `src/AutoTrigger.Core` | Engine, settings model, JSON, log, texts of every language and Windows interop. No user interface. |
| `src/AutoTrigger` | WPF app built in code, without XAML, on [WPF UI](https://github.com/lepoco/wpfui): window, tray, dialogs, keyboard shortcuts, command line. |
| `lang` | One JSON file of texts per language, built into AutoTrigger.Core. |
| `tests/AutoTrigger.Tests` | Console test runner, no test framework. Exit code 0 when every check passes. |

## Threads

| Thread | Owns |
| --- | --- |
| UI thread | Windows, tray, settings edits (`SettingsController`), keyboard shortcuts (`HotkeyService`, `RegisterHotKey` on a message-only window), the focus hook (`ForegroundWatcher`). |
| Engine thread (`EngineLoop`) | All engine state: process detection, focus, event runs, timers. Other threads only `Post` to it. |
| Thread pool | Actions (`ActionExecutor`), the command line server (`CommandServer`), settings saves (`SettingsStore`). |
| Desktop shortcut | One short STA thread per shortcut: the shell's ShellLink object (`WindowsShortcuts`) needs one. |
| Round trip | One short STA thread for the invisible window of a Bring to front round trip (`WindowsWindowFocus`). |
| Icons (`AppIcons`) | Reads program icons and keeps their cache, on its own STA thread. |
| Log writer | Writes `AutoTrigger.log` in batches. |

Rules that keep this safe:

- Engine state is read and changed on the engine thread only. Actions run elsewhere and report back with `Post`.
- Display and Windows settings changes take one shared semaphore: one hardware change at a time.
- Run program, Close program requests, Bring to front and Hotkey keys are sent in the order they were asked for.
- Nothing that can block (pipes, files, network) runs on the engine thread. The UI thread only checks a file the user has just picked in a dialog; a path being typed is read on the thread pool.

## From a process to an action

1. **Detection** (`TriggerEngine`): the process list is read every `StartPollMs`, 500 ms by default (polling is deliberate, see [How it works](#how-it-works)); a new process is matched against the applications by path or file name and fires *Started*. Its exit is signaled by Windows and fires *Closed*. Focus (`TriggerEngine.Focus`) comes from a WinEvent hook and must last the Minimum focus time, 300 ms by default; for Windows Store apps, the app inside the `ApplicationFrameHost` frame is used. *Restart app* is in `TriggerEngine.Restart`; *Wait for it to reopen*, which holds *Closed* for a program that closes soon after it was detected or restarted, in `TriggerEngine.Reopen`.
2. **Plan** (`PlanBuilder`): the profile's actions for the event, with *Reference profile* inlined (8 levels at most, loops refused).
3. **Run** (`EventRun`): actions start one after the other; a delay counts from the end of the previous action; *Hold next* waits for the program to end, up to its cap. Each action gets a `CancellationToken`: a cancelled run stops a Bring to front still waiting for its program, and lets the other actions in progress finish.
4. **Newest takes over** (`TriggerEngine.Runs`): when a run with actions starts, the runs of other applications and of keyboard shortcuts still in progress are hurried: their remaining actions start at once, without delays, and their holds are released. The new run waits for them, 10 s at most. A Bring to front still waiting for its program is not waited for: it goes on alone.
5. **On demand**: a keyboard shortcut, `/started` or `/closed` runs the *Started* or *Closed* actions of a profile, also while monitoring is paused. The Launch button of the Status page, or `/launch` from a desktop shortcut, runs the *Started* actions of the profile chosen in *Launch button*, or starts the application's program.

## How it works

**Starts.** The process list is read with [`NtQuerySystemInformation`](https://learn.microsoft.com/windows/win32/api/winternl/nf-winternl-ntquerysysteminformation). Process start events need administrator rights (ETW), and WMI checks on a timer too, so reading the list directly is the lightest choice: about 0.06% of one CPU core while idle. Focus uses a [`WinEvent` hook](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setwineventhook).

**Display.** The resolution is set with [`SetDisplayConfig`](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setdisplayconfig) and GPU scaling, HDR with [`DisplayConfigSetDeviceInfo`](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-displayconfigsetdeviceinfo), and NVIDIA color with [NVAPI](https://docs.nvidia.com/nvapi/). Only what differs is changed, and a failed step undoes the previous ones. The refresh rates offered are read through DXGI at the resolution of the signal: at start, after each display change, every 5 s while Status or Displays is shown, and on Refresh.

**Windows settings.** The power plan uses [`PowerSetActiveScheme`](https://learn.microsoft.com/windows/win32/api/powersetting/nf-powersetting-powersetactivescheme). An audio device is saved by its Windows ID. When it gets a new one, the connected device with the same name is used, if no other device has that name; of two identical devices, the connected one is used. The screen saver is changed for the current session only.

**Keys and commands.** Hotkey actions use [`SendInput`](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-sendinput), and keyboard shortcuts [`RegisterHotKey`](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-registerhotkey). The command line uses a [named pipe](https://learn.microsoft.com/windows/win32/ipc/named-pipes) (see [Command line](#command-line)).

**Close program** asks the program's windows to close, its hidden ones when none is visible, as `taskkill` does without `/F`.

**Bring to front** calls [`SetForegroundWindow`](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setforegroundwindow) on the largest visible window of the program, in its newest instance that has one, once that instance has run as long as set in **Once it has run for** (its start time comes from `GetProcessTimes`), unless a window of the program is already in front. Windows accepts it from a program in the background only in some cases. AutoTrigger first sends, through `SendInput`, a key that Windows assigns to nothing (0xE8); if the window is still behind, it presses Alt, which the [`LockSetForegroundWindow`](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-locksetforegroundwindow) documentation names as allowing a change of the window in front. Windows can make that change without sending `EVENT_SYSTEM_FOREGROUND`, and programs that follow the focus with a WinEvent hook, AutoTrigger included, then miss it. AutoTrigger counts the notifications its own hook receives; when none arrives within 500 ms, it brings a fully transparent tool window to the front, gives the front back from it, since Windows lets the program in front do that, and destroys it. Windows announces those changes. If the program minimizes itself within half a second, as a game in exclusive full screen can when it loses the front, it is restored and brought to the front again.

**Start with Windows** uses the current user's [`Run` key](https://learn.microsoft.com/windows/win32/setupapi/run-and-runonce-registry-keys). The update check reads the number of the latest release from the [GitHub API](https://docs.github.com/en/rest/releases/releases#get-the-latest-release), shortly after start and then every 4 h by default.

## User interface

The window, pages and dialogs are built in C#, without XAML, on WPF UI. The whole app compiles and reads as C#, and each page builds its layout in short `Build` methods such as `BuildDisplaysCard`.

- `Kit`: the shared controls (buttons, fields, switches, lists) and their WPF UI styles. Its own icons are drawn as paths; the icons of action types and events in **Profiles** are Fluent icons of WPF UI (`Kit.Symbol`), in their 16 px design, the size they are shown at, so that they stay sharp at 100 % scaling.
- `PageColumns`: the frame of the pages in two columns (Status, Profiles, Settings): margins, a heading over each column, and each column scrolling on its own. Each page sets its column widths.
- `Spacing`: the spacing scale (4, 8, 12, 16, 24, 32, plus 18 between form fields) and the page, panel and list margins. Margins use these names; one-off values stay as numbers where they are used.
- `Res`: theme brushes and text, so light and dark themes follow Windows.
- `TabStrip`, `ListRow` and `ChoiceButton` draw their selection themselves, so each has an automation peer that tells screen readers which one is selected (SelectionItem pattern).
- `DropDowns`, `WindowPlacement`, `DialogFit`: list placement and dialog position, as Windows 11 does them.
- `Help` and `CutText`: one tooltip for each line. The help sentence of an option is attached to the area of its line (`Help.Attach`) and to its control as `AutomationProperties.HelpText`. When the tooltip opens, it shows the full text of a cut label, in bold when help follows, then the help. **Show help in tooltips** off leaves only the cut text; screen readers keep the help either way.
- Tray icon: `TrayStatus` (Core) chooses the dot, red first, then green, then blue, never green while paused, and builds the tooltip within the 127 characters Windows keeps: the name, version and update on the first line, then one line per application (`TrayStatus.Lines`), errors first, the most recent first, then the open ones, each once; lines that do not fit are dropped from the end and counted on a last line. The red dot shows while `ErrorSummary` (Core) holds a line. Each icon with a dot is drawn once per state, pixel by pixel, and again when the size of tray icons changes, read from the DPI of the monitor that holds the taskbar: that monitor has its new DPI when Windows announces a change, the taskbar window only once Explorer has handled it. The colors are fixed, and the red dot carries an exclamation mark from 24 px; at 16 and 20 px, color alone tells the dots apart and the tooltip says it in words. `ErrorMark` (Core) sizes the mark in whole pixels, with the parity of the dot, so that it is centered at every size.
- Error summary: `ErrorSummary` (Core) holds one line per source, an application or AutoTrigger (`Guid.Empty`), the most recent first, each with its action lines without duplicates; only **Clear** removes one. Every error written to the log comes with its owner (`Log.ErrorWritten`), or none. `EventRun` logs each failure with an `ErrorOwner`: the application, the event, where the run comes from (`RunOrigin`), the profile that holds the action and the action. The errors an action logs while it runs get the same owner through `Log.BeginOwner`, an `AsyncLocal` that follows the tasks the action starts, and *Restart app* and the Launch button give their own. An error without an owner, or of a run without an application, goes to the AutoTrigger line. The app adds each error on the UI thread, and `ErrorSummary` composes its line with the names of events, profiles and actions that the window gives. `MarkDot` draws the 12 px dot of an application at every icon size, red with the exclamation mark of the tray icon (`ErrorMark`); one set of guidelines, whole device pixels apart, puts the dot and the mark on the pixel grid together.
- Current application (`StatusPage.Current`) is drawn from `EngineSnapshot`. Each `AppStatus` carries `OpenedAt` (the detection, kept through *Wait for it to reopen* and *Restart app*; the start of the process for an application found running), `InFront` (`TriggerEngine._frontApp`, which AutoTrigger's own window does not take, while the focus events follow the real focus) and `Pass`, the last *Started* run with actions, counted by `EventRun` (`Done`, `Succeeded`, `Failed`, `Current`). A Launch button or desktop shortcut passes its application to `RunProfile`, so its run shows once the application starts, unless the application's own profile then runs *Started* actions. Runs report each action, and the engine publishes once for all that happen together (`PublishSoon`). The times move on with the 5 s timer that reads the displays again while the page is shown.
- The process names itself `AutoTrigger.7f3c1d2e` on the taskbar (AppUserModelID), so a window started by a desktop shortcut of a game keeps AutoTrigger's icon instead of the shortcut's.

## Settings

- `%LOCALAPPDATA%\AutoTrigger\settings.json`, saved 500 ms after a change through a temporary file and `File.Replace`.
- Imported icons (`CustomIconStore`) are in `custom-icons`, apart from the icon cache, which earlier versions clean. Each is an .ico of PNG images named after the application ID and a hash of its content: a new icon gets a new path, since Windows keeps shortcut icons by path. `customIcon` in the application says one exists. The window writes it when the application is saved, so Cancel changes nothing.
- The window edits `SettingsController.Current`; the engine receives a copy 300 ms after the last change.
- Unknown action types are kept unchanged, but not run. Older types (`audio`, `powerPlan`, `screenSaver`) are read as `windowsSettings`.
- Reading settings.json (`SettingsJson.Reader`): a value that is there but cannot be used takes its default and is logged as an error with its place in the file, since the setting asked for is not applied; so is an unknown action type. A missing value is not an error: earlier versions did not write every key. A warning means everything was applied but is worth knowing, such as a file from a newer version or a duplicate ID that got a new one.
- A profile group is only a name (`group` of each profile, `ProfileGroups`): it exists while one profile has it, and two names that differ only by case are one group. The engine never reads it. The group listed by the Profiles page is saved with the window size (`profileFilter`, `profileGroup`).
- A file that cannot be parsed is set aside and AutoTrigger starts empty. A file that cannot be opened, or set aside, is never written over. Neither is a file that an error of AutoTrigger itself keeps from being read: it stays in place, so that a corrected version reads it.
- At start, only the 3 most recent copies of each kind are kept (`settings.before-import-*`, `settings.invalid-*`), and cached icons of programs no longer listed are removed, as are imported icons of applications no longer listed.

## Languages

- `lang/en.json` holds every text of the window under a key; `Texts` (in `AutoTrigger.Core.Text`) has one member per key, and a text with values is a method whose parameters are its `{placeholders}`. The tests check that the two match.
- The other files of `lang` translate the same keys. A text that is missing, empty, unknown or without the same placeholders as English is left out, and English is shown instead.
- The language is read once at start: the setting (`language` in settings.json), otherwise the Windows display language, otherwise English. A file of the same name in `%LOCALAPPDATA%\AutoTrigger` replaces texts of the built-in one, so translators see their changes without building; the log says what was used or left out.
- A message the engine or the settings code shows to the user is a `Note`: the window renders it in the active language, the log in English. The log is written in English; only error details that come from Windows or .NET (an exception message) can be in the language of Windows or of the window.
- Layouts never assume the English width: label columns size to their longest label, a control in Settings moves under its label when there is no room beside it, and a text that still does not fit ends with an ellipsis and shows in full in its tooltip (`CutText`), choices of a combo box included. `"language": "pseudo"` in settings.json shows every text accented and 40% longer, to find texts that are cut or not translated.
- Changing the language restarts AutoTrigger: the new process gets `/restarted <pid>`, waits for the old one to close, then opens on Settings.
- Translators work only in `lang`: see [TRANSLATING.md](TRANSLATING.md).

## Command line

A second `AutoTrigger.exe` with `/pause`, `/resume`, `/toggle`, `/started "Name"`, `/closed "Name"` or `/launch <application id>` sends one line through the named pipe `AutoTrigger.7f3c1d2e.Commands.<session>` and waits for one line back. The pipe is local and open to the current user only; when AutoTrigger runs as administrator, only to programs that also run as administrator, so that a program without elevation cannot make it act with administrator rights. The server keeps a single instance for the whole session, so no other program can take the name. It drops a silent client after 5 s and answers within 10 s.

## Build

Use Visual Studio 2026 with the **.NET desktop development** workload. From a Developer Command Prompt:

```
msbuild AutoTrigger.sln -restore -p:Configuration=Release -p:EnableNETAnalyzers=true -p:AnalysisLevel=latest-recommended -p:AnalysisLevelSecurity=latest-all -p:AnalysisLevelReliability=latest-all
```

The program is written to `out\Release`. [WPF UI](https://github.com/lepoco/wpfui) 4.3.0 comes from NuGet on the first build. The tests are written to `out\Tests`: run `AutoTrigger.Tests.exe`, where exit code 0 means they all passed. GitHub builds every change with the same command, warnings treated as errors, and runs the tests.

## Tests

`AutoTrigger.Tests.exe` runs the engine against fakes (process list, scheduler, foreground window, hardware) and checks settings JSON (including files written by earlier versions), display change order, keyboard shortcut rules and the command line through a private pipe. Bring to front runs there with its waits shortened (`ActionExecutor.Timing`), so the suite takes seconds.

## Conventions

- Texts of the window are in `lang/en.json`, read through `Texts`; nothing shown in the window is written in the code. Log messages are written where they are produced, in English.
- Log levels: an error when something asked for is not applied or not done (a setting, an action, a click); a warning when everything was applied but something is worth knowing (the nearest mode, a file from a newer version); Detailed for the steps, and for a skip that had nothing to do (`ActionOutcome.SkipQuietly`). A problem known when the settings are loaded is logged once, at load; a problem while running is logged each time, since the situation can change.
- Windows 11 conventions for controls, wording and spacing.
- No administrator rights. The only network access is `UpdateCheck`: one HTTPS GET to the GitHub API, no redirect, size and time limits, and it can be turned off in Settings. The release page it opens is built from the checked version, never taken from the response.
- Errors: `catch (Exception)` only where an exception must never escape (window procedures, background threads, actions, startup and exit) or around drivers, COM and third-party code (WPF UI, GDI+), whose exceptions are not documented. Everywhere else, only the documented exceptions are caught. Caught failures are logged, unless a fallback is the expected outcome.
