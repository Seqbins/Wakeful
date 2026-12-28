using Wakeful.Core;

namespace Wakeful.Core.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wakeful-tests-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_dir, "Wakeful", "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Load_returns_defaults_when_the_file_is_missing()
    {
        var store = new SettingsStore(FilePath);

        var settings = store.Load();

        Assert.Equal(new AppSettings(), settings);
        Assert.Equal(59, settings.IntervalSeconds);
        Assert.Equal("F15", settings.Key);
        Assert.Equal(KeepAwakeMode.KeyPress, settings.Mode);
        Assert.False(settings.StartWithWindows);
        Assert.False(settings.StartInactive);
        Assert.Null(store.LastLoadError);
    }

    [Fact]
    public void Save_creates_the_folder_and_round_trips_every_setting()
    {
        var store = new SettingsStore(FilePath);
        var original = new AppSettings
        {
            IntervalSeconds = 120,
            Key = "ScrollLock",
            Mode = KeepAwakeMode.ExecutionState,
            StartWithWindows = true,
            StartInactive = true,
        };

        store.Save(original);
        var loaded = new SettingsStore(FilePath).Load();

        Assert.True(File.Exists(FilePath));
        Assert.Equal(original, loaded);
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void Save_writes_readable_json_with_the_mode_as_text()
    {
        var store = new SettingsStore(FilePath);

        store.Save(new AppSettings { Mode = KeepAwakeMode.ExecutionState });
        var json = File.ReadAllText(FilePath);

        Assert.Contains("\"intervalSeconds\": 59", json, StringComparison.Ordinal);
        Assert.Contains("\"mode\": \"ExecutionState\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_stores_the_canonical_key_name()
    {
        var store = new SettingsStore(FilePath);

        store.Save(new AppSettings { Key = "scroll" });

        Assert.Equal("ScrollLock", store.Load().Key);
    }

    [Fact]
    public void Save_rejects_invalid_settings_and_leaves_the_file_alone()
    {
        var store = new SettingsStore(FilePath);
        store.Save(new AppSettings { IntervalSeconds = 30 });

        Assert.Throws<ArgumentException>(() => store.Save(new AppSettings { IntervalSeconds = 0 }));
        Assert.Throws<ArgumentException>(() => store.Save(new AppSettings { Key = "LWin" }));

        Assert.Equal(30, store.Load().IntervalSeconds);
    }

    [Fact]
    public void A_failed_save_leaves_no_temporary_file_behind()
    {
        Directory.CreateDirectory(FilePath); // a folder in the way, so the file can't be replaced

        var error = Record.Exception(() => new SettingsStore(FilePath).Save(new AppSettings()));

        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void Load_replaces_out_of_range_values_with_defaults()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, """{ "intervalSeconds": 99999, "key": "NotAKey", "startInactive": true }""");

        var settings = new SettingsStore(FilePath).Load();

        Assert.Equal(AppSettings.DefaultIntervalSeconds, settings.IntervalSeconds);
        Assert.Equal(AppSettings.DefaultKey, settings.Key);
        Assert.True(settings.StartInactive);
    }

    [Fact]
    public void Load_accepts_missing_properties_comments_and_any_casing()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, """
            {
              // hand-edited
              "IntervalSeconds": 10,
              "MODE": "ExecutionState",
            }
            """);

        var settings = new SettingsStore(FilePath).Load();

        Assert.Equal(10, settings.IntervalSeconds);
        Assert.Equal(KeepAwakeMode.ExecutionState, settings.Mode);
        Assert.Equal("F15", settings.Key);
    }

    [Fact]
    public void A_settings_file_from_version_0_1_loads()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, """
            {
              "intervalSeconds": 30,
              "key": "Shift",
              "mode": "KeyPress",
              "startWithWindows": true,
              "startInactive": true
            }
            """);

        var settings = new SettingsStore(FilePath).Load();

        Assert.Equal(30, settings.IntervalSeconds);
        Assert.Equal("Shift", settings.Key);
    }

    /// <summary>Until 0.4.3 there was a second number, for "only when I'm away".</summary>
    [Fact]
    public void A_settings_file_from_version_0_4_keeps_the_interval_and_drops_the_away_settings()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, """
            {
              "intervalSeconds": 1740,
              "key": "F16",
              "mode": "KeyPress",
              "onlyWhenIdle": true,
              "idleSeconds": 240,
              "startWithWindows": true,
              "startInactive": false
            }
            """);
        var store = new SettingsStore(FilePath);

        var settings = store.Load();

        Assert.Null(store.LastLoadError);
        Assert.Equal(new AppSettings { IntervalSeconds = 1740, Key = "F16", StartWithWindows = true }, settings);
        Assert.Contains("idleSeconds", File.ReadAllText(FilePath), StringComparison.Ordinal); // loading changes nothing

        store.Save(settings);
        Assert.DoesNotContain("dle", File.ReadAllText(FilePath), StringComparison.Ordinal);
    }

    [Fact]
    public void A_locked_file_gives_defaults_and_is_left_alone()
    {
        new SettingsStore(FilePath).Save(new AppSettings { IntervalSeconds = 30 });
        var store = new SettingsStore(FilePath);

        using (Lock())
        {
            Assert.Equal(new AppSettings(), store.Load());
            Assert.True(store.CouldNotOpenFile);
            Assert.Contains("could not be opened", store.LastLoadError, StringComparison.Ordinal);
        }

        Assert.False(File.Exists(FilePath + ".bad"));
        Assert.Equal(30, store.Load().IntervalSeconds);
        Assert.False(store.CouldNotOpenFile);
        Assert.Null(store.LastLoadError);
    }

    [Fact]
    public async Task A_file_locked_only_for_a_moment_is_read_after_all()
    {
        new SettingsStore(FilePath).Save(new AppSettings { IntervalSeconds = 30 });
        var store = new SettingsStore(FilePath);
        var locked = Lock();

        var load = Task.Run(store.Load);
        await Task.Delay(120);
        await locked.DisposeAsync();

        Assert.Equal(30, (await load).IntervalSeconds);
        Assert.Null(store.LastLoadError);
    }

    private FileStream Lock() => new(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    [Theory]
    [InlineData("this is not json")]
    [InlineData("null")]
    [InlineData("""{ "mode": "Turbo" }""")]
    public void Load_falls_back_to_defaults_and_keeps_a_copy_of_a_corrupt_file(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, content);
        var store = new SettingsStore(FilePath);

        var settings = store.Load();

        Assert.Equal(new AppSettings(), settings);
        Assert.NotNull(store.LastLoadError);
        Assert.Equal(content, File.ReadAllText(FilePath + ".bad"));
    }
}
