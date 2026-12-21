using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Backstage.Core.GhostPerformer;

namespace Backstage.Core;

public enum ChartSourceKind
{
    Folder,
    Sng,
}

/// <summary>One audio file inside a Clone Hero chart folder or .sng package.</summary>
public sealed record ChartAudioFile(
    string Key,
    string FileName,
    string Extension,
    long SizeBytes,
    string? FullPath,
    SngEntry? SngEntry);

/// <summary>A valid Clone Hero chart with at least one supported audio file. Read-only view of the user's song.</summary>
public sealed record ChartCandidate(
    string SongId,
    string Title,
    string? Artist,
    string? Album,
    string? Charter,
    string? Year,
    string? Genre,
    long? DurationMs,
    ChartSourceKind Kind,
    string SourcePath,
    string ChartFileName,
    string ChartHash,
    IReadOnlyList<ChartAudioFile> AudioFiles,
    bool IsCombinedMix,
    IReadOnlyList<string> Notes,
    SngArchive? Archive = null);

public sealed record ChartScanResult(List<ChartCandidate> Songs, List<(string Path, string Problem)> Problems);

/// <summary>
/// Read-only Clone Hero song discovery for the performance bridge. It follows the public chart
/// specification (chart-spec.enchor.us): notes.chart or notes.mid, song.ini metadata, and reserved
/// audio stem names with .opus/.ogg/.mp3/.wav. It never writes to a chart folder or .sng file.
/// </summary>
public static class CloneHeroSongScanner
{
    public static readonly string[] SupportedAudioExtensions = { ".opus", ".ogg", ".mp3", ".wav" };
    private static readonly string[] UnsupportedAudioExtensions = { ".flac", ".aiff", ".aif", ".m4a", ".aac" };
    private static readonly string[] AudioBases =
    {
        "song", "guitar", "rhythm", "bass", "keys", "drums", "drums_1", "drums_2", "drums_3", "drums_4",
        "vocals", "vocals_1", "vocals_2", "crowd",
    };
    private static readonly string[] StemOrder =
    {
        "vocals", "vocals_1", "vocals_2", "guitar", "rhythm", "bass", "drums", "drums_1", "drums_2", "drums_3",
        "drums_4", "keys", "song", "crowd",
    };

    private static readonly Dictionary<string, int> ExtensionPrecedence = new(StringComparer.OrdinalIgnoreCase)
    {
        [".opus"] = 0,
        [".ogg"] = 1,
        [".mp3"] = 2,
        [".wav"] = 3,
    };

    public static string BaseLabel(string key) => key switch
    {
        "song" => "Song backing",
        "guitar" => "Lead guitar",
        "rhythm" => "Rhythm guitar",
        "bass" => "Bass",
        "keys" => "Keys",
        "drums" => "Drums",
        "drums_1" => "Drums 1 (kick)",
        "drums_2" => "Drums 2 (snare)",
        "drums_3" => "Drums 3 (toms)",
        "drums_4" => "Drums 4 (cymbals)",
        "vocals" => "Vocals",
        "vocals_1" => "Lead vocals",
        "vocals_2" => "Second vocals",
        "crowd" => "Crowd",
        _ => key,
    };

    public static string LabelFor(string key, bool isCombinedMix)
    {
        if (isCombinedMix && key != "crowd")
            return key == "song" ? "Master mix" : "Master mix (" + BaseLabel(key) + " file)";
        if (key == "song") return "Backing track";
        return BaseLabel(key);
    }

    public static string MimeFor(string extension) => extension.ToLowerInvariant() switch
    {
        ".mp3" => "audio/mpeg",
        ".wav" => "audio/wav",
        _ => "audio/ogg",
    };

    public static ChartScanResult Scan(IEnumerable<string> songsFolders, CancellationToken cancellationToken = default)
    {
        var songs = new List<ChartCandidate>();
        var problems = new List<(string, string)>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var seenFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in songsFolders ?? Array.Empty<string>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string full;
            try { full = Path.GetFullPath(raw.Trim()); } catch { continue; }
            if (!seenFolders.Add(full) || !Directory.Exists(full)) continue;
            WalkFolder(full, 0);
        }

        songs.Sort((a, b) =>
        {
            var byTitle = StringComparer.OrdinalIgnoreCase.Compare(a.Title, b.Title);
            if (byTitle != 0) return byTitle;
            var byArtist = StringComparer.OrdinalIgnoreCase.Compare(a.Artist ?? "", b.Artist ?? "");
            if (byArtist != 0) return byArtist;
            return StringComparer.OrdinalIgnoreCase.Compare(a.SourcePath, b.SourcePath);
        });
        return new ChartScanResult(songs, problems);

