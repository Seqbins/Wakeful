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
    public void A_failure_is_explained_for_the_mode_in_use()
    {
        var error = new System.ComponentModel.Win32Exception(5);

        Assert.Contains("key press", TrayApp.DescribeFailure(error, KeepAwakeMode.KeyPress), StringComparison.Ordinal);
        Assert.DoesNotContain("key press", TrayApp.DescribeFailure(error, KeepAwakeMode.ExecutionState), StringComparison.Ordinal);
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
