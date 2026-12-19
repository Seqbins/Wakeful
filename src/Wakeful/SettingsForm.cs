using System.Diagnostics;
using Wakeful.Core;

namespace Wakeful;

/// <summary>
/// The settings dialog. Built in code (no designer file) with auto-sizing layout panels so it
/// scales cleanly at any DPI. Save validates, then hands the settings to the tray app, which saves
/// and applies them at once.
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly Func<AppSettings, string?> _save;

    private readonly IntervalBox _interval = new()
    {
        Minimum = AppSettings.MinIntervalSeconds,
        Maximum = AppSettings.MaxIntervalSeconds,
        Width = 90,
        TextAlign = HorizontalAlignment.Right,
        Anchor = AnchorStyles.Left,
    };

    private readonly RadioButton _modeKey = new() { Text = "&Simulate a key press (SendInput)", AutoSize = true };
    private readonly RadioButton _modeStes = new() { Text = "&Tell Windows to stay awake (SetThreadExecutionState, no input)", AutoSize = true };
    private readonly ComboBox _key = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, Anchor = AnchorStyles.Left };
    private readonly Button _capture = new() { Text = "&Capture…", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly Label _keyHint = new() { AutoSize = true, MaximumSize = new Size(420, 0), Padding = new Padding(0, 2, 0, 6) };
    private readonly CheckBox _startWithWindows = new() { Text = "Start with &Windows", AutoSize = true };
    private readonly CheckBox _startInactive = new() { Text = "Start &inactive", AutoSize = true };
    private readonly Button _ok = new() { Text = "Save", AutoSize = true, MinimumSize = new Size(80, 0) };
    private readonly Button _cancel = new() { Text = "Cancel", AutoSize = true, MinimumSize = new Size(80, 0), DialogResult = DialogResult.Cancel };
    private readonly ErrorProvider _errors = new() { BlinkStyle = ErrorBlinkStyle.NeverBlink };

    private readonly KeyItem _captureItem = KeyItem.CaptureCommand();
    private KeyItem? _customItem;
    private KeyItem? _lastKeyItem;
    private bool _capturing;
    private string? _intervalProblem;

    public SettingsForm(AppSettings current, string settingsPath, Func<AppSettings, string?> save)
    {
        _save = save;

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
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath);
        AcceptButton = _ok;
        CancelButton = _cancel;
        KeyPreview = true;

        BuildLayout(settingsPath);
        LoadValues(current);

        _modeKey.CheckedChanged += (_, _) => UpdateKeyControls();
        _key.SelectedIndexChanged += OnKeySelected;
        _capture.Click += (_, _) => BeginCapture();
        _ok.Click += (_, _) => OnSave();
        _interval.OutOfRange += (_, message) =>
            _intervalProblem = message + " The box has been reset to the nearest allowed value; check it and save again.";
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
            _keyHint.ForeColor = Color.Firebrick;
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

        // Interval
        var intervalRow = Flow(_interval, new Label
        {
            Text = $"seconds ({AppSettings.MinIntervalSeconds}–{AppSettings.MaxIntervalSeconds})",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Padding = new Padding(0, 4, 0, 0),
        });
        AddRow(grid, "&Interval:", intervalRow);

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

        // Options
        var checks = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 4) };
        checks.Controls.Add(_startWithWindows);
        checks.Controls.Add(_startInactive);
        grid.Controls.Add(checks);
        grid.SetColumnSpan(checks, 2);

        // Settings file location
        var fileLink = new LinkLabel
        {
            Text = "Settings file: " + settingsPath,
            AutoSize = true,
            MaximumSize = new Size(520, 0),
            Margin = new Padding(3, 4, 3, 8),
        };
        fileLink.LinkArea = new LinkArea("Settings file: ".Length, settingsPath.Length);
        fileLink.LinkClicked += (_, _) => OpenFolder(settingsPath);
        grid.Controls.Add(fileLink);
        grid.SetColumnSpan(fileLink, 2);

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
        grid.Controls.Add(buttons);
        grid.SetColumnSpan(buttons, 2);

        Controls.Add(grid);
    }

    private void LoadValues(AppSettings settings)
    {
        _interval.Value = Math.Clamp(settings.IntervalSeconds, AppSettings.MinIntervalSeconds, AppSettings.MaxIntervalSeconds);
        _modeKey.Checked = settings.Mode == KeepAwakeMode.KeyPress;
        _modeStes.Checked = settings.Mode == KeepAwakeMode.ExecutionState;
        _startWithWindows.Checked = settings.StartWithWindows;
        _startInactive.Checked = settings.StartInactive;

        foreach (var key in KeyCatalog.SafeKeys)
        {
            _key.Items.Add(KeyItem.For(key));
        }

        _key.Items.Add(_captureItem);

        var current = KeyCatalog.TryParse(settings.Key, out var parsed) ? parsed : KeyCatalog.Default;
        SelectKey(current);
        UpdateKeyControls();
    }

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
        _keyHint.ForeColor = SystemColors.HotTrack;
        _keyHint.Text = "Press the key Wakeful should use… (Esc cancels)";
        Focus();
    }

    private void EndCapture(VirtualKey? key)
    {
        _capturing = false;
        _key.Enabled = true;
        _capture.Enabled = true;
        _ok.Enabled = true;

        if (key is { } captured)
        {
            SelectKey(captured);
        }
        else if (_lastKeyItem is not null)
        {
            _key.SelectedItem = _lastKeyItem;
            UpdateKeyHint();
        }

        _capture.Focus();
    }

    private void UpdateKeyControls()
    {
        var keyMode = _modeKey.Checked;
        _key.Enabled = keyMode && !_capturing;
        _capture.Enabled = keyMode && !_capturing;
        UpdateKeyHint();
    }

    private void UpdateKeyHint()
    {
        if (_capturing)
        {
            return;
        }

        if (!_modeKey.Checked)
        {
            _keyHint.ForeColor = SystemColors.GrayText;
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
            _keyHint.ForeColor = SystemColors.GrayText;
            _keyHint.Text = KeyCatalog.IsToggleKey(item.Key)
                ? $"{item.Key.DisplayName} is pressed twice so its on/off state does not change."
                : $"{item.Key.DisplayName} does nothing in almost every app.";
        }
        else
        {
            _keyHint.ForeColor = Color.DarkGoldenrod;
            _keyHint.Text = $"{item.Key.DisplayName} may type or trigger shortcuts in the app you are using. F13–F24 are the safest choice.";
        }
    }

    private void OnSave()
    {
        _errors.Clear();
        var valid = true;
        var seconds = 0;

        // NumericUpDown quietly clamps typed values when it loses focus (which clicking Save
        // does), so report what was actually typed instead of saving the clamped value.
        if (_intervalProblem is not null)
        {
            _errors.SetError(_interval, _intervalProblem);
            _intervalProblem = null;
            valid = false;
        }
        else if (!SettingsValidator.TryParseInterval(_interval.Text, out seconds, out var intervalError))
        {
            _errors.SetError(_interval, intervalError);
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
            StartWithWindows = _startWithWindows.Checked,
            StartInactive = _startInactive.Checked,
        };

        var error = _save(settings);
        if (error is not null)
        {
            MessageBox.Show(this, error, "Wakeful", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        DialogResult = DialogResult.OK;
        Close();
    }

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

    /// <summary>A NumericUpDown that reports typed text it is about to clamp or discard.</summary>
    private sealed class IntervalBox : NumericUpDown
    {
        public event EventHandler<string>? OutOfRange;

        protected override void ValidateEditText()
        {
            if (UserEdit && !SettingsValidator.TryParseInterval(Text, out _, out var error))
            {
                OutOfRange?.Invoke(this, error!);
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
