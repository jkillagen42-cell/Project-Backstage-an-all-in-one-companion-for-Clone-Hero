using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Backstage.Core;

/// <summary>
/// Backstage's local index and history in SQLite. Data stays on the PC.
/// </summary>
public sealed class LibraryStore : IDisposable
{
    public const int SchemaVersion = 1;
    private readonly SqliteConnection _conn;

    private LibraryStore(SqliteConnection conn) { _conn = conn; }

    public static LibraryStore Open(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate }.ToString());
        conn.Open();
        var store = new LibraryStore(conn);
        store.Migrate();
        return store;
    }

    public static LibraryStore OpenInMemory()
    {
        // Shared in-memory database that lives as long as the connection.
        var conn = new SqliteConnection("Data Source=BackstageTest;Mode=Memory;Cache=Shared");
        conn.Open();
        var store = new LibraryStore(conn);
        store.Migrate();
        return store;
    }

    private void Migrate()
    {
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS schema_version (version INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS installed (
                    file_name TEXT PRIMARY KEY,
                    full_path TEXT NOT NULL,
                    md5 TEXT,
                    name TEXT, artist TEXT, album TEXT, genre TEXT, year TEXT, charter TEXT,
                    song_length_ms INTEGER,
                    size_bytes INTEGER NOT NULL,
                    sha256 TEXT,
                    installed_at TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS search_cache (
                    cache_key TEXT PRIMARY KEY,
                    response_json TEXT NOT NULL,
                    cached_at TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS settings_backups (
                    path TEXT PRIMARY KEY,
                    created_at TEXT NOT NULL,
                    source_path TEXT NOT NULL,
                    note TEXT
                );
                CREATE TABLE IF NOT EXISTS kv (key TEXT PRIMARY KEY, value TEXT NOT NULL);
                CREATE INDEX IF NOT EXISTS idx_installed_md5 ON installed(md5);
                CREATE INDEX IF NOT EXISTS idx_installed_md5_nocase ON installed(md5 COLLATE NOCASE);
                """;
            cmd.ExecuteNonQuery();
        }
        if (GetKv("schema_version") is null)
        {
            SetKv("schema_version", SchemaVersion.ToString());
        }
    }

    public void UpsertInstalled(InstalledChart c)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO installed (file_name, full_path, md5, name, artist, album, genre, year, charter, song_length_ms, size_bytes, sha256, installed_at)
            VALUES ($f,$p,$md,$n,$ar,$al,$g,$y,$c,$l,$s,$h,$t)
            ON CONFLICT(file_name) DO UPDATE SET
              full_path=$p, md5=$md, name=$n, artist=$ar, album=$al, genre=$g, year=$y, charter=$c,
              song_length_ms=$l, size_bytes=$s, sha256=$h, installed_at=$t
            """;
        cmd.Parameters.AddWithValue("$f", c.FileName);
        cmd.Parameters.AddWithValue("$p", c.FullPath);
        cmd.Parameters.AddWithValue("$md", (object?)c.Md5 ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$n", (object?)c.Name ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ar", (object?)c.Artist ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$al", (object?)c.Album ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$g", (object?)c.Genre ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$y", (object?)c.Year ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$c", (object?)c.Charter ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$l", (object?)c.SongLengthMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$s", c.SizeBytes);
        cmd.Parameters.AddWithValue("$h", (object?)c.Sha256 ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$t", c.InstalledAt.ToString("o"));
        cmd.ExecuteNonQuery();
    }

    public List<InstalledChart> GetInstalled()
    {
        var list = new List<InstalledChart>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT file_name, full_path, md5, name, artist, album, genre, year, charter, song_length_ms, size_bytes, sha256, installed_at FROM installed ORDER BY name COLLATE NOCASE, file_name";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new InstalledChart
            {
                FileName = r.GetString(0),
                FullPath = r.GetString(1),
                Md5 = r.IsDBNull(2) ? null : r.GetString(2),
                Name = r.IsDBNull(3) ? null : r.GetString(3),
                Artist = r.IsDBNull(4) ? null : r.GetString(4),
                Album = r.IsDBNull(5) ? null : r.GetString(5),
                Genre = r.IsDBNull(6) ? null : r.GetString(6),
                Year = r.IsDBNull(7) ? null : r.GetString(7),
                Charter = r.IsDBNull(8) ? null : r.GetString(8),
                SongLengthMs = r.IsDBNull(9) ? null : r.GetInt64(9),
                SizeBytes = r.GetInt64(10),
                Sha256 = r.IsDBNull(11) ? null : r.GetString(11),
                InstalledAt = DateTimeOffset.TryParse(r.GetString(12), out var t) ? t : DateTimeOffset.MinValue,
            });
        }
        return list;
    }

    public InstalledChart? FindByMd5(string md5)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT file_name, full_path, md5, name, artist, album, genre, year, charter, song_length_ms, size_bytes, sha256, installed_at FROM installed WHERE md5 COLLATE NOCASE = $md COLLATE NOCASE ORDER BY name COLLATE NOCASE, file_name LIMIT 1";
        cmd.Parameters.AddWithValue("$md", md5);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new InstalledChart
        {
            FileName = r.GetString(0),
            FullPath = r.GetString(1),
            Md5 = r.IsDBNull(2) ? null : r.GetString(2),
            Name = r.IsDBNull(3) ? null : r.GetString(3),
            Artist = r.IsDBNull(4) ? null : r.GetString(4),
            Album = r.IsDBNull(5) ? null : r.GetString(5),
            Genre = r.IsDBNull(6) ? null : r.GetString(6),
            Year = r.IsDBNull(7) ? null : r.GetString(7),
            Charter = r.IsDBNull(8) ? null : r.GetString(8),
            SongLengthMs = r.IsDBNull(9) ? null : r.GetInt64(9),
            SizeBytes = r.GetInt64(10),
            Sha256 = r.IsDBNull(11) ? null : r.GetString(11),
            InstalledAt = DateTimeOffset.TryParse(r.GetString(12), out var installedAt) ? installedAt : DateTimeOffset.MinValue,
        };
    }

    public void RemoveInstalled(string fileName)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "DELETE FROM installed WHERE file_name = $f";
        cmd.Parameters.AddWithValue("$f", fileName);
        cmd.ExecuteNonQuery();
    }

    public void PutSearchCache(string key, string json, DateTimeOffset now)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "INSERT INTO search_cache (cache_key, response_json, cached_at) VALUES ($k,$j,$t) ON CONFLICT(cache_key) DO UPDATE SET response_json=$j, cached_at=$t";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$j", json);
        cmd.Parameters.AddWithValue("$t", now.ToString("o"));
        cmd.ExecuteNonQuery();
    }

    public (string Json, DateTimeOffset CachedAt)? GetSearchCache(string key)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT response_json, cached_at FROM search_cache WHERE cache_key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return (r.GetString(0), DateTimeOffset.TryParse(r.GetString(1), out var t) ? t : DateTimeOffset.MinValue);
    }

    public void AddSettingsBackup(string path, DateTimeOffset createdAt, string sourcePath, string? note)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "INSERT INTO settings_backups (path, created_at, source_path, note) VALUES ($p,$t,$s,$n) ON CONFLICT(path) DO UPDATE SET created_at=$t, source_path=$s, note=$n";
        cmd.Parameters.AddWithValue("$p", path);
        cmd.Parameters.AddWithValue("$t", createdAt.ToString("o"));
        cmd.Parameters.AddWithValue("$s", sourcePath);
        cmd.Parameters.AddWithValue("$n", (object?)note ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public List<(string Path, DateTimeOffset CreatedAt, string SourcePath, string? Note)> GetSettingsBackups()
    {
        var list = new List<(string, DateTimeOffset, string, string?)>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT path, created_at, source_path, note FROM settings_backups ORDER BY created_at DESC";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add((r.GetString(0), DateTimeOffset.TryParse(r.GetString(1), out var t) ? t : DateTimeOffset.MinValue, r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)));
        }
        return list;
    }

    public string? GetKv(string key)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM kv WHERE key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as string;
    }

    public void SetKv(string key, string value)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "INSERT INTO kv (key, value) VALUES ($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    public void Dispose()
    {
        _conn.Dispose();
    }
}

