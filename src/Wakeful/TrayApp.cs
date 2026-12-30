using System.ComponentModel;
using System.Globalization;
using Microsoft.Win32;
using Wakeful.Core;

namespace Wakeful;

/// <summary>
/// The tray icon, its menu and the glue between settings and the keep-awake loop.
/// There is no main window; the app lives until Exit is chosen.
/// </summary>
internal sealed class TrayApp : ApplicationContext
{
    private static readonly TimeSpan FailureNoticeInterval = TimeSpan.FromMinutes(30);

    private readonly SettingsStore _store;
    private readonly SynchronizationContext _ui;
    private readonly TrayIcons _icons = new();
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _activeItem;
    private readonly ToolStripMenuItem _startupItem;
    private readonly NotifyIcon _notifyIcon;
    private readonly KeepAwakeService _service;
    private readonly ActiveCountdown _countdown;
    private readonly IStartupEntry _startup;
    private readonly System.Windows.Forms.Timer _clockTimer;

    private AppSettings _saved;
    private CommandLineOptions _overrides;
    // --exit-after deadline on Environment.TickCount64, which ignores changes to the clock.
    private long? _exitAtTick;
    private DateTime _lastFailureNoticeUtc = DateTime.MinValue;
    private SettingsForm? _settingsForm;
    private AboutForm? _aboutForm;
    private CustomDurationForm? _customForm;

    // "Activate for" is temporary, so nothing about it goes into settings.json: the countdown
    // and the last custom time only live as long as this run of Wakeful.
    private TimeSpan _lastCustomDuration = TimeSpan.FromMinutes(90);
    private bool _exiting;
    private bool _sessionLocked;
    private bool _blockShown;
    private bool _blockNoticeDue; // the user is back, but still on the lock screen

