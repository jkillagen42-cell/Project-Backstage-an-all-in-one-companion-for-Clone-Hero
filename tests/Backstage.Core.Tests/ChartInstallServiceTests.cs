using System.Net;
using Backstage.Core;
using Xunit;

namespace Backstage.Core.Tests;

public sealed class ChartInstallServiceTests
{
    private const string Md5 = "0123456789abcdef0123456789abcdef";

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
        public List<string> Urls { get; } = new();

        public RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.ToString());
            return Task.FromResult(_respond(request));
        }
    }

    private static string NewDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "bs-install-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public async Task Installs_valid_sng_and_records_it_in_the_library()
    {
        var root = NewDir();
        var songs = Path.Combine(root, "Songs");
        var downloads = Path.Combine(root, "downloads");
        var bytes = SngBuilder.Build(new Dictionary<string, string>
        {
            ["name"] = "Test Song",
            ["artist"] = "Test Artist",
            ["charter"] = "Test Charter",
        });
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(bytes),
        });
        using var store = LibraryStore.OpenInMemory();
        var service = new ChartInstallService(new SafeDownloader(new HttpClient(handler)));

        var result = await service.InstallAsync(new ChartResult { Md5 = Md5, Name = "Test Song", Artist = "Test Artist" },
            songs, downloads, store, noVideo: true);

        Assert.False(result.AlreadyInstalled);
        Assert.Equal("Test Artist - Test Song.sng", result.FileName);
        Assert.True(SngReader.ValidateFile(result.FullPath).IsValid);
        Assert.Contains(Md5 + "_novideo.sng", Assert.Single(handler.Urls));
        Assert.Equal(Md5, store.FindByMd5(Md5)!.Md5);
        Assert.Equal("Test Charter", store.FindByMd5(Md5)!.Charter);
        Assert.Empty(Directory.EnumerateFileSystemEntries(downloads));
    }

    [Fact]
    public async Task Falls_back_to_standard_sng_when_no_video_variant_is_missing()
    {
        var root = NewDir();
        var bytes = SngBuilder.Build(new Dictionary<string, string> { ["name"] = "Fallback" });
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath.EndsWith("_novideo.sng", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        var service = new ChartInstallService(new SafeDownloader(new HttpClient(handler)));

        var result = await service.InstallAsync(new ChartResult { Md5 = Md5 },
            Path.Combine(root, "Songs"), Path.Combine(root, "downloads"), noVideo: true);

        Assert.False(result.AlreadyInstalled);
        Assert.Equal(2, handler.Urls.Count);
        Assert.Contains("_novideo.sng", handler.Urls[0]);
        Assert.EndsWith(Md5 + ".sng", handler.Urls[1]);
    }

    [Fact]
    public async Task Duplicate_indexed_chart_is_returned_without_a_network_request()
    {
        var root = NewDir();
        var songs = Path.Combine(root, "Songs");
        Directory.CreateDirectory(songs);
        var file = Path.Combine(songs, "existing.sng");
        SngBuilder.WriteFile(file, new Dictionary<string, string> { ["name"] = "Existing" });
        using var store = LibraryStore.OpenInMemory();
        store.UpsertInstalled(new InstalledChart
        {
            FileName = Path.GetFileName(file),
            FullPath = file,
            Md5 = Md5,
            Sha256 = "stored-sha",
            SizeBytes = new FileInfo(file).Length,
            InstalledAt = DateTimeOffset.UtcNow,
        });
        var handler = new RecordingHandler(_ => throw new InvalidOperationException("Duplicate should skip download."));
        var service = new ChartInstallService(new SafeDownloader(new HttpClient(handler)));

        var result = await service.InstallAsync(new ChartResult { Md5 = Md5 }, songs,
            Path.Combine(root, "downloads"), store);

        Assert.True(result.AlreadyInstalled);
        Assert.Equal("existing.sng", result.FileName);
        Assert.Empty(handler.Urls);
    }

    [Fact]
    public async Task Invalid_downloaded_sng_is_never_installed_and_job_files_are_removed()
    {
        var root = NewDir();
        var songs = Path.Combine(root, "Songs");
        var downloads = Path.Combine(root, "downloads");
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent("not a chart"u8.ToArray()),
        });
        var service = new ChartInstallService(new SafeDownloader(new HttpClient(handler)));

        await Assert.ThrowsAsync<InvalidDataException>(() => service.InstallAsync(
            new ChartResult { Md5 = Md5 }, songs, downloads));

        Assert.False(Directory.Exists(songs) && Directory.EnumerateFileSystemEntries(songs).Any());
        Assert.Empty(Directory.EnumerateFileSystemEntries(downloads));
    }

    [Fact]
    public async Task Rejects_invalid_chart_identifier_before_network_access()
    {
        var handler = new RecordingHandler(_ => throw new InvalidOperationException("Invalid identifiers must not reach the network."));
        var service = new ChartInstallService(new SafeDownloader(new HttpClient(handler)));

        await Assert.ThrowsAsync<InvalidDataException>(() => service.InstallAsync(
            new ChartResult { Md5 = "../../chart" }, NewDir(), NewDir()));

        Assert.Empty(handler.Urls);
    }
}
