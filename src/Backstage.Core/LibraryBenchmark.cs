using System.Diagnostics;

namespace Backstage.Core;

public sealed record LibraryBenchmarkResult(
    int Count,
    double DatabaseWriteMs,
    double DatabaseReadMs,
    double SearchMs,
    double DuplicateLookupMs,
    double StartupMs,
    double ScanMs,
    long ApproxMemoryBytes,
    int SongsFound,
    int ProblemFolders,
    int DuplicatesFound,
    string Note);

/// <summary>Case-insensitive search over the local installed library. It never calls the network.</summary>
public static class LibrarySearch
{
    public static List<InstalledChart> Search(IEnumerable<InstalledChart> songs, string? text)
    {
        var terms = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var all = songs.ToList();
        if (terms.Length == 0) return all;

        var result = new List<InstalledChart>();
        foreach (var song in all)
        {
            bool matches = true;
            foreach (var term in terms)
            {
                if (!Matches(song, term))
                {
                    matches = false;
                    break;
                }
            }
            if (matches) result.Add(song);
        }
        return result;
    }

    private static bool Matches(InstalledChart song, string term) =>
        (song.Name?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
        || (song.Artist?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
        || (song.Album?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
        || (song.Charter?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
        || song.FileName.Contains(term, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Repeatable synthetic library data for benchmarks. It never downloads or includes real charts.</summary>
public static class SyntheticLibrary
{
    public static readonly int[] BenchmarkSizes = { 100, 1_000, 5_000, 10_000, 25_000, 50_000 };

    public static List<InstalledChart> Create(int count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        var songs = new List<InstalledChart>(count);
        var baseline = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        for (int i = 0; i < count; i++)
        {
            // Every 50th entry repeats the previous md5, so duplicate detection can be measured.
            var duplicateOfPrevious = i > 0 && i % 50 == 49;
            songs.Add(new InstalledChart
            {
                FileName = $"Synthetic Artist {i % 37:00} - Synthetic Song {i:000000}.sng",
                FullPath = "/synthetic/songs/" + $"Synthetic Artist {i % 37:00} - Synthetic Song {i:000000}.sng",
                Md5 = Md5For(duplicateOfPrevious ? i - 1 : i),
                Name = $"Synthetic Song {i:000000}",
                Artist = $"Synthetic Artist {i % 37:00}",
                Album = $"Synthetic Album {i % 23:00}",
                Genre = i % 2 == 0 ? "Rock" : "Pop",
                Year = (2000 + i % 26).ToString(),
                Charter = $"Synthetic Charter {i % 11:00}",
                SongLengthMs = 120_000 + (i % 120) * 1000,
                SizeBytes = 2_000_000 + i,
                Sha256 = Md5For(i) + Md5For(i),
                InstalledAt = baseline.AddSeconds(-i),
            });
        }
        return songs;
    }

    public static int ExpectedDuplicates(int count) => count / 50;

    /// <summary>Writes tiny metadata-only .sng files into a folder for scan benchmarks.</summary>
    public static int WriteSyntheticSongs(string songsFolder, int count, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(songsFolder);
        for (int i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SngBuilder.WriteFile(
                Path.Combine(songsFolder, $"Synthetic Artist {i % 37:00} - Synthetic Song {i:000000}.sng"),
                new Dictionary<string, string>
                {
                    ["name"] = $"Synthetic Song {i:000000}",
                    ["artist"] = $"Synthetic Artist {i % 37:00}",
                    ["charter"] = $"Synthetic Charter {i % 11:00}",
                });
        }
        return count;
    }

    private static string Md5For(int index) => index.ToString("x32");
}

/// <summary>
/// Synthetic-library benchmark. Sizes match the roadmap (100 to 50,000 songs). It measures scan,
/// search, database operations, duplicate lookup, startup time and approximate memory on synthetic
/// data only; no chart is downloaded and no real song folder is used.
/// </summary>
public static class LibraryBenchmark
{
    public const string ScopeNote =
        "Synthetic benchmark only. No chart was downloaded and no real song folder or real library was read.";

    public static LibraryBenchmarkResult RunDatabase(int count)
    {
        var songs = SyntheticLibrary.Create(count);
        var folder = Path.Combine(Path.GetTempPath(), "bs-bench-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var databasePath = Path.Combine(folder, "library.db");
        try
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var memoryBefore = GC.GetTotalMemory(forceFullCollection: true);

            double writeMs;
            double readMs;
            double searchMs;
            double duplicateMs;
            int songsFound;
            int duplicatesFound;

            using (var store = LibraryStore.Open(databasePath))
            {
                var watch = Stopwatch.StartNew();
                foreach (var song in songs) store.UpsertInstalled(song);
                watch.Stop();
                writeMs = watch.Elapsed.TotalMilliseconds;

                watch.Restart();
                var installed = store.GetInstalled();
                watch.Stop();
                readMs = watch.Elapsed.TotalMilliseconds;
                songsFound = installed.Count;

                watch.Restart();
                var search = LibrarySearch.Search(installed, "Synthetic Song");
                watch.Stop();
                searchMs = watch.Elapsed.TotalMilliseconds;
                if (search.Count != count) searchMs = -1;

                var duplicateMd5s = songs
                    .Where(s => !string.IsNullOrEmpty(s.Md5))
                    .GroupBy(s => s.Md5!)
                    .Where(g => g.Count() > 1)
                    .Select(g => g.Key)
                    .ToList();
                duplicatesFound = duplicateMd5s.Count;
                watch.Restart();
                foreach (var md5 in duplicateMd5s)
                {
                    if (store.FindByMd5(md5) is null) duplicatesFound = -1;
                }
                watch.Stop();
                duplicateMs = watch.Elapsed.TotalMilliseconds;
            }

            var startupWatch = Stopwatch.StartNew();
            int startupCount;
            using (var reopened = LibraryStore.Open(databasePath))
            {
                startupCount = reopened.GetInstalled().Count;
            }
            startupWatch.Stop();

            var memoryAfter = GC.GetTotalMemory(forceFullCollection: true);
            var memoryBytes = Math.Max(0, memoryAfter - memoryBefore);

            return new LibraryBenchmarkResult(
                count,
                writeMs,
                readMs,
                searchMs,
                duplicateMs,
                startupWatch.Elapsed.TotalMilliseconds,
                -1,
                memoryBytes,
                startupCount,
                0,
                duplicatesFound,
                ScopeNote + " Memory is an approximate GC delta.");
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch { }
        }
    }

    public static LibraryBenchmarkResult RunScan(int count, string scratchFolder,
        CancellationToken cancellationToken = default, IProgress<LibraryScanProgress>? progress = null)
    {
        var folder = Path.Combine(scratchFolder, "synthetic-library-" + count);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);

        SyntheticLibrary.WriteSyntheticSongs(folder, count, cancellationToken);

        var watch = Stopwatch.StartNew();
        var scan = LibraryScanner.Scan(folder, cancellationToken, progress);
        watch.Stop();

        return new LibraryBenchmarkResult(
            count,
            0,
            0,
            0,
            0,
            0,
            watch.Elapsed.TotalMilliseconds,
            0,
            scan.Songs.Count,
            scan.Problems.Count,
            0,
            "Scan " + ScopeNote);
    }
}
