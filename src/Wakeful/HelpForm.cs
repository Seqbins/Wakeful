using Wakeful.Core;

namespace Wakeful;

/// <summary>
/// The command-line help, shown for <c>--help</c> and, with the error on top, for options Wakeful
/// doesn't understand. It is a window because a Windows app has no terminal to print to.
/// </summary>
internal sealed class HelpForm : ThemedForm
{
    private readonly Font _optionFont;
    private readonly Label _notes;

    /// <param name="error">What was wrong with the options, or null to show only the help.</param>
    public HelpForm(string? error = null)
    {
        Text = "Wakeful command line";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);
        Font = SystemFonts.MessageBoxFont ?? Font;
        _optionFont = new Font("Consolas", Font.Size);

        // Docked, so that the window's padding applies on every side.
        var layout = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };

        if (error is not null)
        {
            ErrorLabelForTests = TextLabel(error, 520, new Padding(3, 0, 3, 14));
            AddWide(layout, ErrorLabelForTests);
        }

        var usage = TextLabel(CommandLineParser.UsageLine, 520, new Padding(3, 0, 3, 12));
        usage.Font = _optionFont;
        AddWide(layout, usage);

        foreach (var entry in CommandLineParser.HelpEntries)
        {
            var option = TextLabel(entry.Option, 0, new Padding(3, 3, 24, 5));
            option.Font = _optionFont;
            layout.Controls.Add(option);
            layout.Controls.Add(TextLabel(entry.Description, 340, new Padding(3, 3, 3, 5)));
        }

        _notes = TextLabel(CommandLineParser.UsageNotes, 520, new Padding(3, 12, 3, 12));
        AddWide(layout, _notes);

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(80, 0), Anchor = AnchorStyles.Right };
        ok.Click += (_, _) => Close();
        AddWide(layout, ok);
        AcceptButton = ok;
        CancelButton = ok;

        Controls.Add(layout);
        ActiveControl = ok;
        ApplyTheme();
    }

    internal Label? ErrorLabelForTests { get; }

    protected override void ApplyThemeColours()
    {
        _notes.ForeColor = Theme.HintText;
        if (ErrorLabelForTests is not null)
        {
            ErrorLabelForTests.ForeColor = Theme.ErrorText;
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _optionFont.Dispose();
        }
    }

    // UseMnemonic is off so that an & typed on the command line shows as it is.
    private static Label TextLabel(string text, int maxWidth, Padding margin) =>
        new() { Text = text, AutoSize = true, UseMnemonic = false, MaximumSize = new Size(maxWidth, 0), Margin = margin };

    private static void AddWide(TableLayoutPanel layout, Control control)
    {
        layout.Controls.Add(control);
        layout.SetColumnSpan(control, 2);
    }
}
