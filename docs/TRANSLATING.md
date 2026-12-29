# Translating AutoTrigger

Every text of the window is in one file per language in the [`lang`](../lang) folder. Fixing a translation means editing that file: no code, no build.

English (`en.json`) is the reference. French (`fr.json`) was reviewed by the author. The other languages were translated with AI, using the words of Windows in each language, and have not been reviewed by native speakers yet. Corrections are welcome.

## Languages

One file per language, named by its code. Regional variants share one file.

| Code | Language | Code | Language |
|---|---|---|---|
| `bg` | Bulgarian | `ko` | Korean |
| `ca` | Catalan | `lt` | Lithuanian |
| `cs` | Czech | `lv` | Latvian |
| `da` | Danish | `nb` | Norwegian (Bokmal, also used for Nynorsk) |
| `de` | German | `nl` | Dutch |
| `el` | Greek | `pl` | Polish |
| `en` | English (reference) | `pt` | Portuguese (Brazil, also used in Portugal) |
| `es` | Spanish | `ro` | Romanian |
| `et` | Estonian | `ru` | Russian |
| `eu` | Basque | `sk` | Slovak |
| `fi` | Finnish | `sl` | Slovenian |
| `fr` | French | `sr-Latn` | Serbian (Latin) |
| `gl` | Galician | `sv` | Swedish |
| `hr` | Croatian | `th` | Thai |
| `hu` | Hungarian | `tr` | Turkish |
| `id` | Indonesian | `uk` | Ukrainian |
| `it` | Italian | `vi` | Vietnamese |
| `ja` | Japanese | `zh-Hans` | Chinese (Simplified) |
| | | `zh-Hant` | Chinese (Traditional) |

## Try a correction in AutoTrigger

1. Create a file named after the language in `%LOCALAPPDATA%\AutoTrigger`, next to `settings.json`, for example `de.json`.
2. Put only the corrected texts in it, with the same keys as in `lang`:

   ```json
   {
     "Save": "Speichern",
     "ActionCount": "Aktionen: {count}"
   }
   ```

3. Choose the language in **Settings**, then restart AutoTrigger. The texts of the file replace the built-in ones; every other text stays as built in.
4. **Open log** in **Settings** shows how many texts of the file were used and why any were ignored, for example a missing comma or a missing `{count}`.

Delete the file once the correction is part of a release.

## Send a correction

- **Pull request**: on GitHub, open the file in `lang`, choose the pencil icon, change the texts, and propose the change. The tests check every file: keys, `{placeholders}` and JSON.
- **Issue**: give the language, the key and the corrected text.

## Rules

- Change only the text on the right. The key on the left must stay as it is.
- Keep every `{placeholder}` with the same name; it can move in the sentence. A text that misses one, or adds an unknown one, is ignored and English is shown instead.
- `\n` is a line break. A `"` inside a text is written `\"`.
- Keep these names as they are: AutoTrigger, AutoActions, Windows, Microsoft Store, HDR, NVIDIA, settings.json, UserSettings.json, Ctrl, Alt, Shift, AltGr, UID.
- Use the words of Windows in that language first: the Settings app, Control Panel, File Explorer. When Windows has no word for it, use the common and simplest one.
- Address the user the way Windows does in that language.
- Texts may be longer than in English: the window makes room for them. If a text is still cut, it ends with an ellipsis and shows in full in its tooltip; please report it.
- Units (ms, s, min, h, Hz) are added by the program and are not translated.

## Texts that need context

