using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Backstage.Core;

public sealed record InstallResult(string FileName, string FullPath, string Sha256, string HashStatus, SngFile Metadata);

/// <summary>Writes a validated .sng into the user's song folder via a temp name and an atomic rename.</summary>
public sealed class ChartInstaller
{
    public const string TempExtension = ".backstage-tmp";

    /// <summary>Install a .sng file that is already on disk (downloaded to a temp folder).</summary>
    public static InstallResult InstallFile(string sourceFile, string songsFolder, Func<string, bool>? fileNameExists = null, string? artist = null, string? title = null, string? md5 = null, string? hashStatus = "Hash recorded", bool overwriteSameMd5 = false, LibraryStore? store = null)
    {
        var validation = SngReader.ValidateFile(sourceFile);
        if (!validation.IsValid) throw new InvalidDataException("Invalid .sng file: " + validation.Error);
        var meta = SngReader.ReadFile(sourceFile);
        Directory.CreateDirectory(songsFolder);

        fileNameExists ??= f => File.Exists(Path.Combine(songsFolder, f));

        var existing = !string.IsNullOrWhiteSpace(md5) ? store?.FindByMd5(md5) : null;
        var songsRoot = Path.GetFullPath(songsFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        bool replacingTrackedChart = overwriteSameMd5
            && existing is not null
            && string.Equals(Path.GetDirectoryName(Path.GetFullPath(existing.FullPath))?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), songsRoot, StringComparison.OrdinalIgnoreCase)
            && string.Equals(existing.Md5, md5, StringComparison.OrdinalIgnoreCase);

        var fileName = replacingTrackedChart
            ? existing!.FileName
            : FileNames.ForChart(meta.Artist ?? artist, meta.Name ?? title, md5, fileNameExists);

        if (!fileName.EndsWith(".sng", StringComparison.OrdinalIgnoreCase)) fileName += ".sng";
        var finalPath = Path.Combine(songsFolder, fileName);
        var tempPath = Path.Combine(songsFolder, "." + fileName + TempExtension + "-" + Guid.NewGuid().ToString("N"));

        try
        {
            File.Copy(sourceFile, tempPath, overwrite: false);
            var sha256 = Hashing.Sha256File(tempPath);
            if (replacingTrackedChart && File.Exists(finalPath)) File.Replace(tempPath, finalPath, null);
            else File.Move(tempPath, finalPath);
            var info = new FileInfo(finalPath);
            return new InstallResult(fileName, finalPath, sha256, hashStatus ?? "Hash recorded",
                new SngFile { FileName = fileName, FullPath = finalPath, SizeBytes = info.Length, Version = meta.Version, Metadata = meta.Metadata });
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
        }
    }

    /// <summary>Remove a file after a failed move, so a half-written chart is never left in the library.</summary>
    public static void CleanupTemp(string songsFolder)
    {
        if (!Directory.Exists(songsFolder)) return;
        foreach (var f in Directory.EnumerateFiles(songsFolder, "*" + TempExtension + "-*"))
        {
            try { File.Delete(f); } catch { }
        }
    }
}

public sealed record LocalSong(string Path, bool IsFile, SngFile? Metadata, string? Name, string? Artist, string? Charter, string? Problem);
public sealed record LibraryScanResult(List<LocalSong> Songs, List<(string Folder, string Problem)> Problems);

/// <summary>Progress reported while scanning a song folder so a slow scan can show status and be cancelled.</summary>
public sealed record LibraryScanProgress(int SongsFound, int Problems, string CurrentPath);

/// <summary>Scans a Clone Hero Songs folder: .sng files (metadata read only) and song folders (song.ini).</summary>
public static class LibraryScanner
{
    private static readonly string[] AudioExtensions = { ".opus", ".ogg", ".mp3", ".wav", ".flac" };

    public static LibraryScanResult Scan(string songsFolder, CancellationToken cancellationToken = default,
        IProgress<LibraryScanProgress>? progress = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var songs = new List<LocalSong>();
        var problems = new List<(string, string)>();
        if (!Directory.Exists(songsFolder)) return new LibraryScanResult(songs, problems);

        ScanFolder(songsFolder, songs, problems, depth: 0, cancellationToken, progress);
        return new LibraryScanResult(songs, problems);
    }

    private static void ScanFolder(string folder, List<LocalSong> songs, List<(string, string)> problems, int depth,
        CancellationToken cancellationToken, IProgress<LibraryScanProgress>? progress)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (depth > 4) return;
        IEnumerable<string> dirs;
        IEnumerable<string> files;
        try
        {
            dirs = Directory.EnumerateDirectories(folder);
            files = Directory.EnumerateFiles(folder);
        }
        catch (Exception ex)
        {
            problems.Add((folder, "Could not read folder: " + ex.Message));
            progress?.Report(new LibraryScanProgress(songs.Count, problems.Count, folder));
            return;
        }

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (file.EndsWith(".sng", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var meta = SngReader.ReadFile(file);
                    songs.Add(new LocalSong(file, true, meta, meta.Name, meta.Artist, meta.Charter, null));
                }
                catch (Exception ex)
                {
                    problems.Add((file, "Unreadable .sng: " + ex.Message));
                    songs.Add(new LocalSong(file, true, null, Path.GetFileNameWithoutExtension(file), null, null, ex.Message));
                }
                progress?.Report(new LibraryScanProgress(songs.Count, problems.Count, file));
            }
        }

        foreach (var dir in dirs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = Path.GetFileName(dir);
            if (name.StartsWith('.')) continue;
            var ini = Path.Combine(dir, "song.ini");
            var hasChart = File.Exists(Path.Combine(dir, "notes.chart")) || File.Exists(Path.Combine(dir, "notes.mid"));
            var hasAudio = Directory.EnumerateFiles(dir).Any(f => AudioExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()));
            var hasSng = Directory.EnumerateFiles(dir, "*.sng").Any();
            if (File.Exists(ini))
            {
                string text = "";
                try { text = File.ReadAllText(ini, Encoding.UTF8); } catch (Exception ex) { problems.Add((dir, "Unreadable song.ini: " + ex.Message)); }
                var title = Ini.GetValue(text, "song", "name");
                var artist = Ini.GetValue(text, "song", "artist");
                var charter = Ini.GetValue(text, "song", "charter");
                string? problem = null;
                if (!hasChart && !hasSng) problem = "Missing chart file (notes.chart or notes.mid).";
                else if (!hasAudio && !hasSng) problem = "Missing audio file.";
                else if (string.IsNullOrWhiteSpace(title)) problem = "song.ini has no name.";
                if (problem is not null) problems.Add((dir, problem));
                songs.Add(new LocalSong(dir, false, null, string.IsNullOrWhiteSpace(title) ? name : title, artist, charter, problem));
                progress?.Report(new LibraryScanProgress(songs.Count, problems.Count, dir));
            }
            else
            {
                if (hasChart) problems.Add((dir, "Missing song.ini."));
                ScanFolder(dir, songs, problems, depth + 1, cancellationToken, progress);
            }
        }
    }
}
