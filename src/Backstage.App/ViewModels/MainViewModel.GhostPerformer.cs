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
        if (_ghostHost is not null)
        {
            GhostStatus = "Loopback API is already running at " + _ghostHost.BaseUrl + ".";
            return;
        }
        try
        {
            var session = new GhostPerformanceSession(GhostMonotonicMs);
            session.SetSong(null, null, null, null);
            session.Midi.Devices.Connect("virtual-lx25", "Virtual Nektar Impact LX25+", "Nektar (simulated)", isVirtual: true);
            var host = new GhostApiHost(session, tokenFilePath: BackstagePaths.GhostTokenFile, port: 0);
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
            GhostStatus = "Loopback API running on 127.0.0.1 only. The clock is metadata-only until an anchor is sent; no physical audio capture adapter is built yet. Pocket Remix Studio can now discover this session automatically.";
            RefreshGhostState();
        }
        catch (Exception ex)
        {
            GhostStatus = "Could not start the loopback API: " + ex.Message;
        }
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
        _ghostHost = null;
        _ghostSession = null;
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
