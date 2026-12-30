# Architecture

Wakeful has two projects. `Wakeful.Core` holds everything that can be tested without a screen.
`Wakeful` is a thin WinForms shell around it.

```text
Wakeful  (WinForms, net10.0-windows)
  Program ──▶ HelpForm (--help, or options that don't parse)
  Program ──▶ SingleInstance ──▶ TrayApp ◀──▶ SettingsForm / AboutForm / CustomDurationForm
                  ▲                 │
  second launch ──┘ named pipe      │ uses
                                    ▼
Wakeful.Core  (net10.0, no UI, unit tested)
  CommandLineParser · SettingsStore · SettingsValidator · KeyCatalog · ActiveCountdown
  UpdateChecker ──▶ api.github.com (only when "Check for updates" is clicked)
  KeepAwakeService ──▶ IKeepAwakeNative ──▶ SendInput / SetThreadExecutionState / GetLastInputInfo
```

## Components

| Type | Responsibility |
| --- | --- |
| `AppSettings` | The user settings and their defaults: 45 s, F15, key-press mode, not at startup, start active. |
| `SettingsValidator` | A range check for the interval, and checks for the key and mode. `Normalize` replaces bad values with defaults. |
| `KeyCatalog` | Maps names to virtual-key codes (`F15` ↔ `0x7E`), lists the safe keys, and refuses keys with side effects (Win, Sleep, media and volume keys, mouse buttons). |
| `SettingsStore` | Reads and writes JSON at `%APPDATA%\Wakeful\settings.json`. It writes atomically through a temporary file and survives a corrupt file. A file that is locked by another program is tried for a moment and then left alone: `TrayApp` doesn't save the defaults over it on its own. |
| `CommandLineParser` | Turns `args` into `CommandLineOptions`, which are session-only overrides, and holds the texts of the help window. |
| `KeepAwakeService` | Keeps the PC awake: holds the request to Windows in both modes, and in key-press mode decides when to press the key. See [Keeping awake](#keeping-awake). |
| `ActiveCountdown` | The "Activate for" countdown, its presets, and parsing and display of durations. It counts on `Environment.TickCount64`, which keeps running while the PC sleeps and ignores changes to the clock. Tests pass a fake clock. |
| `UpdateChecker` | Wakeful's only network code. On a click in About it opens a connection of its own, sends one `GET` to GitHub's latest-release API (10 s timeout) with cookies turned off, and closes the connection when the check ends. It compares the tag with this build using `ReleaseVersion` and returns up to date, update available, test build (`0.0.0-ci.N` from CI, `0.0.0-dev` from a local build) or a reason it failed. It only ever links to this repository's release pages. Tests replace the HTTP handler with a fake. |
| `ReleaseVersion` | Parses versions such as `v0.3.0`, `0.0.0-ci.12` and `0.0.0-dev` and orders them the way semantic versioning does. |
| `WindowsKeepAwakeNative` | The P/Invoke layer behind `IKeepAwakeNative`. Tests replace it with a fake. |
| `TrayApp` | An `ApplicationContext` that owns the `NotifyIcon` and menu, merges saved settings with overrides, and applies changes at once. A one-second WinForms timer drives `--exit-after` and the "Activate for" countdown. Any switch to Inactive ends the countdown; only a countdown running out shows the *time is up* notification. It also shows the two about blocked key presses, when it happens and when the user is back, but not while the PC is locked. Tray notifications disappear after a few seconds, so the first alone would be missed. On the first run (no settings file yet) it shows where the cup is and saves the settings, so that tip appears once. |
| `CustomDurationForm` | The **Activate for → Custom…** window. It checks the hours and minutes as you type and explains what is wrong instead of changing the numbers. |
| `AboutForm` | Version, links and the **Check for updates** button. It opens with **OK** selected, so <kbd>Enter</kbd> closes it, and closing the window cancels a check that is still running. |
| `HelpForm` | The command-line help, for `--help` and, with the error on top, for options that don't parse. It is a window because a Windows app has no terminal to print to. |
| `SettingsForm` | The dialog. It always shows the saved settings, with a note while command-line options are in use and a warning when `settings.json` could not be opened, since it then shows the defaults. It is built in code with auto-sizing layout panels, so it scales with DPI. Closing it asks first if there are unsaved changes. While it is open, its **Start with Windows** checkbox follows the tray menu and, checked every second, Task Manager's Startup apps. |
| `SingleInstance` | Holds a `Local\` named mutex. The first instance listens on a per-user named pipe (`PipeOptions.CurrentUserOnly`). Later instances send their `args` as a JSON array and exit. |
| `StartupRegistration` | Manages the `HKCU\…\Run` value. On launch it rewrites the value if the exe has moved. It also reads, but never changes, the switch Windows keeps for Task Manager's Startup apps (`…\Explorer\StartupApproved\Run`), so the menu and Settings can show *off in Task Manager*. `TrayApp` reaches it through `IStartupEntry`, so tests pass a fake and never change the real Run key. |
| `TrayIcons` | Loads the embedded `.ico` variant that matches the state and the taskbar theme (`SystemUsesLightTheme`). |
| `Theme` | The few text and link colors Wakeful sets itself, in light and dark variants. Windows follow the app theme (`AppsUseLightTheme`) through `Application.SetColorMode(System)`, which is called again on every theme change so the palette stays in step. |
| `ThemedForm` | The base of all windows. WinForms themes buttons and boxes only when their handles are created, so on a theme change an open window recreates its handles and sets its own colors and the title bar again. What the user typed is kept. |

## Keeping awake

**The request.** In both modes, `KeepAwakeService` holds `SetThreadExecutionState` while it is active:
it makes the request on start, renews it every 59 s, whatever the interval is, and takes it back on
stop or dispose. That keeps the PC and the screen on. It also stops the screen saver and the
inactivity lock, which was measured on Windows 11, although Microsoft's documentation says that the
function does not stop the screen saver. If Windows refuses the request, key-press mode still
starts, reports it and asks again with the next renewal; the other mode doesn't start.

**The key press.** Key-press mode presses when Windows' last-input time is one interval old. The user
and its own presses both move that time, so it never presses while the user is at the PC, and one
rule covers the first press and the next ones. The timer is set for the exact moment the interval is
up, and for a second at most, to notice the user coming back.

**Blocked presses.** A press that counted moves Windows' last-input time. When it hasn't moved a second
later, Windows dropped the press, usually because an app running as administrator is in front. The
service then tries again every second. It raises `KeyPressBlocked` once each time the user is away
(for 2 minutes or more), and `UserBackAfterBlock` when they return more than 30 s later. It tells its
own presses apart from the user's input, but only for this and the *paused* state.

## Threading

`SetThreadExecutionState` records its request **per thread**. The request must be set and
cleared on the same thread, or it outlives the "off" switch. So `KeepAwakeService` receives the
UI thread's `SynchronizationContext`, and its `System.Threading.Timer` only *posts* ticks to
that context. Every call to the native layer therefore runs on the UI thread. Each start
increments a generation number, so a tick that was queued before a stop or reconfigure is
ignored.

## Start-up

`Program` sets the exception mode before anything else that touches WinForms windows. In dark mode,
`Application.SetColorMode` contacts the first .NET broadcast window it finds, which can belong to
another Wakeful such as an open help window, and creates a control on the way. The exception mode
can't be set after that, so the other order made Wakeful end at start without a message.

## Shutdown

On **Exit**, `TrayApp.ExitThreadCore` disposes the service first. That stops the timer and
calls `SetThreadExecutionState(ES_CONTINUOUS)` to clear the request. It then unhooks the
`SystemEvents` handlers, closes any open dialogs and hides the icon. `Program` releases the
mutex last. Windows would also drop the request when the process ends, but Wakeful does not
rely on that.

## Settings vs. overrides

```text
effective = overrides.ApplyTo(saved)
```

- `saved` comes from `settings.json` and changes when you save the dialog or toggle **Start with
  Windows**. At launch, Wakeful also turns **Start with Windows** on in it if its startup entry
  already exists.
- `overrides` come from the command line, at launch or forwarded from a second instance. Saving
  the dialog clears the interval, key and mode overrides. The dialog shows the saved values, not
  the effective ones, so overrides never reach `settings.json`.
- **Active / Inactive** is runtime state. It is never saved. Use *Start inactive* to choose
  the state at launch.
- **Activate for** is runtime state too. The countdown and the last custom time are never
  saved, so they end when Wakeful exits.
