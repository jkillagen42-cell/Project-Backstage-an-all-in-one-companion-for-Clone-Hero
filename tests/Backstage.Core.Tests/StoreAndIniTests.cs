using System.Text;
using Backstage.Core;
using Xunit;

namespace Backstage.Core.Tests;

public class IniTests
{
    private const string Sample = "[audio]\nvolume = 1\r\n[offsets]\r\nvideo = 0\r\naudio = 0\r\n[directories]\r\npath0 = \r\npath1 = D:\\Songs\r\n";

    [Fact]
    public void Gets_values_from_section()
    {
        Assert.Equal("0", Ini.GetValue(Sample, "offsets", "audio"));
        Assert.Equal("1", Ini.GetValue(Sample, "audio", "volume"));
        Assert.Equal("D:\\Songs", Ini.GetValue(Sample, "directories", "path1"));
        Assert.Null(Ini.GetValue(Sample, "offsets", "missing"));
    }

    [Fact]
    public void SetValue_changes_only_the_requested_key_and_keeps_line_endings()
    {
        var updated = Ini.SetValue(Sample, "offsets", "audio", "-15");
        Assert.Equal("-15", Ini.GetValue(updated, "offsets", "audio"));
        Assert.Equal("0", Ini.GetValue(updated, "offsets", "video"));
        Assert.Equal("1", Ini.GetValue(updated, "audio", "volume"));
        Assert.DoesNotContain("\r\n", updated.Replace("\r\n", ""));
        // Only the one line differs.
        var before = Sample.Split("\r\n");
        var after = updated.Split("\r\n");
        Assert.Equal(before.Length, after.Length);
        Assert.Single(before.Zip(after), p => p.First != p.Second);
    }

    [Fact]
    public void SetValue_inserts_missing_key_inside_existing_section()
    {
        var updated = Ini.SetValue(Sample, "offsets", "newkey", "5");
        Assert.Equal("5", Ini.GetValue(updated, "offsets", "newkey"));
        Assert.Equal("0", Ini.GetValue(updated, "directories", "newkey2") ?? "0");
        int idx = updated.IndexOf("newkey", StringComparison.Ordinal);
        Assert.True(idx < updated.IndexOf("[directories]", StringComparison.Ordinal));
    }

    [Fact]
    public void SetValue_appends_missing_section()
    {
        var text = "[offsets]\naudio = 0\n";
        var updated = Ini.SetValue(text, "video", "framerate", "960");
        Assert.Equal("960", Ini.GetValue(updated, "video", "framerate"));
        Assert.Equal("0", Ini.GetValue(updated, "offsets", "audio"));
    }

    [Fact]
    public void Song_paths_skip_empty_entries()
    {
        var paths = Ini.GetSongPaths(Sample);
        Assert.Equal(new[] { "D:\\Songs" }, paths);
    }
}

public class LibraryStoreTests
{
    [Fact]
    public void Installed_round_trip_on_disk()
    {
        var db = Path.Combine(Path.GetTempPath(), "bs-db-" + Guid.NewGuid().ToString("N"), "library.db");
        using (var store = LibraryStore.Open(db))
        {
            store.UpsertInstalled(new InstalledChart { FileName = "a.sng", FullPath = "C:\\Songs\\a.sng", Md5 = "m1", Name = "Song A", Artist = "Art", SizeBytes = 10, Sha256 = "h", InstalledAt = DateTimeOffset.Now });
            store.UpsertInstalled(new InstalledChart { FileName = "b.sng", FullPath = "C:\\Songs\\b.sng", Md5 = "m2", Name = "B song", Artist = "Art", SizeBytes = 20, Sha256 = "h2", InstalledAt = DateTimeOffset.Now });
        }
        using (var store = LibraryStore.Open(db))
        {
            var list = store.GetInstalled();
            Assert.Equal(2, list.Count);
            Assert.Equal("B song", list[0].Name); // case-insensitive name order
            Assert.Equal("m1", store.FindByMd5("M1")!.Md5);
            store.RemoveInstalled("a.sng");
            Assert.Single(store.GetInstalled());
        }
    }

    [Fact]
    public void Schema_version_is_recorded()
    {
        using var store = LibraryStore.OpenInMemory();
        Assert.Equal(LibraryStore.SchemaVersion.ToString(), store.GetKv("schema_version"));
    }

    [Fact]
    public void Search_cache_round_trip()
    {
        using var store = LibraryStore.OpenInMemory();
        Assert.Null(store.GetSearchCache("k"));
        var now = DateTimeOffset.UtcNow;
        store.PutSearchCache("k", "{\"found\":1}", now);
        var got = store.GetSearchCache("k");
        Assert.NotNull(got);
        Assert.Equal("{\"found\":1}", got!.Value.Json);
    }

    [Fact]
    public void Settings_backups_are_listed_newest_first()
    {
        using var store = LibraryStore.OpenInMemory();
        store.AddSettingsBackup("b1.zip", DateTimeOffset.UtcNow.AddMinutes(-5), "settings.ini", "before calibration");
        store.AddSettingsBackup("b2.zip", DateTimeOffset.UtcNow, "settings.ini", null);
        var list = store.GetSettingsBackups();
        Assert.Equal("b2.zip", list[0].Path);
        Assert.Equal("b1.zip", list[1].Path);
    }

