using System.Text.Json;
using System.Text.Json.Serialization;
using Backstage.Core.GhostPerformer;

namespace Backstage.Core;

/// <summary>
/// The published description of a running Ghost Performer loopback host. Pocket Remix Studio (or
/// any local client) reads this file to discover the address and token file without a manual copy.
/// It binds 127.0.0.1 only; nothing here is reachable from another machine.
/// </summary>
public sealed record GhostSessionRecord(
    string Protocol,
    string BaseUrl,
    string TokenFile,
    string Host,
    long StartedAtUnixMs);

/// <summary>
/// Reads and writes the Ghost Performer session descriptor in Backstage's own data folder.
/// The write is atomic and user-only on Unix. The token stays in its separate token file.
/// </summary>
public static class GhostSessionStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        // Pocket Remix Studio's desktop main process reads camelCase keys (protocol, baseUrl,
        // tokenFile). Backstage also reads old PascalCase records from earlier builds.
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static GhostSessionRecord Write(string sessionPath, string tokenFilePath, string baseUrl, string? host = null)
    {
        if (string.IsNullOrWhiteSpace(sessionPath)) throw new ArgumentException("Session path is required.", nameof(sessionPath));
        if (!IsLoopbackBaseUrl(baseUrl))
            throw new ArgumentException("The Ghost Performer API must use a loopback http://127.0.0.1 address.", nameof(baseUrl));
        var record = new GhostSessionRecord(
            GhostPerformanceSession.Protocol,
            baseUrl.TrimEnd('/'),
            tokenFilePath ?? "",
            string.IsNullOrWhiteSpace(host) ? Environment.MachineName : host!.Trim(),
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        var full = Path.GetFullPath(sessionPath);
        var dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = full + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(record, Options));
        if (File.Exists(full)) File.Replace(tmp, full, null);
        else File.Move(tmp, full);
        RestrictToUser(full);
        return record;
    }

    public static GhostSessionRecord? Read(string sessionPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(sessionPath) || !File.Exists(sessionPath)) return null;
            var record = JsonSerializer.Deserialize<GhostSessionRecord>(File.ReadAllText(sessionPath), Options);
            if (record is null) return null;
            if (!string.Equals(record.Protocol, GhostPerformanceSession.Protocol, StringComparison.Ordinal)) return null;
            if (!IsLoopbackBaseUrl(record.BaseUrl)) return null;
            return record with { BaseUrl = record.BaseUrl.TrimEnd('/') };
        }
        catch
        {
            return null;
        }
    }

    public static bool Delete(string sessionPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(sessionPath) || !File.Exists(sessionPath)) return false;
            File.Delete(sessionPath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>True only for http:// URLs whose host is the loopback address.</summary>
    public static bool IsLoopbackBaseUrl(string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl)) return false;
        if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)) return false;
        return uri.Host is "127.0.0.1" or "localhost" or "[::1]" or "::1";
    }

    private static void RestrictToUser(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
    }
}

/// <summary>
/// One saved performance session preset: controller model, controller and MIDI profiles, audio
/// input and output, routing policy, MIDI device identity, latency offset, loopback API start-up
/// and the Pocket Remix Studio launch target. Last-known device state is stored separately from
/// the verified current state so a preset never claims hardware that is not present.
/// </summary>
public sealed class PerformanceSessionPreset
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string ControllerModel { get; set; } = "Jaguar";
    public ControllerConnectionPath Path { get; set; } = ControllerConnectionPath.NativeCloneHero;
    public string? ControllerProfileId { get; set; }
    public string? MidiProfileId { get; set; }
    /// <summary>Stable Windows MIDI input identity (winmm key) chosen for this session.</summary>
    public string? MidiDeviceKey { get; set; }
    /// <summary>Whether Backstage should reconnect the saved MIDI device automatically.</summary>
    public bool AutoReconnectMidi { get; set; } = true;
    public string? AudioInputDeviceId { get; set; }
    public string OutputDeviceId { get; set; } = "speakers";
    /// <summary>Playback-ownership policy name; "single-owner" is the only supported value today.</summary>
    public string RoutingPolicy { get; set; } = "single-owner";
    public bool AvoidDuplicatePlayback { get; set; } = true;
    /// <summary>User latency offset in milliseconds; never presented as a measured value.</summary>
    public double UserOffsetMs { get; set; }
    public bool AutoStartLoopbackApi { get; set; } = true;
    public bool LaunchPocketRemix { get; set; }
    public bool PocketRemixIntegration { get; set; } = true;
    public string? PocketRemixExecutable { get; set; }
    public string? CloneHeroExePath { get; set; }
    public string? Notes { get; set; }
    /// <summary>Device state as it was last seen when the session was saved. Always stale data.</summary>
    public List<SessionDeviceMemory> LastKnownDevices { get; set; } = new();
}

public sealed record SessionDeviceMemory(string DeviceId, string Name, string LastState, string LastSeenUtc);

