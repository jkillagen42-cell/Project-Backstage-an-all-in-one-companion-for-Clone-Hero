namespace Backstage.Core;

public static class BackstagePaths
{
    /// <summary>%LOCALAPPDATA%\Backstage — Backstage's own data, kept across app updates.</summary>
    public static string DataRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Backstage");

    public static string ConfigFile => Path.Combine(DataRoot, "config.json");
    public static string DatabaseFile => Path.Combine(DataRoot, "library.db");
    public static string DownloadsDir => Path.Combine(DataRoot, "downloads");
    public static string SettingsBackupsDir => Path.Combine(DataRoot, "backups", "settings");
    public static string CacheImagesDir => Path.Combine(DataRoot, "cache", "images");
    public static string LogsDir => Path.Combine(DataRoot, "logs");
    public static string ControllersDir => Path.Combine(DataRoot, "controllers");
    public static string ControllerProfilesFile => Path.Combine(ControllersDir, "profiles.json");
    public static string MidiProfileFile => Path.Combine(ControllersDir, "midi-profile.json");
    public static string GhostDir => Path.Combine(DataRoot, "ghost");
    public static string GhostTokenFile => Path.Combine(GhostDir, "token");
    public static string GhostSessionFile => Path.Combine(GhostDir, "session.json");
    /// <summary>Backstage's prepared copies of the one active Clone Hero chart's audio stems.</summary>
    public static string PreparedSongsDir => Path.Combine(GhostDir, "songs");
    public static string SessionStateFile => Path.Combine(DataRoot, "session.json");
    public static string SessionPresetsFile => Path.Combine(DataRoot, "sessions", "presets.json");
    public static string PocketRemixDir => Path.Combine(DataRoot, "pocket-remix");
}

public enum GameVersionSource { VersionJson, Registry, FolderName, Unknown }

public sealed class CloneHeroInstall
{
    public string ExePath { get; init; } = "";
    public string GameDir { get; init; } = "";
    public string Version { get; init; } = "";
    public GameVersionSource VersionSource { get; init; }
    public bool IsPortable { get; init; }
    public string DataDir { get; init; } = "";
    public string SongsDir { get; init; } = "";
    public List<string> ExtraSongPaths { get; init; } = new();
    public string? SettingsIniPath { get; init; }
    public string? ScoreDir { get; init; }
    public bool MeetsNativeGuitarGate => CloneHeroVersion.Parse(Version) >= CloneHeroVersion.NativeGuitarMinimum;

    public string Mode => IsPortable ? "Portable" : "Typical";
}

/// <summary>Version helpers. Clone Hero version comes from Clone Hero_Data\version.json, the registry, or the folder name.</summary>
public readonly record struct CloneHeroVersion(int Major, int Minor, int Patch, int Build) : IComparable<CloneHeroVersion>
{
    public static readonly CloneHeroVersion NativeGuitarMinimum = new(1, 1, 0, 0);

    public static CloneHeroVersion Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return default;
        var t = text.Trim().TrimStart('v', 'V');
        int cut = 0;
        while (cut < t.Length && (char.IsDigit(t[cut]) || t[cut] == '.')) cut++;
        var parts = t[..cut].Split('.', StringSplitOptions.RemoveEmptyEntries);
        int P(int i) => i < parts.Length && int.TryParse(parts[i], out var v) ? v : 0;
        return new CloneHeroVersion(P(0), P(1), P(2), P(3));
    }

    public int CompareTo(CloneHeroVersion other)
    {
        int c = Major.CompareTo(other.Major); if (c != 0) return c;
        c = Minor.CompareTo(other.Minor); if (c != 0) return c;
        c = Patch.CompareTo(other.Patch); if (c != 0) return c;
        return Build.CompareTo(other.Build);
    }
    public static bool operator >=(CloneHeroVersion a, CloneHeroVersion b) => a.CompareTo(b) >= 0;
    public static bool operator <=(CloneHeroVersion a, CloneHeroVersion b) => a.CompareTo(b) <= 0;
    public static bool operator >(CloneHeroVersion a, CloneHeroVersion b) => a.CompareTo(b) > 0;
    public static bool operator <(CloneHeroVersion a, CloneHeroVersion b) => a.CompareTo(b) < 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}.{Build}";
}

public static class DeviceStates
{
    public const string AdapterMissing = "Adapter missing";
    public const string AdapterNotReady = "Adapter not ready";
    public const string AdapterOk = "Adapter OK";
    public const string GuitarUnknown = "Guitar not verified";
}

