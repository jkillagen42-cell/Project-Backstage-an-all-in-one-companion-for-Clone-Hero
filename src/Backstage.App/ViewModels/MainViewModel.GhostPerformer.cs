using System.IO;
using System.Windows;
using Backstage.Core;
using Backstage.Core.GhostPerformer;
using Backstage.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Backstage.App.ViewModels;

public sealed partial class MainViewModel
{
    private GhostApiHost? _ghostHost;
    private GhostPerformanceSession? _ghostSession;

    [ObservableProperty] private string ghostStatus = "Loopback API is stopped. Start it to expose ghost/v1 on 127.0.0.1.";
    [ObservableProperty] private string ghostHostUrl = "";
    [ObservableProperty] private string ghostTokenFileText = "";
    [ObservableProperty] private string ghostStateJson = "";
    [ObservableProperty] private string ghostRouteText = "";
    [ObservableProperty] private string ghostManualPosition = "0";
    [ObservableProperty] private string ghostOutputDevice = "speakers";
    [ObservableProperty] private string ghostMidiDeviceId = "ghost-api";
    [ObservableProperty] private string selectedGhostAction = "Fret1";
    [ObservableProperty] private string ghostEventLog = "";

    public string[] GhostActions { get; } = Enum.GetNames<PerformanceAction>();

    private static double GhostMonotonicMs() =>
        System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

    [RelayCommand]
    private void StartGhostHost()
    {
        var outcome = EnsureGhostHostStarted();
        if (outcome.Ok && outcome.AlreadyRunning)
            GhostStatus = "Loopback API is already running at " + _ghostHost!.BaseUrl + ".";
    }

    /// <summary>
    /// Shared start path for the Ghost Performer screen and the one-click Performance Session.
    /// Returns whether the loopback API is running and whether this call started it.
    /// </summary>
    internal SessionGhostStartOutcome EnsureGhostHostStarted()
    {
        if (_ghostHost is not null)
        {
            GhostStatus = "Loopback API is already running at " + _ghostHost.BaseUrl + ".";
            return new SessionGhostStartOutcome(true, true, "Already running at " + _ghostHost.BaseUrl + " (127.0.0.1 only).");
        }
        GhostPerformanceSession? session = null;
        try
        {
            session = new GhostPerformanceSession(GhostMonotonicMs);
            session.SetSong(null, null, null, null);
            session.Midi.Devices.Connect("virtual-lx25", "Virtual Nektar Impact LX25+", "Nektar (simulated)", isVirtual: true);
            StartPerformanceBridge(session);
            session.PerformanceChanged += OnGhostPerformanceChanged;
            var host = new GhostApiHost(session, tokenFilePath: BackstagePaths.GhostTokenFile, port: 0, performanceBridge: _sessionBridge);
            host.EventPublished += OnGhostEventPublished;
            host.Start();
            _ghostSession = session;
            _ghostHost = host;
            GhostHostUrl = host.BaseUrl;
            GhostTokenFileText = host.TokenFilePath ?? "(no token file)";

            // Publish the session record so Pocket Remix Studio (and other local clients) can discover it automatically.
            try
            {
                GhostSessionStore.Write(BackstagePaths.GhostSessionFile, host.TokenFilePath ?? "", host.BaseUrl);
            }
            catch { /* non-fatal for the host */ }

            GhostEventLog = "";
            GhostStatus = "Loopback API running on 127.0.0.1 only. The clock is metadata-only until an anchor is sent. Read-only audio capture is available separately; it shows levels and onsets and does not anchor the clock by itself. Pocket Remix Studio can now discover this session automatically.";
            ApplyPerformanceState(session.Performance);
            RefreshGhostState();
            return new SessionGhostStartOutcome(true, false, "Started at " + host.BaseUrl + " (127.0.0.1 only). The clock is metadata-only until an anchor is sent.");
        }
        catch (Exception ex)
        {
            if (session is not null)
            {
                session.PerformanceChanged -= OnGhostPerformanceChanged;
                try { StopPerformanceBridgeAsync().GetAwaiter().GetResult(); } catch { }
            }
            GhostStatus = "Could not start the loopback API: " + ex.Message;
            return new SessionGhostStartOutcome(false, false, "Could not start the loopback API: " + ex.Message);
        }
    }

    private async Task<SessionServiceStopOutcome> StopGhostHostForSessionAsync()
    {
        if (_ghostHost is null) return new SessionServiceStopOutcome(true, "Already stopped; the loopback API is not running.");
        var hadRecord = File.Exists(BackstagePaths.GhostSessionFile);
        await StopGhostHostAsync();
        var stopped = _ghostHost is null;
        return stopped
            ? new SessionServiceStopOutcome(true, hadRecord
                ? "Stopped. The per-run token file and session record were removed."
                : "Stopped. The per-run token file was removed.")
            : new SessionServiceStopOutcome(false, "The loopback API is still running: " + GhostStatus);
    }

