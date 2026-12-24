using Wakeful.Core;

namespace Wakeful.Core.Tests;

public sealed class CommandLineParserTests
{
    private static CommandLineOptions ParseOk(params string[] args)
    {
        var result = CommandLineParser.Parse(args);
        Assert.True(result.Success, result.Error);
        return result.Options!;
    }

    private static string ParseError(params string[] args)
    {
        var result = CommandLineParser.Parse(args);
        Assert.False(result.Success);
        return result.Error!;
    }

    [Fact]
    public void No_arguments_means_no_overrides()
    {
        var options = ParseOk();

        Assert.False(options.HasAny);
        Assert.Equal(new AppSettings(), options.ApplyTo(new AppSettings()));
    }

    [Fact]
    public void A_bare_number_sets_the_interval() =>
        Assert.Equal(30, ParseOk("30").IntervalSeconds);

    [Fact]
    public void All_documented_options_parse()
    {
        var options = ParseOk("45", "--key", "F16", "--startoff", "--exit-after", "90", "--mode", "stes");

        Assert.Equal(45, options.IntervalSeconds);
        Assert.Equal("F16", options.Key);
        Assert.True(options.StartOff);
        Assert.Equal(90, options.ExitAfterMinutes);
        Assert.Equal(KeepAwakeMode.ExecutionState, options.Mode);
    }

    [Theory]
    [InlineData("--key=F17")]
    [InlineData("-key", "F17")]
    [InlineData("/key:F17")]
    [InlineData("--KEY", "f17")]
    public void Option_spellings_are_flexible(params string[] args) =>
        Assert.Equal("F17", ParseOk(args).Key);

    [Theory]
    [InlineData("key", KeepAwakeMode.KeyPress)]
    [InlineData("stes", KeepAwakeMode.ExecutionState)]
    [InlineData("STES", KeepAwakeMode.ExecutionState)]
    public void Modes_parse(string text, KeepAwakeMode expected) =>
        Assert.Equal(expected, ParseOk("--mode", text).Mode);

    [Theory]
    [InlineData("0")]
    [InlineData("3601")]
    [InlineData("-5")]
    [InlineData("soon")]
    public void An_invalid_interval_is_an_error(string interval) =>
        Assert.Contains("interval", ParseError(interval), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void Two_intervals_are_an_error() =>
        Assert.Contains("already", ParseError("30", "40"), StringComparison.Ordinal);

    [Theory]
    [InlineData("--key")]
    [InlineData("--key", "LWin")]
    [InlineData("--key", "Banana")]
    [InlineData("--mode", "turbo")]
    [InlineData("--exit-after", "0")]
    [InlineData("--exit-after", "abc")]
    [InlineData("--exit-after")]
    [InlineData("--frobnicate")]
    public void Bad_options_are_errors(params string[] args) =>
        Assert.False(string.IsNullOrWhiteSpace(ParseError(args)));

    [Fact]
    public void Overrides_replace_only_what_was_given()
    {
        var saved = new AppSettings { IntervalSeconds = 100, Key = "F13", StartWithWindows = true };

        var effective = ParseOk("--key", "Shift").ApplyTo(saved);

        Assert.Equal(100, effective.IntervalSeconds);
        Assert.Equal("Shift", effective.Key);
        Assert.True(effective.StartWithWindows);
        Assert.Equal("F13", saved.Key); // the saved settings are untouched
    }

    [Fact]
    public void Help_is_recognized()
    {
        Assert.True(ParseOk("--help").ShowHelp);
        Assert.True(ParseOk("/?").ShowHelp);
    }

    [Theory]
    [InlineData(KeepAwakeMode.KeyPress, "--key", "F16")]
    [InlineData(KeepAwakeMode.ExecutionState, "--key", "F16", "--mode", "stes")]
    [InlineData(KeepAwakeMode.ExecutionState, "--mode", "stes", "--key", "F16")]
    [InlineData(KeepAwakeMode.ExecutionState, "30")]
    public void A_key_is_pressed_unless_the_mode_says_otherwise(KeepAwakeMode expected, params string[] args)
    {
        var saved = new AppSettings { Mode = KeepAwakeMode.ExecutionState };

        Assert.Equal(expected, ParseOk(args).ApplyTo(saved).Mode);
    }

    [Fact]
    public void Everything_in_the_help_works()
    {
        foreach (var entry in CommandLineParser.HelpEntries)
        {
            var example = entry.Option.Replace("seconds", "30", StringComparison.Ordinal)
                .Replace("NAME", "F16", StringComparison.Ordinal)
                .Replace("MINUTES", "90", StringComparison.Ordinal);
            Assert.True(ParseOk(example.Split(' ')).HasAny, entry.Option);
        }
    }
}
