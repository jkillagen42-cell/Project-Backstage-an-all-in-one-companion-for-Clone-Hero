using System.Buffers.Binary;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Backstage.Core;
using Xunit;

namespace Backstage.Core.Tests;

public class SafeDownloaderTests
{
    private sealed class SeqHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _fn;
        public List<string> Urls { get; } = new();
        public SeqHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) { _fn = fn; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.ToString());
            return Task.FromResult(_fn(request));
        }
    }

    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    private static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static string NewDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "bs-dl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    [Fact]
    public async Task Rejects_http_url_without_network_call()
    {
        var handler = new SeqHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[1]) });
        var dl = new SafeDownloader(new HttpClient(handler));
        var ex = await Assert.ThrowsAsync<DownloadException>(() => dl.DownloadAsync("http://files.enchor.us/a.sng", Path.Combine(NewDir(), "a.sng"), new DownloadOptions()));
        Assert.Equal(DownloadErrorKind.InsecureUrl, ex.Kind);
        Assert.Empty(handler.Urls);
    }

    [Fact]
    public async Task Streams_to_file_records_sha256_and_size()
    {
        var data = Encoding.UTF8.GetBytes("hello chart data");
        var dir = NewDir();
        var target = Path.Combine(dir, "job", "a.sng");
        var handler = new SeqHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
        var dl = new SafeDownloader(new HttpClient(handler));
        var res = await dl.DownloadAsync("https://files.enchor.us/a.sng", target, new DownloadOptions());
        Assert.Equal(Sha256(data), res.Sha256);
        Assert.Equal(data.Length, res.Bytes);
        Assert.True(File.Exists(target));
        Assert.False(res.HitExpectedSha256);
        Assert.Equal("Hash recorded", res.HashStatus);
    }

    [Fact]
    public async Task Matches_source_hash_when_expected()
    {
        var data = Encoding.UTF8.GetBytes("abc");
        var target = Path.Combine(NewDir(), "a.sng");
        var dl = new SafeDownloader(new HttpClient(new SeqHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) })));
        var res = await dl.DownloadAsync("https://files.enchor.us/a.sng", target, new DownloadOptions { ExpectedSha256 = Sha256(data) });
        Assert.True(res.HitExpectedSha256);
        Assert.Equal("Hash matched source", res.HashStatus);
    }

    [Fact]
    public async Task Source_hash_mismatch_fails_and_cleans_temp()
    {
        var data = Encoding.UTF8.GetBytes("abc");
        var dir = NewDir();
        var target = Path.Combine(dir, "a.sng");
        var dl = new SafeDownloader(new HttpClient(new SeqHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) })));
        var ex = await Assert.ThrowsAsync<DownloadException>(() => dl.DownloadAsync("https://files.enchor.us/a.sng", target, new DownloadOptions { ExpectedSha256 = new string('0', 64) }));
        Assert.Equal(DownloadErrorKind.HttpError, ex.Kind);
        Assert.False(File.Exists(target));
        Assert.Empty(Directory.EnumerateFileSystemEntries(dir));
    }

    [Fact]
    public async Task Recorded_hash_mismatch_is_flagged_but_kept()
    {
        var data = Encoding.UTF8.GetBytes("new bytes");
        var target = Path.Combine(NewDir(), "a.sng");
        var dl = new SafeDownloader(new HttpClient(new SeqHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) })));
        var res = await dl.DownloadAsync("https://files.enchor.us/a.sng", target, new DownloadOptions { RecordedSha256 = new string('a', 64) });
        Assert.True(res.RecordedHashMismatch);
        Assert.Equal("Hash differs from recorded", res.HashStatus);
    }

    [Fact]
    public async Task Recorded_hash_match_says_matches_recorded()
    {
        var data = Encoding.UTF8.GetBytes("same bytes");
        var target = Path.Combine(NewDir(), "a.sng");
        var dl = new SafeDownloader(new HttpClient(new SeqHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) })));
        var res = await dl.DownloadAsync("https://files.enchor.us/a.sng", target, new DownloadOptions { RecordedSha256 = Sha256(data) });
        Assert.False(res.RecordedHashMismatch);
        Assert.Equal("Hash matches recorded", res.HashStatus);
    }

    [Fact]
    public async Task Size_limit_from_content_length_rejects_before_writing()
    {
        var dir = NewDir();
        var target = Path.Combine(dir, "a.sng");
        var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[100]) };
        var dl = new SafeDownloader(new HttpClient(new SeqHandler(_ => resp)));
        var ex = await Assert.ThrowsAsync<DownloadException>(() => dl.DownloadAsync("https://files.enchor.us/a.sng", target, new DownloadOptions { MaxBytes = 10 }));
        Assert.Equal(DownloadErrorKind.TooLarge, ex.Kind);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task Known_content_length_checks_available_space_before_writing()
    {
        var dir = NewDir();
        var target = Path.Combine(dir, "a.sng");
        var handler = new SeqHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(new byte[10]),
        });
        var dl = new SafeDownloader(new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<DownloadException>(() => dl.DownloadAsync(
            "https://files.enchor.us/a.sng", target,
            new DownloadOptions { HasFreeSpace = _ => false }));

        Assert.Equal(DownloadErrorKind.InsufficientSpace, ex.Kind);
        Assert.False(File.Exists(target));
        Assert.Single(handler.Urls);
    }

    [Fact]
    public async Task Failed_hash_check_preserves_an_existing_destination()
    {
        var dir = NewDir();
        var target = Path.Combine(dir, "a.sng");
        File.WriteAllText(target, "keep this chart");
        var dl = new SafeDownloader(new HttpClient(new SeqHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes("unverified replacement")),
        })));

        await Assert.ThrowsAsync<DownloadException>(() => dl.DownloadAsync(
            "https://files.enchor.us/a.sng", target,
            new DownloadOptions { ExpectedSha256 = new string('0', 64) }));

        Assert.Equal("keep this chart", await File.ReadAllTextAsync(target));
        Assert.Single(Directory.EnumerateFiles(dir));
    }

    [Fact]
    public async Task Verified_download_atomically_replaces_an_existing_destination()
    {
        var dir = NewDir();
        var target = Path.Combine(dir, "a.sng");
        File.WriteAllText(target, "old chart");
        var data = Encoding.UTF8.GetBytes("verified replacement");
        var dl = new SafeDownloader(new HttpClient(new SeqHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(data),
        })));

        await dl.DownloadAsync("https://files.enchor.us/a.sng", target,
            new DownloadOptions { ExpectedSha256 = Sha256(data) });

        Assert.Equal("verified replacement", await File.ReadAllTextAsync(target));
        Assert.Single(Directory.EnumerateFiles(dir));
    }

    [Fact]
    public async Task Size_limit_while_streaming_stops_and_cleans()
    {
        var dir = NewDir();
        var target = Path.Combine(dir, "a.sng");
        var content = new StreamContent(new MemoryStream(new byte[5000])); // unknown length
        var dl = new SafeDownloader(new HttpClient(new SeqHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = content })));
        var ex = await Assert.ThrowsAsync<DownloadException>(() => dl.DownloadAsync("https://files.enchor.us/a.sng", target, new DownloadOptions { MaxBytes = 100 }));
        Assert.Equal(DownloadErrorKind.TooLarge, ex.Kind);
        Assert.Empty(Directory.EnumerateFileSystemEntries(dir));
    }

    [Fact]
    public async Task Http_404_is_reported_as_removed_chart()
    {
        var dl = new SafeDownloader(new HttpClient(new SeqHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound))));
        var ex = await Assert.ThrowsAsync<DownloadException>(() => dl.DownloadAsync("https://files.enchor.us/a.sng", Path.Combine(NewDir(), "a.sng"), new DownloadOptions()));
        Assert.Equal(DownloadErrorKind.HttpError, ex.Kind);
        Assert.Contains("removed", ex.Message);
    }

    [Fact]
    public async Task Https_redirect_is_followed()
    {
        var data = Encoding.UTF8.GetBytes("x");
        var handler = new SeqHandler(req => req.RequestUri!.Host == "files.enchor.us"
            ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://cdn.example.net/a.sng") } }
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
        var target = Path.Combine(NewDir(), "a.sng");
        var dl = new SafeDownloader(new HttpClient(handler));
        var res = await dl.DownloadAsync("https://files.enchor.us/a.sng", target, new DownloadOptions());
        Assert.Equal(2, handler.Urls.Count);
        Assert.Equal("https://cdn.example.net/a.sng", handler.Urls[1]);
        Assert.True(File.Exists(target));
    }

    [Fact]
    public async Task Redirect_to_http_is_refused()
    {
        var handler = new SeqHandler(_ => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("http://evil.example/a.sng") } });
        var dl = new SafeDownloader(new HttpClient(handler));
        var ex = await Assert.ThrowsAsync<DownloadException>(() => dl.DownloadAsync("https://files.enchor.us/a.sng", Path.Combine(NewDir(), "a.sng"), new DownloadOptions()));
        Assert.Equal(DownloadErrorKind.RedirectNotHttps, ex.Kind);
        Assert.Single(handler.Urls);
    }

    [Fact]
    public async Task Cancellation_leaves_no_partial_file()
    {
        var dir = NewDir();
        var target = Path.Combine(dir, "a.sng");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var dl = new SafeDownloader(new HttpClient(new SeqHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[10]) })));
        var ex = await Assert.ThrowsAsync<DownloadException>(() => dl.DownloadAsync("https://files.enchor.us/a.sng", target, new DownloadOptions(), null, cts.Token));
        Assert.Equal(DownloadErrorKind.Cancelled, ex.Kind);
        Assert.False(File.Exists(target));
        Assert.Empty(Directory.EnumerateFileSystemEntries(dir));
    }

    [Fact]
    public async Task Cancellation_during_streaming_removes_the_partial_file()
    {
        var dir = NewDir();
        var target = Path.Combine(dir, "a.sng");
        using var cts = new CancellationTokenSource();
        var data = new byte[200_000];
        var dl = new SafeDownloader(new HttpClient(new SeqHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(data),
        })));
        var progress = new InlineProgress<long>(_ => cts.Cancel());

        var ex = await Assert.ThrowsAsync<DownloadException>(() => dl.DownloadAsync(
            "https://files.enchor.us/a.sng", target, new DownloadOptions(), progress, cts.Token));

        Assert.Equal(DownloadErrorKind.Cancelled, ex.Kind);
        Assert.False(File.Exists(target));
        Assert.Empty(Directory.EnumerateFileSystemEntries(dir));
    }

    [Fact]
    public async Task Network_failure_is_reported_without_leaving_a_partial_file()
    {
        var dir = NewDir();
        var target = Path.Combine(dir, "a.sng");
        var dl = new SafeDownloader(new HttpClient(new SeqHandler(_ => throw new HttpRequestException("offline"))));

        var ex = await Assert.ThrowsAsync<DownloadException>(() => dl.DownloadAsync(
            "https://files.enchor.us/a.sng", target, new DownloadOptions()));

        Assert.Equal(DownloadErrorKind.Network, ex.Kind);
        Assert.False(File.Exists(target));
        Assert.Empty(Directory.EnumerateFileSystemEntries(dir));
    }
}

