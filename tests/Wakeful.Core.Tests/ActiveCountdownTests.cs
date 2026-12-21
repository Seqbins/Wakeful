using System.Globalization;
using Wakeful.Core;

namespace Wakeful.Core.Tests;

public sealed class ActiveCountdownTests
{
    private long _now = 1_000_000;

    private ActiveCountdown NewCountdown() => new(() => _now);

    [Theory]
    [InlineData(60, "Your 1 hour is up. Double-click the cup to turn it on again.")]
    [InlineData(1, "Your 1 minute is up. Double-click the cup to turn it on again.")]
    [InlineData(30, "Your 30 minutes are up. Double-click the cup to turn it on again.")]
    [InlineData(120, "Your 2 hours are up. Double-click the cup to turn it on again.")]
    [InlineData(90, "Your 1 h 30 min are up. Double-click the cup to turn it on again.")]
    public void Formats_the_time_up_notice(int minutes, string expected) =>
        Assert.Equal(expected, ActiveCountdown.FormatTimeUp(TimeSpan.FromMinutes(minutes)));

    [Fact]
    public void Remembers_the_duration_it_was_started_with()
    {
        var countdown = new ActiveCountdown(() => 0);
        countdown.Start(TimeSpan.FromHours(2));
        countdown.Cancel();

        Assert.Equal(TimeSpan.FromHours(2), countdown.Duration);
    }

    [Fact]
    public void Is_not_running_until_started()
    {
        var countdown = NewCountdown();

        Assert.False(countdown.IsRunning);
        Assert.False(countdown.HasEnded);
        Assert.Equal(TimeSpan.Zero, countdown.Remaining);
    }

    [Fact]
    public void Counts_down_and_ends_after_the_duration()
    {
        var countdown = NewCountdown();
        countdown.Start(TimeSpan.FromMinutes(15));

        _now += (long)TimeSpan.FromMinutes(10).TotalMilliseconds;
        Assert.True(countdown.IsRunning);
        Assert.False(countdown.HasEnded);
        Assert.Equal(TimeSpan.FromMinutes(5), countdown.Remaining);

        _now += (long)TimeSpan.FromMinutes(5).TotalMilliseconds - 1;
        Assert.False(countdown.HasEnded);

        _now += 1;
        Assert.True(countdown.HasEnded);
        Assert.Equal(TimeSpan.Zero, countdown.Remaining);
    }

    [Fact]
    public void Remaining_never_goes_negative()
    {
        var countdown = NewCountdown();
        countdown.Start(TimeSpan.FromMinutes(1));

        _now += (long)TimeSpan.FromHours(3).TotalMilliseconds; // e.g. the PC slept past the end

        Assert.True(countdown.HasEnded);
        Assert.Equal(TimeSpan.Zero, countdown.Remaining);
    }

    [Fact]
    public void Starting_again_replaces_the_running_countdown()
    {
        var countdown = NewCountdown();
        countdown.Start(TimeSpan.FromHours(4));
        _now += (long)TimeSpan.FromHours(1).TotalMilliseconds;

        countdown.Start(TimeSpan.FromMinutes(30));

        Assert.Equal(TimeSpan.FromMinutes(30), countdown.Remaining);
    }

    [Fact]
    public void Cancel_stops_the_countdown_for_good()
    {
        var countdown = NewCountdown();
        countdown.Start(TimeSpan.FromMinutes(15));

        countdown.Cancel();
        _now += (long)TimeSpan.FromHours(1).TotalMilliseconds;

        Assert.False(countdown.IsRunning);
        Assert.False(countdown.HasEnded);
        Assert.Equal(TimeSpan.Zero, countdown.Remaining);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(24 * 60 + 1)]
    public void Rejects_durations_outside_one_minute_to_a_day(int minutes)
    {
        var countdown = NewCountdown();

        Assert.Throws<ArgumentOutOfRangeException>(() => countdown.Start(TimeSpan.FromMinutes(minutes)));
        Assert.False(countdown.IsRunning);
    }

    [Fact]
    public void Presets_are_valid_and_in_order()
    {
        Assert.Equal(
            [TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30), TimeSpan.FromHours(1), TimeSpan.FromHours(2), TimeSpan.FromHours(4)],
            ActiveCountdown.Presets);
        Assert.All(ActiveCountdown.Presets, p => Assert.True(ActiveCountdown.IsValidDuration(p)));
    }

    [Theory]
    [InlineData("1", "30", 90)]
    [InlineData("0", "45", 45)]
    [InlineData("", "5", 5)]
    [InlineData("2", "", 120)]
    [InlineData(" 3 ", " 0 ", 180)]
    [InlineData("0", "1", 1)]
    [InlineData("24", "0", 1440)]
    public void Parses_hours_and_minutes(string hours, string minutes, int expectedMinutes)
    {
        Assert.True(ActiveCountdown.TryParseDuration(hours, minutes, out var duration, out var error), error);
        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), duration);
        Assert.Null(error);
    }

    [Theory]
    [InlineData("0", "0", "between 1 minute and 24 hours")]
    [InlineData("", "", "between 1 minute and 24 hours")]
    [InlineData("24", "1", "between 1 minute and 24 hours")]
    [InlineData("25", "0", "between 1 minute and 24 hours")]
    [InlineData("99999999999", "0", "whole numbers")]
    [InlineData("1", "60", "between 0 and 59")]
    [InlineData("1.5", "0", "whole numbers")]
    [InlineData("-1", "30", "whole numbers")]
    [InlineData("abc", "0", "whole numbers")]
    public void Rejects_bad_input_with_a_message(string hours, string minutes, string expected)
    {
        Assert.False(ActiveCountdown.TryParseDuration(hours, minutes, out var duration, out var error));
        Assert.Equal(TimeSpan.Zero, duration);
        Assert.Contains(expected, error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, "1 minute")]
    [InlineData(15, "15 minutes")]
    [InlineData(60, "1 hour")]
    [InlineData(120, "2 hours")]
    [InlineData(90, "1 h 30 min")]
    [InlineData(1440, "24 hours")]
    public void Formats_durations_for_the_menu(int minutes, string expected) =>
        WithInvariantCulture(() => Assert.Equal(expected, ActiveCountdown.FormatDuration(TimeSpan.FromMinutes(minutes))));

    [Theory]
    [InlineData(42 * 60, "42 min left")]
    [InlineData(41 * 60 + 1, "42 min left")] // rounded up
    [InlineData(1, "1 min left")] // never "0 min left"
    [InlineData(0, "1 min left")]
    [InlineData(60 * 60, "1 h left")]
    [InlineData(65 * 60, "1 h 5 min left")]
    [InlineData(4 * 60 * 60, "4 h left")]
    public void Formats_the_time_left(int seconds, string expected) =>
        WithInvariantCulture(() => Assert.Equal(expected, ActiveCountdown.FormatRemaining(TimeSpan.FromSeconds(seconds))));

    private static void WithInvariantCulture(Action action)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
