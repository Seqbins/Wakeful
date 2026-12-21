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
}

/// <summary>
/// Adds or removes Wakeful in <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>.
/// Tests use a fake <see cref="IStartupEntry"/> instead, so they never change the real entry.
/// </summary>
internal sealed class StartupRegistration : IStartupEntry
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Wakeful";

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
}
