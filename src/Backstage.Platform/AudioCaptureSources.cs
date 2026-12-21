using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using Backstage.Core.GhostPerformer;

namespace Backstage.Platform;

/// <summary>
/// Picks the platform's read-only audio capture adapter: WASAPI loopback on Windows, a
/// PulseAudio/PipeWire monitor on Linux, or an explicit "unavailable" source elsewhere.
/// </summary>
public static class AudioCaptureSources
{
    public static IAudioCaptureSource CreateDefault()
    {
        if (OperatingSystem.IsWindows()) return new WasapiLoopbackCaptureSource();
        if (OperatingSystem.IsLinux()) return new LinuxMonitorCaptureSource();
        return new UnavailableAudioCaptureSource(OperatingSystem.IsMacOS() ? "macos" : "unknown",
            "No audio capture adapter exists for this platform. Windows uses WASAPI loopback; Linux uses a PulseAudio/PipeWire monitor source.");
    }
}

/// <summary>
/// Read-only WASAPI loopback capture of the default Windows playback device in shared mode.
/// It captures the system mix played to that device (not one process) and never plays, mutes or
/// changes a device. It uses only built-in Windows COM interop and needs no extra package.
/// The code compiles in CI, but a real capture run on the target PC is still unverified.
/// </summary>
public sealed class WasapiLoopbackCaptureSource : IAudioCaptureSource
{
    private const int ShareModeShared = 0;
    private const uint StreamFlagsLoopback = 0x00020000;
    private const uint ClsctxAll = 23;
    private const ushort WaveFormatExtensible = 0xFFFE;
    private const ushort WaveFormatIeeeFloat = 3;
    private const ushort WaveFormatPcm = 1;
    private const uint BufferFlagSilent = 0x2;
    private const int BlockFrames = 4800; // 100 ms at 48 kHz

