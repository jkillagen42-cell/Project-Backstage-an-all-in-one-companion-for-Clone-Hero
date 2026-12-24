using System.Text.Json;
using System.Text.Json.Serialization;

namespace Backstage.Core.GhostPerformer;

public sealed record GhostSongMetadata(
    string? Name,
    string? Artist,
    string? Charter,
    string? Md5);

public sealed record GhostDeviceState(
    string Id,
    string Name,
    string Manufacturer,
    bool IsVirtual,
    bool IsConnected,
    string? ProfileId);

public enum PerformanceSyncStatus
{
    WaitingForSong,
    Loading,
    Ready,
    Synchronizing,
    Synchronized,
    ManualSynchronization,
    ConnectionLost,
}

public enum PerformanceRoutingMode
{
    NormalCloneHero,
    LiveRemixPerformance,
    Monitoring,
}

/// <summary>One original or combined audio file of the prepared Clone Hero chart.</summary>
public sealed record GhostStem(
    string Id,
    string Key,
    string Label,
    string FileName,
    string MimeType,
    long SizeBytes,
    bool IsCombinedMix);

/// <summary>A Clone Hero chart prepared for Pocket Remix Studio. It contains metadata only, never audio bytes.</summary>
public sealed record GhostPreparedSong(
    string SongId,
    string Title,
    string? Artist,
    string? Album,
    string? Charter,
    string? Year,
    string? Genre,
    long? DurationMs,
    string SourceKind,
    string ChartHash,
    string? ChartFileName,
    IReadOnlyList<GhostStem> Stems,
    bool IsCombinedMix,
    string? Note);

/// <summary>Playback state that Pocket Remix Studio reports for its own transport. This is never a Clone Hero clock.</summary>
public sealed record GhostPocketRemixTransport(
    bool Connected,
    string? SongId,
    bool IsPlaying,
    bool Ended,
    double PositionMs,
    double DurationMs,
    double LatencyOffsetMs,
    string ClockSource,
    long UpdatedUnixMs);

public sealed record GhostPerformanceState(
    PerformanceSyncStatus SyncStatus,
    PerformanceRoutingMode RoutingMode,
    GhostPreparedSong? Song,
    GhostPocketRemixTransport? PocketRemix,
    string Note,
    long UpdatedUnixMs);

public sealed record GhostStateSnapshot(
    string Protocol,
    GhostSongMetadata Song,
    SyncEstimate Clock,
    AudioRouteDecision Route,
    IReadOnlyList<GhostDeviceState> Devices,
    GhostPerformanceState? Performance = null);

/// <summary>A scanned Clone Hero chart that can be prepared manually when automatic detection is unavailable.</summary>
public sealed record GhostSongCandidate(
    string SongId,
    string Title,
    string? Artist,
    string? Album,
    string? Charter,
    string? Year,
    string SourceKind,
    string ChartHash,
    int StemCount,
    bool IsCombinedMix,
    string SourceLabel);

public sealed record GhostSongSelection(bool Ok, GhostPreparedSong? Song, string Detail);

public sealed record GhostStemContent(Stream Stream, string ContentType, long Length);

/// <summary>
/// Bridge implemented by Backstage's song coordinator. The loopback host uses it to list and prepare
/// Clone Hero charts and to open the prepared stem audio that Pocket Remix Studio requests locally.
/// Only the prepared song's own stems can be opened; no arbitrary path is accepted.
/// </summary>
public interface IGhostPerformanceBridge
{
    GhostPreparedSong? CurrentSong { get; }
    IReadOnlyList<GhostSongCandidate> ListCandidates();
    Task<GhostSongSelection> SelectSongAsync(string songId, CancellationToken ct);
    Task<GhostStemContent?> OpenStemAsync(string songId, string stemId, CancellationToken ct);
    void UpdateRoutingMode(PerformanceRoutingMode mode);
    GhostPerformanceState ReportTransport(GhostPocketRemixTransport transport);
}

public static class GhostApiCodec
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(GhostStateSnapshot snapshot) => JsonSerializer.Serialize(snapshot, Options);
}

/// <summary>
/// One in-process Ghost Performer session for the planned loopback API. It combines the playback
/// clock, MIDI routing, song metadata and audio-route claims into a versioned JSON snapshot.
/// This is the protocol model only; the HTTP host and token file are not built yet.
/// </summary>
public sealed class GhostPerformanceSession
{
    public const string Protocol = "ghost/v1";

