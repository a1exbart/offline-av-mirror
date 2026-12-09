using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

using OfflineAvMirror.Core.Serialization;

using static OfflineAvMirror.Core.Localization;

namespace OfflineAvMirror.Core.Updates;

public sealed class GitHubReleaseDto
{
    [JsonPropertyName("tag_name")]
    public string TagName { get; set; } = "";

    [JsonPropertyName("html_url")]
    public string? HtmlUrl { get; set; }

    [JsonPropertyName("prerelease")]
    public bool Prerelease { get; set; }

    [JsonPropertyName("assets")]
    public List<GitHubAssetDto> Assets { get; set; } = [];
}

public sealed class GitHubAssetDto
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("browser_download_url")]
    public string BrowserDownloadUrl { get; set; } = "";

    [JsonPropertyName("size")]
    public long Size { get; set; }
}

public sealed record AppUpdateInfo(
    string Version,
    string AssetName,
    Uri DownloadUrl,
    string ExpectedSha256,
    long ExpectedBytes,
    string? ReleasePageUrl);

/// <summary>
/// On-demand, fail-closed self-updater backed by public GitHub Releases
/// (<c>SHA256SUMS.txt</c> verification, HTTPS trusted GitHub hosts only, zero telemetry).
/// </summary>
public static class GitHubReleaseUpdater
{
    public const string DefaultLatestReleaseApiUrl =
        "https://api.github.com/repos/a1exbart/offline-av-mirror/releases/latest";

    public const string ChecksumsAssetName = "SHA256SUMS.txt";

    public static string ExpectedPlatformAssetName =>
        OperatingSystem.IsWindows() ? "offline-av-mirror-win-x64.exe" : "offline-av-mirror-linux-x64";