| Keys | Where they appear |
|---|---|
| `Monitoring`, `Status` | Status page: `Monitoring` is the heading of the cards on the right, `Status` the row of the monitoring switch. `Monitoring` is also a column of the Applications page. |
| `TabDisplays` | Name of the Displays page, also the heading of the Displays card of the Status page. |
| `StatusHdrOn`, `StatusHdrOff` | Status page, value of the HDR row. |
| `StatusMonitoringOn`, `StatusMonitoringOff` | Status page, value of the Status row: monitoring on or off. |
| `StatusNoApplication`, `StatusNoProfile`, `StatusNoShortcuts` | Status page: `StatusNoApplication` stands in the list of applications when none has something to launch; `StatusNoProfile` follows `ProfileOf` for an application without a profile; `StatusNoShortcuts` is the value of Keyboard shortcuts. |
| `CurrentApplication`, `NoApplicationOpen` | Status page: `CurrentApplication` is the heading of the card that shows the errors and the open applications; `NoApplicationOpen` fills the card when none is open. |
| `InFront` | Status page, next to the open application whose window was in front last: a state, not the event `EventGotFocus`, although the words can be the same. |
| `RunningFor`, `ProfileOf`, `ActionsDone`, `ActionResults` | Status page, lines of an open application. `{time}` is how long it has been open, such as 12 min or 1 h 05 min, with units added by the program; use the word of `AppRunning`. `{name}` is a profile name, shown as a link. `ActionsDone` counts the Started actions done, such as 6 / 7; `ActionResults` follows once they are over. Keep the form "label: number" of `ActionCount`. |
| `ApplicationMonitoringOn`, `ApplicationMonitoringOff` | Applications page, monitoring of one application. |
| `LaunchButton`, `LaunchNone` | Applications page and application window: what the Launch button of the Status page runs. `LaunchButton` names that button, as in the Status page; `LaunchNone` is the choice with no button. |
| `CreateDesktopShortcut`, `ShortcutFailed` | Status page, right-click menu of an application, and its error message. The shortcut is a file on the desktop: use the word of Windows for it, not the one for a keyboard shortcut. |
| `NoDesktopFolder`, `ShortcutNamesTaken` | The `{reason}` of `ShortcutFailed`, after a colon. |
| `Group`, `AllProfiles`, `NoGroup` | Profiles page: `Group` labels the list above the profiles, which shows all of them, one group, or those without a group, and the field of the same name in the profile. |
| `NewGroupChoice`, `NewGroup`, `RenameGroup`, `GroupNameTaken` | `NewGroupChoice` is the last choice of the Group field and opens a window titled `NewGroup`; `RenameGroup` names the pencil button next to the Group list and titles its window. `GroupNameTaken` shows under the name when another group has it. |
| `ProfileNone`, `ArgumentsNone` | No profile for an application; no arguments for a program. |
| `DeleteProfileConfirm`, `DeleteApplicationConfirm` | The question asked after Delete on the Profiles and Applications pages, in a window titled `Delete`, with the buttons `Delete` and `Cancel`. |
| `MoveLeft`, `MoveRight` | Profiles page, right-click menu of an action: the action takes the place before or after it, so it runs earlier or later. Followed by their keys, Alt+Left and Alt+Right. |
| `SkipIfRunningHint` | Run program window, under `SkipIfRunning` while it is on. It names the button `ChooseRunning`: use the same words, quoted as a setting is quoted in `ImportAutoStart`. |
| `SkipIfRunningArguments` | Run program window, under the arguments while `SkipIfRunning` is on: a program already running does not get them. The arguments are the unnamed subject. It names `SkipIfRunning`: use the same words, quoted as in `SkipIfRunningHint`. |
| `WaitForReopen`, `WaitForReopenHint` | Application window: `WaitForReopen` labels a switch followed by a number of seconds; the hint is always shown under them. It names the event `EventClosed`: use the same words, quoted as in `SkipIfRunningHint`. |
| `...Unchanged`, `HdrChoiceOn`, `HdrChoiceOff`, `ScreenSaverChoiceOn`, `ScreenSaverChoiceOff` | Choices in an action, for the setting named by the key. In languages with genders, they agree with that setting. |
| `DisplayHdrOn`, `DisplayHdrOffSupported`, `DisplayHdrNotSupported` | Displays page, HDR state of a display. |
| `PrimaryShort`, `DefaultShort`, `ActiveShort` | Lower case, after the name of a display, an audio device or a power plan. |
| `NotAllowed` | In parentheses after a profile name, in the list of profiles to reference. |
| `CopyWord` | Name of a duplicated profile: `Name (copy)`, `Name (copy 2)`. |
| `MaxHz` | In the summary of a Display action, after the resolution: maximum refresh rate. |
| `NotOffered` | A saved value that the display no longer offers. |
| `CheckEvery`, `StopHoldingAfter`, `ForceAfter`, `MinimumFocusTime`, `StartDetectionInterval` | Label before a number and its unit: `Check every [4] h`. |
| `EventStarted`, `EventClosed`, `EventGotFocus`, `EventLostFocus` | The four events of an application. Also in parentheses after `KeyboardShortcut`. |
| `KeyboardShortcut` and `TypeHotkey` | Two different things: the shortcut that runs a profile, and the action that presses keys in another app. They need two different words. |
| `LoopIgnored`, `MissingIgnored`, `MissingDisplayIgnored` | On an action card: the action is ignored. |
| `ImportNotJson`, `ImportNotAutoActions` | The `{reason}` of `ImportFailed`, after a colon. |
| `ImportIcon`, `RemoveIcon`, `FileTypeIcons` | Application window, buttons under `Icon`: `ImportIcon` opens a file dialog whose file type is named `FileTypeIcons` (pictures and programs); `RemoveIcon` goes back to the program's own icon. |
| `IconShortcutHint`, `IconUnusable`, `IconSaveFailed` | Application window, under the icon buttons: the hint shows once the icon is changed; the other two when the chosen file or the saving fails. |
| `Paused` | Tooltip of the tray icon while monitoring is paused. `{name}` is AutoTrigger and its version, such as AutoTrigger v1.7.0. |
| `ErrorOf`, `ClearErrors`, `OthersCount`, `OtherApplications` | Errors at the top of Current application on the Status page. `ErrorOf` heads the line of an application or of AutoTrigger, and is the tooltip of a red dot. `ClearErrors` is the button that removes the line. `OthersCount` counts the failed actions not listed, after the first five: agree with the word for an action. `OtherApplications` counts, on the last line of the tooltip of the tray icon, the applications left out: agree with the word for an application. |
| `AppRunning`, `AppError`, `RunningCount`, `ShowAsOpen` | An application that is open now. `AppRunning` is the tooltip of the green dot on its icon and what screen readers say; `AppRunning` and `AppError` follow the name of an application on its line of the tooltip of the tray icon; `RunningCount` follows the number of applications in the heading of the Applications page; `ShowAsOpen` is a switch of the application window. Use the same word in `AppRunning`, `RunningCount` and `ShowAsOpen`, in agreement with the word for an application. |
| `ShowHelp` | Settings, switch that turns off the help sentences in tooltips. Use the word of Windows for a tooltip. |
| `Help...` | Help sentence in the tooltip of an option, after the name of the option. One or two short sentences that say what the option does, not "this option". The option is the unnamed subject: in English, "Identifies the program...". Names of other settings and events are quoted as in `SkipIfRunningHint`. |
