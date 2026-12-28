using Wakeful.Core;

namespace Wakeful.Tests;

/// <summary>An open window rebuilds itself when Windows switches between light and dark.</summary>
public sealed class ThemedFormTests
{
    [Fact]
    public void Settings_keeps_what_was_typed_when_the_theme_changes() => StaThread.Run(() =>
    {
        using var form = new SettingsForm(new AppSettings(), Path.Combine(Path.GetTempPath(), "settings.json"), _ => SaveResult.Ok);
        form.Show();
        form.IntervalBoxForTests.Value = 120;
        form.StartInactiveForTests.Checked = true;
        form.KeyBoxForTests.SelectedIndex = 1;
        var place = form.Location;
        var handle = form.Handle;

        form.RebuildForTests();

        Assert.NotEqual(handle, form.Handle);
        Assert.True(form.Visible);
        Assert.Equal(place, form.Location);
        Assert.Equal(120, form.IntervalBoxForTests.Value);
        Assert.True(form.StartInactiveForTests.Checked);
        Assert.Equal("F14", form.KeyBoxForTests.Text);
        form.CloseWithoutPrompt();
    });

    [Fact]
    public void Nothing_happens_when_the_theme_stays_the_same() => StaThread.Run(() =>
    {
        using var form = new HelpForm();
        form.Show();
        var handle = form.Handle;

        form.FollowTheme();

        Assert.Equal(handle, form.Handle);
        form.Close();
    });
}
