# AutoTrigger guide

The basics of AutoTrigger, to read once. The [README](../README.md) gives the overview, and [Advanced features](ADVANCED.md) covers the rest.

- [Install](#install)
- [The system tray](#the-system-tray)
- [How it fits together](#how-it-fits-together)
- [The first profile](#the-first-profile)
- [Add a game](#add-a-game)
- [The Display action](#the-display-action)
- [The Windows settings action](#the-windows-settings-action)
- [Status and pause](#status-and-pause)
- [Moving from AutoActions](#moving-from-autoactions)
- [Settings](#settings)
- [When something goes wrong](#when-something-goes-wrong)
- [Uninstall](#uninstall)

## Install

Download the zip from the [Releases page](https://github.com/Fr0stX76/AutoTrigger/releases), extract it to a folder where it can stay, and run AutoTrigger.exe. There is nothing to install. The app isn't signed, so if SmartScreen warns, choose **More info**, then **Run anyway**.

The settings are kept separately, in `%LOCALAPPDATA%\AutoTrigger\settings.json`. To update AutoTrigger, replace the files in its folder; the settings stay. If the folder moves, turn **Start with Windows** on again.

## The system tray

AutoTrigger lives in the system tray. Double-click its icon to open the window, or right-click it for the menu.

<img src="../images/menu.png" width="200" align="top" alt="The tray menu, with Pause and Start with Windows"> <img src="../images/tray-icon.png" width="256" align="top" alt="The tray icon in its five states">

A dot on the icon shows what needs attention. Red means that something failed, and the **Status** page says what. Green means that an application is open, and blue that an update is out. If more than one applies, red shows before green, and green before blue. Pointing at the icon shows the version, then a line for each application that is open or has an error. The icon turns grey while monitoring is paused.

Closing the window exits AutoTrigger, unless **Close to tray** is on in **Settings**.

## How it fits together

An application is a game or a program that AutoTrigger watches. A profile holds the actions to run for it, grouped by event: **Started** when the program starts, **Closed** when it exits. Each application uses one profile, and one profile can serve several applications. The actions of an event run one after the other, each after its own **Delay**, as [How actions run](ADVANCED.md#how-actions-run) shows. To change their order, drag an action, or use **Move left** and **Move right** in its right-click menu.

<img src="../images/profiles.png" width="70%" alt="Profiles page with a profile that turns HDR on and off">

## The first profile

1. In **Profiles**, click **Add**, then type a **Name**, for example HDR.
2. Next to **Started**, click **+** to add an action. Choose **Display**, set HDR to **On**, then click **Save**.
3. Next to **Closed**, add another Display action with HDR **Off**.

Closed is where the usual settings come back, so it often mirrors Started.

## Add a game

Start the game first. In **Applications**, click **Add**, then **Choose from running programs**, and pick the game. Choose its profile, then click **Save**. **Browse** works too, for a program that isn't running.

A game is recognized by the full path of its program. Game Pass games and some programs move to a new folder when they update: for those, choose **File name only** under **Recognize by**.

<img src="../images/applications.png" width="70%" alt="Applications page with each game, its profile and its Launch button">

To stop watching an application without deleting it, turn off its switch. A green dot on its icon means that it is open. A red dot with an exclamation mark means that an error is waiting on the **Status** page.

## The Display action

A **Display** action changes one display, or **All managed displays**: those with **Managed** turned on in **Displays**. Anything left on **Unchanged** stays as it is.

It sets HDR, the **Desktop resolution** and the **Refresh rate**, DSR and DLDSR resolutions included. On NVIDIA cards, **NVIDIA color** also sets the color depth, format and range. A refresh rate no longer offered is replaced by the nearest one, and the log says so.

<img src="../images/display-action.png" width="49%" align="top" alt="Display action window with HDR, resolution and refresh rate"> <img src="../images/displays.png" width="49%" align="top" alt="Displays page with each monitor and its current mode">

## The Windows settings action

A **Windows settings** action sets the default **Audio output device** and **Audio input device**, the **Power plan** and the **Screen saver**. Anything left on **Unchanged** stays as it is.

<img src="../images/windows-settings-action.png" width="49%" alt="Windows settings action window with the audio devices and power plan">

After a driver update or a move to another USB port, an audio device is found again by its name. The screen saver is turned back on when AutoTrigger exits.

## Status and pause

The **Status** page shows at a glance what AutoTrigger is doing: the applications, the ones open now, and the state of monitoring, HDR and each display.

Under **Current application**, each open application has a block with its profile and how long it has been open. While its Started actions run, a bar shows their progress. Afterwards, the block shows how many succeeded and how many failed. **In front** marks the application that was in front before switching to AutoTrigger.

When an action fails, a line at the top names the application and the action, and the tray icon turns red. Choose **Open log** to see why, then **Clear** once the problem is fixed. The line stays until then. [Current application](ADVANCED.md#current-application) has the details.

To stop everything for a while, turn off **Monitoring** on that page, or choose **Pause** in the tray menu. A program that starts during the pause is ignored until it closes.

## Moving from AutoActions

In **Settings**, choose **Import from AutoActions**, then pick its `UserSettings.json`. AutoTrigger backs up its own settings, then replaces its applications, profiles and displays with those of AutoActions. The AutoActions file is never changed.

A summary lists what was imported and the programs the imported profiles will start. AutoActions shortcuts and its default profile are not imported, and an action AutoTrigger doesn't know is kept but does nothing. Quit AutoActions afterwards, or every action runs twice.

## Settings

<img src="../images/settings.png" width="70%" alt="Settings page with the general and advanced options">

Hovering over an option shows a sentence on what it does; **Show help in tooltips** turns these sentences off. The language and theme follow Windows. To use another language, choose it under **Language**, then **Restart now**. To fix a translation, see [Translating AutoTrigger](TRANSLATING.md).

**Check for updates** reads the latest version number on GitHub every 4 hours by default, and a new version shows as a link at the bottom of the window. Nothing is downloaded. With the option off, AutoTrigger never uses the network.

## When something goes wrong

If a game isn't detected, open **Choose from running programs** while it runs, and compare the program shown there with the one set in its application. Some games run under a different program from the one their launcher starts.

Otherwise, set **Log level** to **Detailed**, make the problem happen again, choose **Open log**, and attach `AutoTrigger.log` to an issue. At that level, the log also names the program that takes the focus from a game. The user folder appears in it as `%USERPROFILE%`.

## Uninstall

Uncheck **Start with Windows**, then choose **Exit** in the tray menu. Delete the AutoTrigger folder, `%LOCALAPPDATA%\AutoTrigger`, and any desktop shortcut it created.