    private static readonly Guid IidAudioClient = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    private static readonly Guid IidAudioCaptureClient = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
    private static readonly Guid SubtypeIeeeFloat = new("00000003-0000-0010-8000-00aa00389b71");
    private static readonly Guid SubtypePcm = new("00000001-0000-0010-8000-00aa00389b71");

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MmDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint clsCtx, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        [PreserveSig] int OpenPropertyStore(uint stgmAccess, out IntPtr properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out uint state);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint bufferFrames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint paddingFrames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closestMatch);
        [PreserveSig] int GetMixFormat(out IntPtr deviceFormat);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr eventHandle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint framesRead);
        [PreserveSig] int GetNextPacketSize(out uint nextPacketFrames);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort ExtraSize;
    }

    private IMMDeviceEnumerator? _enumerator;
    private IMMDevice? _device;
    private IAudioClient? _client;
    private IAudioCaptureClient? _capture;
    private Channel<AudioCaptureBlock> _channel = NewChannel();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private int _sampleRate = 48000;
    private int _channels = 2;
    private bool _isFloat = true;
    private string? _loopError;

    public WasapiLoopbackCaptureSource()
    {
        Info = new AudioCaptureDeviceInfo("wasapi-loopback", "Default playback device (WASAPI loopback)", "windows",
            true, false,
            "Read-only shared-mode loopback of the default playback device (system mix, not one process). Real capture is unverified until it is run on the target PC.");
    }

    public AudioCaptureDeviceInfo Info { get; private set; }

    public bool IsRunning => _loop is { IsCompleted: false };

    /// <summary>The last capture-loop error, if any. Null after a clean run.</summary>
    public string? LastError => _loopError;

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (IsRunning) return Task.CompletedTask;
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            _enumerator = (IMMDeviceEnumerator)new MmDeviceEnumeratorComObject();
            Marshal.ThrowExceptionForHR(_enumerator.GetDefaultAudioEndpoint(0, 0, out _device));
            Marshal.ThrowExceptionForHR(_device.GetId(out var deviceId));

            var iidClient = IidAudioClient;
            Marshal.ThrowExceptionForHR(_device.Activate(ref iidClient, ClsctxAll, IntPtr.Zero, out var clientObject));
            _client = (IAudioClient)clientObject;

            Marshal.ThrowExceptionForHR(_client.GetMixFormat(out var formatPtr));
            try
            {
                var format = Marshal.PtrToStructure<WaveFormatEx>(formatPtr);
                _sampleRate = checked((int)format.SamplesPerSec);
                _channels = format.Channels;
                if (_sampleRate <= 0 || _channels <= 0) throw new NotSupportedException("The device mix format is invalid.");
                ushort tag = format.FormatTag;
                if (tag == WaveFormatExtensible)
                {
                    var subtype = Marshal.PtrToStructure<Guid>(IntPtr.Add(formatPtr, 24));
                    tag = subtype == SubtypeIeeeFloat ? WaveFormatIeeeFloat : subtype == SubtypePcm ? WaveFormatPcm : (ushort)0;
                }
                if (tag == WaveFormatIeeeFloat && format.BitsPerSample == 32) _isFloat = true;
                else if (tag == WaveFormatPcm && format.BitsPerSample == 16) _isFloat = false;
                else throw new NotSupportedException($"Unsupported playback mix format (tag {format.FormatTag}, {format.BitsPerSample}-bit). WASAPI loopback needs 32-bit float or 16-bit PCM.");
                Marshal.ThrowExceptionForHR(_client.Initialize(ShareModeShared, StreamFlagsLoopback, 10_000_000, 0, formatPtr, IntPtr.Zero));
            }
            finally
            {
                Marshal.FreeCoTaskMem(formatPtr);
            }

            var iidCapture = IidAudioCaptureClient;
            Marshal.ThrowExceptionForHR(_client.GetService(ref iidCapture, out var captureObject));
            _capture = (IAudioCaptureClient)captureObject;
            Marshal.ThrowExceptionForHR(_client.Start());

            Info = Info with { Id = "wasapi-loopback:" + deviceId };
            _loopError = null;
            _channel = NewChannel();
            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var token = _cts.Token;
            _loop = Task.Run(() => CaptureLoopAsync(token), CancellationToken.None);
            return Task.CompletedTask;
        }
        catch
        {
            ReleaseCom();
            throw;
        }
    }

    private async Task CaptureLoopAsync(CancellationToken ct)
    {
        long sequence = 0;
        var clock = Stopwatch.StartNew();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                int hr = _capture!.GetNextPacketSize(out uint packetFrames);
                if (hr < 0) throw Marshal.GetExceptionForHR(hr)!;
                if (packetFrames == 0)
                {
                    await Task.Delay(10, ct).ConfigureAwait(false);
                    continue;
                }

                while (packetFrames > 0 && !ct.IsCancellationRequested)
                {
                    hr = _capture.GetBuffer(out var data, out uint frames, out uint flags, out _, out _);
                    if (hr < 0) throw Marshal.GetExceptionForHR(hr)!;
                    try
                    {
                        if (frames > 0)
                        {
                            int count = checked((int)frames * _channels);
                            var samples = new float[count];
                            if ((flags & BufferFlagSilent) == 0 && data != IntPtr.Zero)
                            {
                                if (_isFloat)
                                {
                                    Marshal.Copy(data, samples, 0, count);
                                }
                                else
                                {
                                    var pcm = new short[count];
                                    Marshal.Copy(data, pcm, 0, count);
                                    for (int i = 0; i < count; i++) samples[i] = pcm[i] / 32768f;
                                }
                            }
                            _channel.Writer.TryWrite(new AudioCaptureBlock(samples, _sampleRate, _channels, sequence++, clock.Elapsed.TotalMilliseconds));
                        }
                    }
                    finally
                    {
                        _capture.ReleaseBuffer(frames);
                    }
                    hr = _capture.GetNextPacketSize(out packetFrames);
                    if (hr < 0) throw Marshal.GetExceptionForHR(hr)!;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _loopError = ex.Message;
        }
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
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
        }
        if (loop is not null)
        {
            try { await loop.ConfigureAwait(false); } catch { }
        }
        try { _client?.Stop(); } catch { }
        _channel.Writer.TryComplete();
        ReleaseCom();
        cts?.Dispose();
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private void ReleaseCom()
    {
        Release(_capture); _capture = null;
        Release(_client); _client = null;
        Release(_device); _device = null;
        Release(_enumerator); _enumerator = null;
    }

    private static void Release(object? comObject)
    {
        if (comObject is null) return;
        try { if (Marshal.IsComObject(comObject)) Marshal.FinalReleaseComObject(comObject); } catch { }
    }

    private static Channel<AudioCaptureBlock> NewChannel() =>
        Channel.CreateBounded<AudioCaptureBlock>(new BoundedChannelOptions(32)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = true,
        });
}

