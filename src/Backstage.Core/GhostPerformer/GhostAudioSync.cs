namespace Backstage.Core.GhostPerformer;

public sealed record CorrelationResult(int LagSamples, double LagMs, double Confidence, bool IsReliable);

/// <summary>
/// Virtual sync probes over synthetic audio. Correlation finds a known delay; onset detection finds
/// note starts. These are software measurements and never claim physical audio hardware behavior.
/// </summary>
public static class AudioSyncProbe
{
    public static CorrelationResult FindLag(ReadOnlySpan<float> reference, ReadOnlySpan<float> capture,
        int sampleRate, int maxLagSamples)
    {
        if (sampleRate <= 0 || reference.Length < 32 || capture.Length < 32)
            return new CorrelationResult(0, 0, 0, false);

        var meanReference = Mean(reference);
        var meanCapture = Mean(capture);
        var maxLag = Math.Min(Math.Max(0, maxLagSamples), Math.Min(reference.Length, capture.Length) - 1);
        double best = double.NegativeInfinity;
        int bestLag = 0;

        for (int lag = -maxLag; lag <= maxLag; lag++)
        {
            int startReference = Math.Max(0, -lag);
            int startCapture = Math.Max(0, lag);
            int count = Math.Min(reference.Length - startReference, capture.Length - startCapture);
            if (count < 32) continue;

            double dot = 0, energyReference = 0, energyCapture = 0;
            for (int i = 0; i < count; i++)
            {
                var a = reference[startReference + i] - meanReference;
                var b = capture[startCapture + i] - meanCapture;
                dot += a * b;
                energyReference += a * a;
                energyCapture += b * b;
            }
            if (energyReference <= 1e-12 || energyCapture <= 1e-12) continue;
            var correlation = dot / Math.Sqrt(energyReference * energyCapture);
            if (correlation > best)
            {
                best = correlation;
                bestLag = lag;
            }
        }

        if (!double.IsFinite(best) || best < 0) return new CorrelationResult(0, 0, 0, false);
        var confidence = Math.Clamp(best, 0, 1);
        return new CorrelationResult(bestLag, bestLag * 1000.0 / sampleRate, confidence, confidence >= 0.6);
    }

    public static IReadOnlyList<double> DetectOnsets(ReadOnlySpan<float> samples, int sampleRate,
        double threshold = 0.02, int minGapMs = 60)
    {
        if (sampleRate <= 0 || samples.Length == 0 || !double.IsFinite(threshold) || threshold <= 0)
            return Array.Empty<double>();

        var frame = Math.Max(1, sampleRate / 100); // 10 ms frames
        var gap = Math.Max(0, minGapMs);
        var onsets = new List<double>();
        double previous = 0;
        double lastOnsetMs = double.NegativeInfinity;

        for (int start = 0; start + frame <= samples.Length; start += frame)
        {
            double sum = 0;
            for (int i = 0; i < frame; i++)
            {
                var v = samples[start + i];
                sum += v * v;
            }
            var rms = Math.Sqrt(sum / frame);
            var timeMs = start * 1000.0 / sampleRate;
            if (rms >= threshold && rms - previous >= threshold * 0.5 && timeMs - lastOnsetMs >= gap)
            {
                onsets.Add(timeMs);
                lastOnsetMs = timeMs;
            }
            previous = rms;
        }
        return onsets;
    }

    private static double Mean(ReadOnlySpan<float> values)
    {
        if (values.Length == 0) return 0;
        double sum = 0;
        for (int i = 0; i < values.Length; i++) sum += values[i];
        return sum / values.Length;
    }
}

public enum AudioOwner
{
    None,
    CloneHero,
    GhostPerformer,
    PocketRemix,
    Other,
}

public sealed record AudioRouteClaim(
    AudioOwner Owner,
    string OutputDeviceId,
    string? InputDeviceId,
    bool IsPlaying,
    bool IsCapturing,
    double PeakLevel);

