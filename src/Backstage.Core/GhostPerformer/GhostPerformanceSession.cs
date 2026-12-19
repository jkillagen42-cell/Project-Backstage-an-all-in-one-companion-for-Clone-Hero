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

public sealed record GhostStateSnapshot(
    string Protocol,
    GhostSongMetadata Song,
    SyncEstimate Clock,
    AudioRouteDecision Route,
    IReadOnlyList<GhostDeviceState> Devices);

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
    private GhostSongMetadata _song = new(null, null, null, null);
    private string _outputDeviceId = "";

    public GhostPerformanceSession(Func<double>? monotonicMs = null)
    {
        _clock = new GhostPerformanceClock(monotonicMs);
        _midi = new MidiPerformanceEngine();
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
            devices);
    }
}
