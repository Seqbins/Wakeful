using System.Globalization;

namespace Wakeful.Core;

/// <summary>
/// The countdown behind "Activate for…": Wakeful stays active for a fixed amount of real time
/// and then turns itself off. It counts on a monotonic clock that keeps running while the PC
/// sleeps and ignores changes to the system clock, so the end time stays where it was set.
/// </summary>
public sealed class ActiveCountdown
{
    public const int MinMinutes = 1;
    public const int MaxMinutes = 24 * 60;

    /// <summary>The choices offered in the tray menu.</summary>
    public static IReadOnlyList<TimeSpan> Presets { get; } =
    [
        TimeSpan.FromMinutes(15),
        TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(1),
        TimeSpan.FromHours(2),
        TimeSpan.FromHours(4),
    ];

    public static string RangeMessage { get; } = "Choose a time between 1 minute and 24 hours.";

    private readonly Func<long> _clockMs;
    private long _endMs;

    public ActiveCountdown()
        : this(() => Environment.TickCount64)
    {
    }

    /// <param name="clockMs">Milliseconds on a monotonic clock; replaced in tests.</param>
    public ActiveCountdown(Func<long> clockMs)
    {
        ArgumentNullException.ThrowIfNull(clockMs);
        _clockMs = clockMs;
    }

    public bool IsRunning { get; private set; }

    /// <summary>The length of the last countdown started, e.g. 1 hour.</summary>
    public TimeSpan Duration { get; private set; }

    /// <summary>Time left, or zero when no countdown is running.</summary>
    public TimeSpan Remaining =>
        IsRunning ? TimeSpan.FromMilliseconds(Math.Max(0, _endMs - _clockMs())) : TimeSpan.Zero;

    /// <summary>True once a running countdown has reached its end.</summary>
    public bool HasEnded => IsRunning && _clockMs() >= _endMs;

    /// <summary>Starts a countdown, replacing any countdown that is already running.</summary>
    public void Start(TimeSpan duration)
    {
        if (!IsValidDuration(duration))
        {
            throw new ArgumentOutOfRangeException(nameof(duration), duration, RangeMessage);
        }

        _endMs = _clockMs() + (long)duration.TotalMilliseconds;
        Duration = duration;
        IsRunning = true;
    }

    public void Cancel() => IsRunning = false;

    public static bool IsValidDuration(TimeSpan duration) =>
        duration >= TimeSpan.FromMinutes(MinMinutes) && duration <= TimeSpan.FromMinutes(MaxMinutes);

    /// <summary>
    /// Parses the hours and minutes typed in the "Custom…" window. Either box may be empty,
    /// which counts as 0.
    /// </summary>
    public static bool TryParseDuration(string? hoursText, string? minutesText, out TimeSpan duration, out string? error)
    {
        duration = TimeSpan.Zero;
        if (!TryParsePart(hoursText, out var hours) || !TryParsePart(minutesText, out var minutes))
        {
            error = "Enter whole numbers of hours and minutes.";
            return false;
        }

        if (minutes > 59)
        {
            error = "Minutes must be between 0 and 59.";
            return false;
        }

        if (hours > MaxMinutes / 60)
        {
            error = RangeMessage;
            return false;
        }

        var result = TimeSpan.FromMinutes((hours * 60) + minutes);
        if (!IsValidDuration(result))
        {
            error = RangeMessage;
            return false;
        }

        duration = result;
        error = null;
        return true;
    }

    /// <summary>A duration for a menu item: "15 minutes", "1 hour", "1 h 30 min".</summary>
    public static string FormatDuration(TimeSpan duration)
    {
        var totalMinutes = (int)Math.Round(duration.TotalMinutes);
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        if (hours == 0)
        {
            return Plural(minutes, "minute");
        }

        return minutes == 0
            ? Plural(hours, "hour")
            : string.Create(CultureInfo.CurrentCulture, $"{hours} h {minutes} min");
    }

    /// <summary>
    /// The notice shown when a countdown ends, e.g. "Your 1 hour is up. Double-click the cup to
    /// turn it on again."
    /// </summary>
    public static string FormatTimeUp(TimeSpan duration)
    {
        var text = FormatDuration(duration);
        var verb = text is "1 hour" or "1 minute" ? "is" : "are";
        return $"Your {text} {verb} up. Double-click the cup to turn it on again.";
    }

    /// <summary>
    /// Time left for the tray: "42 min left", "1 h 5 min left". Rounded up, so it never
    /// shows "0 min" while the countdown is still running.
    /// </summary>
    public static string FormatRemaining(TimeSpan remaining)
    {
        var totalMinutes = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        if (hours == 0)
        {
            return string.Create(CultureInfo.CurrentCulture, $"{minutes} min left");
        }

        return minutes == 0
            ? string.Create(CultureInfo.CurrentCulture, $"{hours} h left")
            : string.Create(CultureInfo.CurrentCulture, $"{hours} h {minutes} min left");
    }

    private static bool TryParsePart(string? text, out int value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = 0;
            return true;
        }

        return int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out value);
    }

    private static string Plural(int count, string unit) =>
        string.Create(CultureInfo.CurrentCulture, $"{count} {unit}{(count == 1 ? string.Empty : "s")}");
}
