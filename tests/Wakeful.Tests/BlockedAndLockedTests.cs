using Microsoft.Win32;
using Wakeful.Core;

namespace Wakeful.Tests;

/// <summary>Blocked key presses, and a settings file that another program has locked.</summary>
public sealed class BlockedAndLockedTests
{
    [Fact]
    public void Blocked_key_presses_are_explained_but_not_on_the_lock_screen() => WithFolder(path => StaThread.Run(() =>
    {
        var store = new SettingsStore(path);
        store.Save(new AppSettings { StartInactive = true });
        using var app = new TrayApp(store, store.Load(), new CommandLineOptions(), instance: null, startup: new FakeStartupEntry());

        app.SessionSwitchForTests(SessionSwitchReason.SessionLock);
        app.KeyPressBlockedForTests();
        Assert.Null(app.LastBalloonForTests);

        app.SessionSwitchForTests(SessionSwitchReason.SessionUnlock);
        app.KeyPressBlockedForTests();
        Assert.Equal("Key presses are blocked", app.LastBalloonForTests?.Title);
        Assert.Contains("administrator", app.LastBalloonForTests?.Text, StringComparison.Ordinal);

        app.UserBackAfterBlockForTests();
        Assert.Equal("Key presses were blocked while you were away", app.LastBalloonForTests?.Title);
        Assert.Equal(
            "An app running as administrator was in front. Next time, click another window or the taskbar before you leave.",
            app.LastBalloonForTests?.Text);
        app.ExitThread();
    }));

    [Theory]
    [InlineData(true, "The key press failed", "The PC and screen still stay on. Wakeful will try again.")]
    [InlineData(false, "Wakeful could not keep the PC awake", "Windows didn't accept the request to stay awake. Wakeful will try again.")]
    public void A_failure_says_whether_the_PC_still_stays_on(bool onlyKeyPress, string title, string text) => WithFolder(path => StaThread.Run(() =>
    {
        var store = new SettingsStore(path);
        store.Save(new AppSettings { StartInactive = true });
        using var app = new TrayApp(store, store.Load(), new CommandLineOptions(), instance: null, startup: new FakeStartupEntry());

        app.PulseFailedForTests(new KeepAwakeErrorEventArgs(new System.ComponentModel.Win32Exception(5), onlyKeyPress));

        Assert.Equal((title, text), app.LastBalloonForTests);
        app.ExitThread();
    }));

    [Fact]
    public void Coming_back_through_the_lock_screen_is_told_after_unlocking() => WithFolder(path => StaThread.Run(() =>
    {
        var store = new SettingsStore(path);
        store.Save(new AppSettings { StartInactive = true });
        using var app = new TrayApp(store, store.Load(), new CommandLineOptions(), instance: null, startup: new FakeStartupEntry());

        // Only the lock screen blocked: nothing to tell.
        app.SessionSwitchForTests(SessionSwitchReason.SessionLock);
        app.KeyPressBlockedForTests();
        app.UserBackAfterBlockForTests();
        app.SessionSwitchForTests(SessionSwitchReason.SessionUnlock);
        Assert.Null(app.LastBalloonForTests);

        // An admin window blocked, then the PC locked itself.
        app.KeyPressBlockedForTests();
        app.SessionSwitchForTests(SessionSwitchReason.SessionLock);
        app.UserBackAfterBlockForTests();
        Assert.Equal("Key presses are blocked", app.LastBalloonForTests?.Title);
        app.SessionSwitchForTests(SessionSwitchReason.SessionUnlock);
        Assert.Equal("Key presses were blocked while you were away", app.LastBalloonForTests?.Title);
        app.ExitThread();
    }));

    [Fact]
    public void Settings_warns_while_the_file_is_locked_and_not_after() => WithFolder(path => StaThread.Run(() =>
    {
        new SettingsStore(path).Save(new AppSettings { IntervalSeconds = 1740, StartInactive = true });
        var store = new SettingsStore(path);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var defaults = store.Load();
            defaults.StartInactive = true; // never simulates key presses in tests
            using var app = new TrayApp(store, defaults, new CommandLineOptions(), instance: null, startup: new FakeStartupEntry());
            Assert.Equal("Settings could not be opened", app.LastBalloonForTests?.Title);
            Assert.True(app.LastBalloonForTests?.Text.Length < 130, "Windows cuts long notifications off");
            app.ShowSettingsForTests();
            Assert.True(app.SettingsFormForTests!.FileWarningForTests.Visible);
            Assert.Equal(45, app.SettingsFormForTests.IntervalBoxForTests.Value);
            app.ExitThread();
        }

        using var later = new TrayApp(store, new AppSettings { StartInactive = true }, new CommandLineOptions(), instance: null, startup: new FakeStartupEntry());
        later.ShowSettingsForTests();
        Assert.False(later.SettingsFormForTests!.FileWarningForTests.Visible);
        Assert.Equal(1740, later.SettingsFormForTests.IntervalBoxForTests.Value);
        later.ExitThread();
    }));

    private static void WithFolder(Action<string> test)
    {
        var folder = Path.Combine(Path.GetTempPath(), "wakeful-ui-tests", Guid.NewGuid().ToString("N"));
        try
        {
            test(Path.Combine(folder, "settings.json"));
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
