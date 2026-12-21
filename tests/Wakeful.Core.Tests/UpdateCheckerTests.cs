using System.Net;
using System.Text;
using Wakeful.Core;

namespace Wakeful.Core.Tests;

public sealed class UpdateCheckerTests
{
    [Theory]
    [InlineData("0.2.0", "v0.3.0", UpdateStatus.UpdateAvailable)]
    [InlineData("0.2.0", "v0.2.1", UpdateStatus.UpdateAvailable)]
    [InlineData("0.2.0", "v1.0.0", UpdateStatus.UpdateAvailable)]
    [InlineData("0.2.0", "v0.2.0", UpdateStatus.UpToDate)]
    [InlineData("0.3.0", "v0.2.0", UpdateStatus.UpToDate)] // newer than the latest release
    [InlineData("0.3.0-beta", "v0.3.0", UpdateStatus.UpdateAvailable)]
    [InlineData("0.0.0-ci.12", "v0.2.0", UpdateStatus.TestBuild)]
    [InlineData("dev", "v0.2.0", UpdateStatus.TestBuild)]
    [InlineData("0.0.0-dev", "v0.3.1", UpdateStatus.TestBuild)] // built on a developer's own PC
    public async Task Compares_this_version_with_the_latest_release(string current, string tag, UpdateStatus expected)
    {
        var checker = Checker(Json(HttpStatusCode.OK, $$"""{ "tag_name": "{{tag}}", "html_url": "https://github.com/Seqbins/Wakeful/releases/tag/{{tag}}" }"""));

        var result = await checker.CheckAsync(current);

        Assert.Equal(expected, result.Status);
        Assert.Equal(tag.TrimStart('v'), result.LatestVersion);
        Assert.Equal($"https://github.com/Seqbins/Wakeful/releases/tag/{tag}", result.ReleasePageUrl);
        Assert.Null(result.Error);
    }

