using System.Net;

namespace Backstage.Core;

public sealed record ChartInstallOutcome(
    bool AlreadyInstalled,
    string FileName,
    string FullPath,
    string Sha256,
    string HashStatus,
    SngFile Metadata);

/// <summary>Downloads and installs one Chorus Encore .sng without unpacking it.</summary>
public sealed class ChartInstallService
{
    private readonly SafeDownloader _downloader;

    public ChartInstallService(SafeDownloader? downloader = null)
    {
        _downloader = downloader ?? new SafeDownloader();
    }

    public async Task<ChartInstallOutcome> InstallAsync(
        ChartResult chart,
        string songsFolder,
        string downloadsRoot,
        LibraryStore? store = null,
        bool noVideo = false,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chart);
        var md5 = chart.Md5?.Trim().ToLowerInvariant();
        if (md5 is null || md5.Length != 32 || !md5.All(Uri.IsHexDigit))
            throw new InvalidDataException("The chart does not have a valid Chorus Encore MD5.");

        var existing = store?.FindByMd5(md5);
        if (existing is not null && File.Exists(existing.FullPath))
        {
            var metadata = SngReader.ReadFile(existing.FullPath);
            return new ChartInstallOutcome(true, existing.FileName, existing.FullPath,
                existing.Sha256 ?? Hashing.Sha256File(existing.FullPath), "Already installed", metadata);
        }

        var jobDirectory = Path.Combine(Path.GetFullPath(downloadsRoot), md5 + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(jobDirectory);
        var downloadedFile = Path.Combine(jobDirectory, md5 + ".sng");
        try
        {
            var url = chart.GetSngUrl(noVideo);
            if (url is null) throw new InvalidDataException("The chart does not have a downloadable .sng URL.");

            var options = new DownloadOptions
            {
                RecordedSha256 = existing?.Sha256,
                HasFreeSpace = CaptureFreeSpaceCheck(jobDirectory, songsFolder),
            };
            DownloadResult download;
            try
            {
                download = await _downloader.DownloadAsync(url, downloadedFile, options, progress, cancellationToken).ConfigureAwait(false);
            }
            catch (DownloadException ex) when (noVideo && ex.Kind == DownloadErrorKind.HttpError
                && (ex.StatusCode == (int)HttpStatusCode.NotFound || ex.StatusCode == (int)HttpStatusCode.Gone))
            {
                var standardUrl = chart.GetSngUrl();
                if (standardUrl is null) throw;
                download = await _downloader.DownloadAsync(standardUrl, downloadedFile, options, progress, cancellationToken).ConfigureAwait(false);
            }
            var install = ChartInstaller.InstallFile(downloadedFile, songsFolder,
                artist: chart.Artist, title: chart.Name, md5: md5, hashStatus: download.HashStatus,
                overwriteSameMd5: false, store: store);

            if (store is not null)
            {
                store.UpsertInstalled(new InstalledChart
                {
                    FileName = install.FileName,
                    FullPath = install.FullPath,
                    Md5 = md5,
                    Name = install.Metadata.Name,
                    Artist = install.Metadata.Artist,
                    Album = install.Metadata.Album,
                    Genre = install.Metadata.Genre,
                    Year = install.Metadata.Year,
                    Charter = install.Metadata.Charter,
                    SongLengthMs = install.Metadata.SongLengthMs,
                    SizeBytes = download.Bytes,
                    Sha256 = download.Sha256,
                    InstalledAt = DateTimeOffset.UtcNow,
                });
            }

            return new ChartInstallOutcome(false, install.FileName, install.FullPath,
                download.Sha256, download.HashStatus, install.Metadata);
        }
        finally
        {
            try { if (Directory.Exists(jobDirectory)) Directory.Delete(jobDirectory, recursive: true); }
            catch { /* Keep cleanup best-effort; never mask the download or install error. */ }
        }
    }

    private static Func<long, bool> CaptureFreeSpaceCheck(string downloadDirectory, string songsFolder)
    {
        try
        {
            var downloadRoot = Path.GetPathRoot(Path.GetFullPath(downloadDirectory));
            var songsRoot = Path.GetPathRoot(Path.GetFullPath(songsFolder));
            if (string.IsNullOrEmpty(downloadRoot) || string.IsNullOrEmpty(songsRoot)) return _ => true;

            var downloadDrive = new DriveInfo(downloadRoot);
            var downloadFree = downloadDrive.AvailableFreeSpace;
            if (string.Equals(downloadRoot, songsRoot, StringComparison.OrdinalIgnoreCase))
                return bytes => bytes <= long.MaxValue / 2 && downloadFree >= bytes * 2;

            var songsFree = new DriveInfo(songsRoot).AvailableFreeSpace;
            return bytes => downloadFree >= bytes && songsFree >= bytes;
        }
        catch
        {
            // A filesystem that does not report free space must not block an otherwise safe download.
            return _ => true;
        }
    }
}
