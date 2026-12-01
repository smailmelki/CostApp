using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CostApp.Services;

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    string LatestVersion,
    string ReleaseName,
    string ReleaseNotes,
    DateTimeOffset? PublishedAt,
    string ReleaseUrl,
    string? ApkDownloadUrl,
    string? ApkFileName,
    long? ApkSizeBytes,
    string? ApkSha256,
    string Message);

public sealed record DownloadProgress(long BytesReceived, long? TotalBytes)
{
    public double? Fraction => TotalBytes is > 0
        ? Math.Clamp((double)BytesReceived / TotalBytes.Value, 0d, 1d)
        : null;
}

public sealed class UpdateChecker
{
    private const string DefaultReleasesUrl = "https://github.com/smailmelki/CostApp/releases";
    private const string LatestReleaseApi = "https://api.github.com/repos/smailmelki/CostApp/releases/latest";

    private static readonly HttpClient ApiClient = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly HttpClient DownloadClient = new() { Timeout = TimeSpan.FromMinutes(10) };

    public static string UpdatesCacheDirectory => Path.Combine(FileSystem.CacheDirectory, "updates");

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApi);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("CostApp", GetSafeUserAgentVersion()));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        using var response = await ApiClient.SendAsync(request, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new(
                false,
                string.Empty,
                string.Empty,
                string.Empty,
                null,
                DefaultReleasesUrl,
                null,
                null,
                null,
                null,
                "لم يتم العثور على إصدار منشور في GitHub حتى الآن.");
        }

        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            throw new HttpRequestException("تم تجاوز حد طلبات GitHub مؤقتاً. يرجى المحاولة لاحقاً.", null, response.StatusCode);
        }

        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = json.RootElement;

        var tag = TryGetString(root, "tag_name") ?? string.Empty;
        var releaseName = TryGetString(root, "name");
        if (string.IsNullOrWhiteSpace(releaseName))
            releaseName = tag;

        var releaseNotes = (TryGetString(root, "body") ?? string.Empty).Trim();
        var releaseUrl = TryGetString(root, "html_url");
        if (string.IsNullOrWhiteSpace(releaseUrl))
            releaseUrl = DefaultReleasesUrl;

        DateTimeOffset? publishedAt = null;
        if (root.TryGetProperty("published_at", out var pubElement) &&
            pubElement.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(pubElement.GetString(), out var parsedDate))
        {
            publishedAt = parsedDate;
        }

        string? apkUrl = null;
        string? apkFileName = null;
        long? apkSizeBytes = null;
        string? apkSha256 = null;

        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = TryGetString(asset, "name");
                if (name?.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) == true)
                {
                    var downloadUrl = TryGetString(asset, "browser_download_url");
                    if (!string.IsNullOrWhiteSpace(downloadUrl))
                    {
                        apkUrl = downloadUrl;
                        apkFileName = SanitizeFileName(name);
                        if (asset.TryGetProperty("size", out var sizeElement) && sizeElement.TryGetInt64(out var size))
                            apkSizeBytes = size;

                        var digest = TryGetString(asset, "digest");
                        if (!string.IsNullOrWhiteSpace(digest) &&
                            digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                        {
                            apkSha256 = digest["sha256:".Length..].Trim();
                        }
                        break;
                    }
                }
            }
        }

        var latest = NormalizeVersion(tag);
        var current = NormalizeVersion(AppInfo.VersionString);
        var hasUpdate = latest is not null && current is not null && latest.CompareTo(current) > 0;

        var message = hasUpdate
            ? $"يتوفر إصدار أحدث ({tag})."
            : $"أنت تستخدم أحدث إصدار ({AppInfo.VersionString}).";

        return new(
            hasUpdate,
            tag,
            releaseName,
            releaseNotes,
            publishedAt,
            releaseUrl,
            apkUrl,
            apkFileName,
            apkSizeBytes,
            apkSha256,
            message);
    }

    public async Task<string> DownloadApkAsync(
        string downloadUrl,
        string? fileName,
        long? expectedSizeBytes,
        string? expectedSha256,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(downloadUrl))
            throw new ArgumentException("رابط التنزيل غير صالح.", nameof(downloadUrl));

        var safeName = SanitizeFileName(string.IsNullOrWhiteSpace(fileName) ? "CostApp-update.apk" : fileName);
        if (!safeName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
            safeName += ".apk";

        Directory.CreateDirectory(UpdatesCacheDirectory);
        CleanupOldFiles(UpdatesCacheDirectory);

        var finalPath = Path.Combine(UpdatesCacheDirectory, safeName);
        var tempPath = finalPath + ".part";

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, downloadUrl);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("CostApp", GetSafeUserAgentVersion()));

            using var response = await DownloadClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? expectedSizeBytes;

            await using (var networkStream = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                var buffer = new byte[65536];
                long totalRead = 0;
                int lastReportedPercent = -1;
                var lastReportTime = DateTime.UtcNow;

                progress?.Report(new DownloadProgress(0, totalBytes));

                while (true)
                {
                    var bytesRead = await networkStream.ReadAsync(buffer, cancellationToken);
                    if (bytesRead == 0)
                        break;

                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                    totalRead += bytesRead;

                    var now = DateTime.UtcNow;
                    var currentPercent = totalBytes is > 0 ? (int)(totalRead * 100 / totalBytes.Value) : -1;
                    if (currentPercent != lastReportedPercent || (now - lastReportTime).TotalMilliseconds >= 120)
                    {
                        lastReportedPercent = currentPercent;
                        lastReportTime = now;
                        progress?.Report(new DownloadProgress(totalRead, totalBytes));
                    }
                }

                await fileStream.FlushAsync(cancellationToken);
                progress?.Report(new DownloadProgress(totalRead, totalBytes ?? totalRead));
            }

            var fileInfo = new FileInfo(tempPath);
            if (!fileInfo.Exists || fileInfo.Length == 0)
                throw new InvalidDataException("الملف الذي تم تنزيله فارغ أو غير صالح.");

            if (!string.IsNullOrWhiteSpace(expectedSha256))
            {
                var actualSha256 = await ComputeSha256Async(tempPath, cancellationToken);
                if (!string.Equals(actualSha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("فشل التحقق من سلامة ملف التحديث (SHA-256 غير متطابق).");
            }

            if (File.Exists(finalPath))
                File.Delete(finalPath);

            File.Move(tempPath, finalPath);
            return finalPath;
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes} بايت";
        double kb = bytes / 1024d;
        if (kb < 1024)
            return $"{kb:0.#} ك.ب";
        double mb = kb / 1024d;
        return $"{mb:0.##} م.ب";
    }

    private static string? TryGetString(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
    }

    private static string GetSafeUserAgentVersion()
    {
        var v = AppInfo.VersionString;
        return string.IsNullOrWhiteSpace(v) ? "1.0" : v.Replace(' ', '_');
    }

    private static string SanitizeFileName(string name)
    {
        var fileName = Path.GetFileName(name);
        foreach (var invalid in Path.GetInvalidFileNameChars())
            fileName = fileName.Replace(invalid, '_');
        return string.IsNullOrWhiteSpace(fileName) ? "CostApp-update.apk" : fileName;
    }

    private static void CleanupOldFiles(string directory)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory))
                TryDeleteFile(file);
        }
        catch
        {
            // Ignore cleanup failures
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Ignore cleanup failures
        }
    }

    private static async Task<string> ComputeSha256Async(string filePath, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash);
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
