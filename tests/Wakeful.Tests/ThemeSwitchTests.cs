using System.Runtime.InteropServices;
using Microsoft.Win32;
using Wakeful.Core;

namespace Wakeful.Tests;

/// <summary>A test that changes Windows itself, so it runs only on GitHub's machines.</summary>
public sealed class CiFactAttribute : FactAttribute
{
    public CiFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
        {
            Skip = "Switches the Windows theme, so it runs only in CI.";
        }
    }
}

/// <summary>
/// For tests that change the theme or color mode. They run one by one after all other tests, because
/// that affects every open window.
/// </summary>
[CollectionDefinition("Windows theme", DisableParallelization = true)]
public sealed class WindowsThemeGroup;

/// <summary>
/// Switches the real Windows theme while Wakeful's windows are open. Only clear faults fail it,
/// such as button text nobody can read or a title bar in the wrong color, not exact pixels.
/// </summary>
[Collection("Windows theme")]
public sealed class ThemeSwitchTests
{
    private const string ThemeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    [CiFact]
    public void Open_windows_follow_Windows_between_light_and_dark() => StaThread.Run(() =>
    {
        var before = Registry.GetValue(ThemeKey, "AppsUseLightTheme", 1) ?? 1;
        try
        {
            SetWindowsTheme(light: 1);
            Application.SetColorMode(SystemColorMode.System);
            using var help = new HelpForm("Unknown option.");
            using var about = new AboutForm(Path.Combine(Path.GetTempPath(), "settings.json"), _ => throw new InvalidOperationException("must not check"));
            using var custom = new CustomDurationForm(TimeSpan.FromMinutes(90), _ => { });
            using var settings = new SettingsForm(new AppSettings { OnlyWhenIdle = true }, Path.Combine(Path.GetTempPath(), "settings.json"), _ => SaveResult.Ok);
            Form[] windows = [help, about, custom, settings];
            foreach (var window in windows)
            {
                window.Show();
            }

            settings.IntervalBoxForTests.Value = 77;

            var faults = new List<string>();
            CheckAll(windows, dark: false, "opened light", faults);
            SetWindowsTheme(light: 0);
            CheckAll(windows, dark: true, "light to dark", faults);
            SetWindowsTheme(light: 1);
            CheckAll(windows, dark: false, "dark to light", faults);

            Assert.True(faults.Count == 0, string.Join(Environment.NewLine, faults));
            Assert.Equal(77, settings.IntervalBoxForTests.Value);
            settings.CloseWithoutPrompt();
        }
        finally
        {
            Registry.SetValue(ThemeKey, "AppsUseLightTheme", before, RegistryValueKind.DWord);
            Application.SetColorMode(SystemColorMode.Classic);
        }
    });

    private static void CheckAll(Form[] windows, bool dark, string when, List<string> faults)
    {
        // Windows announces the change; give the windows time to rebuild themselves.
        var deadline = Environment.TickCount64 + 5_000;
        while (Environment.TickCount64 < deadline && windows.Any(w => IsDark(w.BackColor) != dark))
        {
            Pump(50);
        }

        Pump(1_000);
        foreach (var window in windows)
        {
            Check(window, dark, $"{when}, {window.Text}", faults);
        }
    }

    private static void Check(Form window, bool dark, string where, List<string> faults)
    {
        _ = DwmGetWindowAttribute(window.Handle, 20, out var titleBar, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
        if (titleBar != 0 != dark)
        {
            faults.Add($"{where}: the title bar is {(titleBar != 0 ? "dark" : "light")}");
        }

        if (IsDark(window.BackColor) != dark)
        {
            faults.Add($"{where}: the background is {window.BackColor}");
        }

        using var picture = new Bitmap(window.Width, window.Height);
        window.DrawToBitmap(picture, new Rectangle(Point.Empty, window.Size));
        foreach (var control in Descendants(window).Where(c => c is Button or TextBoxBase && c.Visible && c.Enabled))
        {
            // The inside of the control, without its border.
            var area = control.RectangleToScreen(control.ClientRectangle);
            area.Offset(-window.Left, -window.Top);
            area.Inflate(control is Button ? new Size(-5, -5) : new Size(-2, -2));
            var brightness = Brightness(picture, area);
            var name = $"{where}: {(control is Button ? "button" : "box")} \"{control.Text}\"";

            var background = brightness[brightness.Count / 2]; // most pixels are background
            if (background < 128 != dark)
            {
                faults.Add($"{name} has a {(background < 128 ? "dark" : "light")} background");
            }

            if (brightness[^1] - brightness[0] < 100)
            {
                faults.Add($"{name} can't be read");
            }
        }
    }

    /// <summary>The brightness of every pixel in <paramref name="area"/>, 0 to 255, sorted.</summary>
    private static List<int> Brightness(Bitmap picture, Rectangle area)
    {
        var result = new List<int>();
        for (var y = area.Top; y < area.Bottom; y++)
        {
            for (var x = area.Left; x < area.Right; x++)
            {
                result.Add(Brightness(picture.GetPixel(x, y)));
            }
        }

        result.Sort();
        return result;
    }

    private static int Brightness(Color color) => ((color.R * 299) + (color.G * 587) + (color.B * 114)) / 1000;

    private static bool IsDark(Color color) => Brightness(color) < 128;

    private static IEnumerable<Control> Descendants(Control parent) =>
        parent.Controls.Cast<Control>().SelectMany(c => Descendants(c).Prepend(c));

    private static void Pump(int milliseconds)
    {
        var end = Environment.TickCount64 + milliseconds;
        while (Environment.TickCount64 < end)
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
    }

    private static void SetWindowsTheme(int light)
    {
        Registry.SetValue(ThemeKey, "AppsUseLightTheme", light, RegistryValueKind.DWord);

        // What Windows Settings does: WM_SETTINGCHANGE to every window.
        SendMessageTimeoutW(0xFFFF, 0x001A, 0, "ImmersiveColorSet", 2, 1_000, out _);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeoutW(IntPtr window, uint message, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);
}