        void AddCandidate(ChartCandidate candidate)
        {
            if (seenIds.Add(candidate.SongId)) songs.Add(candidate);
        }

        void WalkFolder(string folder, int depth)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (depth > 6) return;
            string[] files;
            string[] dirs;
            try
            {
                files = Directory.GetFiles(folder);
                dirs = Directory.GetDirectories(folder);
            }
            catch (Exception ex)
            {
                problems.Add((folder, "Could not read folder: " + ex.Message));
                return;
            }
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>(files.Select(Path.GetFileName)!, StringComparer.OrdinalIgnoreCase);

            foreach (var file in files.Where(f => f.EndsWith(".sng", StringComparison.OrdinalIgnoreCase)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!seenPaths.Add(Path.GetFullPath(file))) continue;
                try { AddCandidate(ReadSng(file)); }
                catch (Exception ex) { problems.Add((file, ex.Message)); }
            }

            var hasChart = names.Contains("notes.chart") || names.Contains("notes.mid");
            var hasIni = names.Contains("song.ini");
            if (hasChart || hasIni)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!seenPaths.Add(Path.GetFullPath(folder))) return;
                try { AddCandidate(ReadFolder(folder, files, names)); }
                catch (Exception ex) { problems.Add((folder, ex.Message)); }
                return;
            }

            foreach (var dir in dirs)
            {
                var name = Path.GetFileName(dir);
                if (name.StartsWith('.')) continue;
                WalkFolder(dir, depth + 1);
            }
        }
    }

    private static ChartCandidate ReadSng(string path)
    {
        var archive = SngReader.ReadArchiveFile(path);
        var metadata = archive.File.Metadata;
        var title = Meta(metadata, "name");
        if (string.IsNullOrWhiteSpace(title)) throw new InvalidDataException("The .sng file has no song name.");

        var chartEntry = archive.Find("notes.mid") ?? archive.Find("notes.chart");
        if (chartEntry is null) throw new InvalidDataException("Missing chart file (notes.chart or notes.mid).");
        var chartBytes = SngReader.ReadEntryBytes(archive, path, chartEntry.Name, 64 * 1024 * 1024);
        var chartHash = Convert.ToHexString(MD5.HashData(chartBytes)).ToLowerInvariant();

        var notes = new List<string>();
        var chosen = new Dictionary<string, (string Ext, SngEntry Entry)>(StringComparer.Ordinal);
        var unsupported = new List<string>();
        foreach (var entry in archive.File.Entries)
        {
            var name = entry.Name;
            if (name.Contains('/') || name.Contains('\\') || name != name.ToLowerInvariant())
            {
                if (IsAudioLike(name)) notes.Add("Ignored audio entry '" + name + "' because .sng audio names must be lowercase and in the root.");
                continue;
            }
            var ext = Path.GetExtension(name);
            var stemKey = name[..^ext.Length];
            if (!AudioBases.Contains(stemKey, StringComparer.Ordinal)) continue;
            if (UnsupportedAudioExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
            {
                unsupported.Add(name);
                continue;
            }
            if (!ExtensionPrecedence.TryGetValue(ext, out _)) continue;
            if (chosen.TryGetValue(stemKey, out var existing))
            {
                if (ExtensionPrecedence[ext] < ExtensionPrecedence[existing.Ext])
                {
                    notes.Add($"Multiple audio files for '{stemKey}' ({existing.Ext} and {ext}); using {name}.");
                    chosen[stemKey] = (ext, entry);
                }
                else notes.Add($"Multiple audio files for '{stemKey}'; using {stemKey}{existing.Ext}.");
                continue;
            }
            chosen[stemKey] = (ext, entry);
        }

        var audio = BuildSngAudioList(chosen, notes, unsupported);
        var songId = MakeSongId(chartHash, path);
        var meta = new ChartCandidate(
            songId, title.Trim(), NullIfBlank(Meta(metadata, "artist")), NullIfBlank(Meta(metadata, "album")),
            NullIfBlank(Meta(metadata, "charter")), NullIfBlank(Meta(metadata, "year")), NullIfBlank(Meta(metadata, "genre")),
            ParseLong(Meta(metadata, "song_length")), ChartSourceKind.Sng, Path.GetFullPath(path), chartEntry.Name,
            chartHash, audio.Files, audio.IsCombinedMix, notes, archive);
        return meta;
    }

    private static ChartCandidate ReadFolder(string folder, string[] files, HashSet<string> names)
    {
        string? chartFile = null;
        foreach (var chartCandidateName in new[] { "notes.mid", "notes.chart" })
        {
            var found = files.FirstOrDefault(f => string.Equals(Path.GetFileName(f), chartCandidateName, StringComparison.OrdinalIgnoreCase));
            if (found is not null) { chartFile = found; break; }
        }
        if (chartFile is null) throw new InvalidDataException("Missing chart file (notes.chart or notes.mid).");
        var chartName = Path.GetFileName(chartFile).ToLowerInvariant();
        var chartInfo = new FileInfo(chartFile);
        if (chartInfo.Length > 64L * 1024 * 1024) throw new InvalidDataException("The chart file is too large.");
        var chartHash = Md5File(chartFile);

        Dictionary<string, string>? ini = null;
        var iniPath = files.FirstOrDefault(f => string.Equals(Path.GetFileName(f), "song.ini", StringComparison.OrdinalIgnoreCase));
        string? iniProblem = null;
        if (iniPath is not null)
        {
            try { ini = Ini.GetSection(File.ReadAllText(iniPath, Encoding.UTF8), "song"); }
            catch (Exception ex) { iniProblem = "Unreadable song.ini: " + ex.Message; }
        }
        else if (chartName == "notes.mid")
        {
            throw new InvalidDataException("Missing song.ini.");
        }

        string? title = ini is not null && ini.TryGetValue("name", out var n) ? n : null;
        string? artist = ini is not null && ini.TryGetValue("artist", out var a) ? a : null;
        string? album = ini is not null && ini.TryGetValue("album", out var al) ? al : null;
        string? charter = ini is not null && ini.TryGetValue("charter", out var c) ? c : null;
        string? year = ini is not null && ini.TryGetValue("year", out var y) ? y : null;
        string? genre = ini is not null && ini.TryGetValue("genre", out var g) ? g : null;
        string? lengthText = ini is not null && ini.TryGetValue("song_length", out var sl) ? sl : null;

        // A .chart folder without song.ini is valid for Clone Hero; read metadata from its [Song] section only.
        if (ini is null && chartName == "notes.chart")
        {
            var fromChart = ReadChartSongSection(chartFile);
            if (string.IsNullOrWhiteSpace(title)) title = fromChart.GetValueOrDefault("name");
            if (string.IsNullOrWhiteSpace(artist)) artist = fromChart.GetValueOrDefault("artist");
            if (string.IsNullOrWhiteSpace(charter)) charter = fromChart.GetValueOrDefault("charter");
            if (string.IsNullOrWhiteSpace(album)) album = fromChart.GetValueOrDefault("album");
            if (string.IsNullOrWhiteSpace(genre)) genre = fromChart.GetValueOrDefault("genre");
            if (string.IsNullOrWhiteSpace(year)) year = fromChart.GetValueOrDefault("year");
        }
        if (iniProblem is not null) throw new InvalidDataException(iniProblem);
        if (string.IsNullOrWhiteSpace(title)) throw new InvalidDataException("song.ini has no name.");

        var notes = new List<string>();
        var chosen = new Dictionary<string, (string Ext, string Path)>(StringComparer.Ordinal);
        var unsupported = new List<string>();
        foreach (var file in files)
        {
            var fileName = Path.GetFileName(file);
            var ext = Path.GetExtension(fileName);
            var stemKey = fileName[..^ext.Length].ToLowerInvariant();
            if (!AudioBases.Contains(stemKey, StringComparer.Ordinal)) continue;
            if (UnsupportedAudioExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
            {
                unsupported.Add(fileName);
                continue;
            }
            if (!ExtensionPrecedence.TryGetValue(ext, out _)) continue;
            var lowerExt = ext.ToLowerInvariant();
            if (chosen.TryGetValue(stemKey, out var existing))
            {
                if (ExtensionPrecedence[lowerExt] < ExtensionPrecedence[existing.Ext])
                {
                    notes.Add($"Multiple audio files for '{stemKey}' ({existing.Ext} and {lowerExt}); using {fileName}.");
                    chosen[stemKey] = (lowerExt, file);
                }
                else notes.Add($"Multiple audio files for '{stemKey}'; using {stemKey}{existing.Ext}.");
                continue;
            }
            chosen[stemKey] = (lowerExt, file);
        }

        var audio = BuildFolderAudioList(chosen, notes, unsupported);
        var candidate = new ChartCandidate(
            MakeSongId(chartHash, folder), title.Trim(), NullIfBlank(artist), NullIfBlank(album), NullIfBlank(charter),
            NullIfBlank(year), NullIfBlank(genre), ParseLong(lengthText), ChartSourceKind.Folder, Path.GetFullPath(folder),
            chartName, chartHash, audio.Files, audio.IsCombinedMix, notes, null);
        return candidate;
    }

    private static (List<ChartAudioFile> Files, bool IsCombinedMix) BuildSngAudioList(
        Dictionary<string, (string Ext, SngEntry Entry)> chosen, List<string> notes, List<string> unsupported)
    {
        var files = new List<ChartAudioFile>();
        foreach (var key in StemOrder)
        {
            if (!chosen.TryGetValue(key, out var item)) continue;
            files.Add(new ChartAudioFile(key, key + item.Ext, item.Ext, (long)item.Entry.Length, null, item.Entry));
        }
        return FinalizeAudio(files, notes, unsupported);
    }

    private static (List<ChartAudioFile> Files, bool IsCombinedMix) BuildFolderAudioList(
        Dictionary<string, (string Ext, string Path)> chosen, List<string> notes, List<string> unsupported)
    {
        var files = new List<ChartAudioFile>();
        foreach (var key in StemOrder)
        {
            if (!chosen.TryGetValue(key, out var item)) continue;
            var info = new FileInfo(item.Path);
            files.Add(new ChartAudioFile(key, key + item.Ext, item.Ext, info.Length, item.Path, null));
        }
        return FinalizeAudio(files, notes, unsupported);
    }

    private static (List<ChartAudioFile> Files, bool IsCombinedMix) FinalizeAudio(
        List<ChartAudioFile> files, List<string> notes, List<string> unsupported)
    {
        var keys = files.Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
        if ((keys.Contains("vocals_1") || keys.Contains("vocals_2")) && keys.Remove("vocals"))
        {
            files.RemoveAll(f => f.Key == "vocals");
            notes.Add("Ignored vocals because numbered vocal stems exist.");
        }
        if ((keys.Contains("drums_1") || keys.Contains("drums_2") || keys.Contains("drums_3") || keys.Contains("drums_4")) && keys.Remove("drums"))
        {
            files.RemoveAll(f => f.Key == "drums");
            notes.Add("Ignored drums because numbered drum stems exist.");
        }
        var nonCrowd = files.Count(f => f.Key != "crowd");
        if (nonCrowd == 0)
        {
            var detail = unsupported.Count > 0
                ? " No supported audio file (opus, ogg, mp3 or wav). Unsupported audio: " + string.Join(", ", unsupported) + "."
                : " Missing supported audio file (opus, ogg, mp3 or wav).";
            throw new InvalidDataException(detail.Trim());
        }
        var combined = nonCrowd == 1;
        if (combined && files.Any(f => f.Key != "crowd" && f.Key != "song"))
            notes.Add("Only one audio file is present, so it is shown as one combined master track; no isolated stems are invented.");
        return (files, combined);
    }

    private static bool IsAudioLike(string name)
    {
        var ext = Path.GetExtension(name);
        return ExtensionPrecedence.ContainsKey(ext) || UnsupportedAudioExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase);
    }

    private static string MakeSongId(string chartHash, string sourcePath)
    {
        var pathHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(sourcePath).ToLowerInvariant()))).ToLowerInvariant();
        return chartHash[..12] + "-" + pathHash[..8];
    }

    private static string Md5File(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(MD5.HashData(fs)).ToLowerInvariant();
    }

    private static Dictionary<string, string> ReadChartSongSection(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var reader = new StreamReader(fs, Encoding.UTF8);
            var inSong = false;
            int lines = 0;
            string? line;
            while ((line = reader.ReadLine()) is not null && lines++ < 2000)
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
                {
                    inSong = string.Equals(trimmed[1..^1].Trim(), "Song", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inSong) continue;
                if (trimmed == "{" || trimmed == "}") continue;
                int eq = trimmed.IndexOf('=');
                if (eq <= 0) continue;
                var key = trimmed[..eq].Trim().ToLowerInvariant();
                var value = trimmed[(eq + 1)..].Trim().Trim('"');
                if (key is "name" or "artist" or "charter" or "album" or "genre" or "year" && value.Length > 0)
                    result[key] = value;
            }
        }
        catch { /* metadata fallback is best-effort; a missing name is reported by the caller */ }
        return result;
    }

    private static string? Meta(Dictionary<string, string> metadata, string key)
    {
        if (metadata.TryGetValue(key, out var value)) return value;
        foreach (var pair in metadata)
            if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase)) return pair.Value;
        return null;
    }

    private static long? ParseLong(string? text) =>
        long.TryParse(text?.Trim(), out var value) && value >= 0 ? value : null;

    private static string? NullIfBlank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

