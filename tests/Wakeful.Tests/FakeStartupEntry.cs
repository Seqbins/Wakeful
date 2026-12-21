namespace Wakeful.Tests;

/// <summary>Stands in for the real Run key, so tests never change Windows' list of startup apps.</summary>
internal sealed class FakeStartupEntry : IStartupEntry
{
    public bool Enabled { get; set; }

    /// <summary>When set, <see cref="Apply"/> throws it, like a Run key Wakeful may not write.</summary>
    public Exception? ApplyFails { get; set; }

    public List<bool> Applied { get; } = [];

    public bool IsEnabled() => Enabled;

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