/// <summary>
/// Read-only capture of the default output's PulseAudio/PipeWire monitor source through
/// `pactl` (discovery) and `parec` (raw float32 stereo 48 kHz stream). It never plays or changes
/// an audio device. When pactl/parec or an audio server is missing, the source explains why it
/// cannot start instead of failing silently.
/// </summary>
public sealed class LinuxMonitorCaptureSource : IAudioCaptureSource
{
    public const int SampleRate = 48000;
    public const int Channels = 2;
    private const int BytesPerFrame = Channels * sizeof(float);
    private const int BlockFrames = 4800; // 100 ms

    private readonly string? _parecPath;
    private string? _device;
    private Process? _process;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private Channel<AudioCaptureBlock> _channel = NewChannel();
    private string? _loopError;

    public LinuxMonitorCaptureSource(string? deviceOverride = null, string? parecPath = null)
    {
        _parecPath = string.IsNullOrWhiteSpace(parecPath) ? null : parecPath;
        var overrideDevice = string.IsNullOrWhiteSpace(deviceOverride) ? null : deviceOverride.Trim();
        Info = Discover(overrideDevice);
        _device = overrideDevice ?? (Info.Id.StartsWith("pulse-monitor:", StringComparison.Ordinal) ? Info.Id["pulse-monitor:".Length..] : null);
    }

    public AudioCaptureDeviceInfo Info { get; }

    public bool IsRunning => _loop is { IsCompleted: false };

    public string? LastError => _loopError;

