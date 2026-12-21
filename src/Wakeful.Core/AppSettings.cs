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
    public const int DefaultIdleSeconds = 20;
    public const int MinIdleSeconds = 1;
    public const int MaxIdleSeconds = 3600;
    public const int DefaultCustomActivateMinutes = 90;

    /// <summary>Seconds between keep-awake pulses (1–3600).</summary>
    public int IntervalSeconds { get; set; } = DefaultIntervalSeconds;

    /// <summary>Key name understood by <see cref="KeyCatalog"/>, e.g. <c>F15</c>, <c>Shift</c>, <c>0x7E</c>.</summary>
    public string Key { get; set; } = DefaultKey;

    public KeepAwakeMode Mode { get; set; } = KeepAwakeMode.KeyPress;

    /// <summary>
    /// Key-press mode only: skip presses while the user is at the PC, and start pressing once
    /// there has been no real input for <see cref="IdleSeconds"/>.
    /// </summary>
    public bool OnlyWhenIdle { get; set; }

    /// <summary>Seconds without real input before key presses start (1–3600). Used with <see cref="OnlyWhenIdle"/>.</summary>
    public int IdleSeconds { get; set; } = DefaultIdleSeconds;

    public bool StartWithWindows { get; set; }

    public bool StartInactive { get; set; }

    /// <summary>The last time chosen in "Activate for → Custom…", in minutes (1–1440).</summary>
    public int CustomActivateMinutes { get; set; } = DefaultCustomActivateMinutes;

    public AppSettings Clone() => (AppSettings)MemberwiseClone();

    public override bool Equals(object? obj) =>
        obj is AppSettings other
        && IntervalSeconds == other.IntervalSeconds
        && string.Equals(Key, other.Key, StringComparison.Ordinal)
        && Mode == other.Mode
        && OnlyWhenIdle == other.OnlyWhenIdle
        && IdleSeconds == other.IdleSeconds
        && StartWithWindows == other.StartWithWindows
        && StartInactive == other.StartInactive
        && CustomActivateMinutes == other.CustomActivateMinutes;

    public override int GetHashCode() =>
        HashCode.Combine(IntervalSeconds, Key, Mode, OnlyWhenIdle, IdleSeconds, StartWithWindows, StartInactive, CustomActivateMinutes);
}