    public static async Task<AppUpdateInfo?> CheckLatestAsync(
        Uri? proxy = null,
        string? currentVersion = null,
        string? apiUrl = null,
        string? platformAssetName = null,
        HttpMessageHandler? handler = null,
        CancellationToken ct = default)
    {
        var enforceHostTrust = handler is null;
        var releaseUri = new Uri(apiUrl ?? DefaultLatestReleaseApiUrl);
        ValidateTrustedHttps(releaseUri, enforceHostTrust);

        using var http = CreateClient(proxy, handler);
        GitHubReleaseDto release;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, releaseUri);
            req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
            using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                throw new UserFacingException(
                    T($"GitHub Releases check failed (HTTP {(int)resp.StatusCode}).",
                      $"Не удалось проверить обновления на GitHub (HTTP {(int)resp.StatusCode})."),
                    T("Try again later or download manually from GitHub Releases.",
                      "Повторите позже или скачайте релиз вручную со страницы GitHub Releases."));
            }

            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            release = JsonSerializer.Deserialize(json, CoreJsonContext.Default.GitHubReleaseDto)
                ?? throw new UserFacingException(T("Empty response from GitHub Releases.", "Пустой ответ от GitHub Releases."));
        }
        catch (UserFacingException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new UserFacingException(
                T("Could not reach GitHub Releases to check for updates.",
                  "Не удалось подключиться к GitHub Releases для проверки обновлений."),
                T("Check internet access or HTTP proxy settings.",
                  "Проверьте доступ в интернет или настройки HTTP-прокси."), ex);
        }

        if (!AppInfo.IsNewerVersion(currentVersion ?? AppInfo.Version, release.TagName))
            return null;

        var wantedAsset = platformAssetName ?? ExpectedPlatformAssetName;
        var binaryAsset = release.Assets.FirstOrDefault(a => string.Equals(a.Name, wantedAsset, StringComparison.OrdinalIgnoreCase))
            ?? throw new UserFacingException(
                T($"Release {release.TagName} does not include {wantedAsset}.",
                  $"В релизе {release.TagName} отсутствует файл {wantedAsset}."));

        var sumsAsset = release.Assets.FirstOrDefault(a => string.Equals(a.Name, ChecksumsAssetName, StringComparison.OrdinalIgnoreCase))
            ?? throw new UserFacingException(
                T($"Release {release.TagName} has no {ChecksumsAssetName}; update refused (fail-closed).",
                  $"В релизе {release.TagName} нет {ChecksumsAssetName}; обновление отклонено из соображений безопасности."));

        var binaryUri = new Uri(binaryAsset.BrowserDownloadUrl);
        var sumsUri = new Uri(sumsAsset.BrowserDownloadUrl);
        ValidateTrustedHttps(binaryUri, enforceHostTrust);
        ValidateTrustedHttps(sumsUri, enforceHostTrust);

        var sumsText = await http.GetStringAsync(sumsUri, ct).ConfigureAwait(false);
        var expectedSha = ParseChecksum(sumsText, binaryAsset.Name)
            ?? throw new UserFacingException(
                T($"{ChecksumsAssetName} does not contain a valid SHA-256 entry for {binaryAsset.Name}.",
                  $"В {ChecksumsAssetName} не найдена корректная контрольная сумма SHA-256 для {binaryAsset.Name}."));

        return new AppUpdateInfo(
            Version: release.TagName.Trim(),
            AssetName: binaryAsset.Name,
            DownloadUrl: binaryUri,
            ExpectedSha256: expectedSha,
            ExpectedBytes: binaryAsset.Size,
            ReleasePageUrl: release.HtmlUrl);
    }

    public static async Task<string> DownloadVerifiedAsync(
        AppUpdateInfo update,
        string stagingDirectory,
        Action<long, long>? onProgress = null,
        Uri? proxy = null,
        HttpMessageHandler? handler = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingDirectory);

        ValidateTrustedHttps(update.DownloadUrl, enforceHostTrust: handler is null);
        Directory.CreateDirectory(stagingDirectory);

        var safeVer = string.Concat(update.Version.Select(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_' ? ch : '_'));
        var ext = update.AssetName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? ".exe" : "";
        var finalPath = Path.Combine(stagingDirectory, $"offline-av-mirror-{safeVer}{ext}");
        var partPath = finalPath + ".part";

        if (File.Exists(finalPath) && MatchesSha256(finalPath, update.ExpectedSha256))
        {
            var existingLen = new FileInfo(finalPath).Length;
            onProgress?.Invoke(existingLen, existingLen);
            return finalPath;
        }

        using var http = CreateClient(proxy, handler);
        try
        {
            using var resp = await http.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? update.ExpectedBytes;
            long done = 0;

            var net = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using (net.ConfigureAwait(false))
            {
                var fs = File.Create(partPath);
                await using (fs.ConfigureAwait(false))
                {
                    var buffer = new byte[128 * 1024];
                    int read;
                    while ((read = await net.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        await fs.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        done += read;
                        onProgress?.Invoke(done, total);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            TryDelete(partPath);
            throw new UserFacingException(
                T($"Failed to download update {update.Version}.", $"Не удалось скачать обновление {update.Version}."),
                T("Check internet access and try again.", "Проверьте подключение к интернету и повторите."), ex);
        }

        if (!MatchesSha256(partPath, update.ExpectedSha256))
        {
            TryDelete(partPath);
            throw new UserFacingException(
                T($"SHA-256 verification failed for {update.AssetName}. Update aborted.",
                  $"Контрольная сумма SHA-256 для {update.AssetName} не совпала. Обновление отменено."));
        }

        File.Move(partPath, finalPath, overwrite: true);
        return finalPath;
    }

    public static string? ParseChecksum(string checksumsText, string assetName)
    {
        if (string.IsNullOrWhiteSpace(checksumsText) || string.IsNullOrWhiteSpace(assetName))
            return null;

        foreach (var rawLine in checksumsText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = rawLine.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
                continue;

            var hash = parts[0].Trim();
            var name = parts[^1].Trim().TrimStart('*');
            if (string.Equals(name, assetName, StringComparison.OrdinalIgnoreCase) && IsHexSha256(hash))
                return hash.ToLowerInvariant();
        }

        return null;
    }

    public static bool MatchesSha256(string filePath, string expectedSha256)
    {
        if (!File.Exists(filePath) || !IsHexSha256(expectedSha256))
            return false;

        using var stream = File.OpenRead(filePath);
        var actual = Convert.ToHexStringLower(SHA256.HashData(stream));
        return string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsTrustedGitHubHost(string host) =>
        string.Equals(host, "github.com", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "api.github.com", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);

    private static void ValidateTrustedHttps(Uri uri, bool enforceHostTrust)
    {
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new UserFacingException(
                T("Self-update requires HTTPS transport.", "Самообновление допускается только по HTTPS."));
        }

        if (enforceHostTrust && !IsTrustedGitHubHost(uri.Host))
        {
            throw new UserFacingException(
                T($"Refusing untrusted update host: {uri.Host}.", $"Недоверенный хост обновления отклонён: {uri.Host}."));
        }
    }

    private static HttpClient CreateClient(Uri? proxy, HttpMessageHandler? handler)
    {
        var ownsHandler = handler is null;
        handler ??= new SocketsHttpHandler
        {
            Proxy = proxy is null ? null : new WebProxy(proxy),
            UseProxy = proxy is not null,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            ConnectTimeout = TimeSpan.FromSeconds(15),
        };
        var http = new HttpClient(handler, disposeHandler: ownsHandler) { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"offline-av-mirror/{AppInfo.Version}");
        return http;
    }

    private static bool IsHexSha256(string value) =>
        value.Length == 64 && value.All(Uri.IsHexDigit);

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup.
        }
    }
}
