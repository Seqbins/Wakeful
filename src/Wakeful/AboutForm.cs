using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using Wakeful.Core;

namespace Wakeful;

/// <summary>Small About window: version, update check, licence, project link and where settings live.</summary>
internal sealed class AboutForm : ThemedForm
{
    public const string ProjectUrl = "https://github.com/Seqbins/Wakeful";

    private readonly Func<CancellationToken, Task<UpdateCheckResult>> _checkForUpdates;
    private readonly CancellationTokenSource _closing = new();
    private readonly Button _checkButton = new() { Text = "Check for &updates", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly LinkLabel _updateStatus = new() { AutoSize = true, MaximumSize = new Size(260, 0), Anchor = AnchorStyles.Left, Margin = new Padding(8, 3, 3, 3) };
    private readonly LinkLabel _site = new() { Text = ProjectUrl, AutoSize = true };
    private readonly LinkLabel _settingsLink = new() { Text = "Open settings folder", AutoSize = true, Margin = new Padding(3, 3, 3, 12) };
    private readonly PictureBox _logo = new() { SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(48, 48), Margin = new Padding(0, 0, 16, 0) };
    private Func<Color> _statusColour = () => Theme.HintText;
    private string? _updatePage;

    internal Button CheckButtonForTests => _checkButton;

    internal LinkLabel UpdateStatusForTests => _updateStatus;

    internal string? UpdatePageForTests => _updatePage;

    internal Button? OkButtonForTests { get; private set; }

    /// <summary>Opens a release page. Replaced in tests.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action<string> OpenPage { get; set; } = Open;

    /// <param name="checkForUpdates">Asks GitHub for the latest release; tests pass a fake.</param>
    public AboutForm(string settingsPath, Func<CancellationToken, Task<UpdateCheckResult>>? checkForUpdates = null)
    {
        // Each check opens its own connection and closes it when done.
        _checkForUpdates = checkForUpdates ?? (token => UpdateChecker.CheckOnceAsync(Version, token));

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

        // Docked, so that the window's padding applies on every side.
        var layout = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };

        layout.Controls.Add(_logo);
        layout.SetRowSpan(_logo, 6);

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

        var updates = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        updates.Controls.Add(_checkButton);
        updates.Controls.Add(_updateStatus);
        layout.Controls.Add(updates);
        _checkButton.Click += async (_, _) => await CheckForUpdatesAsync();
        _updateStatus.LinkClicked += (_, _) =>
        {
            if (_updatePage is not null)
            {
                OpenPage(_updatePage);
            }
        };

        _site.LinkClicked += (_, _) => Open(ProjectUrl);
        layout.Controls.Add(_site);

        _settingsLink.LinkClicked += (_, _) =>
        {
            var folder = Path.GetDirectoryName(settingsPath)!;
            Directory.CreateDirectory(folder);
            Open(folder);
        };
        layout.Controls.Add(_settingsLink);

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(80, 0), Anchor = AnchorStyles.Right };
        ok.Click += (_, _) => Close();
        layout.Controls.Add(ok);
        AcceptButton = ok;
        CancelButton = ok;
        OkButtonForTests = ok;

        Controls.Add(layout);

        // Open with OK selected, so Enter closes the window instead of starting an update check.
        ActiveControl = ok;
        ApplyTheme();
    }

    protected override void ApplyThemeColours()
    {
        var old = _logo.Image;
        _logo.Image = TrayIcons.WindowImage(64);
        old?.Dispose();
        Theme.StyleLink(_site);
        Theme.StyleLink(_settingsLink);
        Theme.StyleLink(_updateStatus);
        _updateStatus.ForeColor = _statusColour();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        // Stops a check that is still waiting for GitHub.
        _closing.Cancel();
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _closing.Dispose();
            _logo.Image?.Dispose();
        }

        base.Dispose(disposing);
    }

    private async Task CheckForUpdatesAsync()
    {
        _checkButton.Enabled = false;
        _updatePage = null;
        ShowStatus("Checking…", () => Theme.HintText);

        UpdateCheckResult result;
        try
        {
            result = await _checkForUpdates(_closing.Token);
        }
        catch (OperationCanceledException)
        {
            return; // the window was closed
        }
#pragma warning disable CA1031 // A failed check must never take the tray app down with it.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            result = new UpdateCheckResult(UpdateStatus.Failed, null, UpdateChecker.LatestReleasePageUrl, ex.Message);
        }

        if (IsDisposed)
        {
            return;
        }

        _checkButton.Enabled = true;
        switch (result.Status)
        {
            case UpdateStatus.UpToDate:
                ShowStatus("You're up to date.", () => Theme.HintText);
                break;
            case UpdateStatus.UpdateAvailable:
                ShowStatus($"Version {result.LatestVersion} is available.", () => Theme.AccentText, "Download", result.ReleasePageUrl);
                break;
            case UpdateStatus.TestBuild:
                ShowStatus($"This is a test build. The latest release is {result.LatestVersion}.", () => Theme.HintText, "Download", result.ReleasePageUrl);
                break;
            default:
                ShowStatus($"Couldn't check for updates. {result.Error}", () => Theme.ErrorText);
                break;
        }
    }

    /// <summary>Shows <paramref name="text"/>, followed by a link when <paramref name="linkText"/> is given.</summary>
    private void ShowStatus(string text, Func<Color> colour, string? linkText = null, string? page = null)
    {
        _statusColour = colour;
        _updateStatus.ForeColor = colour();
        _updatePage = page;
        if (linkText is null)
        {
            _updateStatus.Text = text;
            _updateStatus.LinkArea = new LinkArea(0, 0);
            return;
        }

        _updateStatus.Text = text + " " + linkText;
        _updateStatus.LinkArea = new LinkArea(text.Length + 1, linkText.Length);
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
