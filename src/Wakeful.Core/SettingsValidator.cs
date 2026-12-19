using System.Globalization;

namespace Wakeful.Core;

/// <summary>Validation rules shared by the settings dialog, the settings file and the command line.</summary>
public static class SettingsValidator
{
    public static bool IsValidInterval(int seconds) =>
        seconds is >= AppSettings.MinIntervalSeconds and <= AppSettings.MaxIntervalSeconds;

    /// <summary>Parses an interval typed by the user, e.g. "59".</summary>
    public static bool TryParseInterval(string? text, out int seconds, out string? error)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "Enter an interval in seconds.";
            return false;
        }

        if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds))
        {
            error = $"\"{text.Trim()}\" is not a whole number of seconds.";
            return false;
        }

        if (!IsValidInterval(seconds))
        {
            error = IntervalRangeMessage;
            return false;
        }

        error = null;
        return true;
    }

    public static string IntervalRangeMessage { get; } =
        $"The interval must be between {AppSettings.MinIntervalSeconds} and {AppSettings.MaxIntervalSeconds} seconds.";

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

        return result;
    }
}
