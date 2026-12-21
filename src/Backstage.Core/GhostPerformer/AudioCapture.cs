using System.Runtime.InteropServices;
using System.Threading.Channels;

namespace Backstage.Core.GhostPerformer;

/// <summary>Describes one read-only audio capture source. Never an audio output.</summary>
public sealed record AudioCaptureDeviceInfo(
    string Id,
    string Name,
    string Platform,
    bool IsLoopback,
    bool IsSimulated,
    string Note);

/// <summary>One captured block of interleaved float samples, in [-1, 1].</summary>
public sealed record AudioCaptureBlock(
    float[] Samples,
    int SampleRate,
    int Channels,
    long Sequence,
    double CapturedAtMs);

public sealed record AudioLevels(double Peak, double Rms, int Frames);

/// <summary>
/// A read-only audio capture source: WASAPI loopback on Windows, a PulseAudio/PipeWire monitor on
/// Linux, or a simulated source for tests and the virtual lab. It never plays, mutes or changes an
/// audio device. Real capture stays unverified until it is run on that machine.
/// </summary>
public interface IAudioCaptureSource : IAsyncDisposable
{
    AudioCaptureDeviceInfo Info { get; }

    bool IsRunning { get; }

    Task StartAsync(CancellationToken cancellationToken = default);

    /// <summary>Returns the next block, or null when capture stops.</summary>
    Task<AudioCaptureBlock?> ReadAsync(CancellationToken cancellationToken = default);

    Task StopAsync();
}

public static class AudioLevelMeter
{
    public static AudioLevels Measure(ReadOnlySpan<float> samples)
    {
        if (samples.Length == 0) return new AudioLevels(0, 0, 0);
        double peak = 0, sumSquares = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            double v = samples[i];
            if (!double.IsFinite(v)) v = 0;
            var a = Math.Abs(v);
            if (a > peak) peak = a;
            sumSquares += v * v;
        }
        return new AudioLevels(peak, Math.Sqrt(sumSquares / samples.Length), samples.Length);
    }

    /// <summary>Average interleaved channels into one mono buffer.</summary>
    public static float[] Downmix(ReadOnlySpan<float> interleaved, int channels)
    {
        if (channels <= 1) return interleaved.ToArray();
        int frames = interleaved.Length / channels;
        var mono = new float[frames];
        for (int frame = 0; frame < frames; frame++)
        {
            double sum = 0;
            for (int ch = 0; ch < channels; ch++) sum += interleaved[frame * channels + ch];
            mono[frame] = (float)(sum / channels);
        }
        return mono;
    }
}

/// <summary>
/// Counts energy rises in captured blocks for status display. This is a level indicator, not a
/// playback position clock: without a reference window it does not anchor a chart position.
/// </summary>
public sealed class AudioOnsetCounter
{
    public int Count { get; private set; }
    public double LastOnsetMs { get; private set; } = double.NaN;

    /// <summary>Observe one block and return how many new onsets it contained.</summary>
    public int Observe(AudioCaptureBlock block, double threshold = 0.02, int minGapMs = 60)
    {
        var mono = AudioLevelMeter.Downmix(block.Samples, block.Channels);
        var onsets = AudioSyncProbe.DetectOnsets(mono, block.SampleRate, threshold, minGapMs);
        if (onsets.Count == 0) return 0;
        Count += onsets.Count;
        LastOnsetMs = block.CapturedAtMs + onsets[^1];
        return onsets.Count;
    }
}

public static class PulseAudioParsing
{
    public sealed record MonitorSource(string Name, string State);

