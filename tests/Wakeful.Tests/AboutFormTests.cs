namespace Wakeful.Tests;

/// <summary>
/// In the theme group, so it never runs next to other tests: it switches the color mode of the
/// whole test program, and a window test running at that moment would notice.
/// </summary>
[Collection("Windows theme")]
public sealed class AboutFormTests
{
    [Fact]
    public void Opens_without_errors() => StaThread.Run(() =>
    {
        using var form = new AboutForm(Path.Combine(Path.GetTempPath(), "wakeful-ui-tests", "settings.json"));
        form.Show();
        form.Close();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Window_icons_load_for_both_themes(bool dark) => StaThread.Run(() =>
    {
        Application.SetColorMode(dark ? SystemColorMode.Dark : SystemColorMode.Classic);
        try
        {
            using var icon = TrayIcons.WindowIcon();
            using var image = TrayIcons.WindowImage(64);
            Assert.Equal(64, image.Width);
        }
        finally
        {
            Application.SetColorMode(SystemColorMode.Classic);
        }
    });
}
