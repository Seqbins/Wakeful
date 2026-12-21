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
