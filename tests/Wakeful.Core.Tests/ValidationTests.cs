using Wakeful.Core;

namespace Wakeful.Core.Tests;

public sealed class IntervalValidationTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(59)]
    [InlineData(3600)]
    public void Intervals_from_1_to_3600_are_valid(int seconds) =>
        Assert.True(SettingsValidator.IsValidInterval(seconds));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(3601)]
    [InlineData(int.MaxValue)]
    public void Intervals_outside_the_range_are_invalid(int seconds) =>
        Assert.False(SettingsValidator.IsValidInterval(seconds));

    [Theory]
    [InlineData("30", 30)]
    [InlineData(" 59 ", 59)]
    [InlineData("3600", 3600)]
    public void TryParseInterval_accepts_whole_numbers_in_range(string text, int expected)
    {
        Assert.True(SettingsValidator.TryParseInterval(text, out var seconds, out var error));
        Assert.Equal(expected, seconds);
        Assert.Null(error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("0")]
    [InlineData("3601")]
    [InlineData("99999999999")]
    public void TryParseInterval_rejects_bad_input_with_a_message(string? text)
    {
        Assert.False(SettingsValidator.TryParseInterval(text, out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void Validate_reports_each_problem()
    {
        var errors = SettingsValidator.Validate(new AppSettings { IntervalSeconds = 0, Key = "nope", Mode = (KeepAwakeMode)42, IdleSeconds = 0, CustomActivateMinutes = 0 });

        Assert.Equal(5, errors.Count);
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("20", true)]
    [InlineData("3600", true)]
    [InlineData("0", false)]
    [InlineData("3601", false)]
    [InlineData("", false)]
    [InlineData("soon", false)]
    public void TryParseIdleSeconds_checks_the_range(string text, bool valid)
    {
        Assert.Equal(valid, SettingsValidator.TryParseIdleSeconds(text, out _, out var error));
        Assert.Equal(valid, error is null);
    }

    [Theory]
    [InlineData(false, 20, 30, 30)]
    [InlineData(true, 20, 30, 30)]
    [InlineData(true, 45, 30, 45)]
    public void MaxSecondsWithoutInput_is_the_larger_of_idle_time_and_interval(bool onlyWhenIdle, int idle, int interval, int expected) =>
        Assert.Equal(expected, SettingsValidator.MaxSecondsWithoutInput(
            new AppSettings { OnlyWhenIdle = onlyWhenIdle, IdleSeconds = idle, IntervalSeconds = interval }));

    [Fact]
    public void Validate_accepts_the_defaults() =>
        Assert.Empty(SettingsValidator.Validate(new AppSettings()));
}

public sealed class KeyValidationTests
{
    [Theory]
    [InlineData("F15", 0x7E, "F15")]
    [InlineData("f16", 0x7F, "F16")]
    [InlineData("VK_F24", 0x87, "F24")]
    [InlineData("Shift", 0x10, "Shift")]
    [InlineData("ShiftKey", 0x10, "Shift")]
    [InlineData("scroll", 0x91, "ScrollLock")]
    [InlineData("ScrollLock", 0x91, "ScrollLock")]
    [InlineData("0x7E", 0x7E, "F15")]
    [InlineData("0X88", 0x88, "0x88")]
    [InlineData("a", 0x41, "A")]
    [InlineData("D5", 0x35, "5")]
    public void Known_names_and_hex_codes_resolve_to_canonical_keys(string text, int code, string canonical)
    {
        Assert.True(KeyCatalog.TryResolve(text, out var key, out var error), error);
        Assert.Equal(code, key.Code);
        Assert.Equal(canonical, key.Name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("F25")]
    [InlineData("Hyper")]
    [InlineData("0x")]
    [InlineData("0x1FF")]
    [InlineData("0xZZ")]
    public void Unknown_keys_are_rejected(string? text)
    {
        Assert.False(KeyCatalog.TryResolve(text, out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Theory]
    [InlineData("LWin")]
    [InlineData("RWin")]
    [InlineData("Sleep")]
    [InlineData("LButton")]
    [InlineData("0x02")]
    [InlineData("0xAD")] // volume mute
    [InlineData("0xB3")] // media play/pause
    public void Keys_with_side_effects_are_refused(string text)
    {
        Assert.True(KeyCatalog.TryParse(text, out _));
        Assert.False(KeyCatalog.TryResolve(text, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void The_dropdown_offers_F13_to_F24_Shift_and_Scroll_Lock()
    {
        var names = KeyCatalog.SafeKeys.Select(k => k.Name).ToArray();

        Assert.Equal(
            ["F13", "F14", "F15", "F16", "F17", "F18", "F19", "F20", "F21", "F22", "F23", "F24", "Shift", "ScrollLock"],
            names);
        Assert.All(KeyCatalog.SafeKeys, k => Assert.Null(KeyCatalog.GetRejectionReason(k)));
    }

    [Fact]
    public void Default_key_is_F15() => Assert.Equal("F15", KeyCatalog.Default.Name);

    [Fact]
    public void Scroll_Lock_has_a_friendly_display_name() =>
        Assert.Equal("Scroll Lock", KeyCatalog.FromCode(0x91).DisplayName);

    [Fact]
    public void A_normal_key_is_pressed_once()
    {
        var strokes = KeyStrokeBuilder.Build(KeyCatalog.Default);

        Assert.Equal([new KeyStroke(0x7E, false, false), new KeyStroke(0x7E, true, false)], strokes);
    }

    [Fact]
    public void A_lock_key_is_pressed_twice_so_its_state_is_unchanged()
    {
        Assert.True(KeyCatalog.TryParse("ScrollLock", out var key));

        var strokes = KeyStrokeBuilder.Build(key);

        Assert.Equal(4, strokes.Count);
        Assert.Equal([false, true, false, true], strokes.Select(s => s.KeyUp));
    }

    [Fact]
    public void Extended_keys_carry_the_extended_flag()
    {
        Assert.True(KeyCatalog.TryParse("RControl", out var key));

        Assert.All(KeyStrokeBuilder.Build(key), s => Assert.True(s.Extended));
    }

    [Fact]
    public void Normalize_fixes_bad_values_and_canonicalises_the_key()
    {
        var normalized = SettingsValidator.Normalize(new AppSettings { IntervalSeconds = -5, Key = "scroll", CustomActivateMinutes = 1441 });

        Assert.Equal(AppSettings.DefaultIntervalSeconds, normalized.IntervalSeconds);
        Assert.Equal("ScrollLock", normalized.Key);
        Assert.Equal(AppSettings.DefaultCustomActivateMinutes, normalized.CustomActivateMinutes);
    }
}
