using System.ComponentModel;
using System.Diagnostics;
using Wakeful.Core;

namespace Wakeful;

/// <summary>How saving the settings went.</summary>
/// <param name="Saved">True when the settings were saved, even if something else went wrong.</param>
/// <param name="Problem">What to tell the user, or null when everything worked.</param>
internal sealed record SaveResult(bool Saved, string? Problem)
{
    public static SaveResult Ok { get; } = new(true, null);
}

/// <summary>
/// The settings dialog. Built in code (no designer file) with auto-sizing layout panels so it
/// scales cleanly at any DPI. Save validates, then hands the settings to the tray app, which saves
/// and applies them at once. Cancel, Esc and the close button discard changes, asking first if
/// anything was changed.
/// </summary>
internal sealed class SettingsForm : ThemedForm
{
    private readonly Func<AppSettings, SaveResult> _save;
    private readonly IStartupEntry? _startup;

    private readonly LinkLabel _fileLink = new() { AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(3, 4, 3, 8) };
    private readonly Label _commandLineNote = new() { AutoSize = true, UseMnemonic = false, MaximumSize = new Size(420, 0), Margin = new Padding(3, 3, 3, 10), Visible = false };
    private readonly Label _fileWarning = new()
    {
        Text = "settings.json can't be opened right now, so these are the defaults, not your settings. " +
               "Close this window and try again in a moment. Save would replace your settings.",
        AutoSize = true,
        UseMnemonic = false,
        MaximumSize = new Size(420, 0),
        Margin = new Padding(3, 3, 3, 10),
        Visible = false,
    };
    private readonly SecondsBox _interval = new(AppSettings.MinIntervalSeconds, AppSettings.MaxIntervalSeconds, SettingsValidator.TryParseInterval);
    private readonly Label _intervalUnit = new()
    {
        Text = $"seconds ({AppSettings.MinIntervalSeconds}–{AppSettings.MaxIntervalSeconds})",
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Padding = new Padding(0, 4, 0, 0),
    };
    private readonly RadioButton _modeKey = new() { Text = "&Simulate a key press", AutoSize = true };
    private readonly RadioButton _modeStes = new() { Text = "&Tell Windows to stay awake (no input)", AutoSize = true };
    private readonly ComboBox _key = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, Anchor = AnchorStyles.Left };
    private readonly Button _capture = new() { Text = "&Capture…", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly Label _keyHint = Hint();
    private readonly CheckBox _onlyWhenIdle = new() { Text = "Only press keys when I'm &away, after", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly SecondsBox _idle = new(AppSettings.MinIdleSeconds, AppSettings.MaxIdleSeconds, SettingsValidator.TryParseIdleSeconds);
    private readonly Label _idleUnit = new() { Text = "seconds without input", AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 4, 0, 0) };
    private readonly Label _idleHint = Hint();
    private readonly CheckBox _startWithWindows = new() { Text = StartupRegistration.Label(turnedOffInWindows: false), AutoSize = true };
    private readonly LinkLabel _startupApps = new() { Text = "Open Startup apps", AutoSize = true, Anchor = AnchorStyles.Left, Visible = false };
    private readonly CheckBox _startInactive = new() { Text = "Start &inactive", AutoSize = true };
    private readonly Button _ok = new() { Text = "Save", AutoSize = true, MinimumSize = new Size(80, 0) };
    private readonly Button _cancel = new() { Text = "Cancel", AutoSize = true, MinimumSize = new Size(80, 0) };
    private readonly ErrorProvider _errors = new() { BlinkStyle = ErrorBlinkStyle.NeverBlink };

    // Follows Task Manager's Startup apps while the window is open; Windows doesn't announce changes.
    private readonly System.Windows.Forms.Timer _startupCheck = new() { Interval = 1000 };

    private readonly KeyItem _captureItem = KeyItem.CaptureCommand();
    private KeyItem? _customItem;
    private KeyItem? _lastKeyItem;
    private bool _capturing;
    private string _initialState = string.Empty;
    private bool _initialStartWithWindows;
    private bool _startupTurnedOff;
    private bool _startupChoice; // Start with Windows while the checkbox shows "off in Task Manager"
    private bool _saved;
    private bool _closeWithoutPrompt;

    /// <summary>Asks whether to discard changes; true discards. Replaced in tests.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<IWin32Window, bool> ConfirmDiscard { get; set; } = owner =>
        MessageBox.Show(
            owner,
            "You have changed some settings. Discard your changes?",
            "Wakeful Settings",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    /// <summary>Shows why saving failed or only partly worked. Replaced in tests.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action<IWin32Window, string> ShowProblem { get; set; } = (owner, problem) =>
        MessageBox.Show(owner, problem, "Wakeful", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    internal Button SaveButtonForTests => _ok;

    internal Button CancelButtonForTests => _cancel;

    internal NumericUpDown IntervalBoxForTests => _interval;

    internal NumericUpDown IdleBoxForTests => _idle;

    internal CheckBox OnlyWhenIdleForTests => _onlyWhenIdle;

    internal Label CommandLineNoteForTests => _commandLineNote;

    internal Label FileWarningForTests => _fileWarning;

    internal Label IdleHintForTests => _idleHint;

    internal CheckBox StartWithWindowsForTests => _startWithWindows;

    internal LinkLabel StartupAppsLinkForTests => _startupApps;

    internal RadioButton NoInputModeForTests => _modeStes;

    internal ComboBox KeyBoxForTests => _key;

    internal Button CaptureButtonForTests => _capture;

    internal bool IsCapturingForTests => _capturing;

    /// <param name="startup">Tells whether Task Manager has Wakeful switched off; may be left out in tests.</param>
    public SettingsForm(AppSettings current, string settingsPath, Func<AppSettings, SaveResult> save, IStartupEntry? startup = null)
    {
        _save = save;
        _startup = startup;

        Text = "Wakeful Settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        Font = SystemFonts.MessageBoxFont ?? Font;
        AcceptButton = _ok;
        CancelButton = _cancel; // Esc clicks Cancel
        KeyPreview = true;

        BuildLayout(settingsPath);
        LoadValues(current);
        RememberAsSaved();
        RefreshStartupState();

        _modeKey.CheckedChanged += (_, _) => OnModeChanged();
        _onlyWhenIdle.CheckedChanged += (_, _) => UpdateEnabledControls();
        _interval.ValueChanged += (_, _) => UpdateIdleHint();
        _idle.ValueChanged += (_, _) => UpdateIdleHint();
        _key.SelectedIndexChanged += OnKeySelected;
        _capture.Click += (_, _) => BeginCapture();
        _startupApps.LinkClicked += (_, _) => _startup?.OpenStartupApps();
        _startupCheck.Tick += (_, _) => RefreshStartupState();
        _ok.Click += (_, _) => OnSave();
        _cancel.Click += (_, _) => Close();
        ApplyTheme();
    }

    protected override void ApplyThemeColors()
    {
        _fileWarning.ForeColor = Theme.WarningText;
        _commandLineNote.ForeColor = Theme.AccentText;
        Theme.StyleLink(_startupApps);
        Theme.StyleLink(_fileLink);
        UpdateIdleHint();
        if (_capturing)
        {
            _keyHint.ForeColor = Theme.AccentText;
        }

        UpdateKeyHint();
    }

    /// <summary>Closes the window without asking about unsaved changes, e.g. when Wakeful exits.</summary>
    public void CloseWithoutPrompt()
    {
        _closeWithoutPrompt = true;
        Close();
    }

    /// <summary>
    /// Warns that settings.json could not be opened: this window then shows the defaults, and
    /// saving them would replace the user's own settings.
    /// </summary>
    public void ShowFileWarning() => _fileWarning.Visible = true;

    /// <summary>
    /// Says that command-line options are in use, since this window shows the saved settings
    /// instead. Null hides the note.
    /// </summary>
    public void ShowCommandLineNote(string? action)
    {
        var text = action is null ? string.Empty : $"Command-line options are in use ({action}). Save ends them and uses these settings.";
        if (_commandLineNote.Text != text)
        {
            _commandLineNote.Text = text;
            _commandLineNote.Visible = text.Length > 0;
        }
    }

    /// <summary>Follows a change made in the tray menu while this window is open.</summary>
    public void UpdateStartWithWindows(bool enabled)
    {
        _initialStartWithWindows = enabled;
        _startupChoice = enabled;
        _startWithWindows.Checked = enabled && !_startupTurnedOff;
        RefreshStartupState();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _startupCheck.Enabled = _startup is not null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _startupCheck.Dispose();
            _errors.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>What Start with Windows is set to, even while the checkbox shows it as switched off.</summary>
    private bool StartWithWindowsChoice => _startupTurnedOff ? _startupChoice : _startWithWindows.Checked;

    /// <summary>
    /// When Task Manager has Wakeful switched off, the checkbox says so and can't be ticked: only
    /// Windows' Startup apps can switch it back on. The saved choice is kept meanwhile.
    /// </summary>
    private void RefreshStartupState()
    {
        var turnedOff = _initialStartWithWindows && _startup?.IsTurnedOffInWindows() == true;
        if (turnedOff == _startupTurnedOff)
        {
            return;
        }

        var choice = StartWithWindowsChoice;
        _startupTurnedOff = turnedOff;
        _startupChoice = choice;
        _startWithWindows.Checked = choice && !turnedOff;
        _startWithWindows.Enabled = !turnedOff;
        _startWithWindows.Text = StartupRegistration.Label(turnedOff);
        _startupApps.Visible = turnedOff;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel || _saved || _closeWithoutPrompt || e.CloseReason != CloseReason.UserClosing)
        {
            return;
        }

        if (_capturing)
        {
            EndCapture(null);
        }

        if (CurrentState() == _initialState && StartWithWindowsChoice == _initialStartWithWindows)
        {
            return;
        }

        if (!ConfirmDiscard(this))
        {
            e.Cancel = true; // keep editing
        }
    }

    /// <summary>Captures the next key while in capture mode. Runs before any control sees the key.</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!_capturing)
        {
            return base.ProcessCmdKey(ref msg, keyData);
        }

        var keyCode = keyData & Keys.KeyCode;
        if (keyCode == Keys.Escape)
        {
            EndCapture(null);
            return true;
        }

        var key = KeyCatalog.FromCode((ushort)keyCode);
        var rejection = KeyCatalog.GetRejectionReason(key);
        if (rejection is not null)
        {
            _keyHint.Text = rejection + " Press another key, or Esc to cancel.";
            _keyHint.ForeColor = Theme.ErrorText;
            return true;
        }

        EndCapture(key);
        return true;
    }

    private void BuildLayout(string settingsPath)
    {
        var grid = new TableLayoutPanel
        {
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        // settings.json could not be opened
        grid.Controls.Add(_fileWarning);
        grid.SetColumnSpan(_fileWarning, 2);

        // Command-line options in use
        grid.Controls.Add(_commandLineNote);
        grid.SetColumnSpan(_commandLineNote, 2);

        // Interval
        AddRow(grid, "&Interval:", Flow(_interval, _intervalUnit));

        // Mode
        var modeBox = new GroupBox { Text = "Mode", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Padding = new Padding(8) };
        var modeFlow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        modeFlow.Controls.Add(_modeKey);
        modeFlow.Controls.Add(_modeStes);
        modeBox.Controls.Add(modeFlow);
        grid.Controls.Add(modeBox);
        grid.SetColumnSpan(modeBox, 2);

        // Key
        AddRow(grid, "&Key to press:", Flow(_key, _capture));
        grid.Controls.Add(new Label { AutoSize = true });
        grid.Controls.Add(_keyHint);

        // Only when idle
        var idleRow = Flow(_onlyWhenIdle, _idle, _idleUnit);
        idleRow.Margin = new Padding(0, 2, 0, 0);
        grid.Controls.Add(idleRow);
        grid.SetColumnSpan(idleRow, 2);
        _idleHint.Margin = new Padding(20, 0, 3, 6);
        grid.Controls.Add(_idleHint);
        grid.SetColumnSpan(_idleHint, 2);

        // Options
        var checks = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 4) };
        checks.Controls.Add(Flow(_startWithWindows, _startupApps));
        checks.Controls.Add(_startInactive);
        grid.Controls.Add(checks);
        grid.SetColumnSpan(checks, 2);

        // Settings file location
        _fileLink.Text = "Settings file: " + settingsPath;
        _fileLink.LinkArea = new LinkArea("Settings file: ".Length, settingsPath.Length);
        _fileLink.LinkClicked += (_, _) => OpenFolder(settingsPath);
        grid.Controls.Add(_fileLink);
        grid.SetColumnSpan(_fileLink, 2);

        // Buttons
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Dock = DockStyle.Fill,
            WrapContents = false,
        };
        buttons.Controls.Add(_cancel);
        buttons.Controls.Add(_ok);

        // Laid out right to left, so set the Tab order by hand: the main button comes first.
        _ok.TabIndex = 0;
        _cancel.TabIndex = 1;
        grid.Controls.Add(buttons);
        grid.SetColumnSpan(buttons, 2);

        Controls.Add(grid);
    }

    private void LoadValues(AppSettings settings)
    {
        _interval.Value = Math.Clamp(settings.IntervalSeconds, AppSettings.MinIntervalSeconds, AppSettings.MaxIntervalSeconds);
        _modeKey.Checked = settings.Mode == KeepAwakeMode.KeyPress;
        _modeStes.Checked = settings.Mode == KeepAwakeMode.ExecutionState;
        _onlyWhenIdle.Checked = settings.OnlyWhenIdle;
        _idle.Value = Math.Clamp(settings.IdleSeconds, AppSettings.MinIdleSeconds, AppSettings.MaxIdleSeconds);
        _startWithWindows.Checked = settings.StartWithWindows;
        _startInactive.Checked = settings.StartInactive;

        foreach (var key in KeyCatalog.SafeKeys)
        {
            _key.Items.Add(KeyItem.For(key));
        }

        _key.Items.Add(_captureItem);

        var current = KeyCatalog.TryParse(settings.Key, out var parsed) ? parsed : KeyCatalog.Default;
        SelectKey(current);
        UpdateEnabledControls();
    }

    /// <summary>Makes the values shown the ones that later changes are compared with.</summary>
    private void RememberAsSaved()
    {
        _initialState = CurrentState();
        _initialStartWithWindows = StartWithWindowsChoice;
    }

    /// <summary>
    /// What the user can change, as text, to tell whether anything was changed. Start with Windows
    /// is compared on its own, because the tray menu can change it while this window is open.
    /// </summary>
    private string CurrentState() => string.Join(
        "|",
        _interval.Text,
        _modeKey.Checked,
        _lastKeyItem?.Key.Code,
        _onlyWhenIdle.Checked,
        _idle.Text,
        _startInactive.Checked);

    private void SelectKey(VirtualKey key)
    {
        var existing = _key.Items.OfType<KeyItem>().FirstOrDefault(i => !i.IsCaptureCommand && i.Key.Code == key.Code);
        if (existing is null)
        {
            // A captured key goes in its own entry, just above "Press a key to capture…".
            if (_customItem is not null)
            {
                _key.Items.Remove(_customItem);
            }

            _customItem = KeyItem.For(key, custom: true);
            _key.Items.Insert(_key.Items.IndexOf(_captureItem), _customItem);
            existing = _customItem;
        }

        _lastKeyItem = existing;
        _key.SelectedItem = existing;
        UpdateKeyHint();
    }

    private void OnKeySelected(object? sender, EventArgs e)
    {
        if (_key.SelectedItem is KeyItem { IsCaptureCommand: true })
        {
            BeginCapture();
            return;
        }

        _lastKeyItem = _key.SelectedItem as KeyItem;
        _errors.SetError(_key, null);
        UpdateKeyHint();
    }

    private void BeginCapture()
    {
        _capturing = true;
        _key.Enabled = false;
        _capture.Enabled = false;
        _ok.Enabled = false;
        _keyHint.ForeColor = Theme.AccentText;
        _keyHint.Text = "Press the key Wakeful should use… (Esc cancels)";
        Focus();
    }

    private void EndCapture(VirtualKey? key)
    {
        _capturing = false;
        _ok.Enabled = true;
        UpdateEnabledControls();

        if (key is { } captured)
        {
            SelectKey(captured);
        }
        else if (_lastKeyItem is not null)
        {
            _key.SelectedItem = _lastKeyItem;
            UpdateKeyHint();
        }

        if (_capture.Enabled)
        {
            _capture.Focus();
        }
    }

    private void OnModeChanged()
    {
        if (_capturing && !_modeKey.Checked)
        {
            EndCapture(null); // the no-input mode has no key to choose
        }

        UpdateEnabledControls();
    }

    private void UpdateEnabledControls()
    {
        var keyMode = _modeKey.Checked;
        _interval.Enabled = keyMode;
        _intervalUnit.Enabled = keyMode;
        _key.Enabled = keyMode && !_capturing;
        _capture.Enabled = keyMode && !_capturing;
        _onlyWhenIdle.Enabled = keyMode;
        _idle.Enabled = keyMode && _onlyWhenIdle.Checked;
        _idleUnit.Enabled = _idle.Enabled;
        UpdateKeyHint();
        UpdateIdleHint();
    }

    private void UpdateKeyHint()
    {
        if (_capturing)
        {
            return;
        }

        if (!_modeKey.Checked)
        {
            _keyHint.ForeColor = Theme.HintText;
            _keyHint.Text = "No key is pressed in this mode. Windows will not sleep or turn the display off, but apps may still show you as away, and a screen saver or lock policy may still start.";
            return;
        }

        if (_key.SelectedItem is not KeyItem { IsCaptureCommand: false } item)
        {
            _keyHint.Text = string.Empty;
            return;
        }

        if (KeyCatalog.IsSafe(item.Key))
        {
            _keyHint.ForeColor = Theme.HintText;
            _keyHint.Text = KeyCatalog.IsToggleKey(item.Key)
                ? $"{item.Key.DisplayName} is pressed twice so its on/off state does not change."
                : $"{item.Key.DisplayName} does nothing in almost every app.";
        }
        else
        {
            _keyHint.ForeColor = Theme.WarningText;
            _keyHint.Text = $"{item.Key.DisplayName} may type or trigger shortcuts in the app you are using. F13–F24 are the safest choice.";
        }
    }

    private void UpdateIdleHint()
    {
        _idleHint.ForeColor = Theme.HintText;
        if (!_modeKey.Checked)
        {
            _idleHint.Text = "Only used in key-press mode.";
            return;
        }

        var interval = (int)_interval.Value;
        if (!_onlyWhenIdle.Checked)
        {
            _idleHint.Text = $"Presses every {interval} s, even while you are using the PC.";
            return;
        }

        var maxGap = SettingsValidator.MaxSecondsWithoutInput(new AppSettings
        {
            IntervalSeconds = interval,
            OnlyWhenIdle = true,
            IdleSeconds = (int)_idle.Value,
        });
        _idleHint.Text = $"First press after {(int)_idle.Value} s away, then every {interval} s. Longest time without input: about {maxGap} s.";
    }

    private void OnSave()
    {
        _errors.Clear();
        var valid = _interval.TryGetSeconds(out var seconds, out var intervalError);
        if (!valid)
        {
            _errors.SetError(_interval, intervalError);
        }

        var idleValid = _idle.TryGetSeconds(out var idleSeconds, out var idleError);
        if (!idleValid)
        {
            _errors.SetError(_idle, idleError);
            valid = false;
        }

        var keyName = (_key.SelectedItem as KeyItem is { IsCaptureCommand: false } item) ? item.Key.Name : null;
        if (!KeyCatalog.TryResolve(keyName, out _, out var keyError))
        {
            _errors.SetError(_key, keyError);
            valid = false;
        }

        if (!valid)
        {
            return;
        }

        var settings = new AppSettings
        {
            IntervalSeconds = seconds,
            Key = keyName!,
            Mode = _modeStes.Checked ? KeepAwakeMode.ExecutionState : KeepAwakeMode.KeyPress,
            OnlyWhenIdle = _onlyWhenIdle.Checked,
            IdleSeconds = idleSeconds,
            StartWithWindows = StartWithWindowsChoice,
            StartInactive = _startInactive.Checked,
        };

        var result = _save(settings);
        if (result.Problem is not null)
        {
            if (result.Saved)
            {
                // Closing the window now must not ask about changes that are already saved.
                RememberAsSaved();
                RefreshStartupState();
            }

            ShowProblem(this, result.Problem);
            return;
        }

        _saved = true;
        Close();
    }

    private static Label Hint() =>
        new() { AutoSize = true, MaximumSize = new Size(420, 0), Padding = new Padding(0, 2, 0, 6) };

    private static void AddRow(TableLayoutPanel grid, string label, Control control)
    {
        grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 8, 0) });
        grid.Controls.Add(control);
    }

    private static FlowLayoutPanel Flow(params Control[] controls)
    {
        var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        panel.Controls.AddRange(controls);
        return panel;
    }

    private static void OpenFolder(string settingsPath)
    {
        var folder = Path.GetDirectoryName(settingsPath)!;
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true })?.Dispose();
    }

    private delegate bool SecondsParser(string? text, out int seconds, out string? error);

    /// <summary>
    /// A NumericUpDown for a number of seconds. NumericUpDown quietly clamps typed values when it
    /// loses focus (which clicking Save does), so this remembers what was actually typed and
    /// reports it on Save instead of saving the clamped value.
    /// </summary>
    private sealed class SecondsBox : NumericUpDown
    {
        private readonly SecondsParser _parse;
        private string? _problem;

        public SecondsBox(int minimum, int maximum, SecondsParser parse)
        {
            _parse = parse;
            Minimum = minimum;
            Maximum = maximum;
            Width = 70;
            TextAlign = HorizontalAlignment.Right;
            Anchor = AnchorStyles.Left;
        }

        public bool TryGetSeconds(out int seconds, out string? error)
        {
            if (_problem is not null && Enabled) // a grayed-out number isn't used, so it can't be wrong
            {
                seconds = 0;
                error = _problem;
                _problem = null;
                return false;
            }

            return _parse(Text, out seconds, out error);
        }

        protected override void ValidateEditText()
        {
            // NumericUpDown's own constructor sets Text = "0", which lands here before this
            // class's constructor has run, so _parse can still be null.
            if (UserEdit && _parse is not null)
            {
                _problem = _parse(Text, out _, out var error)
                    ? null
                    : error + " The box has been reset to the nearest allowed value; check it and save again.";
            }

            base.ValidateEditText();
        }
    }

    /// <summary>An entry in the key dropdown.</summary>
    private sealed class KeyItem
    {
        private readonly string _text;

        private KeyItem(VirtualKey key, string text, bool isCaptureCommand)
        {
            Key = key;
            _text = text;
            IsCaptureCommand = isCaptureCommand;
        }

        public VirtualKey Key { get; }

        public bool IsCaptureCommand { get; }

        public static KeyItem For(VirtualKey key, bool custom = false) =>
            new(key, custom ? $"{key.DisplayName} (captured)" : key.DisplayName, isCaptureCommand: false);

        public static KeyItem CaptureCommand() => new(default, "Press a key to capture…", isCaptureCommand: true);

        public override string ToString() => _text;
    }
}