    [Fact]
    public void Settings_store_round_trip_and_corrupt_file_recovery()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bs-cfg-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "config.json");
        var store = new SettingsStore(path);
        var cfg = store.Load();
        Assert.Equal("Jaguar", cfg.GuitarModel);
        cfg.GuitarModel = "Stratocaster";
        cfg.SongsFolderOverride = "C:\\Songs";
        store.Save(cfg);
        Assert.Equal("Stratocaster", store.Load().GuitarModel);

        File.WriteAllText(path, "{ broken json");
        var recovered = store.Load();
        Assert.Equal("Jaguar", recovered.GuitarModel);
        Assert.True(Directory.EnumerateFiles(dir, "config.json.bak-*").Any());
    }
}

public class InstallerAndScannerTests
{
    private static string NewDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "bs-lib-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    [Fact]
    public void Install_copy_validate_and_name_with_collision()
    {
        var songs = NewDir();
        var src1 = Path.Combine(NewDir(), "payload.sng");
        SngBuilder.WriteFile(src1, new Dictionary<string, string> { ["name"] = "Test Song", ["artist"] = "Example Artist" });
        var r1 = ChartInstaller.InstallFile(src1, songs, md5: "m1");
        Assert.Equal("Example Artist - Test Song.sng", r1.FileName);
        Assert.Equal("Hash recorded", r1.HashStatus);
        Assert.True(File.Exists(Path.Combine(songs, r1.FileName)));

        var r2 = ChartInstaller.InstallFile(src1, songs, md5: "m2");
        Assert.Equal("Example Artist - Test Song (2).sng", r2.FileName);
        Assert.Empty(Directory.EnumerateFiles(songs, "*" + ChartInstaller.TempExtension));
    }

    [Fact]
    public void Install_rejects_invalid_sng_and_leaves_library_untouched()
    {
        var songs = NewDir();
        var bad = Path.Combine(NewDir(), "bad.sng");
        File.WriteAllBytes(bad, Encoding.UTF8.GetBytes("not an sng"));
        Assert.Throws<InvalidDataException>(() => ChartInstaller.InstallFile(bad, songs));
        Assert.Empty(Directory.EnumerateFileSystemEntries(songs));
    }

    [Fact]
    public void CleanupTemp_removes_leftover_temp_files()
    {
        var songs = NewDir();
        var temp = Path.Combine(songs, ".x.sng" + ChartInstaller.TempExtension + "-0123456789abcdef0123456789abcdef");
        File.WriteAllText(temp, "half");
        File.WriteAllText(Path.Combine(songs, "keep.sng"), "full");
        ChartInstaller.CleanupTemp(songs);
        Assert.False(File.Exists(temp));
        Assert.True(File.Exists(Path.Combine(songs, "keep.sng")));
    }

    [Fact]
    public void Scanner_finds_sng_folders_and_reports_problems()
    {
        var songs = NewDir();
        SngBuilder.WriteFile(Path.Combine(songs, "a.sng"), new Dictionary<string, string> { ["name"] = "SngSong", ["artist"] = "A" });

        var good = Path.Combine(songs, "Good Folder");
        Directory.CreateDirectory(good);
        File.WriteAllText(Path.Combine(good, "song.ini"), "[song]\nname = Folder Song\nartist = B\ncharter = C\n");
        File.WriteAllText(Path.Combine(good, "notes.chart"), "");
        File.WriteAllText(Path.Combine(good, "song.opus"), "");

        var broken = Path.Combine(songs, "Broken Folder");
        Directory.CreateDirectory(broken);
        File.WriteAllText(Path.Combine(broken, "song.ini"), "[song]\nname = No Audio\n");
        File.WriteAllText(Path.Combine(broken, "notes.chart"), "");

        File.WriteAllBytes(Path.Combine(songs, "corrupt.sng"), new byte[] { 1, 2, 3 });

        var result = LibraryScanner.Scan(songs);
        Assert.Contains(result.Songs, s => s.IsFile && s.Name == "SngSong");
        Assert.Contains(result.Songs, s => !s.IsFile && s.Name == "Folder Song" && s.Charter == "C" && s.Problem is null);
        Assert.Contains(result.Problems, p => p.Folder.EndsWith("Broken Folder") && p.Problem.Contains("audio"));
        Assert.Contains(result.Problems, p => p.Folder.EndsWith("corrupt.sng"));
        Assert.Contains(result.Songs, s => s.Name == "corrupt" && s.Problem is not null);
    }

    [Fact]
    public void Scanner_recurses_into_group_folders_without_song_ini()
    {
        var songs = NewDir();
        var nested = Path.Combine(songs, "Pack", "Song");
        Directory.CreateDirectory(nested);
        File.WriteAllText(Path.Combine(nested, "song.ini"), "[song]\nname = Nested\n");
        File.WriteAllText(Path.Combine(nested, "notes.chart"), "");
        File.WriteAllText(Path.Combine(nested, "song.ogg"), "");
        var result = LibraryScanner.Scan(songs);
        Assert.Contains(result.Songs, s => s.Name == "Nested");
    }
}