    [RelayCommand]
    private async Task StopGhostHostAsync()
    {
        if (_ghostHost is null)
        {
            GhostStatus = "Loopback API is already stopped.";
            return;
        }
        var host = _ghostHost;
        host.EventPublished -= OnGhostEventPublished;
        if (_ghostSession is not null) _ghostSession.PerformanceChanged -= OnGhostPerformanceChanged;
        _ghostHost = null;
        _ghostSession = null;
        await StopPerformanceBridgeAsync();
        SessionPerformanceStatus = "Waiting for song";
        SessionPerformanceSong = "No Clone Hero song is loaded in Backstage yet.";
        SessionPerformanceStems = "No audio stems are prepared yet.";
        SessionPerformanceSync = "Session stopped. Start the Performance Session to prepare Clone Hero songs again.";
        SessionPerformancePocketRemix = "No transport report from Pocket Remix Studio yet.";
        SessionPerformanceNote = "The loopback API is stopped. Prepared song copies were removed; original Clone Hero charts were not changed.";
        await StopGhostCaptureAsync(null);
        try
        {
            await host.StopAsync();
            GhostStatus = "Loopback API stopped. The per-run token file was removed.";
        }
        catch (Exception ex)
        {
            GhostStatus = "Loopback API stopped with a warning: " + ex.Message;
        }
        GhostHostUrl = "";
        GhostTokenFileText = "";
        GhostStateJson = "";
        GhostRouteText = "";
        try { GhostSessionStore.Delete(BackstagePaths.GhostSessionFile); } catch { }
    }

    private void OnGhostEventPublished(GhostApiEvent apiEvent)
    {
        var line = DateTimeOffset.Now.ToString("HH:mm:ss") + "  " + apiEvent.Type;
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;
        dispatcher.BeginInvoke(new Action(() =>
        {
            GhostEventLog = string.IsNullOrEmpty(GhostEventLog) ? line : line + "\n" + GhostEventLog;
            if (GhostEventLog.Length > 4000) GhostEventLog = GhostEventLog[..4000];
            RefreshGhostState();
        }));
    }

    private void RefreshGhostState()
    {
        if (_ghostSession is null)
        {
            GhostStateJson = "";
            GhostRouteText = "";
            return;
        }
        var output = string.IsNullOrWhiteSpace(GhostOutputDevice) ? "speakers" : GhostOutputDevice.Trim();
        var snapshot = _ghostSession.Snapshot(output);
        GhostStateJson = GhostApiCodec.Serialize(snapshot);
        GhostRouteText = "Output \"" + output + "\": " + snapshot.Route.ActiveOwner + " owns playback. Muted: "
            + (snapshot.Route.MutedOwners.Count == 0 ? "none" : string.Join(", ", snapshot.Route.MutedOwners))
            + ". " + snapshot.Route.Note;
    }

    [RelayCommand]
    private void RefreshGhostSnapshot() => RefreshGhostState();

    [RelayCommand]
    private void GhostManualTap()
    {
        if (_ghostSession is null || _ghostHost is null)
        {
            GhostStatus = "Start the loopback API first.";
            return;
        }
        if (!double.TryParse(GhostManualPosition, out var position) || !double.IsFinite(position) || position < 0)
        {
            GhostStatus = "Enter a position in milliseconds (0 or more).";
            return;
        }
        if (!_ghostSession.ManualCorrection(position))
        {
            GhostStatus = "The manual correction was rejected.";
            return;
        }
        _ghostHost.Publish("clock", _ghostSession.Snapshot(GhostOutputDevice));
        GhostStatus = "Manual tap correction sent at " + position.ToString("0") + " ms. It is labelled ManualTap and expires quickly.";
        RefreshGhostState();
    }

    [RelayCommand]
    private void GhostClaimCloneHero() => ClaimGhostRoute(AudioOwner.CloneHero, true, false);

    [RelayCommand]
    private void GhostClaimPocketRemix() => ClaimGhostRoute(AudioOwner.PocketRemix, true, false);

    [RelayCommand]
    private void GhostClaimGhostPerformerCapture() => ClaimGhostRoute(AudioOwner.GhostPerformer, false, true);