    [Fact]
    public async Task Sends_one_request_to_the_GitHub_API_with_a_user_agent()
    {
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, """{ "tag_name": "v0.2.0" }"""));
        using var http = new HttpClient(handler);

        await new UpdateChecker(http).CheckAsync("0.2.0");

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(UpdateChecker.LatestReleaseApiUrl, request.RequestUri!.ToString());
        Assert.Equal("Wakeful/0.2.0", request.Headers.UserAgent.ToString());
    }

    [Theory]
    [InlineData("https://example.com/malware.exe")]
    [InlineData("https://github.com/someone-else/Wakeful/releases/tag/v9.9.9")]
    [InlineData("http://github.com/Seqbins/Wakeful/releases/tag/v0.3.0")]
    public async Task Only_opens_release_pages_of_this_repository(string htmlUrl)
    {
        var checker = Checker(Json(HttpStatusCode.OK, $$"""{ "tag_name": "v0.3.0", "html_url": "{{htmlUrl}}" }"""));

        var result = await checker.CheckAsync("0.2.0");

        Assert.Equal(UpdateStatus.UpdateAvailable, result.Status);
        Assert.Equal(UpdateChecker.LatestReleasePageUrl, result.ReleasePageUrl);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "No release")]
    [InlineData(HttpStatusCode.Forbidden, "limiting requests")]
    [InlineData(HttpStatusCode.TooManyRequests, "limiting requests")]
    [InlineData(HttpStatusCode.InternalServerError, "error 500")]
    public async Task Reports_GitHub_errors(HttpStatusCode status, string expected)
    {
        var result = await Checker(Json(status, "{}")).CheckAsync("0.2.0");

        AssertFailed(result, expected);
    }

    [Theory]
    [InlineData("this is not json")]
    [InlineData("[]")]
    [InlineData("{ }")]
    [InlineData("""{ "tag_name": 42 }""")]
    [InlineData("""{ "tag_name": "latest" }""")]
    public async Task Reports_an_unexpected_answer(string body)
    {
        var result = await Checker(Json(HttpStatusCode.OK, body)).CheckAsync("0.2.0");

        AssertFailed(result, "wasn't what Wakeful expected");
    }

    [Fact]
    public async Task Reports_no_connection()
    {
        var checker = Checker(_ => throw new HttpRequestException("No such host is known."));

        var result = await checker.CheckAsync("0.2.0");

        AssertFailed(result, "couldn't reach GitHub");
    }

    [Fact]
    public async Task Gives_up_when_GitHub_does_not_answer_in_time()
    {
        using var http = new HttpClient(new FakeHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return Json(HttpStatusCode.OK, "{}");
        }));
        var checker = new UpdateChecker(http) { Timeout = TimeSpan.FromMilliseconds(50) };

        var result = await checker.CheckAsync("0.2.0");

        AssertFailed(result, "didn't answer in time");
    }

    [Fact]
    public async Task Closing_the_window_cancels_the_check()
    {
        using var http = new HttpClient(new FakeHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return Json(HttpStatusCode.OK, "{}");
        }));
        using var closing = new CancellationTokenSource();
        var check = new UpdateChecker(http).CheckAsync("0.2.0", closing.Token);

        await closing.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => check);
    }

    [Fact]
    public void The_real_connection_never_stores_cookies()
    {
        using var handler = UpdateChecker.CreateHandler();

        Assert.False(handler.UseCookies);
    }

    [Theory]
    [InlineData("0.2.0", 0, 2, 0, null)]
    [InlineData("v1.10.3", 1, 10, 3, null)]
    [InlineData("V2.1", 2, 1, 0, null)]
    [InlineData("0.0.0-ci.12", 0, 0, 0, "ci.12")]
    [InlineData("1.0.0-beta.2+abc123", 1, 0, 0, "beta.2")]
    [InlineData(" 0.3.0 ", 0, 3, 0, null)]
    public void Parses_versions(string text, int major, int minor, int patch, string? preRelease)
    {
        Assert.True(ReleaseVersion.TryParse(text, out var version));
        Assert.Equal(new ReleaseVersion(major, minor, patch, preRelease), version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("dev")]
    [InlineData("1")]
    [InlineData("1.2.3.4")]
    [InlineData("1.x.0")]
    [InlineData("1.2.3-")]
    [InlineData("-1.2.3")]
    public void Rejects_bad_versions(string? text) => Assert.False(ReleaseVersion.TryParse(text, out _));

    [Theory]
    [InlineData("0.2.0", "0.10.0")] // numbers, not text
    [InlineData("0.9.9", "1.0.0")]
    [InlineData("1.0.0-beta", "1.0.0")]
    [InlineData("1.0.0-alpha", "1.0.0-beta")]
    [InlineData("1.0.0-beta.2", "1.0.0-beta.10")]
    [InlineData("1.0.0-1", "1.0.0-alpha")]
    [InlineData("1.0.0-beta", "1.0.0-beta.1")]
    public void Orders_versions(string lower, string higher)
    {
        Assert.True(ReleaseVersion.TryParse(lower, out var a));
        Assert.True(ReleaseVersion.TryParse(higher, out var b));
        Assert.True(a < b);
        Assert.True(b > a);
    }

    [Fact]
    public void Only_CI_and_local_builds_are_test_builds()
    {
        Assert.True(ReleaseVersion.TryParse("0.0.0-ci.12", out var ci) && ci.IsTestBuild);
        Assert.True(ReleaseVersion.TryParse("0.0.0-dev", out var dev) && dev.IsTestBuild);
        Assert.True(ReleaseVersion.TryParse("1.0.0-developer-preview", out var preview) && !preview.IsTestBuild);
        Assert.True(ReleaseVersion.TryParse("0.3.0-beta", out var beta) && !beta.IsTestBuild);
        Assert.True(ReleaseVersion.TryParse("0.3.0", out var release) && !release.IsTestBuild);
    }

    private static void AssertFailed(UpdateCheckResult result, string expected)
    {
        Assert.Equal(UpdateStatus.Failed, result.Status);
        Assert.Null(result.LatestVersion);
        Assert.Contains(expected, result.Error, StringComparison.Ordinal);
        Assert.Equal(UpdateChecker.LatestReleasePageUrl, result.ReleasePageUrl);
    }

    private static UpdateChecker Checker(HttpResponseMessage response) => Checker(_ => response);

    private static UpdateChecker Checker(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
#pragma warning disable CA2000 // The client lives as long as the checker in these short tests.
        new(new HttpClient(new FakeHandler(respond)));
#pragma warning restore CA2000

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond;

        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
            : this((request, _) => Task.FromResult(respond(request)))
        {
        }

        public FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        {
            _respond = respond;
        }

        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return _respond(request, cancellationToken);
        }
    }
}