public static class PerformanceSessionCodec
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(PerformanceSessionPreset preset) => JsonSerializer.Serialize(preset, Options);

    public static PerformanceSessionPreset Deserialize(string json)
    {
        try
        {
            var preset = JsonSerializer.Deserialize<PerformanceSessionPreset>(json, Options)
                ?? throw new InvalidDataException("Session preset JSON is empty.");
            preset.Name = preset.Name?.Trim() ?? "";
            preset.Notes = string.IsNullOrWhiteSpace(preset.Notes) ? null : preset.Notes.Trim();
            preset.ControllerProfileId = string.IsNullOrWhiteSpace(preset.ControllerProfileId) ? null : preset.ControllerProfileId.Trim();
            preset.MidiProfileId = string.IsNullOrWhiteSpace(preset.MidiProfileId) ? null : preset.MidiProfileId.Trim();
            preset.MidiDeviceKey = string.IsNullOrWhiteSpace(preset.MidiDeviceKey) ? null : preset.MidiDeviceKey.Trim();
            preset.AudioInputDeviceId = string.IsNullOrWhiteSpace(preset.AudioInputDeviceId) ? null : preset.AudioInputDeviceId.Trim();
            preset.PocketRemixExecutable = string.IsNullOrWhiteSpace(preset.PocketRemixExecutable) ? null : preset.PocketRemixExecutable.Trim();
            preset.CloneHeroExePath = string.IsNullOrWhiteSpace(preset.CloneHeroExePath) ? null : preset.CloneHeroExePath.Trim();
            preset.RoutingPolicy = string.IsNullOrWhiteSpace(preset.RoutingPolicy) ? "single-owner" : preset.RoutingPolicy.Trim();
            preset.LastKnownDevices ??= new List<SessionDeviceMemory>();
            return preset;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Session preset JSON is invalid: " + ex.Message, ex);
        }
    }

    public static IReadOnlyList<string> Validate(PerformanceSessionPreset? preset)
    {
        var problems = new List<string>();
        if (preset is null) { problems.Add("Preset is required."); return problems; }
        if (string.IsNullOrWhiteSpace(preset.Id)) problems.Add("Preset id is required.");
        if (string.IsNullOrWhiteSpace(preset.Name)) problems.Add("Preset name is required.");
        if (!Enum.IsDefined(preset.Path)) problems.Add("Connection path is not valid.");
        if (string.IsNullOrWhiteSpace(preset.OutputDeviceId)) problems.Add("Output device id is required.");
        if (string.IsNullOrWhiteSpace(preset.RoutingPolicy)) problems.Add("Routing policy is required.");
        if (!double.IsFinite(preset.UserOffsetMs) || Math.Abs(preset.UserOffsetMs) > 5000)
            problems.Add("User offset must be between -5000 and 5000 milliseconds.");
        if (!ControllerCatalog.DisplayNames.Contains(preset.ControllerModel ?? "", StringComparer.Ordinal))
            problems.Add("Controller model is not a known Controller Center model.");
        return problems;
    }
}

/// <summary>
/// Saved performance session presets in Backstage's own data folder. The write is atomic and a
/// corrupt file is backed up rather than blocking the app.
/// </summary>
public sealed class PerformanceSessionStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    private readonly List<PerformanceSessionPreset> _presets = new();

    public PerformanceSessionStore(string path)
    {
        _path = path;
        Load();
    }

    public string FilePath => _path;

    public IReadOnlyList<PerformanceSessionPreset> Presets => _presets.ToList();

    public void Load()
    {
        _presets.Clear();
        try
        {
            if (!File.Exists(_path)) return;
            var list = JsonSerializer.Deserialize<List<PerformanceSessionPreset>>(File.ReadAllText(_path), Options);
            if (list is null) return;
            foreach (var preset in list)
            {
                if (string.IsNullOrWhiteSpace(preset.Id) || string.IsNullOrWhiteSpace(preset.Name)) continue;
                _presets.RemoveAll(p => string.Equals(p.Id, preset.Id, StringComparison.Ordinal));
                _presets.Add(preset);
            }
        }
        catch
        {
            try
            {
                if (File.Exists(_path))
                    File.Copy(_path, _path + ".bak-" + DateTimeOffset.UtcNow.ToUnixTimeSeconds(), overwrite: true);
            }
            catch { }
            _presets.Clear();
        }
    }

    public void Save(PerformanceSessionPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        var problems = PerformanceSessionCodec.Validate(preset);
        if (problems.Count > 0) throw new InvalidDataException(string.Join(" ", problems));
        _presets.RemoveAll(p => string.Equals(p.Id, preset.Id, StringComparison.Ordinal));
        _presets.Add(preset);
        Write();
    }

    public bool Remove(string id)
    {
        if (_presets.RemoveAll(p => string.Equals(p.Id, id, StringComparison.Ordinal)) == 0) return false;
        Write();
        return true;
    }

    public PerformanceSessionPreset? Find(string id) =>
        _presets.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.Ordinal));

    private void Write()
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(_path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_presets, Options));
        if (File.Exists(_path)) File.Replace(tmp, _path, null);
        else File.Move(tmp, _path);
    }
}