    private void ClaimGhostRoute(AudioOwner owner, bool playing, bool capturing)
    {
        if (_ghostSession is null || _ghostHost is null)
        {
            GhostStatus = "Start the loopback API first.";
            return;
        }
        var output = string.IsNullOrWhiteSpace(GhostOutputDevice) ? "speakers" : GhostOutputDevice.Trim();
        var claim = new AudioRouteClaim(owner, output, capturing ? output : null, playing, capturing, 0.4);
        var decision = _ghostSession.ClaimRoute(claim);
        _ghostHost.Publish("route", decision);
        GhostStatus = "Route claim for " + owner + " on " + output + " recorded in the policy plan. This is a plan, not an audio device change.";
        RefreshGhostState();
    }

    [RelayCommand]
    private void GhostSendIntent()
    {
        if (_ghostHost is null)
        {
            GhostStatus = "Start the loopback API first.";
            return;
        }
        if (!Enum.TryParse<PerformanceAction>(SelectedGhostAction, true, out var action))
        {
            GhostStatus = "Pick an action to send first.";
            return;
        }
        var deviceId = string.IsNullOrWhiteSpace(GhostMidiDeviceId) ? "ghost-api" : GhostMidiDeviceId.Trim();
        var decision = _ghostHost.SubmitIntent(
            new GhostMidiIntent(deviceId, action, true, 1, ControlDomain.LivePerformance));
        GhostStatus = decision.Accepted
            ? "MIDI intent accepted for " + action + " from " + deviceId + ". A virtual MIDI action event was published."
            : "MIDI intent rejected: " + decision.Reason;
        RefreshGhostState();
    }

    [RelayCommand]
    private void GhostDisconnectMidi()
    {
        if (_ghostSession is null)
        {
            GhostStatus = "Start the loopback API first.";
            return;
        }
        _ghostSession.Midi.Devices.Disconnect("virtual-lx25");
        GhostStatus = "Simulated MIDI device disconnected. Remote intents are rejected until a MIDI device reconnects.";
        RefreshGhostState();
    }

    [RelayCommand]
    private void GhostReconnectMidi()
    {
        if (_ghostSession is null)
        {
            GhostStatus = "Start the loopback API first.";
            return;
        }
        _ghostSession.Midi.Devices.Connect("virtual-lx25", "Virtual Nektar Impact LX25+", "Nektar (simulated)", isVirtual: true);
        GhostStatus = "Simulated MIDI device reconnected. Remote intents are accepted again. Physical MIDI input is untested.";
        RefreshGhostState();
    }

    [RelayCommand]
    private void OpenPocketRemixStudio()
    {
        try
        {
            ControllerRepairRunner.OpenUrl(GhostPerformanceLinks.PocketRemixStudioPwa);
            GhostStatus = "Opened Pocket Remix Studio. When this loopback API is running, Pocket Remix's desktop app can discover it automatically through desktop:ghost-session; the browser PWA needs the address and token copied from the token file.";
        }
        catch (Exception ex)
        {
            GhostStatus = "Could not open Pocket Remix Studio: " + ex.Message;
        }
    }

    // ---------- Read-only audio capture (WASAPI loopback on Windows, Pulse/PipeWire monitor on Linux) ----------

    private IAudioCaptureSource? _audioCapture;
    private CancellationTokenSource? _audioCaptureCts;
    private Task? _audioCaptureTask;
    private long _audioCaptureBlocks;
    private long _audioCaptureFrames;
    private double _audioCapturePeak;
    private double _audioCaptureRms;
    private double _audioCaptureLastMs;
    private int _audioCaptureOnsets;
    private AudioOnsetCounter? _audioOnsetCounter;

    [ObservableProperty] private string ghostCaptureStatus = "Audio capture is stopped. It reads the default output only: WASAPI loopback on Windows, a PulseAudio/PipeWire monitor on Linux. It never plays or changes a device.";
    [ObservableProperty] private string ghostCaptureInfo = "";

    [RelayCommand]
    private async Task GhostStartCaptureAsync()
    {
        await EnsureAudioCaptureStartedAsync();
    }

