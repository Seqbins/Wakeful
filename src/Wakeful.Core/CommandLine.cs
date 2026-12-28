using System.Globalization;

namespace Wakeful.Core;

/// <summary>
/// Options given on the command line. They override the saved settings until Wakeful exits or
/// the user saves the Settings window, and are never written to settings.json.
/// </summary>
public sealed record CommandLineOptions
{
    public const int MaxExitAfterMinutes = 43_200; // 30 days

    public int? IntervalSeconds { get; init; }

    /// <summary>Canonical key name, already validated.</summary>
    public string? Key { get; init; }

    public KeepAwakeMode? Mode { get; init; }

    public bool StartOff { get; init; }

    public int? ExitAfterMinutes { get; init; }

    public bool ShowHelp { get; init; }

    /// <summary>True when at least one option was given.</summary>
    public bool HasAny =>
        IntervalSeconds is not null || Key is not null || Mode is not null
        || StartOff || ExitAfterMinutes is not null || ShowHelp;

    /// <summary>Returns <paramref name="saved"/> with the interval, key and mode overrides applied.</summary>
    public AppSettings ApplyTo(AppSettings saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        var result = saved.Clone();
        result.IntervalSeconds = IntervalSeconds ?? result.IntervalSeconds;
        result.Key = Key ?? result.Key;
        result.Mode = Mode ?? result.Mode;
        return result;
    }
}

/// <summary>Result of <see cref="CommandLineParser.Parse"/>: either options or an error message.</summary>
public sealed record CommandLineParseResult(CommandLineOptions? Options, string? Error)
{
    public bool Success => Options is not null;
}

/// <summary>One line of the command-line help.</summary>
public sealed record CommandLineHelpEntry(string Option, string Description);

/// <summary>
/// Parses <c>wakeful.exe [seconds] [--key NAME] [--mode key|stes] [--startoff] [--exit-after MINUTES]</c>.
/// Options are case-insensitive and may also be written with a single dash, a slash, or as
/// <c>--name=value</c>.
/// </summary>
public static class CommandLineParser
{
    /// <summary>The first line of the help window.</summary>
    public const string UsageLine = "wakeful.exe [seconds] [options]";

    /// <summary>The help window's last lines.</summary>
    public const string UsageNotes =
        "Options are temporary: they are never saved, and end when you exit Wakeful or save its Settings. " +
        "If Wakeful is already running, they go to the running copy.";

    /// <summary>Every option with a short explanation, in the order the help window lists them.</summary>
    public static IReadOnlyList<CommandLineHelpEntry> HelpEntries { get; } =
    [
        new("seconds", $"Seconds without input before each key press, from {AppSettings.MinIntervalSeconds} to {AppSettings.MaxIntervalSeconds}.\nNot used with --mode stes."),
        new("--key NAME", "Key to press, such as F15, Shift, ScrollLock or 0x7E.\nNot used with --mode stes."),
        new("--mode key", "Simulate a key press. This is the default."),
        new("--mode stes", "Tell Windows to stay awake, without any input."),
        new("--startoff", "Start inactive."),
        new("--exit-after MINUTES", $"Exit after this many minutes, from 1 to {CommandLineOptions.MaxExitAfterMinutes}."),
        new("--help", "Show this help."),
    ];

    public static CommandLineParseResult Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var options = new CommandLineOptions();

        for (var i = 0; i < args.Count; i++)
        {
            var raw = args[i];
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            if (!IsOption(raw))
            {
                if (options.IntervalSeconds is not null)
                {
                    return Fail($"Unexpected argument \"{raw}\": the interval was already given.");
                }

                if (!SettingsValidator.TryParseInterval(raw, out var seconds, out var intervalError))
                {
                    return Fail($"Interval: {intervalError}");
                }

                options = options with { IntervalSeconds = seconds };
                continue;
            }

            var (name, inlineValue) = SplitOption(raw);
            string? TakeValue()
            {
                if (inlineValue is not null)
                {
                    return inlineValue;
                }

                if (i + 1 < args.Count && !IsOption(args[i + 1]))
                {
                    return args[++i];
                }

                return null;
            }

            switch (name)
            {
                case "help" or "h" or "?":
                    options = options with { ShowHelp = true };
                    break;

                case "startoff" or "start-off":
                    options = options with { StartOff = true };
                    break;

                case "interval" or "i":
                {
                    var value = TakeValue();
                    if (!SettingsValidator.TryParseInterval(value, out var seconds, out var error))
                    {
                        return Fail($"--interval: {error}");
                    }

                    options = options with { IntervalSeconds = seconds };
                    break;
                }

                case "key" or "k":
                {
                    var value = TakeValue();
                    if (!KeyCatalog.TryResolve(value, out var key, out var error))
                    {
                        return Fail($"--key: {error}");
                    }

                    options = options with { Key = key.Name };
                    break;
                }

                case "mode" or "m":
                {
                    var value = TakeValue();
                    if (!TryParseMode(value, out var mode))
                    {
                        return Fail($"--mode: expected \"key\" or \"stes\", got \"{value}\".");
                    }

                    options = options with { Mode = mode };
                    break;
                }

                case "exit-after" or "exitafter":
                {
                    var value = TakeValue();
                    if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes)
                        || minutes < 1 || minutes > CommandLineOptions.MaxExitAfterMinutes)
                    {
                        return Fail($"--exit-after: expected a number of minutes from 1 to {CommandLineOptions.MaxExitAfterMinutes}, got \"{value}\".");
                    }

                    options = options with { ExitAfterMinutes = minutes };
                    break;
                }

                default:
                    return Fail($"Unknown option \"{raw}\".");
            }
        }

        if (options.Key is not null && options.Mode is null)
        {
            // Asking for a key means it should be pressed, whatever mode is saved.
            options = options with { Mode = KeepAwakeMode.KeyPress };
        }

        return new CommandLineParseResult(options, null);
    }

    public static bool TryParseMode(string? text, out KeepAwakeMode mode)
    {
        switch (text?.Trim().ToUpperInvariant())
        {
            case "KEY" or "KEYPRESS" or "INPUT":
                mode = KeepAwakeMode.KeyPress;
                return true;
            case "STES" or "EXECUTIONSTATE":
                mode = KeepAwakeMode.ExecutionState;
                return true;
            default:
                mode = default;
                return false;
        }
    }

    private static bool IsOption(string arg) =>
        arg.Length > 1 && (arg[0] == '-' || arg[0] == '/') && !int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out _);

    private static (string Name, string? Value) SplitOption(string arg)
    {
        var body = arg.TrimStart('-', '/');
        var eq = body.IndexOfAny(['=', ':']);
        return eq < 0
            ? (body.ToLowerInvariant(), null)
            : (body[..eq].ToLowerInvariant(), body[(eq + 1)..]);
    }

    private static CommandLineParseResult Fail(string message) => new(null, message);
}
