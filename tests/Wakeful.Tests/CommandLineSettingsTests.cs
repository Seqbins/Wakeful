using Wakeful.Core;

namespace Wakeful.Tests;

/// <summary>
/// Command-line options are temporary: Settings shows the saved values, and options never reach
/// settings.json. Wakeful stays inactive here, so no key is ever pressed.
/// </summary>
public sealed class CommandLineSettingsTests
{
    [Fact]
    public void Settings_shows_the_saved_values_and_says_that_options_are_in_use() => WithApp((app, _) =>
    {
        app.ForwardArgumentsForTests("1", "--key", "Shift");

        var form = OpenSettings(app);

        Assert.Equal(59, form.IntervalBoxForTests.Value);
        Assert.Equal("F15", form.KeyBoxForTests.Text);
        Assert.True(form.CommandLineNoteForTests.Visible);
        Assert.Contains("Shift every 1 s", form.CommandLineNoteForTests.Text, StringComparison.Ordinal);
    });

    [Fact]
    public void Saving_ends_the_options_and_never_saves_them() => WithApp((app, store) =>
    {
        app.ForwardArgumentsForTests("1", "--key", "Shift");
        var form = OpenSettings(app);
        form.OnlyWhenIdleForTests.Checked = true;

        form.SaveButtonForTests.PerformClick();

        var saved = store.Load();
        Assert.Equal(59, saved.IntervalSeconds);
        Assert.Equal("F15", saved.Key);
        Assert.True(saved.OnlyWhenIdle);
        Assert.Contains("F15 every 59 s", app.TooltipForTests, StringComparison.Ordinal);
    });

    [Fact]
    public void Cancel_keeps_the_options_and_asks_nothing() => WithApp((app, _) =>
    {
        app.ForwardArgumentsForTests("1", "--key", "Shift");
        var form = OpenSettings(app);
        var asked = false;
        form.ConfirmDiscard = _ => asked = true;

        form.CancelButtonForTests.PerformClick();

        Assert.False(asked);
        Assert.Contains("Shift every 1 s", app.TooltipForTests, StringComparison.Ordinal);
    });

    [Fact]
    public void The_note_appears_when_options_arrive_while_Settings_is_open() => WithApp((app, _) =>
    {
        var form = OpenSettings(app);
        Assert.False(form.CommandLineNoteForTests.Visible);

        app.ForwardArgumentsForTests("--exit-after", "90"); // changes no setting
        Assert.False(form.CommandLineNoteForTests.Visible);

        app.ForwardArgumentsForTests("30");
        Assert.True(form.CommandLineNoteForTests.Visible);
        Assert.Equal(59, form.IntervalBoxForTests.Value);
    });

    [Fact]
    public void Seconds_are_accepted_and_ignored_in_stay_awake_mode() => WithApp((app, _) =>
    {
        app.ForwardArgumentsForTests("1740", "--mode", "stes");
        Assert.Contains("(tells Windows to stay awake)", app.TooltipForTests, StringComparison.Ordinal);

        var form = OpenSettings(app);
        Assert.Contains("(tells Windows to stay awake)", form.CommandLineNoteForTests.Text, StringComparison.Ordinal);
        form.NoInputModeForTests.Checked = true;
        form.SaveButtonForTests.PerformClick();

        app.ForwardArgumentsForTests("1740"); // changes nothing in this mode, so there is nothing to note
        Assert.False(OpenSettings(app).CommandLineNoteForTests.Visible);
    });

    private static SettingsForm OpenSettings(TrayApp app)
    {
        app.ShowSettingsForTests();
        return app.SettingsFormForTests!;
    }

    private static void WithApp(Action<TrayApp, SettingsStore> test) => StaThread.Run(() =>
    {
        var folder = Path.Combine(Path.GetTempPath(), "wakeful-ui-tests", Guid.NewGuid().ToString("N"));
        var store = new SettingsStore(Path.Combine(folder, "settings.json"));
        using var app = new TrayApp(store, new AppSettings { StartInactive = true }, new CommandLineOptions(), instance: null, startup: new FakeStartupEntry());
        try
        {
            test(app, store);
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
