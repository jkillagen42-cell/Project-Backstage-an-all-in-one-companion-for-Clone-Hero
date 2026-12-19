namespace Backstage.Core.GhostPerformer;

/// <summary>Where a playback position came from. Metadata alone is never treated as a real clock.</summary>
public enum SyncSource
{
    Unavailable,
    MetadataOnly,
    ChartTiming,
    AudioOnset,
    AudioCorrelation,
    AudioFingerprint,
    ManualTap,
}

public enum SyncQuality
{
    Unavailable,
    Low,
    Medium,
    High,
}

/// <summary>The fallback in use when the preferred clock cannot be trusted.</summary>
public enum SyncFallback
{
    None,
    NoClock,
    MetadataOnly,
    StaleAnchor,
    ManualCorrection,
}

public sealed record SyncEstimate(
    double PositionMs,
    SyncQuality Quality,
    SyncSource Source,
    double Confidence,
    double OffsetMs,
    double DriftMsPerSecond,
    bool IsFallback,
    SyncFallback Fallback,
    string Note);

/// <summary>
/// Estimates a live playback position from verified anchors (audio correlation, onset detection,
/// chart timing or a manual tap). It never invents a clock: metadata-only input is labelled as a
/// fallback, and an anchor older than the extrapolation limit is labelled stale.
/// </summary>
public sealed class GhostPerformanceClock
{
    public const double DefaultMaxExtrapolationMs = 4000;
    public const double MaxUserOffsetMs = 5000;

    private readonly Func<double> _monotonicMs;
    private bool _hasAnchor;
    private double _anchorPositionMs;
    private double _anchorAtMs;
    private double _anchorConfidence;
    private double _driftMsPerSecond;
    private double _userOffsetMs;
    private SyncSource _source = SyncSource.Unavailable;

    public GhostPerformanceClock(Func<double>? monotonicMs = null, double maxExtrapolationMs = DefaultMaxExtrapolationMs)
    {
        _monotonicMs = monotonicMs ?? DefaultMonotonicMs;
        MaxExtrapolationMs = maxExtrapolationMs > 0 ? maxExtrapolationMs : DefaultMaxExtrapolationMs;
    }

    public double MaxExtrapolationMs { get; }

    public double UserOffsetMs => _userOffsetMs;

    public SyncSource Source => _source;

    public bool HasAnchor => _hasAnchor;

    private static double DefaultMonotonicMs() =>
        System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

    public void SetUserOffset(double offsetMs)
    {
        _userOffsetMs = double.IsFinite(offsetMs)
            ? Math.Clamp(offsetMs, -MaxUserOffsetMs, MaxUserOffsetMs)
            : 0;
    }

    public void Reset()
    {
        _hasAnchor = false;
        _anchorPositionMs = 0;
        _anchorAtMs = 0;
        _anchorConfidence = 0;
        _driftMsPerSecond = 0;
        _source = SyncSource.Unavailable;
    }

    /// <summary>Adds or replaces the current clock anchor. Returns false when the anchor is invalid.</summary>
    public bool Anchor(double positionMs, SyncSource source, double confidence, double? monotonicMs = null)
    {
        if (!double.IsFinite(positionMs) || source == SyncSource.Unavailable) return false;
        if (!double.IsFinite(confidence)) return false;
        confidence = Math.Clamp(confidence, 0, 1);
        if (confidence < 0.05) return false;

        var now = monotonicMs ?? _monotonicMs();
        if (!double.IsFinite(now)) return false;

        if (_hasAnchor && now > _anchorAtMs && source != SyncSource.MetadataOnly)
        {
            var elapsed = now - _anchorAtMs;
            if (elapsed >= 100)
            {
                var positionDelta = positionMs - _anchorPositionMs;
                var maxPlausible = elapsed * 4 + 500;
                if (Math.Abs(positionDelta) <= maxPlausible)
                {
                    var observed = (positionDelta - elapsed) / (elapsed / 1000.0);
                    observed = Math.Clamp(observed, -50, 50);
                    _driftMsPerSecond = _driftMsPerSecond == 0
                        ? observed
                        : _driftMsPerSecond * 0.7 + observed * 0.3;
                }
            }
        }

        _anchorPositionMs = Math.Max(0, positionMs);
        _anchorAtMs = now;
        _anchorConfidence = confidence;
        _source = source;
        _hasAnchor = true;
        if (source is SyncSource.ManualTap or SyncSource.MetadataOnly) _driftMsPerSecond = 0;
        return true;
    }

    /// <summary>A manual correction sets a short-lived manual clock; callers still see it as manual.</summary>
    public bool ApplyManualCorrection(double positionMs, double? monotonicMs = null) =>
        Anchor(positionMs, SyncSource.ManualTap, 0.7, monotonicMs);

    public SyncEstimate Get(double? monotonicMs = null)
    {
        if (!_hasAnchor) return Unavailable();

        var now = monotonicMs ?? _monotonicMs();
        var elapsed = Math.Max(0, now - _anchorAtMs);

        if (_source == SyncSource.MetadataOnly)
        {
            var metadataConfidence = Math.Min(_anchorConfidence, 0.2);
            return new SyncEstimate(
                Math.Max(0, _anchorPositionMs + _userOffsetMs),
                SyncQuality.Low,
                SyncSource.MetadataOnly,
                metadataConfidence,
                _userOffsetMs,
                0,
                true,
                SyncFallback.MetadataOnly,
                "Metadata only: the game does not report playback position. Use audio sync or a manual tap.");
        }

        var halfLife = _source == SyncSource.ManualTap ? 1000.0 : 2500.0;
        var confidence = _anchorConfidence * Math.Pow(0.5, elapsed / halfLife);
        var stale = elapsed > MaxExtrapolationMs;
        var usedElapsed = stale ? MaxExtrapolationMs : elapsed;
        var position = _anchorPositionMs + usedElapsed * (1 + _driftMsPerSecond / 1000.0) + _userOffsetMs;
        var note = stale
            ? $"No verified sync update for {elapsed:0} ms. The clock is extrapolated only to {MaxExtrapolationMs:0} ms; use a manual correction if it drifts."
            : _source == SyncSource.ManualTap
                ? "Manual tap clock: position is extrapolated from the last tap."
                : "Estimated from the latest sync anchor.";

        if (stale) confidence = Math.Min(confidence, 0.35);
        var quality = stale
            ? SyncQuality.Low
            : confidence >= 0.75 ? SyncQuality.High
            : confidence >= 0.4 ? SyncQuality.Medium
            : SyncQuality.Low;

        return new SyncEstimate(
            Math.Max(0, position),
            quality,
            _source,
            Math.Clamp(confidence, 0, 1),
            _userOffsetMs,
            _driftMsPerSecond,
            stale,
            stale ? SyncFallback.StaleAnchor : SyncFallback.None,
            note);
    }

    private static SyncEstimate Unavailable() => new(
        0,
        SyncQuality.Unavailable,
        SyncSource.Unavailable,
        0,
        0,
        0,
        true,
        SyncFallback.NoClock,
        "No playback clock. Search for a matching chart or use metadata-only mode until audio sync is available.");
}