    /// <summary>Shared capture start used by the Ghost Performer screen and the Performance Session.</summary>
    internal async Task<string?> EnsureAudioCaptureStartedAsync()
    {
        if (_ghostHost is null || _ghostSession is null) { GhostCaptureStatus = "Start the loopback API first."; return "Start the loopback API first."; }
        if (_audioCapture is not null) { GhostCaptureStatus = "Audio capture is already running: " + _audioCapture.Info.Name; return null; }
        IAudioCaptureSource? source = null;
        try
        {
            source = AudioCaptureSources.CreateDefault();
            GhostCaptureInfo = source.Info.Name + " | platform: " + source.Info.Platform + " | loopback: " + (source.Info.IsLoopback ? "yes" : "no") + (source.Info.IsSimulated ? " | SIMULATED" : "");
            await source.StartAsync();
            _audioCapture = source;
            _audioCaptureCts = new CancellationTokenSource();
            _audioCaptureBlocks = 0;
            _audioCaptureFrames = 0;
            _audioCapturePeak = 0;
            _audioCaptureRms = 0;
            _audioCaptureLastMs = 0;
            _audioCaptureOnsets = 0;
            _audioOnsetCounter = new AudioOnsetCounter();
            GhostCaptureStatus = "Audio capture running: " + source.Info.Name + ". " + source.Info.Note + " The playback clock stays metadata-only; levels and onsets are status only and do not anchor a chart position.";
            _audioCaptureTask = RunAudioCaptureAsync(source, _audioCaptureCts.Token);
        }
        catch (Exception ex)
        {
            if (source is not null) { try { await source.DisposeAsync(); } catch { } }
            _audioCapture = null;
            GhostCaptureStatus = "Could not start audio capture: " + ex.Message;
            return ex.Message;
        }
        return null;
    }

    private async Task RunAudioCaptureAsync(IAudioCaptureSource source, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var block = await source.ReadAsync(token);
                if (block is null)
                {
                    if (_audioCapture == source)
                    {
                        var error = source switch
                        {
                            WasapiLoopbackCaptureSource w when !string.IsNullOrWhiteSpace(w.LastError) => w.LastError,
                            LinuxMonitorCaptureSource l when !string.IsNullOrWhiteSpace(l.LastError) => l.LastError,
                            _ => null,
                        };
                        GhostCaptureStatus = "Audio capture stopped: the source ended" + (error is null ? "." : " (" + error + ").");
                    }
                    break;
                }
                _audioCaptureBlocks++;
                _audioCaptureFrames += block.Samples.Length / Math.Max(1, block.Channels);
                var levels = AudioLevelMeter.Measure(block.Samples);
                if (levels.Peak > _audioCapturePeak) _audioCapturePeak = levels.Peak;
                _audioCaptureRms = levels.Rms;
                _audioCaptureLastMs = block.CapturedAtMs;
                if (_audioOnsetCounter is not null) _audioCaptureOnsets += _audioOnsetCounter.Observe(block);
                if (_audioCapture == source && _audioCaptureBlocks % 5 == 0)
                    GhostCaptureStatus = "Capturing " + source.Info.Name + ": " + _audioCaptureBlocks + " block(s), " + _audioCaptureFrames + " frame(s), level " + _audioCaptureRms.ToString("0.000") + " RMS (peak " + _audioCapturePeak.ToString("0.000") + "), " + _audioCaptureOnsets + " onset(s), at " + (_audioCaptureLastMs / 1000.0).ToString("0.0") + " s. Status only; the playback clock is not anchored from capture.";
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (_audioCapture == source) GhostCaptureStatus = "Audio capture stopped: " + ex.Message;
        }
    }

    [RelayCommand]
    private async Task GhostStopCaptureAsync()
    {
        await StopGhostCaptureAsync("Audio capture stopped. The source was closed; no audio device setting was changed.");
    }

    private async Task StopGhostCaptureAsync(string? status)
    {
        var source = _audioCapture;
        var cts = _audioCaptureCts;
        var task = _audioCaptureTask;
        _audioCapture = null;
        _audioCaptureCts = null;
        _audioCaptureTask = null;
        if (source is null)
        {
            if (status is not null) GhostCaptureStatus = status;
            return;
        }
        try { cts?.Cancel(); } catch { }
        try { await source.StopAsync(); } catch { }
        if (task is not null) { try { await task; } catch { } }
        try { await source.DisposeAsync(); } catch { }
        cts?.Dispose();
        if (status is not null) GhostCaptureStatus = status;
    }

    [ObservableProperty] private string ghostLocalEndpointInfo = "";

    private void RefreshGhostLocalEndpointInfo()
    {
        var record = GhostSessionStore.Read(BackstagePaths.GhostSessionFile);
        if (record is null)
        {
            GhostLocalEndpointInfo = "No published Ghost Performer session record. Start the loopback API to write "
                + BackstagePaths.GhostSessionFile + ".";
            return;
        }
        GhostLocalEndpointInfo = "Published session: " + record.BaseUrl
            + " (host " + record.Host + ", token file " + record.TokenFile + "). "
            + "Pocket Remix Studio's desktop shell reads this record through desktop:ghost-session and connects without a manual address or token copy.";
    }
}
