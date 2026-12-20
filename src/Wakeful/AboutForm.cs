using System.Diagnostics;
using System.Reflection;

namespace Wakeful;

/// <summary>Small About window: version, licence, project link and where settings live.</summary>
internal sealed class AboutForm : Form
{
    public const string ProjectUrl = "https://github.com/Seqbins/Wakeful";

    public AboutForm(string settingsPath)
    {
        Text = "About Wakeful";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);
        Font = SystemFonts.MessageBoxFont ?? Font;
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath);

        var layout = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };

        var logo = new PictureBox
        {
            Image = Icon?.ToBitmap(),
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(48, 48),
            Margin = new Padding(0, 0, 16, 0),
        };
        layout.Controls.Add(logo);
        layout.SetRowSpan(logo, 5);

        layout.Controls.Add(new Label
        {
            Text = $"Wakeful {Version}",
            Font = new Font(Font.FontFamily, Font.Size * 1.4f, FontStyle.Bold),
            AutoSize = true,
        });
        layout.Controls.Add(new Label
        {
            Text = "Keeps your PC from sleeping or locking.\n" +
                   "Double-click the tray cup to turn it on or off.\n\n" +
                   "Inspired by Caffeine from Zhorn Software; written from scratch.\n" +
                   "Free and open source under the MIT License.",
            AutoSize = true,
            Margin = new Padding(3, 6, 3, 6),
        });

        var site = new LinkLabel { Text = ProjectUrl, AutoSize = true };
        site.LinkClicked += (_, _) => Open(ProjectUrl);
        Theme.StyleLink(site);
        layout.Controls.Add(site);

        var settings = new LinkLabel { Text = "Open settings folder", AutoSize = true, Margin = new Padding(3, 3, 3, 12) };
        Theme.StyleLink(settings);
        settings.LinkClicked += (_, _) =>
        {
            var folder = Path.GetDirectoryName(settingsPath)!;
            Directory.CreateDirectory(folder);
            Open(folder);
        };
        layout.Controls.Add(settings);

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(80, 0), Anchor = AnchorStyles.Right };
        ok.Click += (_, _) => Close();
        layout.Controls.Add(ok);
        AcceptButton = ok;
        CancelButton = ok;

        Controls.Add(layout);
    }

    /// <summary>The informational version without the "+commit" suffix the SDK appends.</summary>
    public static string Version
    {
        get
        {
            var info = typeof(AboutForm).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            return info?.Split('+')[0] ?? "dev";
        }
    }

    private static void Open(string target) =>
        Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true })?.Dispose();
}