/// <summary>Parses Clone Hero's documented currentsong.txt export. It contains metadata only, never playback position.</summary>
public static class CurrentSongExport
{
    public static string? ReadText(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var buffer = new char[8192];
            int read = reader.Read(buffer, 0, buffer.Length);
            return new string(buffer, 0, Math.Max(0, read));
        }
        catch { return null; }
    }

    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var builder = new StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var ch in text.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                if (pendingSpace && builder.Length > 0) builder.Append(' ');
                builder.Append(ch);
                pendingSpace = false;
            }
            else pendingSpace = true;
        }
        return builder.ToString();
    }

    /// <summary>
    /// Returns matching charts ordered by confidence. A match requires the chart title to appear in
    /// the export text; artist, charter, album, year and file name add score. Metadata is never a clock.
    /// </summary>
    public static IReadOnlyList<ChartCandidate> Match(string? exportText, IEnumerable<ChartCandidate> candidates)
    {
        var text = Normalize(exportText);
        if (text.Length == 0) return Array.Empty<ChartCandidate>();
        var results = new List<(ChartCandidate Candidate, int Score)>();
        foreach (var candidate in candidates)
        {
            var title = Normalize(candidate.Title);
            if (title.Length == 0 || !ContainsPhrase(text, title)) continue;
            int score = 100 + Math.Min(40, title.Length);
            if (AddPhrase(ref score, text, candidate.Artist, 40)) { }
            if (AddPhrase(ref score, text, candidate.Charter, 20)) { }
            if (AddPhrase(ref score, text, candidate.Album, 15)) { }
            if (AddPhrase(ref score, text, candidate.Year, 5)) { }
            var sourceName = Path.GetFileNameWithoutExtension(candidate.SourcePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            AddPhrase(ref score, text, sourceName, 10);
            results.Add((candidate, score));
        }
        return results
            .OrderByDescending(r => r.Score)
            .ThenByDescending(r => r.Candidate.Title.Length)
            .ThenBy(r => r.Candidate.SongId, StringComparer.Ordinal)
            .Select(r => r.Candidate)
            .ToList();
    }

    private static bool AddPhrase(ref int score, string haystack, string? value, int weight)
    {
        var phrase = Normalize(value);
        if (phrase.Length < 2 || !ContainsPhrase(haystack, phrase)) return false;
        score += weight;
        return true;
    }

    private static bool ContainsPhrase(string haystack, string phrase) =>
        (" " + haystack + " ").Contains(" " + phrase + " ", StringComparison.Ordinal);

    /// <summary>Returns the likely currentsong.txt paths for a Clone Hero install, primary first.</summary>
    public static IReadOnlyList<string> CandidatePaths(string? cloneHeroExePath)
    {
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(cloneHeroExePath))
        {
            try
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(cloneHeroExePath.Trim()));
                if (!string.IsNullOrEmpty(dir))
                {
                    list.Add(Path.Combine(dir, "currentsong.txt"));
                    list.Add(Path.Combine(dir, "PlayerData", "currentsong.txt"));
                }
            }
            catch { }
        }
        try
        {
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!string.IsNullOrEmpty(documents))
            {
                list.Add(Path.Combine(documents, "Clone Hero", "currentsong.txt"));
                list.Add(Path.Combine(documents, "Clone Hero", "PlayerData", "currentsong.txt"));
            }
        }
        catch { }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string? Locate(string? cloneHeroExePath)
    {
        var candidates = CandidatePaths(cloneHeroExePath);
        return candidates.FirstOrDefault(File.Exists) ?? candidates.FirstOrDefault();
    }
}