    private static AudioCaptureDeviceInfo Discover(string? overrideDevice)
    {
        const string note =
            "Monitor source of the default output sink, captured read-only through pulseaudio-utils (pactl/parec). Real capture is unverified until it is tested on this machine.";
        if (overrideDevice is not null)
            return new AudioCaptureDeviceInfo("pulse-monitor:" + overrideDevice, "PulseAudio/PipeWire monitor: " + overrideDevice,
                "linux", true, false, note);

        var pactl = FindOnPath("pactl");
        if (pactl is null)
            return new AudioCaptureDeviceInfo("linux-monitor", "No PulseAudio/PipeWire monitor found", "linux", true, false,
                "pactl was not found on PATH. Install pulseaudio-utils (or PipeWire's PulseAudio compatibility package), or specify a monitor source name with --device <name.monitor>.");
        var defaultSink = Run(pactl, "get-default-sink")?.Trim();
        var sourcesText = Run(pactl, "list short sources");
        if (sourcesText is null)
            return new AudioCaptureDeviceInfo("linux-monitor", "No PulseAudio/PipeWire monitor found", "linux", true, false,
                "pactl did not return a source list. Check that a PulseAudio or PipeWire audio server is running for this user.");
        var monitors = PulseAudioParsing.ParseMonitorSources(sourcesText);
        var picked = PulseAudioParsing.PickDefaultMonitor(monitors, defaultSink);
        if (picked is null)
            return new AudioCaptureDeviceInfo("linux-monitor", "No PulseAudio/PipeWire monitor found", "linux", true, false,
                "No .monitor source was listed by pactl. Check that an audio server (PulseAudio or PipeWire) is running and has an output sink.");
        return new AudioCaptureDeviceInfo("pulse-monitor:" + picked.Name, "PulseAudio/PipeWire monitor: " + picked.Name,
            "linux", true, false, note);
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (IsRunning) return Task.CompletedTask;
        cancellationToken.ThrowIfCancellationRequested();
        if (_device is null) throw new InvalidOperationException(Info.Note);
        var parec = _parecPath ?? FindOnPath("parec");
        if (parec is null)
            throw new InvalidOperationException("parec was not found on PATH. Install pulseaudio-utils (or PipeWire's PulseAudio compatibility package) to capture a monitor source.");

        var psi = new ProcessStartInfo(parec)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("--device=" + _device);
        psi.ArgumentList.Add("--format=float32le");
        psi.ArgumentList.Add("--rate=" + SampleRate);
        psi.ArgumentList.Add("--channels=" + Channels);
        psi.ArgumentList.Add("--raw");

        _loopError = null;
        _process = Process.Start(psi) ?? throw new InvalidOperationException("parec could not be started.");
        var stderr = new System.Text.StringBuilder();
        _process.ErrorDataReceived += (_, e) => { if (e.Data is not null && stderr.Length < 2000) stderr.AppendLine(e.Data); };
        _process.BeginErrorReadLine();
        _channel = NewChannel();
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var process = _process;
        var token = _cts.Token;
        _loop = Task.Run(() => ReadLoopAsync(process, stderr, token), CancellationToken.None);
        return Task.CompletedTask;
    }

    private async Task ReadLoopAsync(Process process, System.Text.StringBuilder stderr, CancellationToken ct)
    {
        long sequence = 0;
        var clock = Stopwatch.StartNew();
        int blockBytes = BlockFrames * BytesPerFrame;
        var buffer = new byte[blockBytes];
        try
        {
            var output = process.StandardOutput.BaseStream;
            int filled = 0;
            while (!ct.IsCancellationRequested)
            {
                int read = await output.ReadAsync(buffer.AsMemory(filled, blockBytes - filled), ct).ConfigureAwait(false);
                if (read <= 0)
                {
                    _loopError = stderr.Length > 0 ? stderr.ToString().Trim() : "parec closed its output stream.";
                    break;
                }
                filled += read;
                if (filled < blockBytes) continue;
                var samples = new float[BlockFrames * Channels];
                MemoryMarshal.Cast<byte, float>(buffer.AsSpan(0, blockBytes)).CopyTo(samples);
                _channel.Writer.TryWrite(new AudioCaptureBlock(samples, SampleRate, Channels, sequence++, clock.Elapsed.TotalMilliseconds));
                filled = 0;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _loopError = ex.Message;
        }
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
        var process = _process;
        _cts = null;
        _loop = null;
        _process = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
        }
        if (loop is not null)
        {
            try { await loop.ConfigureAwait(false); } catch { }
        }
        if (process is not null)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            try { await process.WaitForExitAsync().ConfigureAwait(false); } catch { }
            process.Dispose();
        }
        _channel.Writer.TryComplete();
        cts?.Dispose();
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private static string? FindOnPath(string fileName)
    {
        var paths = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in paths.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir, fileName);
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }
        return null;
    }

    private static string? Run(string fileName, string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo(fileName, arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var process = Process.Start(psi);
            if (process is null) return null;
            var outputTask = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(2000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return null;
            }
            return outputTask.GetAwaiter().GetResult();
        }
        catch
        {
            return null;
        }
    }

    private static Channel<AudioCaptureBlock> NewChannel() =>
        Channel.CreateBounded<AudioCaptureBlock>(new BoundedChannelOptions(32)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = true,
        });
}
