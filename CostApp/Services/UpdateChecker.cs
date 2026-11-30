using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CostApp.Services;

public sealed record UpdateCheckResult(bool IsUpdateAvailable, string LatestVersion, string ReleaseUrl, string? ApkDownloadUrl, string Message);

public sealed class UpdateChecker
{
    private const string LatestReleaseApi = "https://api.github.com/repos/smailmelki/CostApp/releases/latest";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApi);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("CostApp", "1.0"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await Http.SendAsync(request, cancellationToken);

        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return new(false, string.Empty, "https://github.com/smailmelki/CostApp/releases", null,
                "لم يتم العثور على إصدار منشور في GitHub حتى الآن.");

        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = json.RootElement;
        var tag = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() ?? string.Empty : string.Empty;
        var releaseUrl = root.TryGetProperty("html_url", out var urlElement) ? urlElement.GetString() ?? "https://github.com/smailmelki/CostApp/releases" : "https://github.com/smailmelki/CostApp/releases";

        string? apkUrl = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var nameElement) ? nameElement.GetString() : null;
                if (name?.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) == true &&
                    asset.TryGetProperty("browser_download_url", out var downloadElement))
                {
                    apkUrl = downloadElement.GetString();
                    break;
                }
            }
        }

        var latest = NormalizeVersion(tag);
        var current = NormalizeVersion(AppInfo.VersionString);
        var hasUpdate = latest is not null && current is not null && latest.CompareTo(current) > 0;
        return new(hasUpdate, tag, releaseUrl, apkUrl,
            hasUpdate ? $"يتوفر إصدار أحدث ({tag})." : $"أنت تستخدم أحدث إصدار ({AppInfo.VersionString}).");
    }

    private static Version? NormalizeVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var match = Regex.Match(value.Trim(), @"\d+(?:\.\d+){0,3}");
        if (!match.Success) return null;
        var parts = match.Value.Split('.');
        var normalized = string.Join(".", parts.Concat(Enumerable.Repeat("0", 4 - parts.Length)));
        return Version.TryParse(normalized, out var version) ? version : null;
    }
}