public class SngTests
{
    [Fact]
    public void Reads_metadata_from_synthetic_sng()
    {
        var bytes = SngBuilder.Build(new Dictionary<string, string>
        {
            ["name"] = "Test Song", ["artist"] = "Example Artist", ["charter"] = "Example Charter", ["song_length"] = "200000",
        });
        using var ms = new MemoryStream(bytes);
        var file = SngReader.Read(ms, "x.sng");
        Assert.Equal("Test Song", file.Name);
        Assert.Equal("Example Artist", file.Artist);
        Assert.Equal("Example Charter", file.Charter);
        Assert.Equal(200000, file.SongLengthMs);
        Assert.Equal(1u, file.Version);
    }

    [Fact]
    public void Rejects_missing_magic()
    {
        var bytes = SngBuilder.Build(new Dictionary<string, string> { ["name"] = "x" });
        bytes[0] = (byte)'X';
        using var ms = new MemoryStream(bytes);
        var ex = Assert.Throws<SngFormatException>(() => SngReader.Read(ms, "x.sng"));
        Assert.Contains("SNGPKG", ex.Message);
    }

    [Fact]
    public void Rejects_unsupported_version()
    {
        var bytes = SngBuilder.Build(new Dictionary<string, string> { ["name"] = "x" }, version: 2);
        using var ms = new MemoryStream(bytes);
        Assert.Throws<SngFormatException>(() => SngReader.Read(ms, "x.sng"));
    }

