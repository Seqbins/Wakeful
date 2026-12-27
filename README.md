<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/wakeful-logo-dark.png">
    <img src="docs/images/wakeful-logo.png" width="96" alt="Wakeful logo: a cup of coffee">
  </picture>
</p>

<h1 align="center">Wakeful</h1>

<p align="center">
  Keeps your Windows PC from sleeping or locking. It lives in the system tray, and you double-click the cup to turn it on or off.
</p>

<p align="center">
  <a href="https://github.com/Seqbins/Wakeful/actions/workflows/build.yml?query=branch%3Amain"><img src="https://img.shields.io/github/actions/workflow/status/Seqbins/Wakeful/build.yml?branch=main&label=build" alt="Build status"></a>
  <a href="https://github.com/Seqbins/Wakeful/releases/latest"><img src="https://img.shields.io/github/v/release/Seqbins/Wakeful?label=release" alt="Latest release"></a>
  <a href="#what-it-is"><img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4" alt="Platform: Windows 10 and 11"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue" alt="MIT License"></a>
</p>

---

## What it is

Wakeful is a small, open-source tray utility for 64-bit Windows 10 and 11. While it is **active**,
it tells Windows that someone is at the keyboard. The screen does not turn off, the PC does not
sleep, the screen saver and lock screen do not start, and chat apps do not mark you as *Away*.
It is useful during long downloads, presentations and builds, or while you read without
touching the keyboard.