/// <summary>Backstage's own settings in %LOCALAPPDATA%\Backstage\config.json.</summary>
public sealed class BackstageConfig
{
    public int Version { get; set; } = 1;
    public string? CloneHeroExePath { get; set; }
    public string? SongsFolderOverride { get; set; }
    public string GuitarModel { get; set; } = "Jaguar";
    public bool ShowNoVideoOption { get; set; } = true;
    public string UpdateChannel { get; set; } = "stable";
    public DateTimeOffset? LastUpdateCheck { get; set; }
    public string? KnownGoodVersion { get; set; }
    /// <summary>Chosen Pocket Remix Studio desktop executable, used by the Launch action.</summary>
    public string? PocketRemixExecutable { get; set; }
    /// <summary>One-click Performance Session startup preferences; additive, older configs load defaults.</summary>
    public PerformanceSessionPreferences PerformanceSession { get; set; } = new();
}

public sealed class SettingsStore
{
    private readonly string _path;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public SettingsStore(string path) { _path = path; }

    public string ConfigPath => _path;

    public BackstageConfig Load()
    {
        try
        {
            if (!File.Exists(_path)) return new BackstageConfig();
            var json = File.ReadAllText(_path);
            var config = JsonSerializer.Deserialize<BackstageConfig>(json, Options) ?? new BackstageConfig();
            config.PerformanceSession ??= new PerformanceSessionPreferences();
            config.PerformanceSession.Normalize();
            return config;
        }
        catch
        {
            // A corrupt config must never stop the app. Keep a copy and start fresh.
            try { if (File.Exists(_path)) File.Copy(_path, _path + ".bak-" + DateTimeOffset.UtcNow.ToUnixTimeSeconds(), overwrite: true); } catch { }
            return new BackstageConfig();
        }
    }

    public void Save(BackstageConfig config)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(_path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        config.PerformanceSession ??= new PerformanceSessionPreferences();
        config.PerformanceSession.Normalize();
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(config, Options));
        if (File.Exists(_path)) File.Replace(tmp, _path, null);
        else File.Move(tmp, _path);
    }
}