    [Fact]
    public void Rejects_missing_name()
    {
        var bytes = SngBuilder.Build(new Dictionary<string, string> { ["artist"] = "a" });
        using var ms = new MemoryStream(bytes);
        var ex = Assert.Throws<SngFormatException>(() => SngReader.Read(ms, "x.sng"));
        Assert.Contains("name", ex.Message);
    }

    [Fact]
    public void Rejects_truncated_file()
    {
        var bytes = SngBuilder.Build(new Dictionary<string, string> { ["name"] = "x" });
        using var ms = new MemoryStream(bytes[..20]);
        Assert.ThrowsAny<Exception>(() => SngReader.Read(ms, "x.sng"));
    }

    [Fact]
    public void Rejects_metadata_length_beyond_file()
    {
        var bytes = SngBuilder.Build(new Dictionary<string, string> { ["name"] = "x" });
        // Set metadata length (offset 26) to a value larger than the file.
        BitConverter.GetBytes((ulong)bytes.Length * 10).CopyTo(bytes, 26);
        using var ms = new MemoryStream(bytes);
        var ex = Assert.Throws<SngFormatException>(() => SngReader.Read(ms, "x.sng"));
        Assert.Contains("larger than the file", ex.Message);
    }

    [Fact]
    public void Rejects_invalid_file_index_length()
    {
        var bytes = SngBuilder.Build(new Dictionary<string, string> { ["name"] = "x" });
        var metadataLength = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(26, 8));
        int fileIndexLengthOffset = checked(34 + (int)metadataLength);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(fileIndexLengthOffset, 8), 7);

        var validation = SngReader.Validate(new MemoryStream(bytes));

        Assert.False(validation.IsValid);
        Assert.Contains("File index length", validation.Error);
    }

    [Fact]
    public void Rejects_file_data_length_mismatch()
    {
        var bytes = SngBuilder.Build(new Dictionary<string, string> { ["name"] = "x" });
        var metadataLength = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(26, 8));
        int fileDataLengthOffset = checked(34 + (int)metadataLength + 16);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(fileDataLengthOffset, 8), 1);

        var validation = SngReader.Validate(new MemoryStream(bytes));

        Assert.False(validation.IsValid);
        Assert.Contains("File data length", validation.Error);
    }

    /// <summary>
    /// Builds a synthetic .sng with one indexed file entry. The offset written is
    /// dataStart + delta, matching the real v1 layout where offsets are absolute file offsets.
    /// </summary>
    private static byte[] BuildWithIndexEntry(string entryName, long delta, ulong length, byte[] data)
    {
        var baseBytes = SngBuilder.Build(new Dictionary<string, string> { ["name"] = "Indexed Song" });
        ulong metaLength = BinaryPrimitives.ReadUInt64LittleEndian(baseBytes.AsSpan(26, 8));
        int prefixLength = checked(34 + (int)metaLength);
        var nameBytes = Encoding.ASCII.GetBytes(entryName);
        int indexLength = checked(8 + 1 + nameBytes.Length + 16);
        long dataStart = checked(prefixLength + 8 + indexLength + 8);

        using var ms = new MemoryStream();
        ms.Write(baseBytes, 0, prefixLength);
        Span<byte> tmp = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(tmp, (ulong)indexLength);
        ms.Write(tmp);
        BinaryPrimitives.WriteUInt64LittleEndian(tmp, 1);
        ms.Write(tmp);
        ms.WriteByte((byte)nameBytes.Length);
        ms.Write(nameBytes);
        BinaryPrimitives.WriteUInt64LittleEndian(tmp, length);
        ms.Write(tmp);
        BinaryPrimitives.WriteUInt64LittleEndian(tmp, (ulong)(dataStart + delta));
        ms.Write(tmp);
        BinaryPrimitives.WriteUInt64LittleEndian(tmp, (ulong)data.Length);
        ms.Write(tmp);
        ms.Write(data, 0, data.Length);
        return ms.ToArray();
    }

    [Fact]
    public void Accepts_absolute_index_offsets_like_real_sng_files()
    {
        // Real files.enchor.us charts store offsets from the start of the file: the first entry's
        // offset equals the first byte of the file data section.
        var data = Encoding.ASCII.GetBytes("DATA");
        var bytes = BuildWithIndexEntry("notes.chart", 0, (ulong)data.Length, data);

        var validation = SngReader.Validate(new MemoryStream(bytes));

        Assert.True(validation.IsValid, validation.Error);
    }

    [Fact]
    public void Rejects_index_entry_before_the_file_data_section()
    {
        var data = Encoding.ASCII.GetBytes("DATA");
        var bytes = BuildWithIndexEntry("notes.chart", -1, (ulong)data.Length, data);

        var validation = SngReader.Validate(new MemoryStream(bytes));

        Assert.False(validation.IsValid);
        Assert.Contains("outside the file data section", validation.Error);
    }

    [Fact]
    public void Rejects_index_entry_past_the_file_data_section()
    {
        var data = Encoding.ASCII.GetBytes("DATA");
        var bytes = BuildWithIndexEntry("notes.chart", 0, (ulong)data.Length + 1, data);

        var validation = SngReader.Validate(new MemoryStream(bytes));

        Assert.False(validation.IsValid);
        Assert.Contains("outside the file data section", validation.Error);
    }

    [Fact]
    public void Rejects_absurd_entry_count()
    {
        var bytes = SngBuilder.Build(new Dictionary<string, string> { ["name"] = "x" });
        // Metadata count is the first 8 bytes of the metadata block at offset 34.
        BitConverter.GetBytes((ulong)100000).CopyTo(bytes, 34);
        using var ms = new MemoryStream(bytes);
        Assert.Throws<SngFormatException>(() => SngReader.Read(ms, "x.sng"));
    }

    [Fact]
    public void Validate_file_returns_result()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bs-sng-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var good = Path.Combine(dir, "good.sng");
        SngBuilder.WriteFile(good, new Dictionary<string, string> { ["name"] = "Good" });
        Assert.True(SngReader.ValidateFile(good).IsValid);
        var bad = Path.Combine(dir, "bad.sng");
        File.WriteAllBytes(bad, new byte[] { 1, 2, 3 });
        var v = SngReader.ValidateFile(bad);
        Assert.False(v.IsValid);
        Assert.NotNull(v.Error);
    }
}

