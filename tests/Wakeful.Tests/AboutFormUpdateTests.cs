using Wakeful.Core;

namespace Wakeful.Tests;

/// <summary>The "Check for updates" button, with a fake check: these tests never go online.</summary>
public sealed class AboutFormUpdateTests
{
    private const string Page = "https://github.com/Seqbins/Wakeful/releases/tag/v0.3.0";
    private static readonly string SettingsPath = Path.Combine(Path.GetTempPath(), "wakeful-ui-tests", "settings.json");

    [Fact]
    public void Nothing_is_checked_until_the_button_is_clicked() => StaThread.Run(() =>
    {
        var checks = 0;
        using var form = new AboutForm(SettingsPath, _ => { checks++; return Task.FromResult(Result(UpdateStatus.UpToDate)); });
        form.Show();
        form.Close();

        Assert.Equal(0, checks);
    });

    [Fact]
    public void Opens_with_OK_selected_so_Enter_closes_it() => StaThread.Run(() =>
    {
        using var form = new AboutForm(SettingsPath, _ => throw new InvalidOperationException("must not check"));
        form.Show();

        Assert.Same(form.OkButtonForTests, form.ActiveControl);
        Assert.Same(form.OkButtonForTests, form.AcceptButton);
        form.Close();
    });

    [Fact]
    public void Shows_up_to_date() => StaThread.Run(() =>
    {
        using var form = Click(Result(UpdateStatus.UpToDate));

        Assert.Equal("You're up to date.", form.UpdateStatusForTests.Text);
        Assert.Equal(0, form.UpdateStatusForTests.LinkArea.Length);
        Assert.True(form.CheckButtonForTests.Enabled);
    });

    [Fact]
    public void Shows_a_download_link_for_a_newer_version() => StaThread.Run(() =>
    {
        using var form = Click(Result(UpdateStatus.UpdateAvailable));

        Assert.Equal("Version 0.3.0 is available. Download", form.UpdateStatusForTests.Text);
        Assert.Equal("Download", LinkText(form.UpdateStatusForTests));
        Assert.Equal(Page, form.UpdatePageForTests);
    });

    [Fact]
    public void Explains_a_test_build() => StaThread.Run(() =>
    {
        using var form = Click(Result(UpdateStatus.TestBuild));

        Assert.Equal("This is a test build. The latest release is 0.3.0. Download", form.UpdateStatusForTests.Text);
        Assert.Equal("Download", LinkText(form.UpdateStatusForTests));
    });

    [Fact]
    public void Explains_a_failed_check_and_allows_another_try() => StaThread.Run(() =>
    {
        using var form = Click(new UpdateCheckResult(UpdateStatus.Failed, null, UpdateChecker.LatestReleasePageUrl, "GitHub didn't answer in time."));

        Assert.Equal("Couldn't check for updates. GitHub didn't answer in time.", form.UpdateStatusForTests.Text);
        Assert.Equal(0, form.UpdateStatusForTests.LinkArea.Length);
        Assert.Null(form.UpdatePageForTests);
        Assert.True(form.CheckButtonForTests.Enabled);
    });

    [Fact]
    public void An_unexpected_error_is_shown_instead_of_crashing() => StaThread.Run(() =>
    {
        using var form = new AboutForm(SettingsPath, _ => throw new InvalidOperationException("boom"));
        form.Show();

        form.CheckButtonForTests.PerformClick();

        Assert.Equal("Couldn't check for updates. boom", form.UpdateStatusForTests.Text);
        form.Close();
    });

    [Fact]
    public void Shows_checking_while_waiting() => StaThread.Run(() =>
    {
        var pending = new TaskCompletionSource<UpdateCheckResult>();
        using var form = new AboutForm(SettingsPath, _ => pending.Task);
        form.Show();

        form.CheckButtonForTests.PerformClick();

        Assert.Equal("Checking…", form.UpdateStatusForTests.Text);
        Assert.False(form.CheckButtonForTests.Enabled);
        form.Close();
    });

    private static UpdateCheckResult Result(UpdateStatus status) => new(status, "0.3.0", Page);

    private static AboutForm Click(UpdateCheckResult result)
    {
        var form = new AboutForm(SettingsPath, _ => Task.FromResult(result));
        form.Show();
        form.CheckButtonForTests.PerformClick();
        return form;
    }

    private static string LinkText(LinkLabel label) =>
        label.Text.Substring(label.LinkArea.Start, label.LinkArea.Length);
}
