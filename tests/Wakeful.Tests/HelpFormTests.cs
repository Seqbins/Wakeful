using Wakeful.Core;

namespace Wakeful.Tests;

/// <summary>The window shown for --help and for options Wakeful doesn't understand.</summary>
public sealed class HelpFormTests
{
    [Fact]
    public void Lists_every_option() => StaThread.Run(() =>
    {
        using var form = new HelpForm();
        form.Show();

        var texts = form.Controls[0].Controls.OfType<Label>().Select(l => l.Text).ToList();
        Assert.All(CommandLineParser.HelpEntries, e =>
        {
            Assert.Contains(e.Option, texts);
            Assert.Contains(e.Description, texts);
        });
        Assert.Null(form.ErrorLabelForTests);
        form.Close();
    });

    [Fact]
    public void Shows_the_error_as_typed_above_the_help() => StaThread.Run(() =>
    {
        var error = CommandLineParser.Parse(["--a&b"]).Error!;
        using var form = new HelpForm(error);
        form.Show();

        Assert.Same(form.ErrorLabelForTests, form.Controls[0].Controls[0]);
        Assert.Contains("--a&b", form.ErrorLabelForTests!.Text, StringComparison.Ordinal);
        Assert.False(form.ErrorLabelForTests.UseMnemonic);
        form.Close();
    });
}
