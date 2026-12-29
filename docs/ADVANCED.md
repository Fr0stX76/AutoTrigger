# AutoTrigger: advanced features

The features beyond the [guide](GUIDE.md), and recipes that combine them. How the code works is in [ARCHITECTURE.md](ARCHITECTURE.md).

- [Focus events](#focus-events)
- [Run program](#run-program)
- [Close program](#close-program)
- [Bring to front](#bring-to-front)
- [Hotkey](#hotkey)
- [Reference profile](#reference-profile)
- [How actions run](#how-actions-run)
- [Restart app](#restart-app)
- [Wait for it to reopen](#wait-for-it-to-reopen)
- [Show as running](#show-as-running)
- [Current application](#current-application)
- [Launch button and desktop shortcuts](#launch-button-and-desktop-shortcuts)
- [Keyboard shortcuts](#keyboard-shortcuts)
- [Command line](#command-line)
- [Profile groups](#profile-groups)
- [Recipes](#recipes)

## Focus events

Besides **Started** and **Closed**, a profile has **Gained focus** and **Lost focus**. They run when the game's window comes to the front, and when another window does. Use them for settings that matter only while playing.

A change of focus counts once it lasts the **Minimum focus time** set in **Settings**, 300 ms by default, so a quick Alt+Tab runs nothing. For Windows Store apps, AutoTrigger follows the app inside its frame window.

## Run program

To start a tool, a script or a launcher around a game, add a **Run program** action, with its **Arguments** if needed.

<img src="../images/run-program-action.png" width="49%" alt="Run program action window with the program and its arguments">

For a program that stays open, use **Choose from running programs**; for one that ends by itself, such as a script, use **Browse**. For Windows Store apps and programs that update into a new folder, choose the program again after an update. **Hide console window** hides the window of command-line tools and scripts.

**Hold next actions until this program finishes** makes the next actions wait for the program to exit, 30 s at most by default (**Stop holding after**).

**Do not start if already running** checks only the program, not its arguments. Leave it off when the arguments are a command, such as a game link for a launcher: the launcher is already open, so the command would be skipped.

## Close program

To close a program around a game, such as a tool that gets in its way, add a **Close program** action. It asks the program to close, as closing its windows would. With **Force close after**, it ends the program if it is still open once the delay is over.

## Bring to front

Some games lose the focus while they load. The keyboard or controller then stops responding until the game is clicked, and settings that follow the window in front, such as G-SYNC, change too. A **Bring to front** action gives the focus back, as that click would.

<img src="../images/bring-to-front-action.png" width="49%" alt="Bring to front action window with its two times">

Put it in the Started actions of the game's profile. When a desktop shortcut starts the game, put it in the shortcut's profile instead, right after the action that starts the game. Choose the game's program and leave the **Delay** at 0. Set **Once it has run for** to a little past the moment the game loses the focus; the default is 15 s. Keep the action before any Run program that holds the next actions, or it waits for that program to exit first.

The game comes back to the front once, at the time set, even if another app was opened in between. After that, the action does nothing more, so keep the time short. **Stop waiting for its window after**, 60 s by default, counts from the start of the action, so it also covers the time a launcher takes. If the game closes or the same desktop shortcut is used again, the action stops.

The log says how it went. "with a round trip" means that AutoTrigger also had to tell programs such as controller tools that the game is in front. "and a restore" means that the game minimized itself during the round trip and was restored. If Windows refused, the log says so too. [ARCHITECTURE.md](ARCHITECTURE.md#how-it-works) explains how it works.

## Hotkey

A **Hotkey** action presses a keyboard shortcut in another app, for example to switch a mode in an overlay or a recording app.

<img src="../images/hotkey-action.png" width="49%" alt="Hotkey action window with the shortcut to press">

The keys act like real ones, so the window in front receives them too. One action presses one shortcut. If keys are still held down, such as those of the shortcut that ran the profile, the action waits up to 1 s for their release. Windows blocks keys sent to a program run as administrator, and the log names that program. Nothing confirms that the other app reacted, and some games and anti-cheat systems ignore simulated keys.

## Reference profile

When many profiles share the same actions, keep them in one base profile. A **Reference profile** action inserts the actions of another profile for the same event, with their delays, as if they were written in its place. References go 8 levels deep at most, and a profile that would end up running itself is refused.

## How actions run

<!-- Diagram sources are in docs/diagrams, rendered to images/ with the Mermaid CLI (mmdc), transparent background, scale 2. -->

An event of an application, a keyboard shortcut or a command picks a profile. The actions of that event then run one after the other.

<img src="../images/actions-flow.png" width="516" alt="Diagram: an event picks a profile, whose actions run in order">

Each action waits for the previous one to finish, then for its own delay. A delay counts from the end of the previous action, not the start of the event.

<img src="../images/actions-timeline.png" width="800" alt="Timeline: each action waits for the previous one, then its own delay">

If the game closes before its Started actions are done, the rest are cancelled, a Bring to front still waiting included, and Closed runs.

When another profile starts while one is still running, for another game or from a keyboard shortcut, the newest takes over. The older one runs its remaining actions at once, without delays or holds, and the new one waits up to 10 s for it to finish. A Bring to front still waiting in the older one goes on by itself.

## Restart app

Some games read HDR or the resolution only when they start. Turn on **Restart app** in their profile: once its Started actions are done, AutoTrigger closes the game and starts it again with the same arguments, without running Closed or Started again.

Restart app is ignored when the profile runs from a keyboard shortcut or the command line. A program run as administrator cannot be restarted.

## Wait for it to reopen

Some launchers close their game and open it again as it starts, which would run Closed while the game is on its way.

Turn on **Wait for it to reopen** in the application's window, and set the time, from 1 to 60 s, 30 s by default. When the game closes within that time after it was detected, AutoTrigger waits as long for it to come back. If it does, the session goes on, without Closed or a second Started. If not, Closed runs when the wait ends.

A restart by **Restart app** is not taken for a reopening: the time counts again from the restart. If monitoring is paused or the application turned off during the wait, Closed does not run.

## Show as running

An application that stays open all the time, such as a chat app, would keep the tray icon green.

For such an application, turn off **Show as running** in its window. The tray icon and **Current application** then leave it out while it is open. Everything else works as usual: its profile runs, its errors are listed, and the lists still show its green dot.

## Current application

The top of **Current application** lists what went wrong, so that a failed action is not missed. Each application with an error gets a line, open or not. The line names the action that failed, the profiles it came from, and what ran it. After five actions, the others are only counted. Errors of **Restart app**, and of a **Launch button** that cannot start its program, are listed the same way. A line named AutoTrigger collects the rest: profiles run by a keyboard shortcut or the command line, and errors of AutoTrigger itself.

An error stays until **Clear**, even if the game starts again. Clearing an application turns its dot green if it is open, or removes the dot. As long as an error is listed, the tray icon stays red and its tooltip names the application.

Below, each open application has a block that counts its last run of Started actions. If its own profile has no Started actions, as in the first [recipe](#recipes), the block counts the run of the Launch button or desktop shortcut that started it. An action skipped because there was nothing to do counts as succeeded, and a cancelled one counts as neither.

## Launch button and desktop shortcuts

Each application on the **Status** page has a button that starts it, or that prepares everything first. In the application's window, **Launch button** chooses what it runs: **None**, **Program** for the application's own program, or a profile, whose Started actions then run. The first [recipe](#recipes) uses a profile to set up the display before the game starts.

For the same thing on the desktop, right-click the application on the Status page and choose **Create desktop shortcut**. A shortcut for a profile calls AutoTrigger, so choosing another profile later needs no new shortcut. If AutoTrigger moves, create the shortcut again.

The shortcut uses the program's icon. For another one, such as when the game has no icon but its launcher does, choose **Import...** under **Icon** in the application's window: a PNG, JPEG, BMP or ICO picture, or a program. **Remove** goes back to the program's icon. A shortcut already on the desktop keeps its old icon until it is created again.

## Keyboard shortcuts

To run a profile without a game, give it a keyboard shortcut. A profile can have two: **Keyboard shortcut (Started)** runs its Started actions, and **Keyboard shortcut (Closed)** its Closed actions. Use Ctrl or Alt, with or without Shift, plus a key; F13 to F24 also work alone. They work from anywhere, even while monitoring is paused, and the Status page lists them.

## Command line

Scripts and other programs can drive AutoTrigger with these commands.

| Command | Result |
| --- | --- |
| `AutoTrigger.exe /pause` | Pause monitoring |
| `AutoTrigger.exe /resume` | Resume monitoring |
| `AutoTrigger.exe /toggle` | Pause or resume |
| `AutoTrigger.exe /started "Name"` | Run the Started actions of a profile |
| `AutoTrigger.exe /closed "Name"` | Run the Closed actions of a profile |
| `AutoTrigger.exe /launch <id>` | Run what the Launch button of an application runs; written by desktop shortcuts |

A command sent to a running AutoTrigger returns 0 on success and 1 on failure, and an unknown command returns 2. If AutoTrigger isn't running, the command starts it and returns only when AutoTrigger exits.

## Profile groups

With many profiles, groups keep the **Profiles** page tidy; they change nothing else. In the **Group** field of a profile, choose **New group...** or an existing group. The **Group** list above the profiles then shows all of them, one group, or those without a group, and the pencil next to it renames the group shown. A group disappears with its last profile.

## Recipes

### Prepare everything before the game starts

Some games read the display settings only as they start. Rather than restarting them, prepare everything first and let a desktop shortcut start the game:

1. Create a profile, for example "Game", whose Started actions set the display and the rest. End it with a **Run program** action that starts the game through its launcher, such as `steam.exe` with the game's `steam://rungameid/<id>` link as its **Arguments**.
2. Create a second profile, for example "Game Close", with only the Closed actions that put everything back.
3. In the game's application window, choose "Game Close" as its profile and "Game" as its **Launch button**, then create its desktop shortcut.

### Share the common actions

When many games use the same settings, put them in one base profile, for example "HDR", with its Started and Closed actions. Each game profile then starts with a **Reference profile** action to "HDR", followed by what is specific to that game. A change to the base profile applies to every game.

### A game that its launcher reopens

Some games bought on Steam go through another launcher, such as Ubisoft Connect, which closes the game and opens it again. Turn on **Wait for it to reopen** for that game. The default of 30 s also covers a launcher that has to start first. With **Log level** at **Information**, the log says `not reopened within 30 s` when the wait was too short: then raise the time, up to 60 s.
