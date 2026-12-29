# AutoTrigger

**Automatic Windows HDR, resolution, refresh rate, audio device and power plan per game or app, on Windows 10 and 11. An AutoActions alternative.**

AutoTrigger is a free, open-source app that sits in the system tray and changes Windows settings for each game or app. When a game starts, it applies the settings chosen for it. When the game closes, it puts the usual ones back.

[Download](https://github.com/Fr0stX76/AutoTrigger/releases) | [Get started](#get-started) | [FAQ](#faq) | [Guide](docs/GUIDE.md) | [Advanced features](docs/ADVANCED.md)

<img src="images/status.png" width="70%" alt="AutoTrigger Status page with the applications, the open game and its actions">

## What it does

- Turns Windows HDR on when a game starts, and off when it closes.
- Changes the resolution and refresh rate, DSR and DLDSR included. On NVIDIA cards, also the color depth, format and range.
- Switches the default audio device, the power plan and the screen saver.
- Starts or closes other programs around a game, brings the game back to the front, or presses a keyboard shortcut in another app.
- Runs a profile on demand, from a keyboard shortcut, a desktop shortcut or the command line.
- Shows on its tray icon when a game is open, when an action failed and when an update is out.

It works with Steam, Epic Games, GOG and Game Pass, and comes in 37 languages with light and dark themes.

## Get started

1. Download the zip from the [Releases page](https://github.com/Fr0stX76/AutoTrigger/releases), extract it and run AutoTrigger.exe. There is nothing to install. The app isn't signed, so if SmartScreen warns, choose **More info**, then **Run anyway**.
2. In **Profiles**, click **Add**. Under **Started**, add a **Display** action with HDR **On**. Under **Closed**, add one with HDR **Off**.
3. Start the game. In **Applications**, click **Add**, pick the game with **Choose from running programs**, and select the profile.

From then on, HDR follows the game. The [guide](docs/GUIDE.md) covers the rest of the basics.

## FAQ

### How do I turn HDR on automatically for one game?

Follow [Get started](#get-started): one profile turns HDR on in **Started** and off in **Closed**, and the game uses that profile.

### Can it change the resolution, refresh rate or audio device for each game?

Yes. A **Display** action sets the resolution and refresh rate, and a **Windows settings** action the audio device and power plan. See [the guide](docs/GUIDE.md#the-display-action).

### My game doesn't see that HDR is on

Some games check HDR only when they start. Turn on **Restart app** in the profile, and AutoTrigger restarts the game once HDR is on. See [Restart app](docs/ADVANCED.md#restart-app).

### HDR turns off as soon as my game starts

Some launchers, such as Ubisoft Connect, close the game and open it again. Turn on **Wait for it to reopen** for that game. See [Wait for it to reopen](docs/ADVANCED.md#wait-for-it-to-reopen).

### Does it work with Steam, Epic Games, GOG or Game Pass?

Yes. AutoTrigger watches the game's own program, whatever launched it. For Game Pass games, choose **File name only** when adding the game.

### Can it find my games automatically?

No. Each game is added once, most easily while it runs, with **Choose from running programs**.

### Can I change settings without starting a game?

Yes, with a keyboard shortcut, a desktop shortcut or the command line. See [Advanced features](docs/ADVANCED.md).

### Can I keep my AutoActions setup?

Yes. **Import from AutoActions**, in **Settings**, brings in its applications, profiles and displays. See [Moving from AutoActions](docs/GUIDE.md#moving-from-autoactions).

## Lightweight and private

AutoTrigger needs no administrator rights and uses about 0.06% of one CPU core while idle. It is portable: one folder for the app, and its settings in `%LOCALAPPDATA%\AutoTrigger`. The only network access is the update check, which reads the latest version number on GitHub and can be turned off in **Settings**. The source is open, under the MIT license.

## Requirements

Windows 10 22H2 or Windows 11, 64-bit. Both include .NET Framework 4.8, which AutoTrigger runs on. Color depth, format and range need an NVIDIA graphics card; everything else works with any graphics card.

## Documentation

- [Guide](docs/GUIDE.md): the basics.
- [Advanced features](docs/ADVANCED.md): focus events, other programs, shortcuts, the command line and recipes.
- [Translating AutoTrigger](docs/TRANSLATING.md): fixing a translation, with no code.
- [Architecture](docs/ARCHITECTURE.md): the code, and how to build it.

To report a problem, see [When something goes wrong](docs/GUIDE.md#when-something-goes-wrong). To remove AutoTrigger, see [Uninstall](docs/GUIDE.md#uninstall).

## Thanks to AutoActions

Thanks to [AutoActions](https://github.com/Codectory/AutoActions) by Codectory, the app that inspired this one. AutoTrigger is a separate program, written from scratch, with no AutoActions code. It reads AutoActions' settings file only to import it, and is not affiliated with Codectory.

## License

MIT, see [LICENSE](LICENSE). WPF UI and the .NET libraries are distributed under their MIT licenses and the NVAPI definitions under NVIDIA's MIT license. See [NOTICE.txt](NOTICE.txt).

NVIDIA is a trademark or registered trademark of NVIDIA Corporation. AutoTrigger is not affiliated with NVIDIA.

## AI disclosure

This app was built with the help of AI (Claude, by Anthropic) under the direction of the author. The translations other than English and French were made with AI and haven't been reviewed by native speakers yet. See [Translating AutoTrigger](docs/TRANSLATING.md).
