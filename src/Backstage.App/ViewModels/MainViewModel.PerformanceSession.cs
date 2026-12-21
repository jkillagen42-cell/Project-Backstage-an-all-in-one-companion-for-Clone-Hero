using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Backstage.Core;
using Backstage.Core.GhostPerformer;
using Backstage.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Backstage.App.ViewModels;

/// <summary>
/// One-click Performance Session. Start checks stored paths and devices, starts Ghost Performer,
/// publishes and validates the session record, launches Pocket Remix Studio, verifies its local
/// connection where supported, launches Clone Hero and optionally starts read-only audio capture.
/// Stop closes only session-owned apps and services, and always asks apps to close gracefully.
/// </summary>
public sealed partial class MainViewModel
{
    private PerformanceSessionOrchestrator? _sessionOrchestrator;
    private readonly List<SessionOwnedApp> _sessionOwnedApps = new();
    private bool _sessionOwnedGhostHost;
    private bool _sessionOwnedAudioCapture;
    private int _pocketBaselineRequests;
    private bool _sessionPreferencesLoading;

    public ObservableCollection<SessionStepRow> SessionRunSteps { get; } = new();
    public string[] WindowPlacementOptions { get; } = SessionPlacementText.Labels.ToArray();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartPerformanceSessionCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopPerformanceSessionCommand))]
    private bool isSessionBusy;

    [ObservableProperty] private bool sessionIsActive;
    [ObservableProperty] private string sessionRunStatus = "No Performance Session has been started yet. Start it to open the saved setup.";
    [ObservableProperty] private bool sessionPreferLaunchCloneHero = true;
    [ObservableProperty] private bool sessionPreferLaunchPocketRemix = true;
    [ObservableProperty] private bool sessionPreferAudioCapture;
    [ObservableProperty] private string sessionCloneHeroPlacement = SessionPlacementText.Labels[0];
    [ObservableProperty] private string sessionPocketRemixPlacement = SessionPlacementText.Labels[0];

    private sealed record SessionOwnedApp(string RowKey, OwnedProcess Process);

    private PerformanceSessionOrchestrator SessionOrchestrator =>
        _sessionOrchestrator ??= new PerformanceSessionOrchestrator(new VmSessionOperations(this));

    partial void OnSessionPreferLaunchCloneHeroChanged(bool value) => SaveSessionPreferences();
    partial void OnSessionPreferLaunchPocketRemixChanged(bool value) => SaveSessionPreferences();
    partial void OnSessionPreferAudioCaptureChanged(bool value) => SaveSessionPreferences();
    partial void OnSessionCloneHeroPlacementChanged(string value) => SaveSessionPreferences();
    partial void OnSessionPocketRemixPlacementChanged(string value) => SaveSessionPreferences();

    private PerformanceSessionPreferences BuildSessionPreferences()
    {
        var prefs = new PerformanceSessionPreferences
        {
            LaunchCloneHero = SessionPreferLaunchCloneHero,
            LaunchPocketRemix = SessionPreferLaunchPocketRemix,
            StartAudioCapture = SessionPreferAudioCapture,
            CloneHeroWindowPlacement = SessionPlacementText.FromLabel(SessionCloneHeroPlacement),
            PocketRemixWindowPlacement = SessionPlacementText.FromLabel(SessionPocketRemixPlacement),
            LastSuccessfulUtc = _config.PerformanceSession?.LastSuccessfulUtc,
            PerformanceRoutingMode = PerformanceRoutingModeText.ToCode(PerformanceRoutingModeText.Parse(SessionPerformanceRouting)),
            WatchCurrentSong = SessionWatchCurrentSong,
            AutoPrepareCloneHeroSong = SessionAutoPrepareCloneHeroSong,
            CurrentSongFilePath = string.IsNullOrWhiteSpace(SessionCurrentSongFile) ? null : SessionCurrentSongFile.Trim(),
        };
        prefs.Normalize();
        return prefs;
    }

    /// <summary>Saves startup preferences automatically (on every change and after a successful start).</summary>
    private void SaveSessionPreferences()
    {
        if (_sessionPreferencesLoading) return;
        _config.PerformanceSession = BuildSessionPreferences();
        SaveConfig();
    }

    private bool CanStartPerformanceSession() => !IsSessionBusy;
    private bool CanStopPerformanceSession() => !IsSessionBusy;

    [RelayCommand(CanExecute = nameof(CanStartPerformanceSession))]
    private async Task StartPerformanceSessionAsync()
    {
        if (IsSessionBusy) return;
        IsSessionBusy = true;
        SessionRunSteps.Clear();
        SessionRunStatus = "Starting Performance Session...";
        try
        {
            // Re-check the stored application paths and devices right before starting.
            RefreshDetection();
            var context = BuildSessionStartupContext();
            var preferences = BuildSessionPreferences();
            var orchestrator = SessionOrchestrator;
            var result = await orchestrator.StartAsync(context, preferences, ApplySessionStep);
            SessionRunStatus = result.Summary;
            SessionIsActive = orchestrator.IsActive;
            if (result.Started)
            {
                var saved = BuildSessionPreferences();
                saved.LastSuccessfulUtc = DateTimeOffset.UtcNow.ToString("o");
                _config.PerformanceSession = saved;
                SaveConfig();
            }
            RefreshSessionReadiness();
        }
        catch (Exception ex)
        {
            SessionRunStatus = "Performance Session startup failed: " + ex.Message;
        }
        finally
        {
            IsSessionBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanStopPerformanceSession))]
    private async Task StopPerformanceSessionAsync()
    {
        if (IsSessionBusy) return;
        IsSessionBusy = true;
        SessionRunSteps.Clear();
        SessionRunStatus = "Stopping Performance Session...";
        try
        {
            var orchestrator = SessionOrchestrator;
            var result = await orchestrator.StopAsync(ApplySessionStep);
            SessionRunStatus = result.Summary;
            SessionIsActive = orchestrator.IsActive;
            RefreshSessionReadiness();
        }
        catch (Exception ex)
        {
            SessionRunStatus = "Performance Session stop failed: " + ex.Message;
        }
        finally
        {
            IsSessionBusy = false;
        }
    }

    private SessionStartupContext BuildSessionStartupContext()
    {
        var resolution = ResolvePocketRemix();
        string cloneProblem = "";
        if (_install is null) cloneProblem = "Clone Hero was not found at the saved path or a known location.";
        else if (!File.Exists(_install.ExePath)) cloneProblem = "Clone Hero.exe was not found at " + _install.ExePath + ".";
        IReadOnlyList<string> midi;
        try { midi = WindowsMidiProbe.ListInputs().Select(p => p.Name).ToList(); }
        catch { midi = Array.Empty<string>(); }
        return new SessionStartupContext(
            _install?.ExePath,
            cloneProblem,
            resolution.ExecutablePath,
            resolution.Note,
            _adapter.IsOk,
            _adapter.State + ": " + _adapter.Message,
            midi);
    }

    private void ApplySessionStep(SessionStep step)
    {
        var existing = SessionRunSteps.FirstOrDefault(r => r.Key == step.Key);
        if (existing is null) SessionRunSteps.Add(new SessionStepRow(step));
        else existing.Apply(step);
    }

    private void TrackOwnedProcess(string rowKey, string displayName, Process? process, string exePath)
    {
        var owned = SessionProcesses.Capture(process, exePath, displayName);
        if (owned is null) return;
        _sessionOwnedApps.RemoveAll(a => a.RowKey == rowKey);
        _sessionOwnedApps.Add(new SessionOwnedApp(rowKey, owned));
    }

    private async Task<SessionLaunchOutcome> EnsureCloneHeroRunningAsync(string exePath, bool trackOwnership, SessionWindowPlacement placement, CancellationToken ct)
    {
        if (_install is null || !SamePath(_install.ExePath, exePath))
        {
            RefreshDetection();
            if (_install is null || !SamePath(_install.ExePath, exePath))
                return new SessionLaunchOutcome(false, false, "Clone Hero was not found at " + exePath + ".");
        }
        if (GameLauncher.IsRunning(exePath))
            return new SessionLaunchOutcome(true, true, "Clone Hero is already running. Backstage did not start a second instance and did not change its window.");

        Process? process;
        try { process = GameLauncher.Launch(_install!); }
        catch (Exception ex) { return new SessionLaunchOutcome(false, false, "could not start Clone Hero: " + ex.Message); }
        if (trackOwnership) TrackOwnedProcess("clone-hero", "Clone Hero", process, exePath);
        var detail = "Started from " + exePath + ". Select a song there when its song list is ready.";
        if (process is not null && placement != SessionWindowPlacement.LeaveAsOpened)
        {
            var placed = await WindowPlacement.ApplyAsync(process, placement, TimeSpan.FromSeconds(8), ct);
            detail += " " + placed.Detail;
        }
        return new SessionLaunchOutcome(true, false, detail);
    }

    /// <summary>Adapter from the one-click Performance Session to the existing app features.</summary>
    private sealed class VmSessionOperations : IPerformanceSessionOperations
    {
        private readonly MainViewModel _vm;
        public VmSessionOperations(MainViewModel vm) => _vm = vm;

        public Task<SessionGhostStartOutcome> EnsureGhostHostAsync(CancellationToken ct)
        {
            var outcome = _vm.EnsureGhostHostStarted();
            if (outcome.Ok && !outcome.AlreadyRunning) _vm._sessionOwnedGhostHost = true;
            return Task.FromResult(outcome);
        }

        public async Task<SessionRecordOutcome> PublishAndValidateRecordAsync(CancellationToken ct)
        {
            if (_vm._ghostHost is null)
                return new SessionRecordOutcome(false, "The Ghost Performer loopback API is not running.");
            try
            {
                GhostSessionStore.Write(BackstagePaths.GhostSessionFile, _vm._ghostHost.TokenFilePath ?? "", _vm._ghostHost.BaseUrl);
            }
            catch (Exception ex)
            {
                return new SessionRecordOutcome(false, "Could not write the session record: " + ex.Message);
            }
            var validation = await GhostSessionValidator.ValidatePublishedAsync(BackstagePaths.GhostSessionFile, ct);
            return new SessionRecordOutcome(validation.Ok, validation.Detail);
        }

        public Task<SessionLaunchOutcome> EnsurePocketRemixAsync(string executablePath, SessionWindowPlacement placement, CancellationToken ct)
        {
            _vm._pocketBaselineRequests = _vm._ghostHost?.AuthenticatedRequestCount ?? 0;
            return _vm.EnsurePocketRemixRunningAsync(trackOwnership: true, placement, ct);
        }

        public async Task<SessionConnectionOutcome> WaitForPocketConnectionAsync(TimeSpan timeout, CancellationToken ct)
        {
            var host = _vm._ghostHost;
            if (host is null)
                return new SessionConnectionOutcome(false, false, "The Ghost Performer loopback API is not running, so the connection cannot be checked.");
            int baselineRequests = _vm._pocketBaselineRequests;
            var deadline = DateTime.UtcNow + timeout;
            while (true)
            {
                int subscribers = host.EventSubscriberCount;
                int requests = host.AuthenticatedRequestCount;
                if (subscribers > 0)
                    return new SessionConnectionOutcome(true, true,
                        "Connected: " + subscribers + " authenticated event-stream client(s) subscribed to the Ghost Performer API. A local connection is confirmed; synchronized playback is not claimed.");
                if (requests > baselineRequests)
                    return new SessionConnectionOutcome(true, true,
                        "Connected: " + (requests - baselineRequests) + " new authenticated ghost/v1 request(s) arrived from a local client. A local connection is confirmed; synchronized playback is not claimed.");
                if (DateTime.UtcNow >= deadline) break;
                try { await Task.Delay(250, ct); }
                catch (OperationCanceledException) { break; }
            }
            return new SessionConnectionOutcome(false, true,
                "No connection to the Ghost Performer API was observed within " + (int)Math.Max(1, timeout.TotalSeconds) +
                " s. Pocket Remix Studio may still be starting, or it may not have picked up the session record. Restart it once and re-check. Synchronized playback is not claimed.");
        }

        public Task<SessionLaunchOutcome> EnsureCloneHeroAsync(string cloneHeroExePath, SessionWindowPlacement placement, CancellationToken ct) =>
            _vm.EnsureCloneHeroRunningAsync(cloneHeroExePath, trackOwnership: true, placement, ct);

        public async Task<string?> StartAudioCaptureAsync(CancellationToken ct)
        {
            var wasRunning = _vm._audioCapture is not null;
            var error = await _vm.EnsureAudioCaptureStartedAsync();
            if (error is null && !wasRunning && _vm._audioCapture is not null) _vm._sessionOwnedAudioCapture = true;
            return error;
        }

        public async Task<IReadOnlyList<SessionAppCloseResult>> CloseSessionOwnedAppsAsync(CancellationToken ct)
        {
            var results = new List<SessionAppCloseResult>();
            var owned = _vm._sessionOwnedApps.ToList();
            _vm._sessionOwnedApps.Clear();
            foreach (var app in owned)
                results.Add(await SessionProcesses.CloseGracefullyAsync(app.Process, TimeSpan.FromSeconds(8), ct));
            return results;
        }

        public async Task<SessionCaptureStopOutcome> StopAudioCaptureAsync(CancellationToken ct)
        {
            if (!_vm._sessionOwnedAudioCapture)
                return new SessionCaptureStopOutcome(false, "Audio capture was not started by this session; nothing to stop.");
            _vm._sessionOwnedAudioCapture = false;
            await _vm.StopGhostCaptureAsync("Audio capture stopped. The source was closed; no audio device setting was changed.");
            return new SessionCaptureStopOutcome(true, "Stopped. The source was closed; no audio device setting was changed.");
        }

        public async Task<SessionServiceStopOutcome> StopGhostHostAsync(CancellationToken ct)
        {
            if (!_vm._sessionOwnedGhostHost)
                return new SessionServiceStopOutcome(true, "The loopback API was already running before this session; left running.");
            _vm._sessionOwnedGhostHost = false;
            return await _vm.StopGhostHostForSessionAsync();
        }
    }
}

public sealed partial class SessionStepRow : ObservableObject
{
    public SessionStepRow(SessionStep step)
    {
        Key = step.Key;
        Apply(step);
    }

    public string Key { get; }
    [ObservableProperty] private string title = "";
    [ObservableProperty] private string statusText = "";
    [ObservableProperty] private string detail = "";

    public void Apply(SessionStep step)
    {
        Title = step.Title;
        StatusText = Describe(step.Status);
        Detail = step.Detail;
    }

    public static string Describe(SessionStepStatus status) => status switch
    {
        SessionStepStatus.Ok => "OK",
        SessionStepStatus.Warning => "WARNING",
        SessionStepStatus.Failed => "FAILED",
        SessionStepStatus.Skipped => "SKIPPED",
        _ => status.ToString(),
    };
}
