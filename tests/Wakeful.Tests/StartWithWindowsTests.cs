using Wakeful.Core;

namespace Wakeful.Tests;

/// <summary>Start with Windows in the real tray app, with a fake Run key.</summary>
public sealed class StartWithWindowsTests
{
    [Fact]
    public void The_tray_app_uses_the_entry_it_is_given() => WithApp(new FakeStartupEntry { Enabled = true }, (app, startup, store) =>
    {
        // An entry made outside Wakeful is adopted at start-up and rewritten for this exe,
        // all through the fake: the real Run key is never touched by tests.
        Assert.Equal([true], startup.Applied);
        Assert.True(app.StartWithWindowsCheckedForTests);
        Assert.True(store.Load().StartWithWindows);
    });

    [Fact]
    public void The_menu_item_turns_it_on_and_off() => WithApp(new FakeStartupEntry(), (app, startup, store) =>
    {
        app.ToggleStartWithWindowsForTests();
        Assert.True(startup.Enabled);
        Assert.True(app.StartWithWindowsCheckedForTests);
        Assert.True(store.Load().StartWithWindows);

        app.ToggleStartWithWindowsForTests();
        Assert.False(startup.Enabled);
        Assert.False(app.StartWithWindowsCheckedForTests);
        Assert.False(store.Load().StartWithWindows);
    });

    [Fact]
    public void A_failure_from_the_menu_item_is_shown_instead_of_ignored() =>
        WithApp(new FakeStartupEntry { ApplyFails = new UnauthorizedAccessException("Access denied.") }, (app, _, _) =>
        {
            app.ToggleStartWithWindowsForTests();

            Assert.NotNull(app.LastBalloonForTests);
            var (title, text) = app.LastBalloonForTests.Value;
            Assert.Equal("Start with Windows", title);
            Assert.Contains("could not be changed", text, StringComparison.Ordinal);
            Assert.Contains("Access denied.", text, StringComparison.Ordinal);
        });

    [Fact]
    public void An_open_Settings_window_follows_the_menu_item() => WithApp(new FakeStartupEntry(), (app, _, store) =>
    {
        app.ShowSettingsForTests();
        var form = app.SettingsFormForTests!;
        var asked = false;
        form.ConfirmDiscard = _ => asked = true;

        app.ToggleStartWithWindowsForTests();
        Assert.True(form.StartWithWindowsForTests.Checked);

        form.SaveButtonForTests.PerformClick(); // must not put the old value back
        Assert.True(store.Load().StartWithWindows);

        app.ShowSettingsForTests();
        form = app.SettingsFormForTests!;
        form.ConfirmDiscard = _ => asked = true;
        app.ToggleStartWithWindowsForTests();
        form.CancelButtonForTests.PerformClick(); // nothing was changed in the window itself
        Assert.False(asked);
    });

