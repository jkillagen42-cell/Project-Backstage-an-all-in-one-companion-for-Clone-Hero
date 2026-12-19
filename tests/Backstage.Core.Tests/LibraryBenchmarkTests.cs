using Backstage.Core;
using Xunit;

namespace Backstage.Core.Tests;

public class LibraryBenchmarkTests
{
    private sealed class SyncProgress<T> : IProgress<T>
    {
        private readonly List<T> _reports;
        private readonly Action<T>? _onReport;

        public SyncProgress(List<T> reports, Action<T>? onReport = null)
        {
            _reports = reports;
            _onReport = onReport;
        }

        public void Report(T value)
        {
            _reports.Add(value);
            _onReport?.Invoke(value);
        }
    }

    [Fact]
    public void Scanner_reports_progress_and_honours_cancellation()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bs-progress-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            SngBuilder.WriteFile(Path.Combine(dir, "one.sng"),
                new Dictionary<string, string> { ["name"] = "One", ["artist"] = "A" });
            var reports = new List<LibraryScanProgress>();
            var progress = new SyncProgress<LibraryScanProgress>(reports);
            Assert.Throws<OperationCanceledException>(() =>
                LibraryScanner.Scan(dir, new CancellationToken(canceled: true), progress));
            Assert.Empty(reports);

            var result = LibraryScanner.Scan(dir, CancellationToken.None, progress);
            Assert.Single(result.Songs);
            Assert.NotEmpty(reports);
            Assert.Contains(reports, r => r.SongsFound == 1);
            Assert.Contains(reports, r => r.CurrentPath.EndsWith("one.sng", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Scanner_cancels_in_the_middle_of_a_scan()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bs-cancel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            for (int i = 0; i < 8; i++)
            {
                SngBuilder.WriteFile(Path.Combine(dir, $"song-{i}.sng"),
                    new Dictionary<string, string> { ["name"] = $"Song {i}", ["artist"] = "A" });
            }
            using var cts = new CancellationTokenSource();
            var reports = new List<LibraryScanProgress>();
            var progress = new SyncProgress<LibraryScanProgress>(reports, _ => cts.Cancel());
            Assert.Throws<OperationCanceledException>(() => LibraryScanner.Scan(dir, cts.Token, progress));
            Assert.NotEmpty(reports);
            Assert.True(reports[0].SongsFound >= 1);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Benchmark_reports_synthetic_database_search_duplicate_and_startup_measurements()
    {
        Assert.Contains(100, SyntheticLibrary.BenchmarkSizes);
        Assert.Contains(50_000, SyntheticLibrary.BenchmarkSizes);

        var result = LibraryBenchmark.RunDatabase(100);

        Assert.Equal(100, result.Count);
        Assert.Equal(100, result.SongsFound);
        Assert.Equal(SyntheticLibrary.ExpectedDuplicates(100), result.DuplicatesFound);
        Assert.True(result.DatabaseWriteMs >= 0);
        Assert.True(result.DatabaseReadMs >= 0);
        Assert.True(result.SearchMs >= 0);
        Assert.True(result.DuplicateLookupMs >= 0);
        Assert.True(result.StartupMs >= 0);
        Assert.True(result.ApproxMemoryBytes >= 0);
        Assert.Contains("Synthetic", result.Note);
    }

    [Fact]
    public void Search_matches_text_across_fields_and_ignores_case()
    {
        var songs = SyntheticLibrary.Create(30);
        Assert.Equal(30, LibrarySearch.Search(songs, null).Count);
        Assert.Equal(30, LibrarySearch.Search(songs, "   ").Count);

        var byArtist = LibrarySearch.Search(songs, "synthetic artist 07");
        Assert.NotEmpty(byArtist);
        Assert.All(byArtist, s => Assert.Contains("Synthetic Artist 07", s.Artist));

        var single = LibrarySearch.Search(songs, "charter 03 song 000003");
        Assert.Single(single);
        Assert.Equal("Synthetic Song 000003", single[0].Name);
        Assert.Empty(LibrarySearch.Search(songs, "no-such-song-anywhere"));
    }

    [Fact]
    public void Scan_benchmark_measures_a_synthetic_sng_folder_without_downloads()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bs-scan-bench-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var result = LibraryBenchmark.RunScan(25, dir, CancellationToken.None, null);
            Assert.Equal(25, result.Count);
            Assert.Equal(25, result.SongsFound);
            Assert.Equal(0, result.ProblemFolders);
            Assert.True(result.ScanMs >= 0);
            Assert.Contains("Synthetic", result.Note);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
