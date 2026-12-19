using Microsoft.Win32;

namespace Wakeful;

/// <summary>Adds or removes Wakeful in <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>.</summary>
internal static class StartupRegistration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Wakeful";

    /// <summary>The command Windows runs at sign-in: the current exe, quoted.</summary>
    public static string Command => $"\"{Environment.ProcessPath ?? Application.ExecutablePath}\"";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(ValueName) is string;
    }

    /// <summary>
    /// Makes the Run entry match <paramref name="enabled"/>. When enabled, the entry is rewritten
    /// if it points somewhere else, e.g. after the exe was moved.
    /// </summary>
    public static void Apply(bool enabled)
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
}
