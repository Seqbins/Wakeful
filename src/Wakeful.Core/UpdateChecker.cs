using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Wakeful.Core;

public enum UpdateStatus
{
    /// <summary>This copy is the latest release, or newer.</summary>
    UpToDate,

    /// <summary>A newer release is on GitHub.</summary>
    UpdateAvailable,

    /// <summary>This copy is a test build (from CI or built on your own PC), so it can't be compared with releases.</summary>
    TestBuild,

    /// <summary>GitHub couldn't be asked, or its answer couldn't be used. See <see cref="UpdateCheckResult.Error"/>.</summary>
    Failed,
}

/// <param name="LatestVersion">The latest release, e.g. "0.3.0"; null when the check failed.</param>
/// <param name="ReleasePageUrl">The page to open for the download. Always a Wakeful page on github.com.</param>
public sealed record UpdateCheckResult(UpdateStatus Status, string? LatestVersion, string ReleasePageUrl, string? Error = null);

/// <summary>
/// Asks GitHub for the latest Wakeful release and compares it with this copy. This is the only
/// place Wakeful goes online, and it only runs when the user clicks "Check for updates". It
/// sends one request and downloads nothing but the release's details. Use
/// <see cref="CheckOnceAsync"/> so nothing stays open afterwards.
/// </summary>
public sealed class UpdateChecker
{
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/Seqbins/Wakeful/releases/latest";
    public const string LatestReleasePageUrl = "https://github.com/Seqbins/Wakeful/releases/latest";

    /// <summary>Only release pages of this repository are opened, whatever the answer says.</summary>
    private const string TrustedPagePrefix = "https://github.com/Seqbins/Wakeful/releases/";

    private readonly HttpClient _http;

    public UpdateChecker(HttpClient http)
    {
        ArgumentNullException.ThrowIfNull(http);
        _http = http;
    }

    /// <summary>
    /// Checks once over a connection of its own, which is closed as soon as the check ends, so
    /// nothing is left open afterwards. Cookies are turned off: nothing is stored or sent back.
    /// </summary>
    public static async Task<UpdateCheckResult> CheckOnceAsync(string currentVersion, CancellationToken cancellationToken = default)
    {
        using var http = new HttpClient(CreateHandler(), disposeHandler: true);
        return await new UpdateChecker(http).CheckAsync(currentVersion, cancellationToken).ConfigureAwait(false);
    }

    internal static SocketsHttpHandler CreateHandler() => new() { UseCookies = false };

    /// <summary>How long to wait for GitHub before giving up.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <param name="currentVersion">This copy's version, e.g. "0.2.0" or "0.0.0-ci.12".</param>
    public async Task<UpdateCheckResult> CheckAsync(string currentVersion, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
            request.Headers.UserAgent.Add(UserAgent(currentVersion));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return Failed("No release has been published yet.");
            }

            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                return Failed("GitHub is limiting requests from your network right now.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return Failed($"GitHub answered with error {(int)response.StatusCode}.");
            }

            var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                using var json = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);
                return Compare(json.RootElement, currentVersion);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Failed("GitHub didn't answer in time.");
        }
        catch (HttpRequestException)
        {
            return Failed("Wakeful couldn't reach GitHub. Check your internet connection.");
        }
        catch (JsonException)
        {
            return Failed(UnexpectedAnswer);
        }
    }

    private const string UnexpectedAnswer = "GitHub's answer wasn't what Wakeful expected.";

    private static UpdateCheckResult Compare(JsonElement release, string currentVersion)
    {
        if (release.ValueKind != JsonValueKind.Object
            || !release.TryGetProperty("tag_name", out var tag)
            || tag.ValueKind != JsonValueKind.String
            || !ReleaseVersion.TryParse(tag.GetString(), out var latest))
        {
            return Failed(UnexpectedAnswer);
        }

        var page = release.TryGetProperty("html_url", out var url)
            && url.ValueKind == JsonValueKind.String
            && url.GetString() is { } link
            && link.StartsWith(TrustedPagePrefix, StringComparison.Ordinal)
                ? link
                : LatestReleasePageUrl;

        var latestText = latest.ToString();
        if (!ReleaseVersion.TryParse(currentVersion, out var current) || current.IsTestBuild)
        {
            return new UpdateCheckResult(UpdateStatus.TestBuild, latestText, page);
        }

        return latest > current
            ? new UpdateCheckResult(UpdateStatus.UpdateAvailable, latestText, page)
            : new UpdateCheckResult(UpdateStatus.UpToDate, latestText, page);
    }

    private static UpdateCheckResult Failed(string error) =>
        new(UpdateStatus.Failed, null, LatestReleasePageUrl, error);

    private static ProductInfoHeaderValue UserAgent(string version) =>
        ProductInfoHeaderValue.TryParse("Wakeful/" + version, out var value) ? value : new ProductInfoHeaderValue("Wakeful", null);
}