    /// <param name="countdown">The "Activate for" countdown; tests pass one with a fake clock.</param>
    /// <param name="startup">The Start with Windows entry; tests pass a fake so the real one is never changed.</param>
    public TrayApp(
        SettingsStore store,
        AppSettings saved,
        CommandLineOptions overrides,
        SingleInstance? instance,
        ActiveCountdown? countdown = null,
        IStartupEntry? startup = null)
    {
        _store = store;
        _countdown = countdown ?? new ActiveCountdown();
        _startup = startup ?? new StartupRegistration();
        _saved = saved;
        _overrides = overrides;

        // No settings file yet means Wakeful has never run here (checked before anything saves one).
        var firstRun = !File.Exists(store.FilePath) && store.LastLoadError is null;

        // Creating the first control installs the WinForms synchronization context.
        _menu = new ContextMenuStrip();
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        _activeItem = new ToolStripMenuItem("&Active", null, (_, _) => ToggleActive());
        _startupItem = new ToolStripMenuItem(StartupRegistration.Label(turnedOffInWindows: false), null, (_, _) => ToggleStartWithWindows());
        _menu.Items.AddRange(
        [
            _activeItem,
            BuildActivateForMenu(),
            new ToolStripSeparator(),
            new ToolStripMenuItem("&Settings…", null, (_, _) => ShowSettings()),
            _startupItem,
            new ToolStripSeparator(),
            new ToolStripMenuItem("A&bout", null, (_, _) => ShowAbout()),
            new ToolStripMenuItem("E&xit", null, (_, _) => ExitThread()),
        ]);
        _activeItem.Font = new Font(_activeItem.Font, FontStyle.Bold); // double-click action
        _menu.Opening += (_, _) => UpdateUi(); // Startup apps may have changed in Task Manager

        _service = new KeepAwakeService(new WindowsKeepAwakeNative(), KeepAwakeOptions.FromSettings(Effective), _ui);
        _service.StateChanged += (_, _) => OnServiceStateChanged();
        _service.PulseFailed += OnPulseFailed;
        _service.KeyPressBlocked += (_, _) => OnKeyPressBlocked();
        _service.UserBackAfterBlock += (_, _) => OnUserBackAfterBlock();

        _notifyIcon = new NotifyIcon
        {
            ContextMenuStrip = _menu,
            Icon = _icons.Get(active: false),
            Text = "Wakeful",
        };
        _notifyIcon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                ToggleActive();
            }
        };

        // Drives --exit-after and the "Activate for" countdown.
        _clockTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _clockTimer.Tick += (_, _) => OnClockTick();

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;

        SyncStartupEntry();

        if (overrides.ExitAfterMinutes is int minutes)
        {
            SetExitAfter(minutes);
        }

        _notifyIcon.Visible = true;
        if (!(saved.StartInactive || overrides.StartOff))
        {
            TryRun(_service.Start, "Wakeful could not start");
        }

        UpdateUi();

        if (store.LastLoadError is not null)
        {
            ShowSettingsFileNotice();
        }
        else if (firstRun)
        {
            ShowFirstRunTip();
        }

        instance?.Listen(args => _ui.Post(_ => HandleForwardedArguments(args), null));
    }

    internal bool IsActiveForTests => _service.IsActive;

    internal void PulseFailedForTests(KeepAwakeErrorEventArgs e) => OnPulseFailed(this, e);

    internal void KeyPressBlockedForTests() => OnKeyPressBlocked();

    internal void UserBackAfterBlockForTests() => OnUserBackAfterBlock();

    internal void SessionSwitchForTests(SessionSwitchReason reason) => OnSessionSwitch(this, new SessionSwitchEventArgs(reason));

    internal bool ClockRunningForTests => _clockTimer.Enabled;

    internal ContextMenuStrip MenuForTests => _menu;

    internal string TooltipForTests => _notifyIcon.Text;

    internal void ActivateForForTests(TimeSpan duration) => ActivateFor(duration);

    internal void ToggleActiveForTests() => ToggleActive();

    internal void ClockTickForTests() => OnClockTick();

    internal void ForwardArgumentsForTests(params string[] args) => HandleForwardedArguments(args);

    internal void ToggleStartWithWindowsForTests() => ToggleStartWithWindows();

    internal bool StartWithWindowsCheckedForTests => _startupItem.Checked;

    internal string? StartWithWindowsTextForTests => _startupItem.Text;

    internal SettingsForm? SettingsFormForTests => _settingsForm;

    internal void ShowSettingsForTests() => ShowSettings();

    /// <summary>The title and text of the last notification shown.</summary>
    internal (string Title, string Text)? LastBalloonForTests { get; private set; }

    /// <summary>The saved settings with any command-line overrides applied.</summary>
    private AppSettings Effective => _overrides.ApplyTo(_saved);

    protected override void ExitThreadCore()
    {
        if (!_exiting)
        {
            _exiting = true;

            // Stop the timer and clear SetThreadExecutionState before anything else.
            _service.Dispose();
            _clockTimer.Stop();
            _countdown.Cancel();

            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;

            _settingsForm?.CloseWithoutPrompt();
            _aboutForm?.Close();
            _customForm?.Close();
            _notifyIcon.Visible = false;
        }

        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _service.Dispose();
            _clockTimer.Dispose();
            _notifyIcon.Dispose();
            _menu.Dispose();
            _icons.Dispose();
            _settingsForm?.Dispose();
            _aboutForm?.Dispose();
            _customForm?.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Double-click or the Active item. Turning Wakeful on or off by hand ends any countdown.</summary>
    private void ToggleActive()
    {
        _countdown.Cancel();
        UpdateClockTimer();
        TryRun(_service.Toggle, "Wakeful could not change state");
        UpdateUi();
    }

    private ToolStripMenuItem BuildActivateForMenu()
    {
        var menu = new ToolStripMenuItem("Activate &for");
        foreach (var duration in ActiveCountdown.Presets)
        {
            menu.DropDownItems.Add(new ToolStripMenuItem(ActiveCountdown.FormatDuration(duration), null, (_, _) => ActivateFor(duration)));
        }

        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(new ToolStripMenuItem("&Custom…", null, (_, _) => ShowCustomDuration()));
        return menu;
    }

    /// <summary>Turns Wakeful on for <paramref name="duration"/>, replacing any running countdown.</summary>
    private void ActivateFor(TimeSpan duration)
    {
        if (_exiting)
        {
            return;
        }

        // Started before the service, so the menu and tooltip show the time left as soon as
        // Wakeful turns on.
        _countdown.Start(duration);
        TryRun(_service.Start, "Wakeful could not start");
        if (!_service.IsActive)
        {
            _countdown.Cancel();
        }

        UpdateClockTimer();
        UpdateUi();
    }

    private void ShowCustomDuration()
    {
        if (_customForm is { IsDisposed: false })
        {
            _customForm.Activate();
            return;
        }

        _customForm = new CustomDurationForm(_lastCustomDuration, duration =>
        {
            _lastCustomDuration = duration;
            ActivateFor(duration);
        });
        _customForm.FormClosed += (_, _) =>
        {
            _customForm?.Dispose();
            _customForm = null;
        };
        _customForm.Show();
        _customForm.Activate();
    }

    private void OnServiceStateChanged()
    {
        // However Wakeful was turned off (menu, double-click, a forwarded --startoff), a
        // countdown doesn't outlive it.
        if (!_service.IsActive && _countdown.IsRunning)
        {
            _countdown.Cancel();
            UpdateClockTimer();
        }

        UpdateUi();
    }

    /// <summary>Start with Windows is on here, but Windows skips it because of Task Manager.</summary>
    private bool StartupTurnedOff => _saved.StartWithWindows && _startup.IsTurnedOffInWindows();

    private void ToggleStartWithWindows()
    {
        if (StartupTurnedOff)
        {
            // Only the user can switch it back on, so take them there.
            TryRun(_startup.OpenStartupApps, "Startup apps could not be opened");
            return;
        }

        var enable = !_saved.StartWithWindows;
        if (!ReloadUnopenedSettings())
        {
            ShowBalloon("Start with Windows", "Not changed, because settings.json can't be opened right now. Another program may be using it. Try again in a moment.", ToolTipIcon.Warning);
            return;
        }

        var updated = _saved.Clone();
        updated.StartWithWindows = enable;
        var problem = TrySaveSettings(updated, clearOverrides: false).Problem;
        if (_saved.StartWithWindows == enable)
        {
            // Otherwise saving an open Settings window would put the old value back.
            _settingsForm?.UpdateStartWithWindows(enable);
        }

        if (problem is not null)
        {
            ShowBalloon("Start with Windows", problem, ToolTipIcon.Warning);
        }
    }

    /// <summary>
    /// When settings.json could not be opened at start-up, the defaults are in use and the user's
    /// settings are still in the file. Tries to read them again, so that a change made now doesn't
    /// replace them with the defaults. Returns false when the file still can't be opened.
    /// </summary>
    private bool ReloadUnopenedSettings()
    {
        if (!_store.CouldNotOpenFile)
        {
            return true;
        }

        var loaded = _store.Load();
        if (_store.CouldNotOpenFile)
        {
            return false;
        }

        _saved = loaded;
        SyncStartupEntry(); // start-up did this with the defaults
        TryRun(() => _service.Configure(KeepAwakeOptions.FromSettings(Effective)), "The settings could not be applied");
        UpdateUi();
        return true;
    }

    private void ShowSettings()
    {
        if (_settingsForm is { IsDisposed: false })
        {
            _settingsForm.Activate();
            return;
        }

        // Shows the user's own settings if the file can be opened by now.
        var opened = ReloadUnopenedSettings();
        // The saved values, not the ones from the command line: what it shows is what Save saves.
        _settingsForm = new SettingsForm(_saved, _store.FilePath, settings => TrySaveSettings(settings, clearOverrides: true), _startup);
        _settingsForm.FormClosed += (_, _) =>
        {
            _settingsForm?.Dispose();
            _settingsForm = null;
        };
        _settingsForm.ShowCommandLineNote(DescribeCommandLineOptions());
        if (!opened)
        {
            _settingsForm.ShowFileWarning();
        }

        _settingsForm.Show();
        _settingsForm.Activate();
    }

    private void ShowAbout()
    {
        if (_aboutForm is { IsDisposed: false })
        {
            _aboutForm.Activate();
            return;
        }

        _aboutForm = new AboutForm(_store.FilePath);
        _aboutForm.FormClosed += (_, _) =>
        {
            _aboutForm?.Dispose();
            _aboutForm = null;
        };
        _aboutForm.Show();
        _aboutForm.Activate();
    }

    /// <summary>
    /// Saves <paramref name="settings"/> and applies them at once. Saving from the dialog replaces
    /// any command-line overrides.
    /// </summary>
    private SaveResult TrySaveSettings(AppSettings settings, bool clearOverrides)
    {
        var errors = SettingsValidator.Validate(settings);
        if (errors.Count > 0)
        {
            return new SaveResult(false, string.Join(Environment.NewLine, errors));
        }

        try
        {
            _store.Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SaveResult(false, $"The settings could not be saved to {_store.FilePath}: {ex.Message}");
        }

        var startupTurnedOn = settings.StartWithWindows && !_saved.StartWithWindows;
        _saved = SettingsValidator.Normalize(settings);
        if (clearOverrides)
        {
            _overrides = _overrides with { IntervalSeconds = null, Key = null, Mode = null };
        }

        string? problem = null;
        try
        {
            _startup.Apply(_saved.StartWithWindows);
            if (startupTurnedOn && _startup.IsTurnedOffInWindows())
            {
                problem = "The settings were saved, but Windows won't start Wakeful yet: it is turned off under Startup apps in Task Manager. Turn it on there.";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            problem = $"The settings were saved, but Start with Windows could not be changed: {ex.Message}";
        }

        TryRun(() => _service.Configure(KeepAwakeOptions.FromSettings(Effective)), "The new settings could not be applied");
        UpdateUi();
        return new SaveResult(true, problem);
    }

    /// <summary>Arguments from a second copy of Wakeful that was started while this one runs.</summary>
    private void HandleForwardedArguments(string[] args)
    {
        if (_exiting)
        {
            return;
        }

        var result = CommandLineParser.Parse(args);
        if (!result.Success)
        {
            ShowBalloon("Wakeful", result.Error!, ToolTipIcon.Error);
            return;
        }

        var options = result.Options!;
        if (!options.HasAny || options.ShowHelp)
        {
            ShowBalloon("Wakeful is already running", "Double-click the cup to turn it on or off; right-click for options.", ToolTipIcon.Info);
            return;
        }

        _overrides = _overrides with
        {
            IntervalSeconds = options.IntervalSeconds ?? _overrides.IntervalSeconds,
            Key = options.Key ?? _overrides.Key,
            Mode = options.Mode ?? _overrides.Mode,
        };
        TryRun(() => _service.Configure(KeepAwakeOptions.FromSettings(Effective)), "The options could not be applied");

        if (options.StartOff)
        {
            TryRun(_service.Stop, "Wakeful could not change state");
        }

        if (options.ExitAfterMinutes is int minutes)
        {
            SetExitAfter(minutes);
        }

        UpdateUi();
        ShowBalloon("Wakeful", "Options applied: " + DescribeState(), ToolTipIcon.Info);
    }

    private void SetExitAfter(int minutes)
    {
        _exitAtTick = Environment.TickCount64 + ((long)minutes * 60_000);
        UpdateClockTimer();
    }

    private void UpdateClockTimer() => _clockTimer.Enabled = !_exiting && (_exitAtTick is not null || _countdown.IsRunning);

    private void OnClockTick()
    {
        if (_exitAtTick is { } exitAt && Environment.TickCount64 >= exitAt)
        {
            _clockTimer.Stop();
            ExitThread();
            return;
        }

        if (_countdown.HasEnded)
        {
            // Time's up: the same as turning Wakeful off by hand, plus a notice so that the PC
            // going to sleep later is no surprise.
            var duration = _countdown.Duration;
            _countdown.Cancel();
            TryRun(_service.Stop, "Wakeful could not change state");
            UpdateClockTimer();
            UpdateUi();
            if (!_service.IsActive)
            {
                ShowBalloon("Wakeful is now inactive", ActiveCountdown.FormatTimeUp(duration), ToolTipIcon.Info);
            }

            return;
        }

        UpdateActiveItemText();
        UpdateTooltip();
    }

    /// <summary>
    /// Windows 11 hides new tray icons under the ^ button, so on the very first run say where
    /// Wakeful went. Saving the settings file now means the tip is shown only once.
    /// </summary>
    private void ShowFirstRunTip()
    {
        try
        {
            if (!File.Exists(_store.FilePath))
            {
                _store.Save(_saved);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // The tip then shows again next time, which is harmless.
        }

        ShowBalloon(
            "Wakeful is running in the tray",
            "Double-click the cup to turn it on or off. It waits while you use the PC. Tip: drag the cup out of the ^ menu so it's always visible.",
            ToolTipIcon.Info);
    }

    private void SyncStartupEntry()
    {
        try
        {
            // A Run entry made outside Wakeful (or before settings.json was lost) wins.
            if (!_saved.StartWithWindows && _startup.IsEnabled())
            {
                _saved.StartWithWindows = true;

                // When the file could not be opened, _saved holds the defaults: saving them now
                // would replace the user's settings.
                if (!_store.CouldNotOpenFile)
                {
                    _store.Save(_saved);
                }
            }

            // Rewrites the entry if the exe has moved since it was made.
            if (_saved.StartWithWindows)
            {
                _startup.Apply(true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Not fatal: the menu still shows the saved choice.
        }
    }

    private void OnPulseFailed(object? sender, KeepAwakeErrorEventArgs e)
    {
        if (DateTime.UtcNow - _lastFailureNoticeUtc < FailureNoticeInterval)
        {
            return;
        }

        _lastFailureNoticeUtc = DateTime.UtcNow;
        if (e.OnlyKeyPress)
        {
            ShowBalloon("The key press failed", "The PC and screen still stay on. Wakeful will try again.", ToolTipIcon.Warning);
        }
        else
        {
            ShowBalloon("Wakeful could not keep the PC awake", DescribeFailure(e.Error), ToolTipIcon.Warning);
        }
    }

    internal static string DescribeFailure(Exception error) => error is Win32Exception
        ? "Windows didn't accept the request to stay awake. Wakeful will try again."
        : error.Message;

    /// <summary>
    /// Windows drops the key presses while an app running as administrator is in front. Said once
    /// when it happens, for someone who is still near the PC. On the lock screen presses are blocked
    /// too, but nothing is wrong there: the user locked the PC.
    /// </summary>
    private void OnKeyPressBlocked()
    {
        if (!_sessionLocked)
        {
            _blockShown = true;
            ShowBalloon(
                "Key presses are blocked",
                "An app running as administrator is in front. Click another window or the taskbar before you leave.",
                ToolTipIcon.Warning);
        }
    }

    /// <summary>
    /// Tray notifications disappear after a few seconds and aren't kept, so a user who was away
    /// hears about the block again when they are back.
    /// </summary>
    private void OnUserBackAfterBlock()
    {
        if (!_blockShown)
        {
            return;
        }

        _blockShown = false;
        if (_sessionLocked)
        {
            _blockNoticeDue = true;
            return;
        }

        ShowBalloon(
            "Key presses were blocked while you were away",
            "An app running as administrator was in front. Next time, click another window or the taskbar before you leave.",
            ToolTipIcon.Warning);
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        _sessionLocked = e.Reason is SessionSwitchReason.SessionLock
            or SessionSwitchReason.ConsoleDisconnect
            or SessionSwitchReason.RemoteDisconnect;
        if (!_sessionLocked && _blockNoticeDue)
        {
            _blockNoticeDue = false;
            _blockShown = true;
            OnUserBackAfterBlock();
        }
    }

    /// <summary>Says why the defaults are in use. Short, because Windows cuts long notifications off.</summary>
    private void ShowSettingsFileNotice()
    {
        if (_store.CouldNotOpenFile)
        {
            ShowBalloon(
                "Settings could not be opened",
                "Another program may be using settings.json. Wakeful uses the defaults for now and left your file as it is.",
                ToolTipIcon.Warning);
            return;
        }

        var kept = File.Exists(_store.FilePath + ".bad") ? " A copy was kept as settings.json.bad." : string.Empty;
        ShowBalloon("Settings were reset", "settings.json could not be read, so Wakeful uses the defaults." + kept, ToolTipIcon.Warning);
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        // Switching between light and dark mode raises the General category.
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
        {
            _ui.Post(_ =>
            {
                // WinForms only swaps its light/dark palette inside SetColorMode, so ask again
                // to follow a theme change made while Wakeful is running.
                if (!_exiting)
                {
                    Application.SetColorMode(SystemColorMode.System);
                }

                UpdateUi();
            }, null);
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        _ui.Post(_ =>
        {
            _icons.Reset();
            UpdateUi();
        }, null);

    private void UpdateUi()
    {
        if (_exiting)
        {
            return;
        }

        var active = _service.IsActive;
        _notifyIcon.Icon = _icons.Get(active);
        _activeItem.Checked = active;
        UpdateActiveItemText();
        var startupTurnedOff = StartupTurnedOff;
        _startupItem.Checked = _saved.StartWithWindows && !startupTurnedOff;
        _startupItem.Text = StartupRegistration.Label(startupTurnedOff);
        _settingsForm?.ShowCommandLineNote(DescribeCommandLineOptions());
        UpdateTooltip();
    }

    private void UpdateActiveItemText()
    {
        var text = _countdown.IsRunning
            ? $"&Active ({ActiveCountdown.FormatRemaining(_countdown.Remaining)})"
            : "&Active";
        if (_activeItem.Text != text)
        {
            _activeItem.Text = text;
        }
    }

    private void UpdateTooltip()
    {
        var text = "Wakeful: " + DescribeState();
        if (_exitAtTick is { } exitAt)
        {
            var left = TimeSpan.FromMilliseconds(exitAt - Environment.TickCount64);
            var minutes = Math.Max(1, (int)Math.Ceiling(left.TotalMinutes));
            text += string.Create(CultureInfo.CurrentCulture, $"\nExits in {minutes} min");
        }

        // NotifyIcon.Text is limited to 127 characters.
        if (text.Length > 127)
        {
            text = text[..127];
        }

        if (_notifyIcon.Text != text)
        {
            _notifyIcon.Text = text;
        }
    }

    /// <summary>What command-line options make Wakeful do, or null when they change nothing.</summary>
    private string? DescribeCommandLineOptions()
    {
        var action = DescribeAction(KeepAwakeOptions.FromSettings(Effective));
        return action == DescribeAction(KeepAwakeOptions.FromSettings(_saved)) ? null : action;
    }

    /// <summary>What Wakeful does while it is active, for the tooltip and the note in Settings.</summary>
    private static string DescribeAction(KeepAwakeOptions options)
    {
        if (options.Mode == KeepAwakeMode.ExecutionState)
        {
            return "tells Windows to stay awake";
        }

        var seconds = (int)options.Interval.TotalSeconds;
        return $"presses {options.Key.DisplayName} every {seconds} s while you're away";
    }

    private string DescribeState()
    {
        var state = _service.IsActive ? "Active" : "Inactive";
        if (_service.IsActive && _countdown.IsRunning)
        {
            state += $" ({ActiveCountdown.FormatRemaining(_countdown.Remaining)})";
        }

        // After the time left, which would otherwise read as how long the pause lasts.
        if (_service.IsWaitingForUser)
        {
            state += ", paused";
        }

        return $"{state}\n({DescribeAction(_service.Options)})";
    }

    private void ShowBalloon(string title, string text, ToolTipIcon icon)
    {
        if (!_exiting)
        {
            LastBalloonForTests = (title, text);
            _notifyIcon.ShowBalloonTip(5000, title, text, icon);
        }
    }

    private void TryRun(Action action, string failureTitle)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException)
        {
            ShowBalloon(failureTitle, ex.Message, ToolTipIcon.Error);
        }
    }
}
