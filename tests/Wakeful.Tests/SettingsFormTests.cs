using Wakeful.Core;

namespace Wakeful.Tests;

public sealed class SettingsFormTests
{
    private static readonly string SettingsPath = Path.Combine(Path.GetTempPath(), "wakeful-ui-tests", "settings.json");

    public static TheoryData<AppSettings> Variants() =>
    [
        new AppSettings(),
        new AppSettings { Mode = KeepAwakeMode.ExecutionState },
        new AppSettings { OnlyWhenIdle = true, IdleSeconds = 45, IntervalSeconds = 30 },
        new AppSettings { Key = "Space", StartWithWindows = true, StartInactive = true }, // captured key
    ];

    [Theory]
    [MemberData(nameof(Variants))]
    public void Opens_without_errors(AppSettings settings) => StaThread.Run(() =>
    {
        using var form = new SettingsForm(settings, SettingsPath, _ => null);
        form.Show();
        form.Close();
    });

    [Fact]
    public void Save_passes_the_values_shown_in_the_window()
    {
        AppSettings? saved = null;
        StaThread.Run(() =>
        {
            var initial = new AppSettings { IntervalSeconds = 30, OnlyWhenIdle = true, IdleSeconds = 25 };
            using var form = new SettingsForm(initial, SettingsPath, s => { saved = s; return null; });
            form.Show();
            form.SaveButtonForTests.PerformClick();
            Assert.False(form.Visible);
        });

        Assert.NotNull(saved);
        Assert.Equal(30, saved.IntervalSeconds);
        Assert.Equal("F15", saved.Key);
        Assert.True(saved.OnlyWhenIdle);
        Assert.Equal(25, saved.IdleSeconds);
    }

    [Fact]
    public void Cancel_without_changes_closes_without_asking() => StaThread.Run(() =>
    {
        var asked = false;
        using var form = new SettingsForm(new AppSettings(), SettingsPath, _ => throw new InvalidOperationException("must not save"));
        form.ConfirmDiscard = _ => asked = true;
        form.Show();

        form.CancelButtonForTests.PerformClick();

        Assert.False(asked);
        Assert.False(form.Visible);
    });

    [Fact]
    public void Cancel_after_a_change_asks_and_keeps_the_window_open_when_told_to() => StaThread.Run(() =>
    {
        var asked = 0;
        using var form = new SettingsForm(new AppSettings(), SettingsPath, _ => throw new InvalidOperationException("must not save"));
        form.ConfirmDiscard = _ => { asked++; return false; }; // "No, keep editing"
        form.Show();
        form.OnlyWhenIdleForTests.Checked = true;

        form.CancelButtonForTests.PerformClick();

        Assert.Equal(1, asked);
        Assert.True(form.Visible);
        form.CloseWithoutPrompt();
    });

    [Fact]
    public void Cancel_after_a_change_closes_when_the_user_discards() => StaThread.Run(() =>
    {
        using var form = new SettingsForm(new AppSettings(), SettingsPath, _ => throw new InvalidOperationException("must not save"));
        form.ConfirmDiscard = _ => true; // "Yes, discard"
        form.Show();
        form.IntervalBoxForTests.Value = 120;

        form.CancelButtonForTests.PerformClick();

        Assert.False(form.Visible);
    });

    [Fact]
    public void A_typed_interval_out_of_range_is_reported_instead_of_saved()
    {
        var saveCalled = false;
        StaThread.Run(() =>
        {
            using var form = new SettingsForm(new AppSettings(), SettingsPath, _ => { saveCalled = true; return null; });
            form.Show();
            form.IntervalBoxForTests.Text = "5000"; // as if typed: NumericUpDown clamps it to 3600

            form.SaveButtonForTests.PerformClick();

            Assert.True(form.Visible);
            form.CloseWithoutPrompt();
        });

        Assert.False(saveCalled);
    }

    [Fact]
    public void Switching_to_the_no_input_mode_while_capturing_leaves_the_key_box_off() => StaThread.Run(() =>
    {
        using var form = new SettingsForm(new AppSettings(), SettingsPath, _ => null);
        form.Show();

        form.CaptureButtonForTests.PerformClick();
        form.NoInputModeForTests.Checked = true;
        form.CancelCaptureForTests();

        Assert.False(form.KeyBoxForTests.Enabled);
        Assert.False(form.CaptureButtonForTests.Enabled);
        Assert.True(form.SaveButtonForTests.Enabled);
        form.CloseWithoutPrompt();
    });

    [Fact]
    public void Tab_reaches_Save_before_Cancel() => StaThread.Run(() =>
    {
        using var form = new SettingsForm(new AppSettings(), SettingsPath, _ => null);
        form.Show();

        Assert.True(form.SaveButtonForTests.TabIndex < form.CancelButtonForTests.TabIndex);
        Assert.Same(form.SaveButtonForTests.Parent, form.CancelButtonForTests.Parent);
        form.CloseWithoutPrompt();
    });
}