It was inspired by [Caffeine](https://www.zhornsoftware.co.uk/caffeine/) from Zhorn Software.
Wakeful is a separate project written from scratch, with the help of an AI coding assistant
([how it was made](#how-wakeful-was-made)). It uses no code, icons or other assets from
Caffeine.

## Features

- **Lives in the tray.** No main window: double-click the cup to turn Wakeful on or off. It starts on.
- **Presses a harmless key.** **F15** every **59 s** by default. You choose the key and the interval, and keys with side effects are refused.
- **Only when you're away (optional).** Waits while you use the mouse or keyboard, so nothing reaches your game or app.
- **Activate for a set time.** From 1 minute to 24 hours. Then it turns itself off and tells you.
- **Tell Windows to stay awake.** The other mode: it keeps the PC on without pressing anything.
- **Light and dark.** The cup and Wakeful's windows follow your Windows theme (dark windows need Windows 11).
- **Start with Windows.** One click in the tray menu, no admin rights needed.
- **Command line** for scripts and shortcuts.
- **Private.** Goes online only when you click **Check for updates** in About. It never downloads or installs anything by itself and collects no telemetry.
- **One portable exe.** Nothing to install, not even .NET.

## Install

1. Download **[Wakeful.exe](https://github.com/Seqbins/Wakeful/releases/latest/download/Wakeful.exe)**.
   This link always gets the newest version. Older versions are on the
   [releases page](https://github.com/Seqbins/Wakeful/releases).
2. Put it anywhere you like, such as `%LOCALAPPDATA%\Programs\Wakeful\`, and run it. Windows
   SmartScreen may warn you the first time, because the exe isn't code-signed: choose
   **More info → Run anyway**.
3. Look for the cup in the tray; there is no main window. Windows 11 may hide it under the **^**
   button. Drag it out of that menu to keep it visible.

**To check the download** (optional), compare its hash with the SHA-256 digest GitHub shows next
to the file on the release page:

```powershell
Get-FileHash .\Wakeful.exe -Algorithm SHA256
```

Releases from 0.4.0 on also carry a signed build attestation, which proves the exe was built by
this repository's GitHub Actions workflow and shows from which commit. With the
[GitHub CLI](https://cli.github.com/) installed:

```powershell
gh attestation verify .\Wakeful.exe --repo Seqbins/Wakeful
```

**To see if there's a new version**, open **About** and click **Check for updates**. If one is
available, **Download** opens its release page.

**To update**, right-click the cup and choose **Exit**, replace `Wakeful.exe` with the new one,
and start it again. Windows locks the file while Wakeful is running. Your settings and
**Start with Windows** carry over. To see which version you have, open **About**, or check the
exe's **Properties → Details**.

**To uninstall**, untick **Start with Windows**, exit the app, and delete the exe and the
`%APPDATA%\Wakeful` folder. If the menu says *off in Task Manager*, click it and turn Wakeful on
in Windows first, so that you can untick it.

## Before you use it

- **Work or school:** check that the rules allow a tool like this.
- **Games:** some don't allow simulated key presses or avoiding AFK kicks, and could ban you. If
  you're not sure, exit Wakeful while you play.
- **Controllers:** Windows notices Xbox-type controllers, but usually not others, such as a
  DualSense or VR controllers. Wakeful then thinks you're away and may press keys while you play.
- **Your PC stays unlocked.** Press <kbd>Win</kbd>+<kbd>L</kbd> when others can get to it.
- **Laptops on battery:** they don't go to sleep while Wakeful is on, so the battery can run empty.

## Usage

| Action | What happens |
| --- | --- |
| **Double-click** the tray cup | Switches between Active (a full, steaming cup) and Inactive (an empty cup). |
| **Right-click** the tray cup | Opens the menu: **Active** ☑, **Activate for** ▸, **Settings…**, **Start with Windows** ☑, **About**, **Exit**. |
| Hover over the cup | Shows the state (including *paused while you use the PC*), the key and interval, the time left on an **Activate for** countdown, and the time left if `--exit-after` is set. |

### Which mode?

**Simulate a key press** is the default and does the most. **Tell Windows to stay awake** presses
nothing. You choose the mode in Settings.

| | Simulate a key press | Tell Windows to stay awake |
| --- | :---: | :---: |
| Prevents sleep | ✅ | ✅ |
| Keeps the display on | ✅ | ✅ |
| Prevents the screen saver or auto-lock | ✅ | ❌ |
| Keeps chat status *Available* | ✅ | ❌ |
| Sends no input to other apps | ❌ | ✅ |
| Works while an app running as administrator is in front | ❌ | ✅ |

[How it works](#how-it-works) explains both modes in detail.

### Activate for

**Activate for** ▸ turns Wakeful on for **15 minutes**, **30 minutes**, **1 hour**, **2 hours**
or **4 hours**. **Custom…** asks for hours and minutes, from 1 minute to 24 hours, and remembers
the last time you entered until Wakeful exits.

- The **Active** item and the tooltip show the time left, such as *Active (42 min left)*.
- The countdown runs in real time, including while *paused while you use the PC* with the
  "only when I'm away" setting. That setting still decides whether keys are pressed.
- When the time is up, Wakeful switches to **Inactive**, shows a notification such as *Your
  1 hour is up*, and stays in the tray. Double-click the cup to turn it on again.
  (`--exit-after` is different: it quits Wakeful.)
- Choosing another time restarts the countdown. Turning Wakeful on or off yourself (double-click,
  **Active**, or `--startoff`) ends it, and turning it on again has no timer.
- Nothing about **Activate for** is saved to `settings.json`. It's a one-off, so the countdown
  and the last custom time are forgotten when Wakeful exits.

### Settings

| Setting | Default | Notes |
| --- | --- | --- |
| Interval (seconds) | `59` | From 1 to 3600. Key-press mode only. Windows' shortest idle timeout is 1 minute, so a value under 60 is enough. |
| Key to press | `F15` | F13–F24, Shift, Scroll Lock, or **Press a key to capture…** / **Capture…** to choose any other key. Wakeful warns you if the key might type into the app you are using, and refuses the Windows and Sleep keys, media and volume keys, and mouse buttons. |
| Mode | Simulate a key press | Or **Tell Windows to stay awake**, which sends no input. See [How it works](#how-it-works). |
| Only press keys when I'm away | Off | Key-press mode only. No presses while you use the mouse or keyboard. Once you have been idle for the set time, Wakeful presses at once and then every interval. Not every controller counts as input, see [Before you use it](#before-you-use-it). |
| …after *N* seconds without input | `20` | From 1 to 3600. How long you must be away before the first press; the interval says how often it repeats. The longest time without input is about the larger of the two, so keep both below the timeout you want to beat. |
| Start with Windows | Off | Adds `Wakeful` to `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. If you turn Wakeful off under **Startup apps** in Task Manager, the menu and Settings show *off in Task Manager*, and clicking the menu item opens Windows' Startup apps page. Wakeful never changes that switch itself. |
| Start inactive | Off | Wakeful starts with the empty cup, so you turn it on when you need it. |

Saving the settings applies them straight away. Wakeful checks your input first: it rejects
an empty or out-of-range number and any key it does not know or will not press. **Cancel**,
<kbd>Esc</kbd> and the window's close button discard your changes, and ask first if you changed
anything. The settings are in `%APPDATA%\Wakeful\settings.json`:

```json
{
  "intervalSeconds": 59,
  "key": "F15",
  "mode": "KeyPress",
  "onlyWhenIdle": false,
  "idleSeconds": 20,
  "startWithWindows": false,
  "startInactive": false
}
```

`mode` is either `"KeyPress"` or `"ExecutionState"`. You can edit the file by hand. If it can't
be read, Wakeful keeps a copy as `settings.json.bad`, starts with the defaults and shows a
notification. If another program has the file locked, Wakeful uses the defaults for now and
leaves the file as it is. Settings then warns you, because saving would replace your settings.

## Command line

```text
wakeful.exe [seconds] [--key NAME] [--mode key|stes] [--startoff] [--exit-after MINUTES]
```

| Option | Example | Description |
| --- | --- | --- |
| `seconds` | `wakeful.exe 30` | The time between key presses, from 1 to 3600 seconds. Not used with `--mode stes`. |
| `--key NAME` | `--key F16` | The key to press. Use a name (`F13`–`F24`, `Shift`, `ScrollLock`, `A`, `Space`…) or a hex virtual-key code (`0x7F`). It uses key-press mode for this run, unless you also give `--mode stes`, which ignores the key. |
| `--mode key\|stes` | `--mode stes` | `key` simulates a key press. `stes` tells Windows to stay awake, without any input. |
| `--startoff` | `--startoff` | Starts inactive (the empty cup). |
| `--exit-after MINUTES` | `--exit-after 90` | Exits after this many minutes, from 1 to 43200 (30 days). The tooltip counts down. |
| `--help` | `--help` | Opens a small help window. |

Options can also be written as `--key=F16`, `-key F16` or `/key:F16`, and they are not case-sensitive.

Command-line options are **temporary and never saved**. They override your saved settings until you
exit Wakeful or click **Save** in Settings. The Settings window always shows your saved settings,
with a note at the top while command-line options are in use. (`--exit-after` keeps counting after
you save.) Anything you don't give on the command line, such as **Only press keys when I'm away**,
still comes from your saved settings.

If Wakeful is already running, starting it again sends the arguments to the running copy
through a named pipe. The new process then exits. For example:

```bat
:: Quit after two hours (stays awake until then, unless Wakeful is Inactive)
wakeful.exe --exit-after 120

:: Switch the running copy to F16 every 30 seconds
wakeful.exe 30 --key F16

:: Turn the running copy off
wakeful.exe --startoff
```

Running `wakeful.exe` with no arguments while Wakeful is already running only shows a reminder
that it is running.

## How it works

Wakeful has two ways to keep the PC awake.

### 1. Simulate a key press (the default)

Every *N* seconds, Wakeful calls [`SendInput`][sendinput] with a key-down and a key-up event for
the chosen key. Windows treats this injected input like real typing, so it resets the
**system idle timer**. Every feature that watches that timer then sees you as present.

- ✅ Stops sleep, the display turning off, the screen saver and the lock screen, including the
  Group Policy "machine inactivity limit".
- ✅ Stops Teams, Slack and similar apps from showing you as *Away*.
- ⚠️ The active app receives the key. Use a key that does nothing, which is why F13–F24 are the
  defaults: almost no keyboard has them. Shift is also harmless. Wakeful presses Scroll Lock and
  other lock keys twice, so their state does not change.
- ⚠️ Windows' *User Interface Privilege Isolation* blocks input sent to an app running as
  administrator, so the press doesn't count while such an app is in front. The same applies on
  the UAC prompt and the lock screen. Before you leave, click a normal window or the taskbar. If a
  press is blocked, Wakeful tries again every second until one gets through. It shows a
  notification when that happens and another one when you're back, but none while you have locked
  the PC.
- ⚠️ Some games and remote-desktop tools may react to the injected key.

**Only press keys when I'm away** avoids the key reaching your apps at all while you work. Each
second, Wakeful reads the time of the last input from [`GetLastInputInfo`][lastinput]. That time
also counts Wakeful's own presses, so right after each press Wakeful reads the exact time
Windows recorded for it. Any input with a different time is you, so moving the mouse, clicking
or typing pauses the presses within about a second. No keyboard hook is installed.

### 2. Tell Windows to stay awake (no input)

When Wakeful becomes active, it calls [`SetThreadExecutionState`][stes] with
`ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED`. It renews the call every 59 seconds
as a safety net, and clears it with `ES_CONTINUOUS` when it is turned off or exits. This is the
official way for an app to say "don't sleep right now", and it is what video players use.

- ✅ No input is simulated, so nothing can reach the active app.
- ✅ Stops system sleep and the display turning off. The request appears in `powercfg /requests`.
- ⚠️ It doesn't reset the idle timer. The screen saver can still start, the "lock after
  inactivity" policy still applies, and chat apps can still mark you as *Away*.

[sendinput]: https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-sendinput
[lastinput]: https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-getlastinputinfo
[stes]: https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-setthreadexecutionstate

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), even if you have a
newer one: `global.json` keeps the build on .NET 10. Windows is needed to *run* the app. The
project also builds on Linux and macOS, where the core tests run too; the UI tests, which open
the real windows, run only on Windows.

```powershell
git clone https://github.com/Seqbins/Wakeful.git
cd Wakeful
dotnet build -c Release
dotnet test -c Release
```

To publish the single self-contained exe, which comes out at about 50 MB because it includes
the .NET runtime:

```powershell
dotnet publish src/Wakeful -c Release -r win-x64 -p:PublishSingleFile=true -o publish
# -> publish\Wakeful.exe
```

To run it straight from source on Windows:

```powershell
dotnet run --project src/Wakeful -- 30 --key F16
```

The icons are drawn by [`tools/make_icons.py`](tools/make_icons.py). To regenerate them, run
`pip install pillow` and then `python tools/make_icons.py`.

### Project layout

```text
src/Wakeful.Core/   The logic, without any windows
src/Wakeful/        The tray app and its windows
tests/              Tests for both; the UI ones run only on Windows
docs/, tools/       Docs and images, and the icon generator
```

[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) explains what each part does, and
[docs/RELEASING.md](docs/RELEASING.md) how releases are made.

## How Wakeful was made

Wakeful was written with the help of an AI coding assistant (Claude). I designed the features,
tested them on Windows, and decide what goes in. All the code is open, covered by automated
tests, and every release exe is built by GitHub Actions from this repository, so you can check
exactly what you're running.

## Contributing

Bug reports and ideas are welcome: [open an issue](https://github.com/Seqbins/Wakeful/issues/new/choose)
and pick the form that fits. Please report security problems privately instead, as described in
the [security policy](.github/SECURITY.md).

Pull requests are welcome too. Please run `dotnet test` before you open one, and use
[Conventional Commits](https://www.conventionalcommits.org/) for commit messages, such as
`feat: …`, `fix: …` or `docs: …`.

## License

[MIT](LICENSE) © 2026 Wakeful contributors.
