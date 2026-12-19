using System.Net;
using System.Net.Http;
using System.Security.Cryptography;

namespace Backstage.Core;

public enum DownloadErrorKind
{
    InsecureUrl,
    RedirectNotHttps,
    TooLarge,
    HttpError,
    Network,
    Cancelled,
    InsufficientSpace,
}

public sealed class DownloadException : Exception
{
    public DownloadErrorKind Kind { get; }
    public int? StatusCode { get; }

    public DownloadException(DownloadErrorKind kind, string message, int? statusCode = null, Exception? inner = null)
        : base(message, inner)
    {
        Kind = kind;
        StatusCode = statusCode;
    }
}

public sealed record DownloadOptions
{
    /// <summary>Maximum allowed file size in bytes. Default 1 GiB for a single chart.</summary>
    public long MaxBytes { get; init; } = 1L * 1024 * 1024 * 1024;
    /// <summary>Hash expected by the source (never invented). Null when the source publishes none.</summary>
    public string? ExpectedSha256 { get; init; }
    /// <summary>SHA-256 recorded for this chart on an earlier download. A mismatch triggers a warning.</summary>
    public string? RecordedSha256 { get; init; }
    /// <summary>Optional free-space check callback.</summary>
    public Func<long, bool>? HasFreeSpace { get; init; } = null;
}

public sealed record DownloadResult
{
    public string FinalPath { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public long Bytes { get; init; }
    /// <summary>True only when the source published a hash and it matched. Never true for a local fingerprint.</summary>
    public bool HitExpectedSha256 { get; init; }
    /// <summary>True when the hash differs from an earlier recorded hash for the same chart.</summary>
    public bool RecordedHashMismatch { get; init; }
    /// <summary>How the hash status should be shown in the UI.</summary>
    public string HashStatus => HitExpectedSha256 ? "Hash matched source" : RecordedHashMismatch ? "Hash differs from recorded" : RecordedSha256 is not null ? "Hash matches recorded" : "Hash recorded";
    public string? RecordedSha256 { get; init; }
}

/// <summary>
/// Safe streaming download: HTTPS only, size cap, hashes while writing, temp file, atomic move, cleanup.
/// </summary>
public sealed class SafeDownloader
{
    private readonly HttpClient _http;