    private readonly GhostPerformanceClock _clock;
    private readonly MidiPerformanceEngine _midi;
    private readonly Dictionary<string, AudioRouteClaim> _routeClaims = new(StringComparer.Ordinal);
    private readonly Func<double> _monotonicMs;
    private GhostSongMetadata _song = new(null, null, null, null);
    private string _outputDeviceId = "";
    private GhostPerformanceState _performance;

    public GhostPerformanceSession(Func<double>? monotonicMs = null)
    {
        _monotonicMs = monotonicMs ?? DefaultMonotonicMs;
        _clock = new GhostPerformanceClock(monotonicMs);
        _midi = new MidiPerformanceEngine();
        _performance = new GhostPerformanceState(
            PerformanceSyncStatus.WaitingForSong,
            PerformanceRoutingMode.NormalCloneHero,
            null,
            null,
            "Waiting for a Clone Hero song. Clone Hero exports song metadata only and does not report playback position.",
            NowUnixMs());
    }

    private static double DefaultMonotonicMs() =>
        System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

    private static long NowUnixMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>Raised whenever the performance bridge state changes (song, sync status, routing mode or reported transport).</summary>
    public event Action<GhostPerformanceState>? PerformanceChanged;

    public GhostPerformanceState Performance => _performance;

    /// <summary>Updates the shared performance state, keeps song metadata in sync and raises PerformanceChanged.</summary>
    public GhostPerformanceState SetPerformance(PerformanceSyncStatus status, GhostPreparedSong? song, string note,
        PerformanceRoutingMode? routingMode = null)
    {
        var mode = routingMode ?? _performance.RoutingMode;
        var normalizedNote = string.IsNullOrWhiteSpace(note) ? "" : note.Trim();
        _performance = new GhostPerformanceState(status, mode, song, _performance.PocketRemix, normalizedNote, NowUnixMs());
        if (song is not null) SetSong(song.Title, song.Artist, song.Charter, song.ChartHash);
        else _song = new GhostSongMetadata(null, null, null, null);
        PerformanceChanged?.Invoke(_performance);
        return _performance;
    }

    public GhostPerformanceState SetRoutingMode(PerformanceRoutingMode mode)
    {
        var status = _performance.SyncStatus;
        var note = _performance.Note;
        if (mode != PerformanceRoutingMode.LiveRemixPerformance)
        {
            if (status is PerformanceSyncStatus.ManualSynchronization or PerformanceSyncStatus.Synchronizing or PerformanceSyncStatus.Synchronized)
                status = _performance.Song is null ? PerformanceSyncStatus.WaitingForSong : PerformanceSyncStatus.Ready;
            note = mode == PerformanceRoutingMode.NormalCloneHero
                ? "Normal Clone Hero: Clone Hero owns playback. Pocket Remix stays paused and muted and does not play the song. Clone Hero playback position is not reported."
                : "Monitoring: Backstage only monitors status and audio levels. Pocket Remix stays paused and muted and does not play the song.";
        }
        else
        {
            note = "Live Remix Performance: Pocket Remix may play the loaded chart stems. Clone Hero does not report playback position, so use manual synchronization and set Clone Hero's song/instrument music volumes to 0 in Clone Hero's own settings to avoid two copies.";
        }
        _performance = _performance with { RoutingMode = mode, SyncStatus = status, Note = string.IsNullOrWhiteSpace(note) ? _performance.Note : note, UpdatedUnixMs = NowUnixMs() };
        PerformanceChanged?.Invoke(_performance);
        return _performance;
    }

