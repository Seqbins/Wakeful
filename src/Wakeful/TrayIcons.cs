using Microsoft.Win32;

namespace Wakeful;

/// <summary>Loads the tray icons and picks the variant that suits the taskbar theme.</summary>
internal sealed class TrayIcons : IDisposable
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private readonly Dictionary<string, Icon> _cache = [];

    public Icon Get(bool active)
    {
        var name = $"cup-{(active ? "active" : "inactive")}-{(IsTaskbarLight() ? "light" : "dark")}";
        if (!_cache.TryGetValue(name, out var icon))
        {
            icon = Load(name);
            _cache[name] = icon;
        }

        return icon;
    }

    /// <summary>Forgets loaded icons, e.g. after a DPI or theme change.</summary>
    public void Reset()
    {
        foreach (var icon in _cache.Values)
        {
            icon.Dispose();
        }

        _cache.Clear();
    }

    public void Dispose() => Reset();

    /// <summary>
    /// True when the taskbar uses the light theme (Windows 10 1903+ / Windows 11).
    /// Older systems, and a missing value, mean a dark taskbar.
    /// </summary>
    public static bool IsTaskbarLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey, writable: false);
            return key?.GetValue("SystemUsesLightTheme") is int value && value != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Icon for Wakeful's own windows (title bar, Alt+Tab): the full cup in the variant that
    /// shows up on the window theme, light or dark. All sizes are kept so Windows can pick.
    /// </summary>
    public static Icon WindowIcon()
    {
        using var stream = OpenResource(WindowIconName);
        return new Icon(stream);
    }

    /// <summary>The window icon as a picture of <paramref name="size"/> pixels, e.g. for About.</summary>
    public static Bitmap WindowImage(int size)
    {
        using var stream = OpenResource(WindowIconName);
        using var icon = new Icon(stream, size, size);
        return icon.ToBitmap();
    }

    // "-dark" icons have light strokes and are meant for dark backgrounds.
    private static string WindowIconName => Application.IsDarkModeEnabled ? "cup-active-dark" : "cup-active-light";

    private static Icon Load(string name)
    {
        using var stream = OpenResource(name);
        // Ask for the small-icon size of the current DPI so Windows does not rescale a 32 px frame.
        return new Icon(stream, SystemInformation.SmallIconSize);
    }

    private static Stream OpenResource(string name)
    {
        var resource = $"Wakeful.Assets.{name}.ico";
        return typeof(TrayIcons).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Missing embedded icon {resource}.");
    }
}
