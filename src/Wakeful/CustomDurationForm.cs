using System.Globalization;
using Wakeful.Core;

namespace Wakeful;

/// <summary>
/// The "Activate for → Custom…" window: asks for hours and minutes and hands the result to
/// <c>start</c>. Values are checked as typed, so an out-of-range number is reported instead of
/// being quietly changed.
/// </summary>
internal sealed class CustomDurationForm : ThemedForm
{
    private readonly Action<TimeSpan> _start;
    private readonly TextBox _hours = NumberBox();
    private readonly TextBox _minutes = NumberBox();
    private readonly Label _message = new() { AutoSize = true, MaximumSize = new Size(320, 0), Padding = new Padding(0, 6, 0, 0) };
    private readonly Button _ok = new() { Text = "Start", AutoSize = true, MinimumSize = new Size(80, 0) };
    private readonly Button _cancel = new() { Text = "Cancel", AutoSize = true, MinimumSize = new Size(80, 0) };

    internal TextBox HoursBoxForTests => _hours;

    internal TextBox MinutesBoxForTests => _minutes;

    internal Button StartButtonForTests => _ok;

    internal Label MessageForTests => _message;

    public CustomDurationForm(TimeSpan initial, Action<TimeSpan> start)
    {
        _start = start;

        Text = "Activate Wakeful for";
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
        CancelButton = _cancel;

        var minutes = (int)Math.Round(initial.TotalMinutes);
        _hours.Text = (minutes / 60).ToString(CultureInfo.CurrentCulture);
        _minutes.Text = (minutes % 60).ToString(CultureInfo.CurrentCulture);

        // Docked, so that the window's padding applies on every side.
        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        layout.Controls.Add(new Label { Text = "Keep the PC awake for:", AutoSize = true, Margin = new Padding(3, 3, 3, 8) });

        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        row.Controls.Add(_hours);
        row.Controls.Add(UnitLabel("hours"));
        row.Controls.Add(_minutes);
        row.Controls.Add(UnitLabel("minutes"));
        layout.Controls.Add(row);

        layout.Controls.Add(_message);

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 8, 0, 0),
        };
        buttons.Controls.Add(_cancel);
        buttons.Controls.Add(_ok);

        // Laid out right to left, so set the Tab order by hand: the main button comes first.
        _ok.TabIndex = 0;
        _cancel.TabIndex = 1;
        layout.Controls.Add(buttons);
        Controls.Add(layout);

        _hours.TextChanged += (_, _) => UpdateMessage();
        _minutes.TextChanged += (_, _) => UpdateMessage();
        _ok.Click += (_, _) => OnStart();
        _cancel.Click += (_, _) => Close();
        ApplyTheme();
    }

    protected override void ApplyThemeColours() => UpdateMessage();

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _hours.Focus();
        _hours.SelectAll();
    }

    private void UpdateMessage()
    {
        if (ActiveCountdown.TryParseDuration(_hours.Text, _minutes.Text, out var duration, out var error))
        {
            _message.ForeColor = Theme.HintText;
            _message.Text = $"Wakeful turns itself off after {ActiveCountdown.FormatDuration(duration)}.";
            _ok.Enabled = true;
        }
        else
        {
            _message.ForeColor = Theme.ErrorText;
            _message.Text = error;
            _ok.Enabled = false;
        }
    }

    private void OnStart()
    {
        if (!ActiveCountdown.TryParseDuration(_hours.Text, _minutes.Text, out var duration, out _))
        {
            UpdateMessage();
            return;
        }

        _start(duration);
        Close();
    }

    private static TextBox NumberBox() =>
        new() { Width = 48, MaxLength = 4, TextAlign = HorizontalAlignment.Right, Anchor = AnchorStyles.Left };

    private static Label UnitLabel(string text) =>
        new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(2, 3, 12, 3) };
}