    public SafeDownloader(HttpClient? http = null)
    {
        _http = http ?? new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(20),
        })
        {
            Timeout = TimeSpan.FromMinutes(10),
        };
    }

    public static bool IsHttps(Uri uri) => uri.Scheme == Uri.UriSchemeHttps && !string.IsNullOrEmpty(uri.Host);

    public async Task<DownloadResult> DownloadAsync(string url, string destinationPath, DownloadOptions options, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsHttps(uri))
            throw new DownloadException(DownloadErrorKind.InsecureUrl, "Refusing to download: only https URLs are allowed.");

        // Follow redirects manually so every hop must stay on HTTPS.
        HttpResponseMessage response;
        try { response = await SendWithHttpsRedirectsAsync(uri, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw new DownloadException(DownloadErrorKind.Cancelled, "Download cancelled.");
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                    throw new DownloadException(DownloadErrorKind.HttpError, "The file is not available (HTTP " + (int)response.StatusCode + "). The chart may have been removed from the source.", (int)response.StatusCode);
                throw new DownloadException(DownloadErrorKind.HttpError, "Download failed with HTTP " + (int)response.StatusCode + ".", (int)response.StatusCode);
            }

            var contentLength = response.Content.Headers.ContentLength;
            if (contentLength is { } len && len > options.MaxBytes)
                throw new DownloadException(DownloadErrorKind.TooLarge, $"The file is {len} bytes, above the {options.MaxBytes} byte limit.");
            if (contentLength is { } knownLength && options.HasFreeSpace is not null && !options.HasFreeSpace(knownLength))
                throw new DownloadException(DownloadErrorKind.InsufficientSpace, "Not enough free disk space for this download.");

            var dir = Path.GetDirectoryName(destinationPath);
            bool createdDir = false;
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
                createdDir = true;
            }

            // Temp file lives beside the destination and is removed on failure.
            var tempPath = destinationPath + ".part-" + Guid.NewGuid().ToString("N");

            try
            {
                long total = 0;
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using (var sourceStream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                await using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    var buffer = new byte[81920];
                    while (true)
                    {
                        ct.ThrowIfCancellationRequested();
                        var read = await sourceStream.ReadAsync(buffer, ct).ConfigureAwait(false);
                        if (read <= 0) break;
                        total += read;
                        if (total > options.MaxBytes)
                            throw new DownloadException(DownloadErrorKind.TooLarge, $"Download exceeded the {options.MaxBytes} byte limit and was stopped.");
                        sha.AppendData(buffer, 0, read);
                        await fs.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        progress?.Report(total);
                    }
                    await fs.FlushAsync(ct).ConfigureAwait(false);
                }

                if (contentLength is null && options.HasFreeSpace is not null && !options.HasFreeSpace(total))
                    throw new DownloadException(DownloadErrorKind.InsufficientSpace, "Not enough free disk space for this download.");

                var hash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
                bool matchedSource = false;
                if (!string.IsNullOrWhiteSpace(options.ExpectedSha256))
                {
                    if (!string.Equals(hash, options.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        TryDelete(tempPath);
                        throw new DownloadException(DownloadErrorKind.HttpError, "The downloaded file does not match the hash published by the source.");
                    }
                    matchedSource = true;
                }
                bool mismatch = !string.IsNullOrWhiteSpace(options.RecordedSha256)
                    && !string.Equals(hash, options.RecordedSha256, StringComparison.OrdinalIgnoreCase);

                ct.ThrowIfCancellationRequested();
                if (File.Exists(destinationPath)) File.Replace(tempPath, destinationPath, null);
                else File.Move(tempPath, destinationPath);

                return new DownloadResult
                {
                    FinalPath = destinationPath,
                    Sha256 = hash,
                    Bytes = total,
                    HitExpectedSha256 = matchedSource,
                    RecordedHashMismatch = mismatch,
                    RecordedSha256 = options.RecordedSha256,
                };
            }
            catch (OperationCanceledException)
            {
                TryDelete(tempPath);
                throw new DownloadException(DownloadErrorKind.Cancelled, "Download cancelled.", inner: null);
            }
            catch (DownloadException)
            {
                TryDelete(tempPath);
                throw;
            }
            catch (Exception ex)
            {
                TryDelete(tempPath);
                throw new DownloadException(DownloadErrorKind.Network, "Download failed: " + ex.Message, inner: ex);
            }
            finally
            {
                // Remove only the folder this download created and only if it is still empty.
                if (createdDir && !string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    try
                    {
                        if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
                    }
                    catch
                    {
                        // best effort
                    }
                }
            }
        }
    }

    private async Task<HttpResponseMessage> SendWithHttpsRedirectsAsync(Uri uri, CancellationToken ct)
    {
        var current = uri;
        for (int hop = 0; hop < 5; hop++)
        {
            ct.ThrowIfCancellationRequested();
            HttpResponseMessage response;
            try
            {
                var req = new HttpRequestMessage(HttpMethod.Get, current);
                req.Headers.UserAgent.ParseAdd("ProjectBackstage/0.1");
                response = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new DownloadException(DownloadErrorKind.Network, "Could not reach the download host: " + ex.Message, inner: ex);
            }

            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                var location = response.Headers.Location;
                response.Dispose();
                if (location is null) throw new DownloadException(DownloadErrorKind.RedirectNotHttps, "The server sent a redirect without a target.");
                var target = location.IsAbsoluteUri ? location : new Uri(current, location);
                if (!IsHttps(target)) throw new DownloadException(DownloadErrorKind.RedirectNotHttps, "Refusing to follow a redirect that is not https.");
                current = target;
                continue;
            }
            return response;
        }
        throw new DownloadException(DownloadErrorKind.Network, "Too many redirects.");
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
    }
}
