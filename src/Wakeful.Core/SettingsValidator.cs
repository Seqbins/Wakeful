using System.Globalization;

namespace Wakeful.Core;

/// <summary>Validation rules shared by the settings dialog, the settings file and the command line.</summary>
public static class SettingsValidator
{
    public static string IntervalRangeMessage { get; } =
        $"The interval must be between {AppSettings.MinIntervalSeconds} and {AppSettings.MaxIntervalSeconds} seconds.";

    public static string IdleRangeMessage { get; } =
        $"The idle time must be between {AppSettings.MinIdleSeconds} and {AppSettings.MaxIdleSeconds} seconds.";

    public static bool IsValidInterval(int seconds) =>
        seconds is >= AppSettings.MinIntervalSeconds and <= AppSettings.MaxIntervalSeconds;

    public static bool IsValidIdleSeconds(int seconds) =>
        seconds is >= AppSettings.MinIdleSeconds and <= AppSettings.MaxIdleSeconds;

    public static bool IsValidCustomActivateMinutes(int minutes) =>
        minutes is >= ActiveCountdown.MinMinutes and <= ActiveCountdown.MaxMinutes;

    /// <summary>Parses an interval typed by the user, e.g. "59".</summary>
    public static bool TryParseInterval(string? text, out int seconds, out string? error) =>
        TryParseSeconds(text, IsValidInterval, IntervalRangeMessage, "an interval", out seconds, out error);

    /// <summary>Parses an idle time typed by the user, e.g. "20".</summary>
    public static bool TryParseIdleSeconds(string? text, out int seconds, out string? error) =>
        TryParseSeconds(text, IsValidIdleSeconds, IdleRangeMessage, "an idle time", out seconds, out error);

    /// <summary>Returns every problem with <paramref name="settings"/>; empty when it is valid.</summary>
    public static IReadOnlyList<string> Validate(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var errors = new List<string>();

        if (!IsValidInterval(settings.IntervalSeconds))
        {
            errors.Add(IntervalRangeMessage);
        }

        if (!KeyCatalog.TryResolve(settings.Key, out _, out var keyError))
        {
            errors.Add(keyError!);
        }

        if (!Enum.IsDefined(settings.Mode))
        {
            errors.Add($"Unknown mode \"{settings.Mode}\".");
        }

        if (!IsValidIdleSeconds(settings.IdleSeconds))
        {
            errors.Add(IdleRangeMessage);
        }

        if (!IsValidCustomActivateMinutes(settings.CustomActivateMinutes))
        {
            errors.Add("Activate for: " + ActiveCountdown.RangeMessage);
        }

        return errors;
    }

    /// <summary>
    /// Returns a copy with every invalid value replaced by its default and the key written
    /// in canonical form (so "scroll" becomes "ScrollLock").
    /// </summary>
    public static AppSettings Normalize(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var result = settings.Clone();

        if (!IsValidInterval(result.IntervalSeconds))
        {
            result.IntervalSeconds = AppSettings.DefaultIntervalSeconds;
        }

        result.Key = KeyCatalog.TryResolve(result.Key, out var key, out _) ? key.Name : AppSettings.DefaultKey;

        if (!Enum.IsDefined(result.Mode))
        {
            result.Mode = KeepAwakeMode.KeyPress;
        }

        if (!IsValidIdleSeconds(result.IdleSeconds))
        {
            result.IdleSeconds = AppSettings.DefaultIdleSeconds;
        }

        if (!IsValidCustomActivateMinutes(result.CustomActivateMinutes))
        {
            result.CustomActivateMinutes = AppSettings.DefaultCustomActivateMinutes;
        }

        return result;
    }

    /// <summary>
    /// The longest time Windows can go without seeing input while Wakeful is active in key-press
    /// mode: the interval, or with "only when idle" the larger of the idle time and the interval.
    /// </summary>
    public static int MaxSecondsWithoutInput(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.OnlyWhenIdle
            ? Math.Max(settings.IdleSeconds, settings.IntervalSeconds)
            : settings.IntervalSeconds;
    }

    private static bool TryParseSeconds(
        string? text, Func<int, bool> isValid, string rangeMessage, string what, out int seconds, out string? error)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = $"Enter {what} in seconds.";
            return false;
        }

        if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds))
        {
            error = $"\"{text.Trim()}\" is not a whole number of seconds.";
            return false;
        }

        if (!isValid(seconds))
        {
            error = rangeMessage;
            return false;
        }

        error = null;
        return true;
    }
}
