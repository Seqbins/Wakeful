namespace Wakeful.Tests;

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
