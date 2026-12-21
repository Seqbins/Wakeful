namespace Wakeful.Tests;

public sealed class CustomDurationFormTests
{
    [Fact]
    public void Opens_with_the_last_custom_time() => StaThread.Run(() =>
    {
        using var form = new CustomDurationForm(TimeSpan.FromMinutes(90), _ => { });
        form.Show();

        Assert.Equal("1", form.HoursBoxForTests.Text);
        Assert.Equal("30", form.MinutesBoxForTests.Text);
        Assert.True(form.StartButtonForTests.Enabled);
        form.Close();
    });

    [Theory]
    [InlineData("1", "75", "between 0 and 59")]
    [InlineData("0", "0", "between 1 minute and 24 hours")]
    [InlineData("30", "0", "between 1 minute and 24 hours")]
    [InlineData("x", "5", "whole numbers")]
    public void Bad_values_are_explained_and_cannot_be_started(string hours, string minutes, string expected) => StaThread.Run(() =>
    {
        var started = false;
        using var form = new CustomDurationForm(TimeSpan.FromMinutes(90), _ => started = true);
        form.Show();

        form.HoursBoxForTests.Text = hours;
        form.MinutesBoxForTests.Text = minutes;

        Assert.False(form.StartButtonForTests.Enabled);
        Assert.Contains(expected, form.MessageForTests.Text, StringComparison.Ordinal);
        form.StartButtonForTests.PerformClick();
        Assert.False(started);
        form.Close();
    });

    [Fact]
    public void Start_passes_the_time_and_closes() => StaThread.Run(() =>
    {
        TimeSpan? started = null;
        using var form = new CustomDurationForm(TimeSpan.FromMinutes(90), d => started = d);
        form.Show();

        form.HoursBoxForTests.Text = "2";
        form.MinutesBoxForTests.Text = "15";
        form.StartButtonForTests.PerformClick();

        Assert.Equal(TimeSpan.FromMinutes(135), started);
        Assert.False(form.Visible);
    });

    [Fact]
    public void Tab_reaches_Start_before_Cancel() => StaThread.Run(() =>
    {
        using var form = new CustomDurationForm(TimeSpan.FromMinutes(90), _ => { });
        form.Show();

        var start = form.StartButtonForTests;
        Assert.True(start.TabIndex < start.Parent!.Controls.Cast<Control>().Single(c => c != start).TabIndex);
        form.Close();
    });
}