    /// <summary>
    /// Parses `pactl list short sources`. Each row is tab-separated; column 1 is the source name and
    /// the last column is the state when present (SUSPENDED, RUNNING or IDLE). Only monitor sources
    /// (names ending in ".monitor") are returned.
    /// </summary>
    public static IReadOnlyList<MonitorSource> ParseMonitorSources(string output)
    {
        var list = new List<MonitorSource>();
        if (string.IsNullOrWhiteSpace(output)) return list;
        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0) continue;
            var fields = line.Split('\t');
            if (fields.Length < 2) fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2) continue;
            var name = fields[1].Trim();
            if (!name.EndsWith(".monitor", StringComparison.OrdinalIgnoreCase)) continue;
            var state = "";
            if (fields.Length > 2)
            {
                var last = fields[^1].Trim();
                if (last.Equals("RUNNING", StringComparison.OrdinalIgnoreCase)
                    || last.Equals("SUSPENDED", StringComparison.OrdinalIgnoreCase)
                    || last.Equals("IDLE", StringComparison.OrdinalIgnoreCase))
                    state = last.ToUpperInvariant();
            }
            if (!list.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
                list.Add(new MonitorSource(name, state));
        }
        return list;
    }

    /// <summary>Picks the monitor of the default sink when listed, otherwise the first monitor source.</summary>
    public static MonitorSource? PickDefaultMonitor(IReadOnlyList<MonitorSource> sources, string? defaultSinkName)
    {
        if (sources.Count == 0) return null;
        if (!string.IsNullOrWhiteSpace(defaultSinkName))
        {
            var wanted = defaultSinkName.Trim() + ".monitor";
            var match = sources.FirstOrDefault(s => string.Equals(s.Name, wanted, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
        }
        return sources[0];
    }
}

/// <summary>
/// Deterministic synthetic source for tests and the virtual lab. It generates a short 440 Hz burst
/// every fifth block and silence between bursts. Every result it produces is labelled simulated.
/// </summary>
public sealed class SimulatedAudioCaptureSource : IAudioCaptureSource
{
    private readonly int _sampleRate;
    private readonly int _channels;
    private readonly int _blockFrames;
    private readonly bool _realtime;
    private readonly int _maxBlocks;
    private readonly int _delayMs;
    private Channel<AudioCaptureBlock> _channel = NewChannel();
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public SimulatedAudioCaptureSource(int sampleRate = 48000, int channels = 2, int blockFrames = 4800,
        bool realtime = true, int maxBlocks = 0, int delayMs = 0)
    {
        if (sampleRate <= 0 || channels <= 0 || blockFrames <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        _sampleRate = sampleRate;
        _channels = channels;
        _blockFrames = blockFrames;
        _realtime = realtime;
        _maxBlocks = maxBlocks;
        _delayMs = Math.Max(0, delayMs);
        Info = new AudioCaptureDeviceInfo("simulated-loopback", "Simulated loopback (synthetic audio)", "simulated",
            true, true, "Synthetic 440 Hz bursts and silence. This is a software simulation, not audio from a real device.");
    }

    public AudioCaptureDeviceInfo Info { get; }

    public bool IsRunning => _loop is { IsCompleted: false };

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (IsRunning) return Task.CompletedTask;
        _channel = NewChannel();
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = _cts.Token;
        _loop = Task.Run(() => ProduceAsync(token), CancellationToken.None);
        return Task.CompletedTask;
    }

    private async Task ProduceAsync(CancellationToken ct)
    {
        try
        {
            long sequence = 0;
            var started = Environment.TickCount64;
            while (!ct.IsCancellationRequested && (_maxBlocks <= 0 || sequence < _maxBlocks))
            {
                if (_delayMs > 0) await Task.Delay(_delayMs, ct).ConfigureAwait(false);
                var samples = new float[_blockFrames * _channels];
                bool burst = (sequence + 1) % 5 == 0; // one burst every fifth block
                if (burst)
                {
                    for (int frame = 0; frame < _blockFrames; frame++)
                    {
                        // 440 Hz for the first 60 % of the block, then silence.
                        double value = frame < _blockFrames * 0.6
                            ? 0.3 * Math.Sin(2 * Math.PI * 440.0 * frame / _sampleRate)
                            : 0;
                        for (int ch = 0; ch < _channels; ch++) samples[frame * _channels + ch] = (float)value;
                    }
                }
                double atMs = _realtime
                    ? Environment.TickCount64 - started
                    : sequence * (_blockFrames * 1000.0 / _sampleRate);
                await _channel.Writer.WriteAsync(new AudioCaptureBlock(samples, _sampleRate, _channels, sequence, atMs), ct).ConfigureAwait(false);
                sequence++;
                if (_realtime) await Task.Delay(_blockFrames * 1000 / _sampleRate, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            _channel.Writer.TryComplete();
        }
    }

    public async Task<AudioCaptureBlock?> ReadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (await _channel.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false)
                && _channel.Reader.TryRead(out var block))
                return block;
            return null;
        }
        catch (ChannelClosedException) { return null; }
    }

    public async Task StopAsync()
    {
        var cts = _cts;
        var loop = _loop;
        _cts = null;
        _loop = null;
        if (cts is null) return;
        try { cts.Cancel(); } catch { }
        if (loop is not null)
        {
            try { await loop.ConfigureAwait(false); } catch { }
        }
        _channel.Writer.TryComplete();
        cts.Dispose();
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private static Channel<AudioCaptureBlock> NewChannel() =>
        Channel.CreateBounded<AudioCaptureBlock>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = true,
        });
}

/// <summary>Used when the platform has no capture adapter (for example an unsupported OS).</summary>
public sealed class UnavailableAudioCaptureSource : IAudioCaptureSource
{
    public UnavailableAudioCaptureSource(string platform, string note)
    {
        Info = new AudioCaptureDeviceInfo("unavailable", "No audio capture adapter", platform, false, false, note);
    }

    public AudioCaptureDeviceInfo Info { get; }

    public bool IsRunning => false;

    public Task StartAsync(CancellationToken cancellationToken = default) =>
        Task.FromException(new NotSupportedException(Info.Note));

    public Task<AudioCaptureBlock?> ReadAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<AudioCaptureBlock?>(null);

    public Task StopAsync() => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