    /// <summary>Stores the transport state reported by Pocket Remix for its own playback (never a Clone Hero clock).</summary>
    public GhostPerformanceState ReportPocketTransport(GhostPocketRemixTransport transport)
    {
        ArgumentNullException.ThrowIfNull(transport);
        var song = _performance.Song;
        var mode = _performance.RoutingMode;
        var status = _performance.SyncStatus;
        var note = _performance.Note;
        if (!transport.Connected)
        {
            if (song is not null)
            {
                status = PerformanceSyncStatus.ConnectionLost;
                note = "Pocket Remix Studio reported that it lost its Backstage connection. Reconnect it, then use manual synchronization again.";
            }
        }
        else if (song is not null)
        {
            if (mode == PerformanceRoutingMode.LiveRemixPerformance && transport.IsPlaying)
            {
                status = PerformanceSyncStatus.ManualSynchronization;
                note = "Pocket Remix reports playback of the prepared chart stems under manual synchronization. Clone Hero does not report position, so no automatic sync accuracy is claimed.";
            }
            else if (status is PerformanceSyncStatus.ConnectionLost or PerformanceSyncStatus.ManualSynchronization or PerformanceSyncStatus.Synchronizing or PerformanceSyncStatus.Synchronized)
            {
                status = PerformanceSyncStatus.Ready;
                note = transport.Ended
                    ? "Pocket Remix reports that playback reached the end of the song."
                    : "Pocket Remix is paused or stopped. Ready for a manual synchronized start.";
            }
        }
        _performance = new GhostPerformanceState(status, mode, song, transport, note, NowUnixMs());
        PerformanceChanged?.Invoke(_performance);
        return _performance;
    }

    public GhostPerformanceClock Clock => _clock;

    public MidiPerformanceEngine Midi => _midi;

    public GhostSongMetadata Song => _song;

    public void SetSong(string? name, string? artist, string? charter, string? md5) =>
        _song = new GhostSongMetadata(
            string.IsNullOrWhiteSpace(name) ? null : name.Trim(),
            string.IsNullOrWhiteSpace(artist) ? null : artist.Trim(),
            string.IsNullOrWhiteSpace(charter) ? null : charter.Trim(),
            string.IsNullOrWhiteSpace(md5) ? null : md5.Trim());

    public bool Anchor(double positionMs, SyncSource source, double confidence, double? monotonicMs = null) =>
        _clock.Anchor(positionMs, source, confidence, monotonicMs);

    public bool ManualCorrection(double positionMs, double? monotonicMs = null) =>
        _clock.ApplyManualCorrection(positionMs, monotonicMs);

    /// <summary>
    /// Anchors from a synthetic or captured audio correlation. The reference window start is a
    /// known chart position; the measured lag is added to it. A weak match is not used.
    /// </summary>
    public CorrelationResult AnchorFromCorrelation(double referencePositionMs, ReadOnlySpan<float> reference,
        ReadOnlySpan<float> capture, int sampleRate, int maxLagSamples, double? monotonicMs = null)
    {
        var result = AudioSyncProbe.FindLag(reference, capture, sampleRate, maxLagSamples);
        if (result.IsReliable)
            _clock.Anchor(referencePositionMs + result.LagMs, SyncSource.AudioCorrelation, result.Confidence, monotonicMs);
        return result;
    }

    public IReadOnlyList<MidiActionEvent> ProcessMidi(MidiEvent message) => _midi.Process(message);

    public AudioRouteDecision ClaimRoute(AudioRouteClaim claim)
    {
        var key = claim.Owner + "|" + claim.OutputDeviceId;
        _routeClaims[key] = claim;
        return PlanRoute(claim.OutputDeviceId);
    }

    public bool ReleaseRoute(AudioOwner owner, string outputDeviceId)
    {
        var key = owner + "|" + outputDeviceId;
        if (!_routeClaims.Remove(key)) return false;
        if (string.Equals(_outputDeviceId, outputDeviceId, StringComparison.OrdinalIgnoreCase)) _outputDeviceId = "";
        return true;
    }

    public void SetOutputDevice(string? outputDeviceId) =>
        _outputDeviceId = string.IsNullOrWhiteSpace(outputDeviceId) ? "" : outputDeviceId.Trim();

    public AudioRouteDecision PlanRoute(string? outputDeviceId = null)
    {
        var output = string.IsNullOrWhiteSpace(outputDeviceId) ? _outputDeviceId : outputDeviceId.Trim();
        return AudioRoutePlanner.Plan(output, _routeClaims.Values.ToList());
    }

    public GhostStateSnapshot Snapshot(string? outputDeviceId = null)
    {
        var devices = _midi.Devices.Connected
            .Select(device => new GhostDeviceState(
                device.Id,
                device.Name,
                device.Manufacturer,
                device.IsVirtual,
                device.IsConnected,
                _midi.ActiveProfile(device.Id)?.Id))
            .ToList();
        return new GhostStateSnapshot(
            Protocol,
            _song,
            _clock.Get(),
            PlanRoute(outputDeviceId),
            devices,
            _performance);
    }
}
