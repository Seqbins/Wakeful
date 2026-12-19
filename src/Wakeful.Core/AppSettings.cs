using System.Text.Json.Serialization;

namespace Wakeful.Core;

/// <summary>How Wakeful keeps the machine awake.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<KeepAwakeMode>))]
public enum KeepAwakeMode
{
    /// <summary>Inject a harmless key press with <c>SendInput</c> every interval.</summary>
    KeyPress,

    /// <summary>Ask Windows to stay awake with <c>SetThreadExecutionState</c>; no input is simulated.</summary>
    ExecutionState,
}

/// <summary>User settings persisted to <c>%APPDATA%\Wakeful\settings.json</c>.</summary>
public sealed class AppSettings
{
    public const int DefaultIntervalSeconds = 59;
    public const int MinIntervalSeconds = 1;
    public const int MaxIntervalSeconds = 3600;
    public const string DefaultKey = "F15";

    /// <summary>Seconds between keep-awake pulses (1–3600).</summary>
    public int IntervalSeconds { get; set; } = DefaultIntervalSeconds;

    /// <summary>Key name understood by <see cref="KeyCatalog"/>, e.g. <c>F15</c>, <c>Shift</c>, <c>0x7E</c>.</summary>
    public string Key { get; set; } = DefaultKey;

    public KeepAwakeMode Mode { get; set; } = KeepAwakeMode.KeyPress;

    public bool StartWithWindows { get; set; }

    public bool StartInactive { get; set; }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();

    public override bool Equals(object? obj) =>
        obj is AppSettings other
        && IntervalSeconds == other.IntervalSeconds
        && string.Equals(Key, other.Key, StringComparison.Ordinal)
        && Mode == other.Mode
        && StartWithWindows == other.StartWithWindows
        && StartInactive == other.StartInactive;

    public override int GetHashCode() =>
        HashCode.Combine(IntervalSeconds, Key, Mode, StartWithWindows, StartInactive);
}
