using Wakeful.Core;

namespace Wakeful.Tests;

/// <summary>The tip shown the very first time Wakeful runs, so the cup can be found under ^.</summary>
public sealed class FirstRunTests
{
    private const string TipTitle = "Wakeful is running in the tray";

    [Fact]
    public void The_first_run_shows_where_the_cup_is_and_saves_the_settings() => WithFolder(store =>
    {
        Start(store, app =>
        {
            Assert.Equal(TipTitle, app.LastBalloonForTests?.Title);
            Assert.Contains("^ menu", app.LastBalloonForTests?.Text, StringComparison.Ordinal);
            Assert.Contains("waits while you use the PC", app.LastBalloonForTests?.Text, StringComparison.Ordinal);
        });

        Assert.True(File.Exists(store.FilePath));
    });

    [Fact]
    public void The_tip_shows_only_once() => WithFolder(store =>
    {
        Start(store, _ => { });

        Start(store, app => Assert.Null(app.LastBalloonForTests));
    });

    [Fact]
    public void Existing_settings_mean_no_tip() => WithFolder(store =>
    {
        store.Save(new AppSettings { StartInactive = true });

        Start(store, app => Assert.Null(app.LastBalloonForTests));
    });

    [Fact]
    public void A_broken_settings_file_gets_its_own_notice_instead() => WithFolder(store =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, "{ not json");

        Start(store, app => Assert.Equal("Settings were reset", app.LastBalloonForTests?.Title));
    });

    private static void Start(SettingsStore store, Action<TrayApp> check) => StaThread.Run(() =>
    {
        var saved = store.Load();
        saved.Mode = KeepAwakeMode.ExecutionState; // never simulates key presses in tests
        saved.StartInactive = true;
        using var app = new TrayApp(store, saved, new CommandLineOptions(), instance: null, startup: new FakeStartupEntry());
        try
        {
            check(app);
        }
        finally
        {
            app.ExitThread();
        }
    });

    private static void WithFolder(Action<SettingsStore> test)
    {
        var folder = Path.Combine(Path.GetTempPath(), "wakeful-ui-tests", Guid.NewGuid().ToString("N"));
        try
        {
            test(new SettingsStore(Path.Combine(folder, "settings.json")));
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
