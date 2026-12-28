using Wakeful.Core;

namespace Wakeful.Tests;

/// <summary>
/// The "Activate for" countdown in the real tray app. Wakeful runs in execution-state mode
/// here, so the tests never simulate key presses, and the countdown uses a fake clock.
/// </summary>
public sealed class ActivateForTests
{
    [Fact]
    public void The_menu_offers_the_presets_and_custom() => WithApp((app, _) =>
    {
        var activateFor = app.MenuForTests.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "Activate &for");
        var choices = activateFor.DropDownItems.Cast<ToolStripItem>().Select(i => i is ToolStripSeparator ? "-" : i.Text);

        Assert.Equal(["15 minutes", "30 minutes", "1 hour", "2 hours", "4 hours", "-", "&Custom…"], choices);
    });

    [Fact]
    public void Choosing_a_time_turns_Wakeful_on_and_shows_the_time_left() => WithApp((app, _) =>
    {
        app.ActivateForForTests(TimeSpan.FromMinutes(30));

        Assert.True(app.IsActiveForTests);
        Assert.True(app.ClockRunningForTests);
        Assert.Equal("&Active (30 min left)", ActiveItem(app).Text);
        Assert.Contains("Active (30 min left)", app.TooltipForTests, StringComparison.Ordinal);
    });

    [Fact]
    public void The_time_left_counts_down() => WithApp((app, clock) =>
    {
        app.ActivateForForTests(TimeSpan.FromHours(1));

        clock.Advance(TimeSpan.FromMinutes(20));
        app.ClockTickForTests();

        Assert.Equal("&Active (40 min left)", ActiveItem(app).Text);
    });

    [Fact]
    public void Wakeful_turns_off_when_the_time_is_up() => WithApp((app, clock) =>
    {
        app.ActivateForForTests(TimeSpan.FromMinutes(15));

        clock.Advance(TimeSpan.FromMinutes(15));
        app.ClockTickForTests();

        Assert.False(app.IsActiveForTests);
        Assert.False(app.ClockRunningForTests);
        Assert.Equal("&Active", ActiveItem(app).Text);
        Assert.StartsWith("Wakeful: Inactive", app.TooltipForTests, StringComparison.Ordinal);
        Assert.Equal(
            ("Wakeful is now inactive", "Your 15 minutes are up. Double-click the cup to turn it on again."),
            app.LastBalloonForTests);
    });

    [Fact]
    public void The_time_up_notice_shows_once() => WithApp((app, clock) =>
    {
        app.ActivateForForTests(TimeSpan.FromHours(1));
        clock.Advance(TimeSpan.FromHours(1));
        app.ClockTickForTests();
        Assert.Equal("Wakeful is now inactive", app.LastBalloonForTests?.Title);

        app.ForwardArgumentsForTests(); // any later notice replaces it
        clock.Advance(TimeSpan.FromHours(1));
        app.ClockTickForTests();

        Assert.Equal("Wakeful is already running", app.LastBalloonForTests?.Title);
    });

    [Fact]
    public void Choosing_another_time_restarts_the_countdown() => WithApp((app, clock) =>
    {
        app.ActivateForForTests(TimeSpan.FromHours(4));
        clock.Advance(TimeSpan.FromHours(1));

        app.ActivateForForTests(TimeSpan.FromMinutes(15));

        Assert.Equal("&Active (15 min left)", ActiveItem(app).Text);
    });

    [Fact]
    public void Turning_off_by_hand_ends_the_countdown_and_turning_on_again_has_no_timer() => WithApp((app, clock) =>
    {
        app.ActivateForForTests(TimeSpan.FromHours(1));

        app.ToggleActiveForTests(); // off
        Assert.False(app.IsActiveForTests);
        Assert.False(app.ClockRunningForTests);
        Assert.Equal("&Active", ActiveItem(app).Text);
        Assert.NotEqual("Wakeful is now inactive", app.LastBalloonForTests?.Title); // you did it yourself

        app.ToggleActiveForTests(); // on again: "until I turn it off"
        clock.Advance(TimeSpan.FromHours(2));
        app.ClockTickForTests();

        Assert.True(app.IsActiveForTests);
        Assert.Equal("&Active", ActiveItem(app).Text);
    });

    [Fact]
    public void A_forwarded_startoff_also_ends_the_countdown() => WithApp((app, clock) =>
    {
        app.ActivateForForTests(TimeSpan.FromHours(1));

        app.ForwardArgumentsForTests("--startoff");

        Assert.False(app.IsActiveForTests);
        Assert.False(app.ClockRunningForTests);
        Assert.Equal("&Active", ActiveItem(app).Text);
    });

    private static ToolStripMenuItem ActiveItem(TrayApp app) =>
        app.MenuForTests.Items.OfType<ToolStripMenuItem>().First();

    [Fact]
    public void The_tooltip_says_paused_after_the_time_left() => WithApp((app, _) =>
    {
        // The user was at the PC within the last hour, so nothing is pressed.
        app.ForwardArgumentsForTests("3600", "--mode", "key");
        app.ActivateForForTests(TimeSpan.FromMinutes(30));

        Assert.StartsWith("Wakeful: Active (30 min left), paused\n(presses F15 every 3600 s while you're away)", app.TooltipForTests, StringComparison.Ordinal);
    });

    private static void WithApp(Action<TrayApp, FakeClock> test) => StaThread.Run(() =>
    {
        var folder = Path.Combine(Path.GetTempPath(), "wakeful-ui-tests", Guid.NewGuid().ToString("N"));
        var store = new SettingsStore(Path.Combine(folder, "settings.json"));
        var saved = new AppSettings { Mode = KeepAwakeMode.ExecutionState, StartInactive = true };
        var clock = new FakeClock();
        using var app = new TrayApp(store, saved, new CommandLineOptions(), instance: null, new ActiveCountdown(() => clock.Now), new FakeStartupEntry());
        try
        {
            test(app, clock);
        }
        finally
        {
            app.ExitThread();
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    });

    private sealed class FakeClock
    {
        public long Now { get; private set; } = 1_000_000;

        public void Advance(TimeSpan by) => Now += (long)by.TotalMilliseconds;
    }
}
