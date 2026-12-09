using System.Net;

using OfflineAvMirror.Core.State;

using static OfflineAvMirror.Core.Localization;

namespace OfflineAvMirror.Core.Kaspersky;

/// <summary>
/// Parallel plain-HTTP client for Kaspersky CDN mirrors (<c>dnl-01..19.geo.kaspersky.com</c>)
/// with round-robin host selection, per-file failover across up to 4 mirrors, and
/// cooperative pause support. Integrity is enforced offline by embedded DSKM/DSKM2 signatures.
/// </summary>
public sealed class KasperskyMirrorClient : IDisposable
{
    public const int MaxAttemptsPerFile = 4;

    public static IReadOnlyList<Uri> DefaultMirrors { get; } = Enumerable
        .Range(1, 19)
        .Select(i => new Uri($"http://dnl-{i:00}.geo.kaspersky.com/"))
        .ToArray();

    private readonly HttpClient _http;
    private readonly IReadOnlyList<Uri> _mirrors;
    private int _nextMirror = -1;

    public KasperskyMirrorClient(
        Uri? proxy = null,
        IReadOnlyList<Uri>? mirrors = null,
        HttpMessageHandler? handler = null)
    {
        _mirrors = mirrors is { Count: > 0 } ? mirrors : DefaultMirrors;

        handler ??= new SocketsHttpHandler
        {
            Proxy = proxy is null ? null : new WebProxy(proxy),
            UseProxy = proxy is not null,
            AutomaticDecompression = DecompressionMethods.None,
            MaxConnectionsPerServer = 16,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(20),
        };

        _http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(5) };
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"offline-av-mirror/{AppInfo.Version}");
        _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "*/*");
    }

    public async Task<byte[]?> TryGetBytesAsync(string relativePath, PauseController? pause, CancellationToken ct)
    {
        try
        {
            return await GetBytesAsync(relativePath, pause, ct).ConfigureAwait(false);
        }
        catch (KasperskyNotFoundException)
        {
            return null;
        }
    }

    public async Task<byte[]> GetBytesAsync(string relativePath, PauseController? pause, CancellationToken ct)
    {
        Exception? last = null;
        var attempts = Math.Min(MaxAttemptsPerFile, _mirrors.Count);
        var startIndex = NextStartIndex();
        var sawOnly404 = true;

        for (var attempt = 0; attempt < attempts; attempt++)
        {
            if (pause is not null)
                await pause.WaitIfPausedAsync(ct).ConfigureAwait(false);

            var mirror = _mirrors[(startIndex + attempt) % _mirrors.Count];
            var url = BuildUrl(mirror, relativePath);
            try
            {
                using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                    return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);

                if (response.StatusCode != HttpStatusCode.NotFound)
                    sawOnly404 = false;

                last = new HttpRequestException($"HTTP {(int)response.StatusCode} for {url}", null, response.StatusCode);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
            {
                sawOnly404 = false;
                last = ex;
            }
        }

        if (sawOnly404)
            throw new KasperskyNotFoundException(relativePath, last);

        throw new UserFacingException(
            T($"Failed to fetch {relativePath} from Kaspersky mirrors.",
              $"Не удалось скачать {relativePath} с зеркал Kaspersky."),
            T("Check your internet connection or proxy settings and run again to resume.",
              "Проверьте подключение к интернету или настройки прокси и запустите повторно для докачки."),
            last);
    }

    public async Task<long> DownloadToFileAsync(
        string relativePath,
        string destinationPath,
        PauseController? pause,
        Action<long>? onBytes,
        CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var partPath = destinationPath + ".part";
        Exception? last = null;
        var attempts = Math.Min(MaxAttemptsPerFile, _mirrors.Count);
        var startIndex = NextStartIndex();

        for (var attempt = 0; attempt < attempts; attempt++)
        {
            if (pause is not null)
                await pause.WaitIfPausedAsync(ct).ConfigureAwait(false);

            var mirror = _mirrors[(startIndex + attempt) % _mirrors.Count];
            var url = BuildUrl(mirror, relativePath);
            long written = 0;
            try
            {
                using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    last = new HttpRequestException($"HTTP {(int)response.StatusCode} for {url}", null, response.StatusCode);
                    continue;
                }

                var net = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using (net.ConfigureAwait(false))
                {
                    var file = File.Create(partPath);
                    await using (file.ConfigureAwait(false))
                    {
                        var buffer = new byte[128 * 1024];
                        int read;
                        while ((read = await net.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                        {
                            if (pause is not null)
                                await pause.WaitIfPausedAsync(ct).ConfigureAwait(false);

                            await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                            written += read;
                            onBytes?.Invoke(read);
                        }
                    }
                }

                if (written <= 0)
                {
                    TryDelete(partPath);
                    last = new IOException($"Empty response body for {url}");
                    continue;
                }

                File.Move(partPath, destinationPath, overwrite: true);
                return written;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                TryDelete(partPath);
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
            {
                TryDelete(partPath);
                last = ex;
            }
        }

        throw new UserFacingException(
            T($"Failed to download {relativePath} after {attempts} mirror attempts.",
              $"Не удалось скачать {relativePath} после {attempts} попыток по зеркалам."),
            T("Completed files are saved; run again to resume from the checkpoint.",
              "Уже скачанные файлы сохранены — повторите запуск для докачки."),
            last);
    }

    public void Dispose() => _http.Dispose();

    private int NextStartIndex() =>
        (int)((uint)Interlocked.Increment(ref _nextMirror) % (uint)_mirrors.Count);

    private static Uri BuildUrl(Uri mirror, string relativePath) =>
        new($"{mirror.AbsoluteUri.TrimEnd('/')}/{relativePath.TrimStart('/')}");

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Ignore temp file cleanup failure.
        }
    }
}

internal sealed class KasperskyNotFoundException(string relativePath, Exception? inner)
    : Exception($"Kaspersky mirror returned 404 for {relativePath}", inner);
