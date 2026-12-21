namespace Wakeful.Tests;

/// <summary>Stands in for the real Run key, so tests never change Windows' list of startup apps.</summary>
internal sealed class FakeStartupEntry : IStartupEntry
{
    public bool Enabled { get; set; }

    /// <summary>When set, <see cref="Apply"/> throws it, like a Run key Wakeful may not write.</summary>
    public Exception? ApplyFails { get; set; }

    public List<bool> Applied { get; } = [];

    /// <summary>Wakeful's switch under Startup apps in Task Manager.</summary>
    public bool TurnedOffInWindows { get; set; }

    public int StartupAppsOpened { get; private set; }

    public bool IsEnabled() => Enabled;

    public bool IsTurnedOffInWindows() => TurnedOffInWindows;

    public void OpenStartupApps() => StartupAppsOpened++;

    public void Apply(bool enabled)
    {
        if (ApplyFails is not null)
        {
            throw ApplyFails;
        }

        Applied.Add(enabled);
        Enabled = enabled;
    }
}
