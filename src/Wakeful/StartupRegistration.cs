using System.Diagnostics;
using Microsoft.Win32;

namespace Wakeful;

/// <summary>Wakeful's entry in the list of apps Windows starts at sign-in.</summary>
internal interface IStartupEntry
{
    /// <summary>True when the entry exists.</summary>
    bool IsEnabled();

    /// <summary>
    /// Makes the entry match <paramref name="enabled"/>. When enabled, the entry is rewritten
    /// if it points somewhere else, e.g. after the exe was moved.
    /// </summary>
    void Apply(bool enabled);

    /// <summary>
    /// True when Wakeful is switched off under Startup apps (Task Manager or Windows Settings).
    /// Windows then skips the entry although it exists. Wakeful only shows this; the choice is
    /// the user's, so it never changes it.
    /// </summary>
    bool IsTurnedOffInWindows();

    /// <summary>Opens the Startup apps page of Windows Settings.</summary>
    void OpenStartupApps();
}

/// <summary>
/// Adds or removes Wakeful in <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>.
/// Tests use a fake <see cref="IStartupEntry"/> instead, so they never change the real entry.
/// </summary>
internal sealed class StartupRegistration : IStartupEntry
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "Wakeful";

    /// <summary>The text of the Start with Windows menu item and checkbox.</summary>
    public static string Label(bool turnedOffInWindows) =>
        turnedOffInWindows ? "Start with &Windows (off in Task Manager)" : "Start with &Windows";

    /// <summary>The command Windows runs at sign-in: the current exe, quoted.</summary>
    public static string Command => $"\"{Environment.ProcessPath ?? Application.ExecutablePath}\"";

    public bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(ValueName) is string;
    }

    public void Apply(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        if (enabled)
        {
            if (!string.Equals(key.GetValue(ValueName) as string, Command, StringComparison.OrdinalIgnoreCase))
            {
                key.SetValue(ValueName, Command, RegistryValueKind.String);
            }
        }
        else if (key.GetValue(ValueName) is not null)
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    public bool IsTurnedOffInWindows()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(ApprovedKeyPath, writable: false);
            return MeansTurnedOff(key?.GetValue(ValueName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    public void OpenStartupApps() =>
        Process.Start(new ProcessStartInfo { FileName = "ms-settings:startupapps", UseShellExecute = true })?.Dispose();

    /// <summary>
    /// Reads the switch Windows keeps for each startup app. The format isn't documented: the
    /// first byte is even (2 or 6) when the app is on and odd (3 or 7) when it is off. No value
    /// means it was never switched off, and anything unexpected counts as on.
    /// </summary>
    internal static bool MeansTurnedOff(object? value) => value is byte[] { Length: > 0 } data && (data[0] & 1) == 1;
}