/// <summary>
/// Copies the audio files of one chart into Backstage's own prepared-song folder, read-only from the
/// user's chart, and removes the previous prepared song so Pocket Remix unloads it. The original
/// chart folder or .sng file is never modified.
/// </summary>
public sealed class PreparedSongStore
{
    public const long MaxStemBytes = 1024L * 1024 * 1024;
    public const long MaxTotalBytes = 4L * 1024 * 1024 * 1024;

    private static readonly JsonSerializerOptions ManifestOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly string _root;
    private readonly object _gate = new();

    public PreparedSongStore(string rootDirectory)
    {
        _root = Path.GetFullPath(rootDirectory);
    }

    public string RootDirectory => _root;

    public GhostPreparedSong? Current { get; private set; }

    public string? CurrentDirectory { get; private set; }

    public async Task<GhostPreparedSong> PrepareAsync(ChartCandidate candidate, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (candidate.AudioFiles.Count == 0) throw new InvalidDataException("The chart has no supported audio files.");
        long total = 0;
        foreach (var file in candidate.AudioFiles)
        {
            if (file.SizeBytes > MaxStemBytes)
                throw new InvalidDataException("The audio file '" + file.FileName + "' is larger than the 1 GiB preparation limit.");
            total += file.SizeBytes;
            if (total > MaxTotalBytes)
                throw new InvalidDataException("The chart audio is larger than the 4 GiB preparation limit.");
        }

        Directory.CreateDirectory(_root);
        CleanupStaleFolders();
        var songId = candidate.SongId;
        if (!IsSafeId(songId)) throw new InvalidDataException("The chart identifier is not safe.");
        var tempDir = Path.Combine(_root, ".tmp-" + songId + "-" + Guid.NewGuid().ToString("N"));
        var targetDir = Path.Combine(_root, songId);
        Directory.CreateDirectory(tempDir);
        try
        {
            SngArchive? archive = null;
            if (candidate.Kind == ChartSourceKind.Sng)
            {
                if (!File.Exists(candidate.SourcePath))
                    throw new InvalidDataException("The .sng file is no longer present at " + candidate.SourcePath + ".");
                archive = SngReader.ReadArchiveFile(candidate.SourcePath);
            }

            var stems = new List<GhostStem>();
            foreach (var audio in candidate.AudioFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsSafeAudioKey(audio.Key) || !IsSafeExtension(audio.Extension))
                    throw new InvalidDataException("The chart audio entry has an unsafe name.");
                var destPath = Path.Combine(tempDir, audio.Key + audio.Extension.ToLowerInvariant());
                if (candidate.Kind == ChartSourceKind.Sng)
                {
                    var entry = archive!.File.Entries.FirstOrDefault(e =>
                        string.Equals(e.Name, audio.SngEntry?.Name, StringComparison.Ordinal) && e.Offset == audio.SngEntry!.Offset && e.Length == audio.SngEntry.Length)
                        ?? throw new InvalidDataException("The .sng file changed after scanning. Refresh the library and try again.");
                    SngReader.ExtractEntryToFile(archive, candidate.SourcePath, entry, destPath, cancellationToken, MaxStemBytes);
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(audio.FullPath) || !File.Exists(audio.FullPath))
                        throw new InvalidDataException("The audio file '" + audio.FileName + "' is missing.");
                    var info = new FileInfo(audio.FullPath);
                    if (info.Length > MaxStemBytes) throw new InvalidDataException("The audio file '" + audio.FileName + "' is larger than the 1 GiB limit.");
                    await using var source = new FileStream(audio.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    await using var dest = new FileStream(destPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    await source.CopyToAsync(dest, 128 * 1024, cancellationToken);
                    await dest.FlushAsync(cancellationToken);
                }
                var written = new FileInfo(destPath).Length;
                if (written != audio.SizeBytes && candidate.Kind == ChartSourceKind.Sng)
                    throw new InvalidDataException("The extracted audio size for '" + audio.FileName + "' does not match the chart index.");
                stems.Add(new GhostStem(
                    audio.Key, audio.Key, CloneHeroSongScanner.LabelFor(audio.Key, candidate.IsCombinedMix), audio.Key + audio.Extension.ToLowerInvariant(),
                    CloneHeroSongScanner.MimeFor(audio.Extension), written, candidate.IsCombinedMix && audio.Key != "crowd"));
            }

            var note = string.Join(" ", candidate.Notes)
                + (candidate.Notes.Count > 0 ? " " : "")
                + "Original chart audio copied read-only from the " + (candidate.Kind == ChartSourceKind.Sng ? ".sng package" : "chart folder") + "; chart files were not modified.";
            var prepared = new GhostPreparedSong(
                songId, candidate.Title, candidate.Artist, candidate.Album, candidate.Charter, candidate.Year, candidate.Genre,
                candidate.DurationMs, candidate.Kind == ChartSourceKind.Sng ? "sng" : "folder", candidate.ChartHash,
                candidate.ChartFileName, stems, candidate.IsCombinedMix, note.Trim());
            await File.WriteAllTextAsync(Path.Combine(tempDir, "manifest.json"), JsonSerializer.Serialize(prepared, ManifestOptions), cancellationToken);

            lock (_gate)
            {
                var backupDir = Path.Combine(_root, ".old-" + songId + "-" + Guid.NewGuid().ToString("N"));
                if (Directory.Exists(targetDir)) Directory.Move(targetDir, backupDir);
                try
                {
                    Directory.Move(tempDir, targetDir);
                }
                catch
                {
                    if (Directory.Exists(backupDir) && !Directory.Exists(targetDir)) Directory.Move(backupDir, targetDir);
                    throw;
                }
                Current = prepared;
                CurrentDirectory = targetDir;
                DeleteOtherSongFolders(targetDir, backupDir);
            }
            return prepared;
        }
        catch
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
            throw;
        }
    }

    /// <summary>Unloads the active prepared song and removes Backstage's copied stems. Originals are untouched.</summary>
    public void Clear(bool deleteFiles = true)
    {
        lock (_gate)
        {
            Current = null;
            CurrentDirectory = null;
            if (!deleteFiles || !Directory.Exists(_root)) return;
            foreach (var dir in Directory.GetDirectories(_root))
            {
                var name = Path.GetFileName(dir);
                if (name.StartsWith(".tmp-", StringComparison.Ordinal) || IsSafeId(name) || name.StartsWith(".old-", StringComparison.Ordinal))
                {
                    try { Directory.Delete(dir, recursive: true); } catch { /* a reader may still hold a file; best effort */ }
                }
            }
        }
    }

    /// <summary>Opens one prepared stem of the active song read-only. Unknown songs or stems return null.</summary>
    public GhostStemContent? OpenStem(string songId, string stemId)
    {
        lock (_gate)
        {
            var current = Current;
            if (current is null || CurrentDirectory is null) return null;
            if (!string.Equals(current.SongId, songId, StringComparison.Ordinal)) return null;
            var stem = current.Stems.FirstOrDefault(s => string.Equals(s.Id, stemId, StringComparison.Ordinal));
            if (stem is null) return null;
            var root = Path.GetFullPath(CurrentDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var path = Path.GetFullPath(Path.Combine(CurrentDirectory, stem.FileName));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return null;
            var info = new FileInfo(path);
            if (info.Length <= 0) return null;
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return new GhostStemContent(stream, stem.MimeType, info.Length);
        }
    }

    private void CleanupStaleFolders()
    {
        foreach (var dir in Directory.GetDirectories(_root))
        {
            var name = Path.GetFileName(dir);
            if (name.StartsWith(".tmp-", StringComparison.Ordinal) || name.StartsWith(".old-", StringComparison.Ordinal))
            {
                try { Directory.Delete(dir, recursive: true); } catch { }
            }
        }
    }

    private void DeleteOtherSongFolders(string keepTarget, string backupDir)
    {
        foreach (var dir in Directory.GetDirectories(_root))
        {
            if (string.Equals(Path.GetFullPath(dir), Path.GetFullPath(keepTarget), StringComparison.OrdinalIgnoreCase)) continue;
            var name = Path.GetFileName(dir);
            if (!IsSafeId(name) && !string.Equals(Path.GetFullPath(dir), Path.GetFullPath(backupDir), StringComparison.OrdinalIgnoreCase)) continue;
            try { Directory.Delete(dir, recursive: true); } catch { /* best effort: a reader may hold a file */ }
        }
    }

    private static bool IsSafeId(string id) =>
        id.Length is > 0 and <= 40 && id.All(c => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-');

    private static bool IsSafeAudioKey(string key) => key.Length > 0 && key.All(c => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_');

    private static bool IsSafeExtension(string extension) =>
        extension is ".opus" or ".ogg" or ".mp3" or ".wav";
}

/// <summary>
/// Coordinates Clone Hero song detection (currentsong.txt), chart resolution, stem preparation and
/// the ghost/v1 performance bridge. Metadata from Clone Hero is never used as a playback clock.
/// </summary>
public sealed class PerformanceBridgeCoordinator : IGhostPerformanceBridge
{
    private readonly GhostPerformanceSession _session;
    private readonly PreparedSongStore _store;
    private readonly Func<IReadOnlyList<string>> _songsFolders;
    private readonly SemaphoreSlim _operationLock = new(1, 1);
    private List<ChartCandidate> _candidates = new();
    private List<(string Path, string Problem)> _problems = new();
    private bool _hasExportSnapshot;
    private string _lastExportText = "";

    public PerformanceBridgeCoordinator(
        GhostPerformanceSession session,
        PreparedSongStore store,
        Func<IReadOnlyList<string>> songsFolders)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _songsFolders = songsFolders ?? throw new ArgumentNullException(nameof(songsFolders));
    }

    public GhostPreparedSong? CurrentSong => _store.Current;

    public IReadOnlyList<ChartCandidate> Candidates => _candidates;

    public IReadOnlyList<(string Path, string Problem)> ScanProblems => _problems;

    public string LastExportText => _lastExportText;

    public int RefreshLibrary(CancellationToken ct = default)
    {
        var result = CloneHeroSongScanner.Scan(_songsFolders(), ct);
        _candidates = result.Songs;
        _problems = result.Problems;
        return _candidates.Count;
    }

    public IReadOnlyList<GhostSongCandidate> ListCandidates()
    {
        return _candidates
            .OrderBy(c => c.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Artist ?? "", StringComparer.OrdinalIgnoreCase)
            .Take(500)
            .Select(c => new GhostSongCandidate(
                c.SongId, c.Title, c.Artist, c.Album, c.Charter, c.Year,
                c.Kind == ChartSourceKind.Sng ? "sng" : "folder", c.ChartHash, c.AudioFiles.Count, c.IsCombinedMix,
                Path.GetFileName(c.SourcePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))))
            .ToList();
    }

    public async Task<GhostSongSelection> SelectSongAsync(string songId, CancellationToken ct)
    {
        await _operationLock.WaitAsync(ct);
        try
        {
            var candidate = _candidates.FirstOrDefault(c => string.Equals(c.SongId, songId, StringComparison.Ordinal));
            if (candidate is null)
            {
                RefreshLibrary(ct);
                candidate = _candidates.FirstOrDefault(c => string.Equals(c.SongId, songId, StringComparison.Ordinal));
            }
            if (candidate is null)
                return new GhostSongSelection(false, null, "No scanned Clone Hero chart has that song id. Refresh the library or choose another song.");
            return await PrepareLockedAsync(candidate, "Manual song selection", "", ct);
        }
        finally
        {
            _operationLock.Release();
        }
    }

    /// <summary>
    /// Handles a new currentsong.txt text. Identical text is ignored. Empty text means the game
    /// cleared the export (song ended or left the song): the prepared song is unloaded. A new song
    /// that does not match a scanned chart also unloads the previous prepared song.
    /// </summary>
    public async Task<GhostPerformanceState> UpdateFromCurrentSongTextAsync(string? exportText, CancellationToken ct = default)
    {
        var raw = exportText ?? "";
        await _operationLock.WaitAsync(ct);
        try
        {
            if (_hasExportSnapshot && string.Equals(raw, _lastExportText, StringComparison.Ordinal))
                return _session.Performance;
            _lastExportText = raw;
            _hasExportSnapshot = true;

            if (string.IsNullOrWhiteSpace(raw))
            {
                UnloadLocked("Clone Hero cleared currentsong.txt (the song ended or gameplay left the song). The previous prepared song was unloaded.");
                return _session.Performance;
            }

            if (_candidates.Count == 0)
                RefreshLibrary(ct);
            var matches = CurrentSongExport.Match(raw, _candidates);
            if (matches.Count == 0)
            {
                UnloadLocked("Clone Hero reports \"" + Preview(raw) + "\" but no scanned chart matches it. Choose a song manually in Backstage. Clone Hero exports metadata only, never playback position.");
                return _session.Performance;
            }
            var candidate = matches[0];
            var extra = matches.Count > 1
                ? " " + matches.Count + " chart versions matched; using " + candidate.Title + " (" + Path.GetFileName(candidate.SourcePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) + "). Choose another version manually if needed."
                : "";
            await PrepareLockedAsync(candidate, "Auto-detected from currentsong.txt (\"" + Preview(raw) + "\")", extra, ct);
            return _session.Performance;
        }
        finally
        {
            _operationLock.Release();
        }
    }

    public void UpdateRoutingMode(PerformanceRoutingMode mode) => _session.SetRoutingMode(mode);

    public GhostPerformanceState ReportTransport(GhostPocketRemixTransport transport) => _session.ReportPocketTransport(transport);

    public Task<GhostStemContent?> OpenStemAsync(string songId, string stemId, CancellationToken ct) =>
        Task.FromResult(_store.OpenStem(songId, stemId));

    private async Task<GhostSongSelection> PrepareLockedAsync(ChartCandidate candidate, string reason, string extraNote, CancellationToken ct)
    {
        try
        {
            _store.Clear();
            _session.SetPerformance(PerformanceSyncStatus.Loading, null,
                "Loading " + candidate.Title + (string.IsNullOrWhiteSpace(candidate.Artist) ? "" : " by " + candidate.Artist) + " from the Clone Hero chart. The previous prepared song was unloaded.");
            var prepared = await _store.PrepareAsync(candidate, ct);
            var stems = string.Join(", ", prepared.Stems.Select(s => s.Label));
            var note = reason + ": \"" + prepared.Title + "\""
                + (string.IsNullOrWhiteSpace(prepared.Artist) ? "" : " by " + prepared.Artist)
                + " (" + prepared.SourceKind + ", " + prepared.ChartFileName + "). " + prepared.Stems.Count + " audio file(s): " + stems + "."
                + (prepared.IsCombinedMix ? " This chart contains one combined audio file; no isolated stems were invented." : "")
                + extraNote
                + " Clone Hero does not report playback position; use manual synchronization in Pocket Remix Studio. Routing mode: " + _session.Performance.RoutingMode + ".";
            _session.SetPerformance(PerformanceSyncStatus.Ready, prepared, note);
            return new GhostSongSelection(true, prepared, note);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            UnloadLocked("Could not prepare \"" + candidate.Title + "\": " + ex.Message + " Choose another chart manually or fix the chart files.");
            return new GhostSongSelection(false, null, _session.Performance.Note);
        }
    }

    private void UnloadLocked(string note)
    {
        _store.Clear();
        _session.SetPerformance(PerformanceSyncStatus.WaitingForSong, null, note);
    }

    private static string Preview(string text)
    {
        var single = string.Join(" ", text.Replace("\r", " ").Replace("\n", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return single.Length <= 70 ? single : single[..70] + "…";
    }
}