public class FileNamesTests
{
    [Theory]
    [InlineData("a/b\\c:d*e?f\"g<h>i|j", "a b c d e f g h i j")]
    [InlineData("  ..name..  ", "name")]
    [InlineData("CON", "_CON")]
    [InlineData("nul.txt", "_nul.txt")]
    [InlineData("", "chart")]
    [InlineData("Line\nBreak", "Line Break")]
    public void Sanitize_removes_unsafe_characters(string input, string expected)
    {
        Assert.Equal(expected, FileNames.Sanitize(input));
    }

    [Fact]
    public void Sanitize_caps_length()
    {
        var s = FileNames.Sanitize(new string('a', 400), maxLength: 150);
        Assert.Equal(150, s.Length);
    }

    [Fact]
    public void ForChart_uses_artist_and_title_with_collision_suffix()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Example Artist - Test Song.sng", "Example Artist - Test Song (2).sng" };
        var name = FileNames.ForChart("Example Artist", "Test Song", "md5", f => existing.Contains(f));
        Assert.Equal("Example Artist - Test Song (3).sng", name);
    }

    [Fact]
    public void ForChart_strips_path_traversal_from_title()
    {
        var name = FileNames.ForChart("..", "../evil", null, _ => false);
        Assert.DoesNotContain("..", name);
        Assert.DoesNotContain("/", name);
        Assert.DoesNotContain("\\", name);
        Assert.EndsWith(".sng", name);
    }

    [Fact]
    public void ForChart_falls_back_to_md5()
    {
        var name = FileNames.ForChart(null, null, "abc123", _ => false);
        Assert.Equal("abc123.sng", name);
    }
}
