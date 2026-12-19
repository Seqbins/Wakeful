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

    private static Icon Load(string name)
    {
        var resource = $"Wakeful.Assets.{name}.ico";
        using var stream = typeof(TrayIcons).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Missing embedded icon {resource}.");
        // Ask for the small-icon size of the current DPI so Windows does not rescale a 32 px frame.
        return new Icon(stream, SystemInformation.SmallIconSize);
    }
}
