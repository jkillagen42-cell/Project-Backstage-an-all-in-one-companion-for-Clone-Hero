using System.Text.Json;
using Backstage.Core;
using Microsoft.Win32;

namespace Backstage.Platform;

/// <summary>
/// Finds Clone Hero installs and their data folders. Read-only: it never writes to the game.
/// Order: user override, uninstall registry, known folders (C:\Games, Program Files, LocalAppData\Programs),
/// then Typical data folder. Version comes from Clone Hero_Data\version.json, the registry, or the folder name.
/// </summary>
public static class GameLocator
{
    public sealed record Candidate(string ExePath, string Version, GameVersionSource Source, string? RegistryVersion);

    public static CloneHeroInstall? Detect(string? userOverrideExePath = null)
    {
        var candidates = new List<Candidate>();

        foreach (var exe in DiscoverExePaths(userOverrideExePath))
        {
            var registryVersion = exe.RegistryVersion;
            var dir = Path.GetDirectoryName(exe.ExePath)!;
            var (version, source) = ReadVersion(dir, registryVersion);
            candidates.Add(new Candidate(exe.ExePath, version, source, registryVersion));
        }

        if (candidates.Count == 0)
        {
            // No Clone Hero executable found. Typical data folder may still exist (user data without game).
            return null;
        }

        // A valid user override is an explicit choice and takes precedence over discovery ranking.
        if (!string.IsNullOrWhiteSpace(userOverrideExePath))
        {
            string overridePath;
            try { overridePath = Path.GetFullPath(userOverrideExePath); }
            catch { return null; }
            var selected = candidates.FirstOrDefault(c => c.ExePath.Equals(overridePath, StringComparison.OrdinalIgnoreCase));
            return selected is null ? null : BuildInstall(selected.ExePath, selected.Version, selected.Source);
        }

        // Otherwise prefer the highest version; tie-break: portable installs.
        return candidates
            .Select(c => BuildInstall(c.ExePath, c.Version, c.Source))
            .OrderByDescending(i => CloneHeroVersion.Parse(i.Version))
            .ThenByDescending(i => i.IsPortable)
            .First();
    }

    /// <summary>All installs found, newest first. Useful for diagnostics and tests.</summary>
    public static List<CloneHeroInstall> DetectAll(string? userOverrideExePath = null)
    {
        var list = new List<(CloneHeroInstall, CloneHeroVersion v, int portable)>();
        foreach (var exe in DiscoverExePaths(userOverrideExePath))
        {
            var dir = Path.GetDirectoryName(exe.ExePath)!;
            var (version, source) = ReadVersion(dir, exe.RegistryVersion);
            var install = BuildInstall(exe.ExePath, version, source);
            list.Add((install, CloneHeroVersion.Parse(version), install.IsPortable ? 1 : 0));
        }
        return list.OrderByDescending(x => x.v).ThenByDescending(x => x.portable).Select(x => x.Item1).ToList();
    }

    public sealed record ExeFound(string ExePath, string? RegistryVersion);

