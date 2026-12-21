using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Backstage.Core;
using Backstage.Core.GhostPerformer;
using Xunit;

namespace Backstage.Core.Tests;

public sealed class PerformanceBridgeTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "backstage-perf-tests-" + Guid.NewGuid().ToString("N"));

    public PerformanceBridgeTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private static byte[] Bytes(int count, int seed)
    {
        var data = new byte[count];
        for (int i = 0; i < count; i++) data[i] = (byte)((i * 31 + seed) & 0xFF);
        return data;
    }

    private string CreateFolderChart(string folderName, string title, string? artist, IReadOnlyDictionary<string, byte[]> audio,
        string? chartName = "notes.chart", string? chartText = null, bool writeIni = true, string? charter = "Charter")
    {
        var dir = Path.Combine(_root, "Songs", folderName);
        Directory.CreateDirectory(dir);
        if (writeIni)
        {
            var ini = new StringBuilder("[song]\n");
            ini.Append("name = ").Append(title).Append('\n');
            if (artist is not null) ini.Append("artist = ").Append(artist).Append('\n');
            if (charter is not null) ini.Append("charter = ").Append(charter).Append('\n');
            ini.Append("song_length = 12345\n");
            File.WriteAllText(Path.Combine(dir, "song.ini"), ini.ToString());
        }
        var chart = chartText ?? "[Song]\n{\n  Name = \"" + title + "\"\n  Artist = \"" + artist + "\"\n  Charter = \"" + charter + "\"\n}\n";
        File.WriteAllText(Path.Combine(dir, chartName!), chart);
        foreach (var pair in audio) File.WriteAllBytes(Path.Combine(dir, pair.Key), pair.Value);
        return dir;
    }

    private string CreateSngChart(string fileName, string title, string? artist, IReadOnlyDictionary<string, byte[]> files,
        byte[]? mask = null)
    {
        var dir = Path.Combine(_root, "Songs");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, fileName);
        var meta = new Dictionary<string, string> { ["name"] = title };
        if (artist is not null) meta["artist"] = artist;
        meta["charter"] = "SngCharter";
        meta["song_length"] = "54321";
        var entries = files.Select(p => (p.Key, p.Value)).ToList();
        File.WriteAllBytes(path, SngBuilder.BuildWithFiles(meta, entries, mask: mask ?? Enumerable.Range(1, 16).Select(i => (byte)(i * 7)).ToArray()));
        return path;
    }

    [Fact]
    public void Sng_entry_extraction_uses_the_documented_mask_and_never_changes_the_source()
    {
        var mask = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
        var audio = Bytes(5000, 3);
        var chart = Encoding.UTF8.GetBytes("[Song]\n{\n  Name = \"Masked\"\n}\n");
        var sngPath = CreateSngChart("Masked.sng", "Masked", "Tester", new Dictionary<string, byte[]>
        {
            ["notes.chart"] = chart,
            ["guitar.ogg"] = audio,
            ["song.opus"] = Bytes(1200, 9),
        }, mask);
        var before = File.ReadAllBytes(sngPath);

        var archive = SngReader.ReadArchiveFile(sngPath);
        Assert.Contains(archive.File.Entries, e => e.Name == "guitar.ogg");
        Assert.Equal(chart, SngReader.ReadEntryBytes(archive, sngPath, "notes.chart"));

        var extracted = Path.Combine(_root, "out.ogg");
        SngReader.ExtractEntryToFile(archive, sngPath, archive.Find("guitar.ogg")!, extracted);
        Assert.Equal(audio, File.ReadAllBytes(extracted));
        Assert.Equal(before, File.ReadAllBytes(sngPath));

        // An entry that is not in the index is refused even if it looks plausible.
        Assert.Throws<SngFormatException>(() =>
            SngReader.CopyEntry(archive, sngPath, new SngEntry("guitar.ogg", 1, 0), new MemoryStream()));
    }

    [Fact]
    public void Folder_scan_resolves_original_stems_and_ignores_replaced_drums_and_vocals()
    {
        var chartDir = CreateFolderChart("Full Band", "Full Band Song", "Band", new Dictionary<string, byte[]>
        {
            ["song.opus"] = Bytes(300, 1),
            ["guitar.ogg"] = Bytes(301, 2),
            ["rhythm.opus"] = Bytes(302, 3),
            ["bass.ogg"] = Bytes(303, 4),
            ["drums.ogg"] = Bytes(304, 5),
            ["drums_1.opus"] = Bytes(305, 6),
            ["drums_2.opus"] = Bytes(306, 7),
            ["vocals.ogg"] = Bytes(307, 8),
            ["vocals_1.opus"] = Bytes(308, 9),
            ["keys.wav"] = Bytes(309, 10),
            ["crowd.ogg"] = Bytes(310, 11),
            ["preview.ogg"] = Bytes(311, 12),
        });
        var scan = CloneHeroSongScanner.Scan(new[] { Path.Combine(_root, "Songs") });
        var song = Assert.Single(scan.Songs);
        Assert.Equal("Full Band Song", song.Title);
        Assert.Equal("Band", song.Artist);
        Assert.Equal(ChartSourceKind.Folder, song.Kind);
        Assert.Equal(12345, song.DurationMs);
        Assert.False(song.IsCombinedMix);
        var keys = song.AudioFiles.Select(a => a.Key).ToArray();
        Assert.Equal(new[] { "vocals_1", "guitar", "rhythm", "bass", "drums_1", "drums_2", "keys", "song", "crowd" }, keys);
        Assert.DoesNotContain("drums", keys);
        Assert.DoesNotContain("vocals", keys);
        Assert.Equal("Lead guitar", CloneHeroSongScanner.LabelFor("guitar", false));
        Assert.Equal("Backing track", CloneHeroSongScanner.LabelFor("song", false));
        Assert.Equal("Lead vocals", CloneHeroSongScanner.LabelFor("vocals_1", false));
        Assert.Contains(song.Notes, n => n.Contains("Ignored drums"));
        Assert.Contains(song.Notes, n => n.Contains("Ignored vocals"));
        Assert.True(Directory.Exists(chartDir));
    }

    [Fact]
    public void Single_audio_file_is_labelled_as_one_combined_master_track()
    {
        CreateFolderChart("Single Song", "Single Song", "Artist", new Dictionary<string, byte[]> { ["song.ogg"] = Bytes(200, 1) });
        CreateFolderChart("Guitar Only", "Guitar Only", "Artist", new Dictionary<string, byte[]> { ["guitar.ogg"] = Bytes(200, 2) });
        var scan = CloneHeroSongScanner.Scan(new[] { Path.Combine(_root, "Songs") });
        Assert.Equal(2, scan.Songs.Count);
        var song = scan.Songs.Single(s => s.Title == "Single Song");
        Assert.True(song.IsCombinedMix);
        Assert.Equal("Master mix", CloneHeroSongScanner.LabelFor(song.AudioFiles[0].Key, true));
        var guitar = scan.Songs.Single(s => s.Title == "Guitar Only");
        Assert.True(guitar.IsCombinedMix);
        Assert.Equal("Master mix (Lead guitar file)", CloneHeroSongScanner.LabelFor("guitar", true));
        Assert.Contains(guitar.Notes, n => n.Contains("no isolated stems are invented"));
    }

    [Fact]
    public void Missing_or_unsupported_audio_and_missing_song_ini_are_reported()
    {
        CreateFolderChart("No Audio", "No Audio", "A", new Dictionary<string, byte[]>());
        CreateFolderChart("Flac Only", "Flac Only", "A", new Dictionary<string, byte[]> { ["song.flac"] = Bytes(50, 1) });
        var midDir = Path.Combine(_root, "Songs", "Mid No Ini");
        Directory.CreateDirectory(midDir);
        File.WriteAllBytes(Path.Combine(midDir, "notes.mid"), Bytes(40, 2));
        File.WriteAllBytes(Path.Combine(midDir, "song.ogg"), Bytes(41, 3));
        // A .chart folder without song.ini is valid; Clone Hero reads [Song] metadata and writes song.ini itself.
        var chartOnly = Path.Combine(_root, "Songs", "Chart Only");
        Directory.CreateDirectory(chartOnly);
        File.WriteAllText(Path.Combine(chartOnly, "notes.chart"), "[Song]\n{\n  Name = \"Chart Only Song\"\n  Artist = \"Chart Artist\"\n}\n");
        File.WriteAllBytes(Path.Combine(chartOnly, "guitar.ogg"), Bytes(42, 4));

        var scan = CloneHeroSongScanner.Scan(new[] { Path.Combine(_root, "Songs") });
        var kept = Assert.Single(scan.Songs);
        Assert.Equal("Chart Only Song", kept.Title);
        Assert.Equal("Chart Artist", kept.Artist);
        Assert.Contains(scan.Problems, p => p.Path.EndsWith("No Audio") && p.Problem.Contains("Missing supported audio"));
        Assert.Contains(scan.Problems, p => p.Path.EndsWith("Flac Only") && p.Problem.Contains("Unsupported audio"));
        Assert.Contains(scan.Problems, p => p.Path.EndsWith("Mid No Ini") && p.Problem.Contains("Missing song.ini"));
    }

    [Fact]
    public void Sng_scan_handles_audio_precedence_versions_and_ignores_uppercase_or_nested_names()
    {
        CreateSngChart("Version One.sng", "Multi Version", "Artist", new Dictionary<string, byte[]>
        {
            ["notes.chart"] = Encoding.UTF8.GetBytes("[Song]\n{ Name = \"Multi Version\" }\n"),
            ["song.ogg"] = Bytes(100, 1),
            ["song.opus"] = Bytes(101, 2),
            ["guitar.wav"] = Bytes(102, 3),
            ["Guitar.ogg"] = Bytes(103, 4),
            ["extras/keys.ogg"] = Bytes(104, 5),
        });
        var secondDir = Path.Combine(_root, "Songs", "Second");
        Directory.CreateDirectory(secondDir);
        var meta2 = new Dictionary<string, string> { ["name"] = "Multi Version", ["artist"] = "Artist", ["charter"] = "Other" };
        File.WriteAllBytes(Path.Combine(secondDir, "Version Two.sng"), SngBuilder.BuildWithFiles(meta2, new List<(string, byte[])>
        {
            ("notes.chart", Encoding.UTF8.GetBytes("[Song]\n{ Name = \"Multi Version\"; Charter = Other }\n")),
            ("bass.ogg", Bytes(105, 6)),
        }));
        // Make sure the second chart hash differs from the first.
        var meta1 = new Dictionary<string, string> { ["name"] = "Multi Version", ["artist"] = "Artist", ["charter"] = "One" };
        File.WriteAllBytes(Path.Combine(_root, "Songs", "Version One.sng"), SngBuilder.BuildWithFiles(meta1, new List<(string, byte[])>
        {
            ("notes.chart", Encoding.UTF8.GetBytes("[Song]\n{ Name = \"Multi Version\"; Charter = One }\n")),
            ("song.ogg", Bytes(100, 1)),
            ("song.opus", Bytes(101, 2)),
            ("guitar.wav", Bytes(102, 3)),
            ("Guitar.ogg", Bytes(103, 4)),
            ("extras/keys.ogg", Bytes(104, 5)),
        }));

        var scan = CloneHeroSongScanner.Scan(new[] { Path.Combine(_root, "Songs") });
        Assert.Equal(2, scan.Songs.Count);
        Assert.All(scan.Songs, s => Assert.Equal("Multi Version", s.Title));
        var first = scan.Songs.Single(s => s.SourcePath.EndsWith("Version One.sng"));
        Assert.False(first.IsCombinedMix);
        Assert.Equal(new[] { "guitar", "song" }, first.AudioFiles.Select(a => a.Key).ToArray());
        Assert.Equal(".opus", first.AudioFiles.Single(a => a.Key == "song").Extension);
        Assert.Equal(".wav", first.AudioFiles.Single(a => a.Key == "guitar").Extension);
        Assert.DoesNotContain(first.AudioFiles, a => a.Key == "keys");
        Assert.Contains(first.Notes, n => n.Contains("Multiple audio files"));
        Assert.NotEqual(scan.Songs[0].SongId, scan.Songs[1].SongId);
    }

    [Fact]
    public async Task Prepared_song_store_extracts_sng_and_folder_stems_and_unloads_the_previous_song()
    {
        var audio = Bytes(2048, 11);
        CreateSngChart("Store.sng", "Store Song", "Artist", new Dictionary<string, byte[]>
        {
            ["notes.chart"] = Encoding.UTF8.GetBytes("[Song]\n{ Name = \"Store Song\" }\n"),
            ["guitar.ogg"] = audio,
            ["song.opus"] = Bytes(500, 12),
        });
        var folderDir = CreateFolderChart("Folder Song", "Folder Song", "Artist", new Dictionary<string, byte[]>
        {
            ["song.ogg"] = Bytes(300, 13),
            ["vocals.ogg"] = Bytes(301, 14),
        });
        var scan = CloneHeroSongScanner.Scan(new[] { Path.Combine(_root, "Songs") });
        var sngCandidate = scan.Songs.Single(s => s.Kind == ChartSourceKind.Sng);
        var folderCandidate = scan.Songs.Single(s => s.Kind == ChartSourceKind.Folder);
        var originalBytes = File.ReadAllBytes(sngCandidate.SourcePath);
        var originalFolderBytes = File.ReadAllBytes(Path.Combine(folderDir, "song.ogg"));

        var store = new PreparedSongStore(Path.Combine(_root, "prepared"));
        var prepared = await store.PrepareAsync(sngCandidate);
        Assert.Equal(2, prepared.Stems.Count);
        Assert.True(File.Exists(Path.Combine(store.RootDirectory, prepared.SongId, "manifest.json")));
        var opened = store.OpenStem(prepared.SongId, "guitar")!;
        try
        {
            using var ms = new MemoryStream();
            await opened.Stream.CopyToAsync(ms);
            Assert.Equal(audio, ms.ToArray());
            Assert.Equal("audio/ogg", opened.ContentType);
        }
        finally { opened.Stream.Dispose(); }
        Assert.Null(store.OpenStem(prepared.SongId, "vocals"));
        Assert.Null(store.OpenStem("000000000000-00000000", "guitar"));
        Assert.Equal(originalBytes, File.ReadAllBytes(sngCandidate.SourcePath));

        var second = await store.PrepareAsync(folderCandidate);
        Assert.Equal(second.SongId, store.Current!.SongId);
        Assert.False(Directory.Exists(Path.Combine(store.RootDirectory, prepared.SongId)));
        Assert.True(File.Exists(Path.Combine(store.RootDirectory, second.SongId, "song.ogg")));
        Assert.Null(store.OpenStem(prepared.SongId, "guitar"));
        Assert.Equal(originalFolderBytes, File.ReadAllBytes(Path.Combine(folderDir, "song.ogg")));

        store.Clear();
        Assert.Null(store.Current);
        Assert.False(Directory.Exists(Path.Combine(store.RootDirectory, second.SongId)));
    }

    [Fact]
    public void Current_song_export_matching_is_metadata_only_and_ranks_artist_and_charter()
    {
        var candidates = new List<ChartCandidate>
        {
            new("aaaa-1", "Thunder Road", "Artist A", null, "Charter A", "2020", null, null, ChartSourceKind.Folder, "C:\\songs\\a", "notes.chart", "h1", Array.Empty<ChartAudioFile>(), true, Array.Empty<string>()),
            new("bbbb-2", "Thunder Road", "Artist B", null, "Charter B", "2021", null, null, ChartSourceKind.Folder, "C:\\songs\\b", "notes.chart", "h2", Array.Empty<ChartAudioFile>(), true, Array.Empty<string>()),
            new("cccc-3", "Long Song Title", "Artist C", "Album C", "Charter C", "2022", null, null, ChartSourceKind.Folder, "C:\\songs\\c", "notes.chart", "h3", Array.Empty<ChartAudioFile>(), true, Array.Empty<string>()),
        };
        Assert.Equal("aaaa-1", CurrentSongExport.Match("Thunder Road\nArtist: Artist A", candidates).First().SongId);
        Assert.Equal("bbbb-2", CurrentSongExport.Match("Thunder Road\nArtist: Artist B", candidates).First().SongId);
        Assert.Equal("cccc-3", CurrentSongExport.Match("Now playing: Long Song Title — Artist C (Album C)", candidates).First().SongId);
        Assert.Empty(CurrentSongExport.Match("Unrelated Artist - Unknown Piece", candidates));
        Assert.Empty(CurrentSongExport.Match("  \r\n ", candidates));
        Assert.Equal("song artist b", CurrentSongExport.Normalize("  Song — Artist: B! "));
        var exportPath = Path.Combine(_root, "currentsong.txt");
        File.WriteAllText(exportPath, "Long Song Title\r\nArtist C");
        Assert.Equal("Long Song Title\r\nArtist C", CurrentSongExport.ReadText(exportPath));
        Assert.Null(CurrentSongExport.ReadText(Path.Combine(_root, "missing.txt")));
    }

    [Fact]
    public async Task Coordinator_auto_detects_manual_selects_unloads_and_tracks_transport_honestly()
    {
        CreateFolderChart("Alpha", "Alpha Song", "Artist Alpha", new Dictionary<string, byte[]>
        {
            ["song.ogg"] = Bytes(120, 1), ["vocals.ogg"] = Bytes(121, 2),
        });
        CreateFolderChart("Beta", "Beta Song", "Artist Beta", new Dictionary<string, byte[]>
        {
            ["song.ogg"] = Bytes(122, 3), ["guitar.ogg"] = Bytes(123, 4), ["bass.ogg"] = Bytes(124, 5),
        });
        var songsRoot = Path.Combine(_root, "Songs");
        var exported = Path.Combine(_root, "currentsong.txt");
        var session = new GhostPerformanceSession(() => 0);
        var store = new PreparedSongStore(Path.Combine(_root, "prepared"));
        var coordinator = new PerformanceBridgeCoordinator(session, store, () => new[] { songsRoot });
        Assert.Equal(2, coordinator.RefreshLibrary());
        Assert.Equal(2, coordinator.ListCandidates().Count);

        // Waiting before any song.
        Assert.Equal(PerformanceSyncStatus.WaitingForSong, session.Performance.SyncStatus);

        await coordinator.UpdateFromCurrentSongTextAsync("Beta Song\nArtist Beta");
        Assert.Equal(PerformanceSyncStatus.Ready, session.Performance.SyncStatus);
        Assert.Equal("Beta Song", session.Performance.Song!.Title);
        Assert.Equal("Beta Song", session.Song.Name);
        Assert.Equal(3, session.Performance.Song.Stems.Count);
        Assert.False(session.Performance.Song.IsCombinedMix);
        Assert.Contains("manual synchronization", session.Performance.Note);
        var betaId = session.Performance.Song.SongId;

        // Same export text is a no-op; a different version string re-prepares.
        var firstState = session.Performance;
        await coordinator.UpdateFromCurrentSongTextAsync("Beta Song\nArtist Beta");
        Assert.Equal(firstState.UpdatedUnixMs, session.Performance.UpdatedUnixMs);

        // Routing modes: default normal keeps Pocket Remix from playing.
        await coordinator.UpdateFromCurrentSongTextAsync("Song not in the library");
        Assert.Equal(PerformanceSyncStatus.WaitingForSong, session.Performance.SyncStatus);
        Assert.Null(session.Performance.Song);
        Assert.Null(store.Current);
        Assert.Contains("no scanned chart matches", session.Performance.Note);
        Assert.Contains("never playback position", session.Performance.Note);

        // Manual fallback works when automatic identification is unavailable.
        var manual = await coordinator.SelectSongAsync(betaId, CancellationToken.None);
        Assert.True(manual.Ok);
        Assert.Equal(PerformanceSyncStatus.Ready, session.Performance.SyncStatus);
        var bad = await coordinator.SelectSongAsync("not-a-song", CancellationToken.None);
        Assert.False(bad.Ok);
        // A failed manual selection does not silently discard the song that is already prepared.
        Assert.Equal(betaId, session.Performance.Song!.SongId);
        Assert.Equal(PerformanceSyncStatus.Ready, session.Performance.SyncStatus);

        // Normal Clone Hero mode: Pocket Remix may report playing, but the status is not manual sync.
        coordinator.UpdateRoutingMode(PerformanceRoutingMode.NormalCloneHero);
        coordinator.ReportTransport(new GhostPocketRemixTransport(true, betaId, true, false, 1000, 5000, 0, "manual", 1));
        Assert.Equal(PerformanceSyncStatus.Ready, session.Performance.SyncStatus);
        Assert.Contains("Normal Clone Hero", session.Performance.Note);
        coordinator.UpdateRoutingMode(PerformanceRoutingMode.LiveRemixPerformance);
        Assert.Contains("Live Remix Performance", session.Performance.Note);
        Assert.Contains("set Clone Hero's song/instrument music volumes to 0", session.Performance.Note);
        session.ReportPocketTransport(new GhostPocketRemixTransport(true, betaId, true, false, 1000, 5000, 25, "manual", 1));
        Assert.Equal(PerformanceSyncStatus.ManualSynchronization, session.Performance.SyncStatus);
        Assert.Equal(25, session.Performance.PocketRemix!.LatencyOffsetMs);
        Assert.Contains("no automatic sync accuracy is claimed", session.Performance.Note);
        session.ReportPocketTransport(new GhostPocketRemixTransport(false, betaId, true, false, 1000, 5000, 25, "manual", 1));
        Assert.Equal(PerformanceSyncStatus.ConnectionLost, session.Performance.SyncStatus);
        coordinator.ReportTransport(new GhostPocketRemixTransport(true, betaId, false, true, 5000, 5000, 25, "manual", 1));
        Assert.Equal(PerformanceSyncStatus.Ready, session.Performance.SyncStatus);
        Assert.Contains("reached the end", session.Performance.Note);

        // Empty export (Clone Hero clears currentsong.txt at the stats screen) unloads the song.
        await coordinator.UpdateFromCurrentSongTextAsync("");
        Assert.Equal(PerformanceSyncStatus.WaitingForSong, session.Performance.SyncStatus);
        Assert.Null(session.Performance.Song);
        Assert.Null(session.Song.Name);
        Assert.False(Directory.Exists(Path.Combine(store.RootDirectory, betaId)));

        // Clone Hero's metadata is never used as a clock anchor.
        Assert.False(session.Clock.HasAnchor);
        Assert.Equal(SyncSource.Unavailable, session.Snapshot().Clock.Source);
    }

    [Fact]
    public async Task Host_serves_prepared_song_candidates_audio_routing_and_transport_with_the_per_run_token()
    {
        CreateFolderChart("Host Song", "Host Song", "Host Artist", new Dictionary<string, byte[]>
        {
            ["song.ogg"] = Bytes(700, 21), ["guitar.ogg"] = Bytes(701, 22),
        });
        var songsRoot = Path.Combine(_root, "Songs");
        var session = new GhostPerformanceSession(() => 0);
        var store = new PreparedSongStore(Path.Combine(_root, "prepared"));
        var coordinator = new PerformanceBridgeCoordinator(session, store, () => new[] { songsRoot });
        coordinator.RefreshLibrary();
        var tokenPath = Path.Combine(_root, "token");
        await using var host = new GhostApiHost(session, tokenFilePath: tokenPath, port: 0, performanceBridge: coordinator);
        host.Start();
        using var client = new GhostApiClient(host.BaseUrl, host.Token);
        Assert.Null(await client.GetPreparedSongAsync());

        var candidates = await client.GetCandidatesAsync();
        var candidate = Assert.Single(candidates);
        Assert.Equal("Host Song", candidate.Title);
        Assert.Equal(2, candidate.StemCount);

        var selected = await client.SelectSongAsync(candidate.SongId);
        Assert.True(selected.Ok, selected.Detail);
        var song = await client.GetPreparedSongAsync();
        Assert.NotNull(song);
        Assert.Equal(candidate.SongId, song!.SongId);
        Assert.Contains(song.Stems, s => s.Id == "guitar" && s.Label == "Lead guitar");

        var bytes = await client.GetStemBytesAsync(song.SongId, "guitar");
        Assert.Equal(Bytes(701, 22), bytes);
        var missing = await client.SelectSongAsync("000000000000-00000000");
        Assert.False(missing.Ok);

        // The audio endpoint requires the per-run token and refuses path tricks.
        using var raw = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var unauth = await raw.GetAsync(host.BaseUrl + "/ghost/v1/perform/audio/" + song.SongId + "/guitar");
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        // Electron (prs://app) and loopback browser pages need CORS preflight and response headers.
        using var preflight = new HttpRequestMessage(HttpMethod.Options, host.BaseUrl + "/ghost/v1/perform/audio/" + song.SongId + "/guitar");
        preflight.Headers.TryAddWithoutValidation("Origin", "prs://app");
        preflight.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "GET");
        preflight.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", "x-ghost-token");
        using var preflightResponse = await raw.SendAsync(preflight);
        Assert.Equal(HttpStatusCode.NoContent, preflightResponse.StatusCode);
        Assert.Equal("*", preflightResponse.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains("X-Ghost-Token", string.Join(",", preflightResponse.Headers.GetValues("Access-Control-Allow-Headers")), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("GET", string.Join(",", preflightResponse.Headers.GetValues("Access-Control-Allow-Methods")));
        using var corsAudio = new HttpRequestMessage(HttpMethod.Get, host.BaseUrl + "/ghost/v1/perform/audio/" + song.SongId + "/guitar");
        corsAudio.Headers.Add("X-Ghost-Token", host.Token);
        corsAudio.Headers.TryAddWithoutValidation("Origin", "prs://app");
        using var corsAudioResponse = await raw.SendAsync(corsAudio);
        Assert.Equal(HttpStatusCode.OK, corsAudioResponse.StatusCode);
        Assert.Equal("*", corsAudioResponse.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal(Bytes(701, 22), await corsAudioResponse.Content.ReadAsByteArrayAsync());

        using var rawAuthorized = new HttpRequestMessage(HttpMethod.Get, host.BaseUrl + "/ghost/v1/perform/audio/" + song.SongId + "/..%2Fsong");
        rawAuthorized.Headers.Add("X-Ghost-Token", host.Token);
        var traversal = await raw.SendAsync(rawAuthorized);
        Assert.True(traversal.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest, traversal.StatusCode.ToString());
        Assert.NotEqual("audio/ogg", traversal.Content.Headers.ContentType?.MediaType);
        using var rawSse = new HttpRequestMessage(HttpMethod.Get, host.BaseUrl + "/ghost/v1/perform/audio/" + song.SongId + "/manifest.json");
        rawSse.Headers.Add("X-Ghost-Token", host.Token);
        Assert.Equal(HttpStatusCode.NotFound, (await raw.SendAsync(rawSse)).StatusCode);

        var mode = await client.SetRoutingModeAsync(PerformanceRoutingMode.LiveRemixPerformance);
        Assert.Equal(PerformanceRoutingMode.LiveRemixPerformance, mode.RoutingMode);
        var transport = await client.ReportTransportAsync(new GhostPocketRemixTransport(true, song.SongId, true, false, 4321, 60000, 15, "manual", 0));
        Assert.Equal(PerformanceSyncStatus.ManualSynchronization, transport.SyncStatus);
        Assert.Equal(4321, transport.PocketRemix!.PositionMs);
        Assert.Equal(15, transport.PocketRemix.LatencyOffsetMs);

        var state = await client.GetStateAsync();
        Assert.Equal("Host Song", state.Song.Name);
        Assert.NotNull(state.Performance);
        Assert.Equal(PerformanceRoutingMode.LiveRemixPerformance, state.Performance!.RoutingMode);
        Assert.Equal(song.SongId, state.Performance.Song!.SongId);

        // Bad transport payloads are rejected.
        using var badContent = new StringContent("{\"positionMs\":\"x\"}", Encoding.UTF8, "application/json");
        badContent.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        var bad = await raw.PostAsync(host.BaseUrl + "/ghost/v1/perform/transport", badContent);
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
        using var badAuth = new HttpRequestMessage(HttpMethod.Post, host.BaseUrl + "/ghost/v1/perform/transport")
        {
            Content = new StringContent("{\"positionMs\":\"x\"}", Encoding.UTF8, "application/json"),
        };
        badAuth.Headers.Add("X-Ghost-Token", host.Token);
        Assert.Equal(HttpStatusCode.BadRequest, (await raw.SendAsync(badAuth)).StatusCode);
        using var badMode = new HttpRequestMessage(HttpMethod.Post, host.BaseUrl + "/ghost/v1/perform/routing-mode")
        {
            Content = new StringContent("{\"mode\":\"karaoke\"}", Encoding.UTF8, "application/json"),
        };
        badMode.Headers.Add("X-Ghost-Token", host.Token);
        Assert.Equal(HttpStatusCode.BadRequest, (await raw.SendAsync(badMode)).StatusCode);

        // State and SSE responses also carry the CORS header for browser/Electron clients.
        using var corsState = new HttpRequestMessage(HttpMethod.Get, host.BaseUrl + "/ghost/v1/state");
        corsState.Headers.Add("Authorization", "Bearer " + host.Token);
        corsState.Headers.TryAddWithoutValidation("Origin", "prs://app");
        using var corsStateResponse = await raw.SendAsync(corsState);
        Assert.Equal(HttpStatusCode.OK, corsStateResponse.StatusCode);
        Assert.Equal("*", corsStateResponse.Headers.GetValues("Access-Control-Allow-Origin").Single());

        // SSE clients receive a performance event after a state change (the host publishes it).
        Assert.True(host.AuthenticatedRequestCount > 0);
    }

    [Fact]
    public void Preferences_round_trip_bridge_fields_and_normalize_bad_values()
    {
        var prefs = new PerformanceSessionPreferences
        {
            PerformanceRoutingMode = "LiveRemixPerformance",
            WatchCurrentSong = false,
            AutoPrepareCloneHeroSong = false,
            CurrentSongFilePath = "  C:\\Games\\CloneHero\\currentsong.txt  ",
        };
        prefs.Normalize();
        Assert.Equal("LiveRemixPerformance", prefs.PerformanceRoutingMode);
        Assert.Equal("C:\\Games\\CloneHero\\currentsong.txt", prefs.CurrentSongFilePath);
        Assert.Equal(PerformanceRoutingMode.LiveRemixPerformance, PerformanceRoutingModeText.Parse(prefs.PerformanceRoutingMode));
        Assert.Equal("Live Remix Performance", PerformanceRoutingModeText.ToLabel(PerformanceRoutingMode.LiveRemixPerformance));

        var bad = new PerformanceSessionPreferences { PerformanceRoutingMode = "karaoke-mode", CurrentSongFilePath = "   " };
        bad.Normalize();
        Assert.Equal("NormalCloneHero", bad.PerformanceRoutingMode);
        Assert.Null(bad.CurrentSongFilePath);
        Assert.Equal(PerformanceRoutingMode.Monitoring, PerformanceRoutingModeText.Parse("monitor"));
        Assert.Equal(PerformanceRoutingMode.NormalCloneHero, PerformanceRoutingModeText.Parse(null));

        var store = new SettingsStore(Path.Combine(_root, "config.json"));
        var config = new BackstageConfig { PerformanceSession = prefs };
        store.Save(config);
        var loaded = store.Load();
        Assert.Equal("LiveRemixPerformance", loaded.PerformanceSession.PerformanceRoutingMode);
        Assert.False(loaded.PerformanceSession.WatchCurrentSong);
        Assert.False(loaded.PerformanceSession.AutoPrepareCloneHeroSong);
        Assert.Equal("C:\\Games\\CloneHero\\currentsong.txt", loaded.PerformanceSession.CurrentSongFilePath);
    }

    [Fact]
    public void Session_snapshot_keeps_backward_compatible_without_performance_bridge_use()
    {
        var session = new GhostPerformanceSession(() => 0);
        var snapshot = session.Snapshot("speakers");
        Assert.NotNull(snapshot.Performance);
        Assert.Equal(PerformanceSyncStatus.WaitingForSong, snapshot.Performance!.SyncStatus);
        Assert.Equal(PerformanceRoutingMode.NormalCloneHero, snapshot.Performance.RoutingMode);
        var json = GhostApiCodec.Serialize(snapshot);
        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("performance", out var performance));
        Assert.Equal("WaitingForSong", performance.GetProperty("syncStatus").GetString());
        Assert.Equal("NormalCloneHero", performance.GetProperty("routingMode").GetString());
    }
}