public sealed record AdapterStatus(string State, string? FriendlyName, string? InstanceId, string? Status, string Message)
{
    public bool IsOk => State == DeviceStates.AdapterOk;
}

public sealed record DiagnosticCheck(string Name, string Status, string Detail, bool IsBlocking = false);

public static class DiagnosticsRules
{
    public const string AdapterHardwareIdFragment = "VID_045E&PID_02FE";

    public static List<DiagnosticCheck> Evaluate(CloneHeroInstall? install, AdapterStatus adapter, int librarySongs)
    {
        var list = new List<DiagnosticCheck>();

        if (install is null)
        {
            list.Add(new DiagnosticCheck("Clone Hero", "FAIL", "Clone Hero was not found. Install it from clonehero.net or pick its folder in Settings.", true));
        }
        else
        {
            list.Add(new DiagnosticCheck("Clone Hero install", "OK", $"{install.ExePath} (v{install.Version}, {install.Mode} mode, version from {install.VersionSource})"));
            list.Add(new DiagnosticCheck("Clone Hero version gate", install.MeetsNativeGuitarGate ? "OK" : "WARN",
                install.MeetsNativeGuitarGate ? "v1.1 or newer: native Xbox One guitar support is available." : $"v{install.Version} is older than 1.1.0: no native Xbox One guitar support. Update Clone Hero."));
            bool writable = IsWritable(install.SongsDir);
            list.Add(new DiagnosticCheck("Songs folder", writable ? "OK" : "FAIL",
                writable ? install.SongsDir + " is writable." : install.SongsDir + " is not writable by this user. Use a portable install in a user folder.", !writable));
            list.Add(new DiagnosticCheck("Settings file", install.SettingsIniPath is not null && File.Exists(install.SettingsIniPath) ? "OK" : "INFO",
                install.SettingsIniPath is not null && File.Exists(install.SettingsIniPath) ? install.SettingsIniPath : "No settings.ini found yet. Clone Hero creates it on first run."));
        }

        var adapterStatus = adapter.State switch
        {
            DeviceStates.AdapterOk => "OK",
            DeviceStates.AdapterNotReady => "WARN",
            _ => "INFO",
        };
        list.Add(new DiagnosticCheck("Xbox Wireless Adapter", adapterStatus, adapter.Message));
        list.Add(new DiagnosticCheck("Guitar input", "UNVERIFIED", "Paired-guitar detection and native mapping are not verified. Use Clone Hero's input viewer to check each control."));
        list.Add(new DiagnosticCheck("Library", "INFO", librarySongs == 1 ? "1 song file found." : $"{librarySongs} song files found."));
        return list;
    }

    private static bool IsWritable(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, ".backstage-write-test-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

public static class VersionText
{
    /// <summary>
    /// Compare two dotted version strings numerically. Non-numeric suffixes are ignored.
    /// Returns &lt;0 if a &lt; b, 0 if equal, &gt;0 if a &gt; b.
    /// </summary>
    public static int Compare(string? a, string? b)
    {
        var pa = Parts(a);
        var pb = Parts(b);
        int n = Math.Max(pa.Length, pb.Length);
        for (int i = 0; i < n; i++)
        {
            int x = i < pa.Length ? pa[i] : 0;
            int y = i < pb.Length ? pb[i] : 0;
            if (x != y) return x.CompareTo(y);
        }
        return 0;
    }

    private static int[] Parts(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return new[] { 0 };
        var t = v.Trim().TrimStart('v', 'V');
        var dash = t.IndexOf('-');
        if (dash >= 0) t = t[..dash];
        return t.Split('.', StringSplitOptions.RemoveEmptyEntries).Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
    }
}

public static class ReleaseSelection
{
    /// <summary>Pick the newest version from a list of version strings (Velopack semantics: higher is newer).</summary>
    public static string? Latest(IEnumerable<string> versions)
    {
        string? best = null;
        foreach (var v in versions)
        {
            if (string.IsNullOrWhiteSpace(v)) continue;
            if (best is null || VersionText.Compare(v, best) > 0) best = v;
        }
        return best;
    }

    /// <summary>True when the remote version is newer than the installed one.</summary>
    public static bool IsUpdate(string? installed, string remote)
        => !string.IsNullOrWhiteSpace(remote) && VersionText.Compare(remote, installed) > 0;

    /// <summary>True when the target is older than the installed version (a downgrade / rollback).</summary>
    public static bool IsDowngrade(string? installed, string target)
        => !string.IsNullOrWhiteSpace(target) && VersionText.Compare(target, installed) < 0;
}