    private static IEnumerable<ExeFound> DiscoverExePaths(string? userOverrideExePath)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string? TryAdd(string? path, string? regVersion)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            string full;
            try { full = Path.GetFullPath(path); } catch { return null; }
            if (!File.Exists(full)) return null;
            if (!Path.GetFileName(full).Equals("Clone Hero.exe", StringComparison.OrdinalIgnoreCase)) return null;
            if (!seen.Add(full)) return null;
            return full;
        }

        // 1. User override from config.
        var o = TryAdd(userOverrideExePath, null);
        if (o is not null) yield return new ExeFound(o, null);

        // 2. Uninstall registry entries.
        foreach (var (installLocation, version) in ReadUninstallEntries())
        {
            var p = TryAdd(Path.Combine(installLocation, "Clone Hero.exe"), version);
            if (p is not null) yield return new ExeFound(p, version);
        }

        // 3. Known folders.
        var roots = new List<string>();
        roots.Add(@"C:\Games");
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Clone Hero"));
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Clone Hero"));
        roots.Add(@"C:\Games\Clone Hero");
        var games = @"C:\Games";
        if (Directory.Exists(games))
        {
            try
            {
                foreach (var d in Directory.EnumerateDirectories(games, "*CloneHero*", SearchOption.TopDirectoryOnly))
                    roots.Add(d);
                foreach (var d in Directory.EnumerateDirectories(games, "*Clone Hero*", SearchOption.TopDirectoryOnly))
                    roots.Add(d);
            }
            catch { }
        }
        foreach (var r in roots)
        {
            var p = TryAdd(Path.Combine(r, "Clone Hero.exe"), null);
            if (p is not null) yield return new ExeFound(p, null);
        }
    }

    private static IEnumerable<(string InstallLocation, string? Version)> ReadUninstallEntries()
    {
        var results = new List<(string, string?)>();
        foreach (var view in new[] { RegistryView.Registry64 })
        {
            foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using var key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                    if (key is null) continue;
                    foreach (var sub in key.GetSubKeyNames())
                    {
                        try
                        {
                            using var sk = key.OpenSubKey(sub);
                            var display = sk?.GetValue("DisplayName") as string;
                            if (display is null || !display.Contains("Clone Hero", StringComparison.OrdinalIgnoreCase)) continue;
                            var loc = sk!.GetValue("InstallLocation") as string;
                            if (string.IsNullOrWhiteSpace(loc)) continue;
                            var ver = sk.GetValue("DisplayVersion") as string;
                            results.Add((loc, ver));
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }
        return results;
    }

    /// <summary>Read the game version: version.json first (the real game version), then registry, then folder name.</summary>
    public static (string Version, GameVersionSource Source) ReadVersion(string gameDir, string? registryVersion)
    {
        var versionJson = Path.Combine(gameDir, "Clone Hero_Data", "version.json");
        if (File.Exists(versionJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(versionJson));
                if (doc.RootElement.TryGetProperty("version", out var v) && v.GetString() is { Length: > 0 } s)
                    return (s, GameVersionSource.VersionJson);
            }
            catch { }
        }
        if (!string.IsNullOrWhiteSpace(registryVersion))
            return (registryVersion, GameVersionSource.Registry);
        var name = Path.GetFileName(gameDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var m = System.Text.RegularExpressions.Regex.Match(name ?? "", @"v?(\d+\.\d+(?:\.\d+){0,2}(?:\.\d+)?)");
        if (m.Success) return (m.Groups[1].Value, GameVersionSource.FolderName);
        return ("", GameVersionSource.Unknown);
    }

    private static CloneHeroInstall BuildInstall(string exePath, string version, GameVersionSource source)
    {
        var gameDir = Path.GetDirectoryName(exePath)!;
        var playerData = Path.Combine(gameDir, "PlayerData");
        var isPortable = Directory.Exists(playerData);
        string dataDir;
        if (isPortable)
        {
            dataDir = playerData;
        }
        else
        {
            dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Clone Hero");
        }
        var songsDir = Path.Combine(dataDir, "Songs");
        var settings = Path.Combine(dataDir, "settings.ini");
        var extraPaths = new List<string>();
        if (File.Exists(settings))
        {
            try
            {
                var text = File.ReadAllText(settings);
                foreach (var p in Ini.GetSongPaths(text))
                {
                    try { extraPaths.Add(Environment.ExpandEnvironmentVariables(p)); } catch { }
                }
            }
            catch { }
        }
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var localAppDataParent = Path.GetDirectoryName(localAppData.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? localAppData;
        var scoreDir = isPortable
            ? Path.Combine(gameDir, "GameData")
            : Path.Combine(localAppDataParent, "LocalLow", @"srylain Inc_", "Clone Hero");

        return new CloneHeroInstall
        {
            ExePath = exePath,
            GameDir = gameDir,
            Version = version,
            VersionSource = source,
            IsPortable = isPortable,
            DataDir = dataDir,
            SongsDir = songsDir,
            ExtraSongPaths = extraPaths,
            SettingsIniPath = File.Exists(settings) ? settings : settings,
            ScoreDir = scoreDir,
        };
    }
}