    [Fact]
    public void Settings_locked_at_start_up_are_never_replaced_with_the_defaults() => StaThread.Run(() =>
    {
        var folder = Path.Combine(Path.GetTempPath(), "wakeful-ui-tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(folder, "settings.json");
        try
        {
            new SettingsStore(path).Save(new AppSettings
            {
                IntervalSeconds = 30, Mode = KeepAwakeMode.ExecutionState, StartWithWindows = true, StartInactive = true,
            });
            var store = new SettingsStore(path);
            AppSettings saved;
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                saved = store.Load();
            }

            saved.StartInactive = true; // never simulates key presses in tests
            using var app = new TrayApp(store, saved, new CommandLineOptions(), instance: null, startup: new FakeStartupEntry { Enabled = true });
            Assert.Equal("Settings could not be opened", app.LastBalloonForTests?.Title);
            Assert.True(app.StartWithWindowsCheckedForTests);
            Assert.Equal(30, new SettingsStore(path).Load().IntervalSeconds);

            app.ToggleStartWithWindowsForTests(); // reads the file again before changing it
            var after = new SettingsStore(path).Load();
            Assert.False(after.StartWithWindows);
            Assert.Equal(30, after.IntervalSeconds);
            Assert.Equal(KeepAwakeMode.ExecutionState, after.Mode);
            app.ExitThread();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    });

    [Fact]
    public void Turned_off_in_Task_Manager_is_shown_and_never_changed() =>
        WithApp(new FakeStartupEntry { Enabled = true, TurnedOffInWindows = true }, (app, startup, store) =>
        {
            Assert.False(app.StartWithWindowsCheckedForTests);
            Assert.Equal("Start with &Windows (off in Task Manager)", app.StartWithWindowsTextForTests);

            app.ToggleStartWithWindowsForTests(); // opens Startup apps and changes nothing
            Assert.Equal(1, startup.StartupAppsOpened);
            Assert.True(startup.Enabled);
            Assert.True(startup.TurnedOffInWindows);
            Assert.True(store.Load().StartWithWindows);
        });

    [Fact]
    public void Turning_it_on_says_so_when_Task_Manager_still_has_it_off() =>
        WithApp(new FakeStartupEntry { TurnedOffInWindows = true }, (app, startup, _) =>
        {
            Assert.Equal("Start with &Windows", app.StartWithWindowsTextForTests); // simply off

            app.ToggleStartWithWindowsForTests();

            Assert.True(startup.Enabled);
            Assert.Contains("Task Manager", app.LastBalloonForTests?.Text, StringComparison.Ordinal);
            Assert.Equal("Start with &Windows (off in Task Manager)", app.StartWithWindowsTextForTests);
        });

    [Fact]
    public void Settings_shows_it_too_and_saving_keeps_the_choice() =>
        WithApp(new FakeStartupEntry { Enabled = true, TurnedOffInWindows = true }, (app, startup, store) =>
        {
            app.ShowSettingsForTests();
            var form = app.SettingsFormForTests!;
            Assert.False(form.StartWithWindowsForTests.Checked);
            Assert.False(form.StartWithWindowsForTests.Enabled);
            Assert.Contains("off in Task Manager", form.StartWithWindowsForTests.Text, StringComparison.Ordinal);
            Assert.True(form.StartupAppsLinkForTests.Visible);

            startup.TurnedOffInWindows = false; // switched back on in Windows
            WaitUntil(() => form.StartWithWindowsForTests.Checked); // follows by itself, without a click
            Assert.True(form.StartWithWindowsForTests.Enabled);
            Assert.False(form.StartupAppsLinkForTests.Visible);

            startup.TurnedOffInWindows = true;
            WaitUntil(() => !form.StartWithWindowsForTests.Enabled);
            form.IntervalBoxForTests.Value = 30;
            form.SaveButtonForTests.PerformClick();
            Assert.False(form.Visible);
            Assert.Equal(30, store.Load().IntervalSeconds);
            Assert.True(store.Load().StartWithWindows); // the entry stays, so Windows can switch it on
            Assert.True(startup.Enabled);
        });

    [Theory]
    [InlineData(null, false)]
    [InlineData(new byte[0], false)]
    [InlineData(new byte[] { 2, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 6, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 3, 0, 0, 0 }, true)]
    [InlineData(new byte[] { 7, 0, 0, 0 }, true)]
    [InlineData("text", false)]
    public void Reads_the_Startup_apps_switch(object? value, bool turnedOff) =>
        Assert.Equal(turnedOff, StartupRegistration.MeansTurnedOff(value));

    [Fact]
    public void A_failure_is_explained_for_the_mode_in_use()
    {
        var error = new System.ComponentModel.Win32Exception(5);

        Assert.Contains("key press", TrayApp.DescribeFailure(error, KeepAwakeMode.KeyPress), StringComparison.Ordinal);
        Assert.DoesNotContain("key press", TrayApp.DescribeFailure(error, KeepAwakeMode.ExecutionState), StringComparison.Ordinal);
    }

    /// <summary>Lets the window's timer run until <paramref name="condition"/> is true.</summary>
    private static void WaitUntil(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + 10_000;
        while (!condition())
        {
            Assert.True(Environment.TickCount64 < deadline, "The window did not follow the change.");
            Application.DoEvents();
            Thread.Sleep(20);
        }
    }

    private static void WithApp(FakeStartupEntry startup, Action<TrayApp, FakeStartupEntry, SettingsStore> test) => StaThread.Run(() =>
    {
        var folder = Path.Combine(Path.GetTempPath(), "wakeful-ui-tests", Guid.NewGuid().ToString("N"));
        var store = new SettingsStore(Path.Combine(folder, "settings.json"));
        var saved = new AppSettings { Mode = KeepAwakeMode.ExecutionState, StartInactive = true };
        using var app = new TrayApp(store, saved, new CommandLineOptions(), instance: null, startup: startup);
        try
        {
            test(app, startup, store);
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
}