public sealed record AudioRouteDecision(
    string OutputDeviceId,
    AudioOwner ActiveOwner,
    IReadOnlyList<AudioOwner> MutedOwners,
    bool FeedbackLoopRisk,
    bool ClippingRisk,
    bool DuplicatePlaybackPrevented,
    string Note);

/// <summary>
/// Plans which app owns playback on one output. Only one app plays that output, other apps are
/// muted, loopback capture of a playing owner is flagged, and summed peaks above the threshold
/// are reported as a clipping risk. This is a policy plan, not an audio device implementation.
/// </summary>
public static class AudioRoutePlanner
{
    public static AudioRouteDecision Plan(string outputDeviceId, IReadOnlyList<AudioRouteClaim> claims,
        double clippingThreshold = 0.98)
    {
        var onOutput = claims
            .Where(c => string.Equals(c.OutputDeviceId, outputDeviceId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var playing = onOutput.Where(c => c.IsPlaying).ToList();
        var active = playing.OrderBy(c => Priority(c.Owner)).FirstOrDefault();
        var muted = new List<AudioOwner>();
        foreach (var claim in playing)
        {
            if (ReferenceEquals(claim, active)) continue;
            if (!muted.Contains(claim.Owner)) muted.Add(claim.Owner);
        }

        var duplicate = playing.Count > 1;
        var feedback = onOutput.Any(c => c.IsPlaying && c.IsCapturing && SameDevice(c.InputDeviceId, c.OutputDeviceId))
            || claims.Any(c => c.IsCapturing && !string.IsNullOrWhiteSpace(c.InputDeviceId)
                && SameDevice(c.InputDeviceId, outputDeviceId) && claims.Any(p => p.IsPlaying
                    && SameDevice(p.OutputDeviceId, outputDeviceId) && p.Owner != c.Owner));
        var summedPeak = playing.Sum(c => Math.Max(0, c.PeakLevel));
        var clipping = summedPeak > clippingThreshold;

        var note = active is null
            ? "No audio is playing to this output."
            : duplicate
                ? $"Muted other playing apps so {active.Owner} keeps this output; the preview does not claim device-level mixing."
                : feedback
                    ? $"Only {active.Owner} plays to this output, but loopback capture of the same output is active. Mute the captured monitor or use another output."
                    : clipping
                        ? $"Summed peak is {summedPeak:0.00}; one playing app may clip above {clippingThreshold:0.00}."
                        : $"{active.Owner} owns playback on this output.";

        return new AudioRouteDecision(
            outputDeviceId,
            active?.Owner ?? AudioOwner.None,
            muted,
            feedback,
            clipping,
            duplicate,
            note);
    }

    private static int Priority(AudioOwner owner) => owner switch
    {
        AudioOwner.CloneHero => 0,
        AudioOwner.GhostPerformer => 1,
        AudioOwner.PocketRemix => 2,
        AudioOwner.Other => 3,
        _ => 4,
    };

    private static bool SameDevice(string? first, string? second) =>
        !string.IsNullOrWhiteSpace(first) && !string.IsNullOrWhiteSpace(second)
        && string.Equals(first.Trim(), second.Trim(), StringComparison.OrdinalIgnoreCase);
}

public enum SongAudioSource
{
    None,
    OriginalStems,
    PreloadedSongData,
    DemucsFallback,
    LoopbackCapture,
}

/// <summary>Uses original stems or preloaded song data first. Demucs is optional, never required in play.</summary>
public static class SongAudioPolicy
{
    public static SongAudioSource Choose(bool hasOriginalStems, bool hasPreloadedSongData, bool demucsInstalled)
    {
        if (hasOriginalStems) return SongAudioSource.OriginalStems;
        if (hasPreloadedSongData) return SongAudioSource.PreloadedSongData;
        if (demucsInstalled) return SongAudioSource.DemucsFallback;
        return SongAudioSource.LoopbackCapture;
    }
}
