using Backstage.Core;
using Backstage.Core.GhostPerformer;
using Xunit;

namespace Backstage.Core.Tests;

public class PerformanceSessionStartupTests
{
    private sealed class FakeOperations : IPerformanceSessionOperations
    {
        public List<string> Calls { get; } = new();
        public SessionGhostStartOutcome GhostOutcome { get; set; } = new(true, false, "Started at http://127.0.0.1:5555 (127.0.0.1 only).");
        public SessionRecordOutcome RecordOutcome { get; set; } = new(true, "Validated loopback record.");
        public SessionLaunchOutcome PocketOutcome { get; set; } = new(true, false, "Launched Pocket Remix Studio.");
        public SessionConnectionOutcome ConnectionOutcome { get; set; } = new(true, true, "Connected: 1 authenticated event-stream client.");
        public SessionLaunchOutcome CloneOutcome { get; set; } = new(true, false, "Started Clone Hero.");
        public string? CaptureError { get; set; }
        public SessionCaptureStopOutcome CaptureStopOutcome { get; set; } = new(true, "Stopped.");
        public SessionServiceStopOutcome GhostStopOutcome { get; set; } = new(true, "Stopped; token and session record removed.");
        public List<SessionAppCloseResult> CloseResults { get; } = new();
        public TaskCompletionSource? GhostGate { get; set; }
        public SessionWindowPlacement? PocketPlacement { get; private set; }
        public SessionWindowPlacement? ClonePlacement { get; private set; }
        public TimeSpan? ConnectionWait { get; private set; }

        public async Task<SessionGhostStartOutcome> EnsureGhostHostAsync(CancellationToken ct)
        {
            Calls.Add("ghost");
            if (GhostGate is not null) await GhostGate.Task;
            return GhostOutcome;
        }

        public Task<SessionRecordOutcome> PublishAndValidateRecordAsync(CancellationToken ct)
        {
            Calls.Add("record");
            return Task.FromResult(RecordOutcome);
        }

        public Task<SessionLaunchOutcome> EnsurePocketRemixAsync(string executablePath, SessionWindowPlacement placement, CancellationToken ct)
        {
            Calls.Add("pocket");
            PocketPlacement = placement;
            return Task.FromResult(PocketOutcome);
        }

        public Task<SessionConnectionOutcome> WaitForPocketConnectionAsync(TimeSpan timeout, CancellationToken ct)
        {
            Calls.Add("wait-pocket");
            ConnectionWait = timeout;
            return Task.FromResult(ConnectionOutcome);
        }

        public Task<SessionLaunchOutcome> EnsureCloneHeroAsync(string cloneHeroExePath, SessionWindowPlacement placement, CancellationToken ct)
        {
            Calls.Add("clone");
            ClonePlacement = placement;
            return Task.FromResult(CloneOutcome);
        }

        public Task<string?> StartAudioCaptureAsync(CancellationToken ct)
        {
            Calls.Add("capture-start");
            return Task.FromResult(CaptureError);
        }

        public Task<IReadOnlyList<SessionAppCloseResult>> CloseSessionOwnedAppsAsync(CancellationToken ct)
        {
            Calls.Add("close-apps");
            return Task.FromResult<IReadOnlyList<SessionAppCloseResult>>(CloseResults.ToList());
        }

        public Task<SessionCaptureStopOutcome> StopAudioCaptureAsync(CancellationToken ct)
        {
            Calls.Add("capture-stop");
            return Task.FromResult(CaptureStopOutcome);
        }

        public Task<SessionServiceStopOutcome> StopGhostHostAsync(CancellationToken ct)
        {
            Calls.Add("ghost-stop");
            return Task.FromResult(GhostStopOutcome);
        }
    }

    private static SessionStartupContext Context(
        string? cloneHero = @"C:\Games\CloneHero-v1.1.0.6169\Clone Hero.exe",
        string cloneProblem = "",
        string? pocketRemix = @"C:\workspace\PocketRemixStudio-Responsive\PocketRemixStudio.exe",
        string pocketNote = "",
        bool adapterOk = true,
        string adapterDetail = "Adapter OK: Adapter is present and OK.",
        IReadOnlyList<string>? midi = null) =>
        new(cloneHero, cloneProblem, pocketRemix, pocketNote, adapterOk, adapterDetail, midi ?? new[] { "Nektar Impact LX25+" });

    private static PerformanceSessionPreferences Prefs(
        bool cloneHero = true, bool pocket = true, bool capture = false, string clonePlacement = "leave", string pocketPlacement = "leave") =>
        new()
        {
            LaunchCloneHero = cloneHero,
            LaunchPocketRemix = pocket,
            StartAudioCapture = capture,
            CloneHeroWindowPlacement = clonePlacement,
            PocketRemixWindowPlacement = pocketPlacement,
        };

    [Fact]
    public async Task Normal_start_runs_steps_in_order_and_skips_audio_capture_by_default()
    {
        var ops = new FakeOperations();
        var orchestrator = new PerformanceSessionOrchestrator(ops, TimeSpan.FromMilliseconds(1));
        var reported = new List<SessionStep>();

        var result = await orchestrator.StartAsync(Context(), Prefs(), reported.Add);

        Assert.True(result.Started);
        Assert.False(result.StartedWithWarnings);
        Assert.Equal(new[] { "ghost", "record", "pocket", "wait-pocket", "clone" }, ops.Calls);
        Assert.Equal(new[] { "clone-hero-path", "pocket-remix-path", "adapter", "midi-inputs", "ghost-host", "ghost-record", "pocket-remix-launch", "pocket-remix-connection", "clone-hero", "audio-capture" }, result.Steps.Select(s => s.Key));
        Assert.Equal(result.Steps, reported);
        Assert.Equal(SessionStepStatus.Skipped, result.Steps.Single(s => s.Key == "audio-capture").Status);
        Assert.Contains("Synchronized playback has not been physically verified", result.Summary);
        Assert.True(orchestrator.IsActive);
        Assert.False(orchestrator.IsBusy);
    }

    [Fact]
    public async Task Optional_audio_capture_starts_when_enabled_and_warns_when_it_fails()
    {
        var ops = new FakeOperations();
        var orchestrator = new PerformanceSessionOrchestrator(ops, TimeSpan.FromMilliseconds(1));

        var ok = await orchestrator.StartAsync(Context(), Prefs(capture: true));
        Assert.True(ok.Started);
        Assert.False(ok.StartedWithWarnings);
        Assert.Contains("capture-start", ops.Calls);
        Assert.Equal(SessionStepStatus.Ok, ok.Steps.Single(s => s.Key == "audio-capture").Status);

        var failing = new FakeOperations { CaptureError = "pactl was not found on PATH" };
        var orchestrator2 = new PerformanceSessionOrchestrator(failing, TimeSpan.FromMilliseconds(1));
        var warned = await orchestrator2.StartAsync(Context(), Prefs(capture: true));
        Assert.True(warned.Started);
        Assert.True(warned.StartedWithWarnings);
        var step = warned.Steps.Single(s => s.Key == "audio-capture");
        Assert.Equal(SessionStepStatus.Warning, step.Status);
        Assert.Contains("pactl was not found", step.Detail);
    }

    [Fact]
    public async Task Window_placement_preferences_are_passed_to_the_launchers()
    {
        var ops = new FakeOperations();
        var orchestrator = new PerformanceSessionOrchestrator(ops, TimeSpan.FromMilliseconds(1));

        await orchestrator.StartAsync(Context(), Prefs(
            clonePlacement: SessionPlacementText.SecondMonitorMaximized,
            pocketPlacement: SessionPlacementText.Maximize));

        Assert.Equal(SessionWindowPlacement.Maximize, ops.PocketPlacement);
        Assert.Equal(SessionWindowPlacement.SecondMonitorMaximized, ops.ClonePlacement);
    }

    [Fact]
    public async Task Already_running_apps_are_not_launched_again()
    {
        var ops = new FakeOperations
        {
            GhostOutcome = new SessionGhostStartOutcome(true, true, "Already running at http://127.0.0.1:5555."),
            PocketOutcome = new SessionLaunchOutcome(true, true, "Already running."),
            CloneOutcome = new SessionLaunchOutcome(true, true, "Already running."),
            ConnectionOutcome = new SessionConnectionOutcome(true, true, "Connected."),
        };
        var orchestrator = new PerformanceSessionOrchestrator(ops, TimeSpan.FromMilliseconds(1));

        var result = await orchestrator.StartAsync(Context(), Prefs());

        Assert.True(result.Started);
        Assert.False(result.StartedWithWarnings);
        Assert.Equal(1, ops.Calls.Count(c => c == "pocket"));
        Assert.Equal(1, ops.Calls.Count(c => c == "clone"));
        Assert.Contains("Already running", result.Steps.Single(s => s.Key == "pocket-remix-launch").Detail);
        Assert.Contains("Already running", result.Steps.Single(s => s.Key == "clone-hero").Detail);
    }

    [Fact]
    public async Task Missing_clone_hero_fails_before_any_action()
    {
        var ops = new FakeOperations();
        var orchestrator = new PerformanceSessionOrchestrator(ops);
        var context = Context(cloneHero: null, cloneProblem: "Clone Hero was not found at the saved path or a known location.");

        var result = await orchestrator.StartAsync(context, Prefs());

        Assert.False(result.Started);
        Assert.Empty(ops.Calls);
        var step = Assert.Single(result.Steps);
        Assert.Equal(SessionStepStatus.Failed, step.Status);
        Assert.Contains("Clone Hero", result.Summary);
        Assert.False(orchestrator.IsActive);
    }

    [Fact]
    public async Task Missing_adapter_and_midi_inputs_warn_but_startup_continues()
    {
        var ops = new FakeOperations();
        var orchestrator = new PerformanceSessionOrchestrator(ops, TimeSpan.FromMilliseconds(1));
        var context = Context(adapterOk: false, adapterDetail: "Adapter missing: Xbox Wireless Adapter was not found.", midi: Array.Empty<string>());

        var result = await orchestrator.StartAsync(context, Prefs());

        Assert.True(result.Started);
        Assert.True(result.StartedWithWarnings);
        Assert.Equal(SessionStepStatus.Warning, result.Steps.Single(s => s.Key == "adapter").Status);
        Assert.Equal(SessionStepStatus.Warning, result.Steps.Single(s => s.Key == "midi-inputs").Status);
        Assert.Contains("clone", ops.Calls);
    }

    [Fact]
    public async Task Missing_pocket_remix_warns_and_still_launches_clone_hero()
    {
        var ops = new FakeOperations();
        var orchestrator = new PerformanceSessionOrchestrator(ops, TimeSpan.FromMilliseconds(1));

        var result = await orchestrator.StartAsync(Context(pocketRemix: null, pocketNote: "Pocket Remix Studio's desktop app was not found on this PC."), Prefs());

        Assert.True(result.Started);
        Assert.True(result.StartedWithWarnings);
        Assert.DoesNotContain("pocket", ops.Calls);
        Assert.Contains("clone", ops.Calls);
        var step = result.Steps.Single(s => s.Key == "pocket-remix-path");
        Assert.Equal(SessionStepStatus.Warning, step.Status);
        Assert.Contains("not found", step.Detail);
    }

    [Fact]
    public async Task Ghost_api_startup_failure_stops_startup_and_leaves_nothing_active()
    {
        var ops = new FakeOperations { GhostOutcome = new SessionGhostStartOutcome(false, false, "Could not start the loopback API: port unavailable.") };
        var orchestrator = new PerformanceSessionOrchestrator(ops, TimeSpan.FromMilliseconds(1));

        var result = await orchestrator.StartAsync(Context(), Prefs());

        Assert.False(result.Started);
        Assert.Equal(new[] { "ghost" }, ops.Calls);
        Assert.Equal(SessionStepStatus.Failed, result.Steps.Last().Status);
        Assert.Contains("Ghost Performer loopback API did not start", result.Summary);
        Assert.False(orchestrator.IsActive);

        var stop = await orchestrator.StopAsync();
        Assert.True(stop.StoppedCleanly);
        Assert.Contains("No Performance Session is running", stop.Summary);
        Assert.Equal(new[] { "ghost" }, ops.Calls);
    }

    [Fact]
    public async Task Invalid_session_record_stops_before_launching_apps_and_stop_can_clean_up()
    {
        var ops = new FakeOperations { RecordOutcome = new SessionRecordOutcome(false, "No valid ghost/v1 session record was published.") };
        var orchestrator = new PerformanceSessionOrchestrator(ops, TimeSpan.FromMilliseconds(1));

        var result = await orchestrator.StartAsync(Context(), Prefs());

        Assert.False(result.Started);
        Assert.Equal(new[] { "ghost", "record" }, ops.Calls);
        Assert.Equal(SessionStepStatus.Failed, result.Steps.Single(s => s.Key == "ghost-record").Status);
        Assert.True(orchestrator.IsActive);

        ops.Calls.Clear();
        ops.GhostStopOutcome = new SessionServiceStopOutcome(true, "Stopped.");
        var stop = await orchestrator.StopAsync();
        Assert.True(stop.StoppedCleanly);
        Assert.Contains("ghost-stop", ops.Calls);
        Assert.False(orchestrator.IsActive);
    }

    [Fact]
    public async Task Pocket_remix_connection_failure_warns_and_clone_hero_still_starts()
    {
        var ops = new FakeOperations { ConnectionOutcome = new SessionConnectionOutcome(false, true, "No connection observed within 8 s.") };
        var orchestrator = new PerformanceSessionOrchestrator(ops, TimeSpan.FromSeconds(8));

        var result = await orchestrator.StartAsync(Context(), Prefs());

        Assert.True(result.Started);
        Assert.True(result.StartedWithWarnings);
        Assert.Equal(TimeSpan.FromSeconds(8), ops.ConnectionWait);
        Assert.Equal(SessionStepStatus.Warning, result.Steps.Single(s => s.Key == "pocket-remix-connection").Status);
        Assert.Contains("clone", ops.Calls);
    }

    [Fact]
    public async Task Unsupported_pocket_connection_check_is_skipped_not_a_warning()
    {
        var ops = new FakeOperations { ConnectionOutcome = new SessionConnectionOutcome(false, false, "Connection check is not supported.") };
        var orchestrator = new PerformanceSessionOrchestrator(ops, TimeSpan.FromMilliseconds(1));

        var result = await orchestrator.StartAsync(Context(), Prefs());

        Assert.True(result.Started);
        Assert.False(result.StartedWithWarnings);
        Assert.Equal(SessionStepStatus.Skipped, result.Steps.Single(s => s.Key == "pocket-remix-connection").Status);
    }

    [Fact]
    public async Task Pocket_remix_launch_failure_warns_and_clone_hero_still_starts()
    {
        var ops = new FakeOperations { PocketOutcome = new SessionLaunchOutcome(false, false, "could not start PocketRemixStudio.exe.") };
        var orchestrator = new PerformanceSessionOrchestrator(ops, TimeSpan.FromMilliseconds(1));

        var result = await orchestrator.StartAsync(Context(), Prefs());

        Assert.True(result.Started);
        Assert.True(result.StartedWithWarnings);
        Assert.DoesNotContain("wait-pocket", ops.Calls);
        Assert.Equal(SessionStepStatus.Warning, result.Steps.Single(s => s.Key == "pocket-remix-launch").Status);
        Assert.Contains("clone", ops.Calls);
    }

    [Fact]
    public async Task Clone_hero_launch_failure_is_reported_and_session_can_still_be_stopped()
    {
        var ops = new FakeOperations { CloneOutcome = new SessionLaunchOutcome(false, false, "could not start Clone Hero.") };
        var orchestrator = new PerformanceSessionOrchestrator(ops, TimeSpan.FromMilliseconds(1));

        var result = await orchestrator.StartAsync(Context(), Prefs());

        Assert.False(result.Started);
        Assert.Equal(SessionStepStatus.Failed, result.Steps.Single(s => s.Key == "clone-hero").Status);
        Assert.Contains("errors", result.Summary);
        Assert.True(orchestrator.IsActive);

        ops.CloseResults.Add(new SessionAppCloseResult("pocket-remix", "Pocket Remix Studio", true, true, "Closed."));
        ops.Calls.Clear();
        var stop = await orchestrator.StopAsync();
        Assert.True(stop.StoppedCleanly);
        Assert.Equal(new[] { "close-apps", "capture-stop", "ghost-stop" }, ops.Calls);
    }

    [Fact]
    public async Task Repeated_start_and_stop_clicks_are_rejected_while_a_request_is_running()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ops = new FakeOperations { GhostGate = gate };
        var orchestrator = new PerformanceSessionOrchestrator(ops, TimeSpan.FromMilliseconds(1));

        var first = orchestrator.StartAsync(Context(), Prefs());
        for (int i = 0; i < 100 && !ops.Calls.Contains("ghost"); i++) await Task.Delay(5);
        Assert.True(orchestrator.IsBusy);

        var second = await orchestrator.StartAsync(Context(), Prefs());
        Assert.False(second.Started);
        Assert.Contains("already in progress", second.Summary);
        Assert.Empty(second.Steps);
        Assert.Equal(1, ops.Calls.Count(c => c == "ghost"));

        var stopDuringStart = await orchestrator.StopAsync();
        Assert.False(stopDuringStart.StoppedCleanly);
        Assert.Contains("already in progress", stopDuringStart.Summary);
        Assert.Empty(stopDuringStart.Steps);

        gate.SetResult();
        var finished = await first;
        Assert.True(finished.Started);
        Assert.False(orchestrator.IsBusy);
    }

    [Fact]
    public async Task Stop_requests_close_of_session_apps_then_stops_capture_and_host()
    {
        var ops = new FakeOperations();
        var orchestrator = new PerformanceSessionOrchestrator(ops, TimeSpan.FromMilliseconds(1));
        await orchestrator.StartAsync(Context(), Prefs(capture: true));
        ops.Calls.Clear();
        ops.CloseResults.Add(new SessionAppCloseResult("pocket-remix", "Pocket Remix Studio", true, true, "Closed after a graceful close request."));
        ops.CloseResults.Add(new SessionAppCloseResult("clone-hero", "Clone Hero", true, true, "Closed after a graceful close request."));

        var stop = await orchestrator.StopAsync();

        Assert.True(stop.StoppedCleanly);
        Assert.Equal(new[] { "close-apps", "capture-stop", "ghost-stop" }, ops.Calls);
        Assert.Equal(new[] { "app-pocket-remix", "app-clone-hero", "capture-stop", "ghost-stop" }, stop.Steps.Select(s => s.Key));
        Assert.All(stop.Steps, s => Assert.Equal(SessionStepStatus.Ok, s.Status));
        Assert.Contains("nothing was force-closed", stop.Summary);
        Assert.False(orchestrator.IsActive);
    }

    [Fact]
    public async Task Stop_with_an_open_close_prompt_warns_and_never_force_closes()
    {
        var ops = new FakeOperations();
        var orchestrator = new PerformanceSessionOrchestrator(ops, TimeSpan.FromMilliseconds(1));
        await orchestrator.StartAsync(Context(), Prefs());
        ops.Calls.Clear();
        ops.CloseResults.Add(new SessionAppCloseResult("clone-hero", "Clone Hero", true, false, "A close request was sent, but the app is still open. It may be showing a save or close prompt."));

        var stop = await orchestrator.StopAsync();

        Assert.False(stop.StoppedCleanly);
        var step = stop.Steps.Single(s => s.Key == "app-clone-hero");
        Assert.Equal(SessionStepStatus.Warning, step.Status);
        Assert.Contains("save or close prompt", step.Detail);
        Assert.Equal(new[] { "close-apps", "capture-stop", "ghost-stop" }, ops.Calls);
        Assert.Contains("never force-closes", stop.Summary);
        Assert.False(orchestrator.IsActive);
    }

    [Fact]
    public async Task Stop_skips_a_process_that_no_longer_belongs_to_the_session()
    {
        var ops = new FakeOperations();
        var orchestrator = new PerformanceSessionOrchestrator(ops, TimeSpan.FromMilliseconds(1));
        await orchestrator.StartAsync(Context(), Prefs());
        ops.CloseResults.Add(new SessionAppCloseResult("clone-hero", "Clone Hero", false, false, "The process no longer matches the one Backstage launched. It was left running."));

        var stop = await orchestrator.StopAsync();

        Assert.True(stop.StoppedCleanly);
        Assert.Equal(SessionStepStatus.Skipped, stop.Steps.Single(s => s.Key == "app-clone-hero").Status);
    }

    [Fact]
    public async Task Stop_without_an_active_session_does_nothing()
    {
        var ops = new FakeOperations();
        var orchestrator = new PerformanceSessionOrchestrator(ops);

        var stop = await orchestrator.StopAsync();

        Assert.True(stop.StoppedCleanly);
        Assert.Contains("No Performance Session is running", stop.Summary);
        Assert.Empty(stop.Steps);
        Assert.Empty(ops.Calls);
    }

    [Fact]
    public async Task Stop_with_no_owned_apps_reports_skipped_apps_and_stops_services()
    {
        var ops = new FakeOperations
        {
            GhostOutcome = new SessionGhostStartOutcome(true, true, "Already running before the session."),
            PocketOutcome = new SessionLaunchOutcome(true, true, "Already running."),
            CloneOutcome = new SessionLaunchOutcome(true, true, "Already running."),
        };
        var orchestrator = new PerformanceSessionOrchestrator(ops, TimeSpan.FromMilliseconds(1));
        await orchestrator.StartAsync(Context(), Prefs());
        ops.Calls.Clear();

        var stop = await orchestrator.StopAsync();

        Assert.True(stop.StoppedCleanly);
        Assert.Equal(SessionStepStatus.Skipped, stop.Steps.Single(s => s.Key == "apps-stop").Status);
        Assert.Equal(new[] { "close-apps", "capture-stop", "ghost-stop" }, ops.Calls);
    }

    // ---------- Preferences and executable-path persistence ----------

    [Fact]
    public void Startup_preferences_round_trip_through_config_and_legacy_config_gets_defaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bs-sessionprefs-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "config.json");
        try
        {
            var store = new SettingsStore(path);
            var cfg = store.Load();
            Assert.True(cfg.PerformanceSession.LaunchCloneHero);
            Assert.True(cfg.PerformanceSession.LaunchPocketRemix);
            Assert.False(cfg.PerformanceSession.StartAudioCapture);
            Assert.Equal(SessionPlacementText.LeaveAsOpened, cfg.PerformanceSession.CloneHeroWindowPlacement);
            Assert.Equal(SessionPlacementText.LeaveAsOpened, cfg.PerformanceSession.PocketRemixWindowPlacement);

            cfg.PerformanceSession.LaunchPocketRemix = false;
            cfg.PerformanceSession.StartAudioCapture = true;
            cfg.PerformanceSession.CloneHeroWindowPlacement = SessionPlacementText.SecondMonitor;
            cfg.PerformanceSession.PocketRemixWindowPlacement = SessionPlacementText.Maximize;
            cfg.PerformanceSession.LastSuccessfulUtc = "2026-12-21T10:00:00.0000000Z";
            cfg.PocketRemixExecutable = @"C:\workspace\PocketRemixStudio-Responsive\PocketRemixStudio.exe";
            store.Save(cfg);

            var reloaded = store.Load().PerformanceSession;
            Assert.True(reloaded.LaunchCloneHero);
            Assert.False(reloaded.LaunchPocketRemix);
            Assert.True(reloaded.StartAudioCapture);
            Assert.Equal(SessionPlacementText.SecondMonitor, reloaded.CloneHeroWindowPlacement);
            Assert.Equal(SessionPlacementText.Maximize, reloaded.PocketRemixWindowPlacement);
            Assert.Equal("2026-12-21T10:00:00.0000000Z", reloaded.LastSuccessfulUtc);
            Assert.Equal(@"C:\workspace\PocketRemixStudio-Responsive\PocketRemixStudio.exe", store.Load().PocketRemixExecutable);

            // Older config without the PerformanceSession section still loads and keeps its saved path.
            File.WriteAllText(path, """{"Version":1,"GuitarModel":"Jaguar","PocketRemixExecutable":"C:\\workspace\\PocketRemixStudio-Responsive\\PocketRemixStudio.exe"}""");
            var legacy = store.Load();
            Assert.True(legacy.PerformanceSession.LaunchCloneHero);
            Assert.True(legacy.PerformanceSession.LaunchPocketRemix);
            Assert.False(legacy.PerformanceSession.StartAudioCapture);
            Assert.Equal(SessionPlacementText.LeaveAsOpened, legacy.PerformanceSession.PocketRemixWindowPlacement);
            Assert.Equal(@"C:\workspace\PocketRemixStudio-Responsive\PocketRemixStudio.exe", legacy.PocketRemixExecutable);

            // Unknown placement text is normalized to the safe default.
            File.WriteAllText(path, """{"Version":1,"PerformanceSession":{"PocketRemixWindowPlacement":"not-a-placement","CloneHeroWindowPlacement":"MAXIMIZE"}}""");
            var normalized = store.Load().PerformanceSession;
            Assert.Equal(SessionPlacementText.LeaveAsOpened, normalized.PocketRemixWindowPlacement);
            Assert.Equal(SessionPlacementText.Maximize, normalized.CloneHeroWindowPlacement);
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Placement_labels_map_to_saved_codes()
    {
        Assert.Equal("Leave as opened", SessionPlacementText.ToLabel("leave"));
        Assert.Equal("Maximize", SessionPlacementText.ToLabel("maximize"));
        Assert.Equal("Second monitor", SessionPlacementText.ToLabel("second-monitor"));
        Assert.Equal("Second monitor, maximized", SessionPlacementText.ToLabel("second-monitor-maximized"));
        Assert.Equal(SessionPlacementText.Maximize, SessionPlacementText.FromLabel("Maximize"));
        Assert.Equal(SessionPlacementText.SecondMonitorMaximized, SessionPlacementText.FromLabel("Second monitor, maximized"));
        Assert.Equal(SessionPlacementText.LeaveAsOpened, SessionPlacementText.FromLabel("unknown"));
        Assert.Equal(SessionWindowPlacement.SecondMonitorMaximized, SessionPlacementText.Parse("second-monitor-maximized"));
    }

    [Fact]
    public void Pocket_remix_saved_responsive_path_stays_selected_even_when_defaults_exist()
    {
        var root = Path.Combine(Path.GetTempPath(), "bs-prs-" + Guid.NewGuid().ToString("N"));
        try
        {
            var saved = Path.Combine(root, "PocketRemixStudio-Responsive", "PocketRemixStudio.exe");
            var other = Path.Combine(root, "Programs", "Pocket Remix Studio", "Pocket Remix Studio.exe");
            var legacy = Path.Combine(root, "PocketRemixStudio-Backstage-1", "PocketRemixStudio.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
            Directory.CreateDirectory(Path.GetDirectoryName(other)!);
            Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);
            File.WriteAllText(saved, "exe");
            File.WriteAllText(other, "exe");
            File.WriteAllText(legacy, "exe");

            var resolution = PocketRemixLocator.Resolve(saved, new[] { other, legacy, saved });

            Assert.Equal(saved, resolution.ExecutablePath);
            Assert.True(resolution.FromSavedPath);
            Assert.False(resolution.MigratedFromLegacyPath);
            Assert.False(resolution.SavedPathMissing);
            Assert.False(resolution.UsesLegacyPath);
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Pocket_remix_legacy_saved_path_migrates_to_the_responsive_build()
    {
        var root = Path.Combine(Path.GetTempPath(), "bs-prs-" + Guid.NewGuid().ToString("N"));
        try
        {
            var legacy = Path.Combine(root, "PocketRemixStudio-Backstage-1", "PocketRemixStudio.exe");
            var responsive = Path.Combine(root, "PocketRemixStudio-Responsive", "PocketRemixStudio.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);
            Directory.CreateDirectory(Path.GetDirectoryName(responsive)!);
            File.WriteAllText(legacy, "exe");
            File.WriteAllText(responsive, "exe");

            var resolution = PocketRemixLocator.Resolve(legacy, new[] { legacy, responsive });

            Assert.Equal(responsive, resolution.ExecutablePath);
            Assert.False(resolution.FromSavedPath);
            Assert.True(resolution.MigratedFromLegacyPath);
            Assert.Contains("older folder", resolution.Note);
            Assert.Contains("not selected again", resolution.Note);
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Pocket_remix_legacy_saved_path_is_kept_when_no_newer_location_exists()
    {
        var root = Path.Combine(Path.GetTempPath(), "bs-prs-" + Guid.NewGuid().ToString("N"));
        try
        {
            var legacy = Path.Combine(root, "PocketRemixStudio-Backstage-1", "PocketRemixStudio.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);
            File.WriteAllText(legacy, "exe");

            var resolution = PocketRemixLocator.Resolve(legacy, new[] { Path.Combine(root, "missing", "PocketRemixStudio.exe") });

            Assert.Equal(legacy, resolution.ExecutablePath);
            Assert.True(resolution.FromSavedPath);
            Assert.True(resolution.UsesLegacyPath);
            Assert.False(resolution.MigratedFromLegacyPath);
            Assert.Contains("older", resolution.Note);
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Pocket_remix_missing_saved_path_falls_back_with_a_visible_note_and_never_selects_legacy_defaults()
    {
        var root = Path.Combine(Path.GetTempPath(), "bs-prs-" + Guid.NewGuid().ToString("N"));
        try
        {
            var missing = Path.Combine(root, "gone", "PocketRemixStudio.exe");
            var fallback = Path.Combine(root, "PocketRemixStudio-Responsive", "PocketRemixStudio.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(fallback)!);
            File.WriteAllText(fallback, "exe");

            var withFallback = PocketRemixLocator.Resolve(missing, new[] { fallback });
            Assert.Equal(fallback, withFallback.ExecutablePath);
            Assert.True(withFallback.SavedPathMissing);
            Assert.False(withFallback.FromSavedPath);
            Assert.Contains("was not found", withFallback.Note);
            Assert.Contains("Browse", withFallback.Note);

            var noFallback = PocketRemixLocator.Resolve(missing, new[] { Path.Combine(root, "none", "PocketRemixStudio.exe") });
            Assert.Null(noFallback.ExecutablePath);
            Assert.True(noFallback.SavedPathMissing);

            // With no saved path, a legacy folder passed in the candidate list is never selected.
            var legacyOnly = Path.Combine(root, "PocketRemixStudio-Backstage-1", "PocketRemixStudio.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(legacyOnly)!);
            File.WriteAllText(legacyOnly, "exe");
            var noSaved = PocketRemixLocator.Resolve(null, new[] { legacyOnly });
            Assert.Null(noSaved.ExecutablePath);
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Saved_candidate_path_named_PocketRemixStudio_wins_over_the_responsive_fallback_after_reload()
    {
        var root = Path.Combine(Path.GetTempPath(), "bs-prs-candidate-" + Guid.NewGuid().ToString("N"));
        var configPath = Path.Combine(root, "config.json");
        try
        {
            var candidate = Path.Combine(root, "Candidates", "PocketRemixStudio-2.8.0", "Unpacked-Test", "PocketRemixStudio.exe");
            var responsive = Path.Combine(root, "PocketRemixStudio-Responsive", "PocketRemixStudio.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(candidate)!);
            Directory.CreateDirectory(Path.GetDirectoryName(responsive)!);
            File.WriteAllText(candidate, "exe");
            File.WriteAllText(responsive, "exe");

            var store = new SettingsStore(configPath);
            var cfg = store.Load();
            cfg.PocketRemixExecutable = candidate;
            store.Save(cfg);

            var reloaded = store.Load();
            Assert.Equal(candidate, reloaded.PocketRemixExecutable);
            var resolution = PocketRemixLocator.Resolve(reloaded.PocketRemixExecutable, new[] { responsive, candidate });
            Assert.Equal(candidate, resolution.ExecutablePath);
            Assert.True(resolution.FromSavedPath);
            Assert.False(resolution.MigratedFromLegacyPath);
            Assert.False(resolution.SavedPathMissing);
            Assert.Equal("", resolution.Note);
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Default_pocket_remix_candidates_include_the_verified_responsive_path_and_no_legacy_path()
    {
        var defaults = PocketRemixLocator.DefaultCandidates();
        Assert.Contains(PocketRemixLocator.VerifiedResponsiveDefault, defaults);
        Assert.DoesNotContain(defaults, p => p.Contains(PocketRemixLocator.LegacyFolderMarker, StringComparison.OrdinalIgnoreCase));
    }

    // ---------- Session record validation and host connection counters ----------

    [Fact]
    public async Task Published_session_record_validates_against_the_live_loopback_host_and_counters_observe_clients()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bs-ghostval-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var sessionPath = Path.Combine(dir, "session.json");
        var tokenPath = Path.Combine(dir, "token");
        await using var host = new GhostApiHost(new GhostPerformanceSession(), tokenFilePath: tokenPath, port: 0);
        host.Start();
        try
        {
            GhostSessionStore.Write(sessionPath, tokenPath, host.BaseUrl);

            var validation = await GhostSessionValidator.ValidatePublishedAsync(sessionPath);

            Assert.True(validation.Ok, validation.Detail);
            Assert.Contains(host.BaseUrl, validation.Detail);
            Assert.Contains("ghost/v1", validation.Detail);
            Assert.DoesNotContain(host.Token, validation.Detail);
            Assert.True(host.AuthenticatedRequestCount >= 1);

            // An authenticated SSE subscription is visible in EventSubscriberCount.
            using var client = new GhostApiClient(host.BaseUrl, host.Token);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await using (var events = client.ReadEventsAsync(cts.Token).GetAsyncEnumerator(cts.Token))
            {
                Assert.True(await events.MoveNextAsync());
                Assert.Equal("state", events.Current.Type);
                Assert.Equal(1, host.EventSubscriberCount);
                cts.Cancel();
                try { while (await events.MoveNextAsync()) { } }
                catch (OperationCanceledException) { }
            }
            for (int i = 0; i < 100 && host.EventSubscriberCount != 0; i++) await Task.Delay(100);
            Assert.Equal(0, host.EventSubscriberCount);

            // A wrong token in the token file fails validation without leaking either token.
            File.WriteAllText(tokenPath, "wrong-token-value");
            var wrong = await GhostSessionValidator.ValidatePublishedAsync(sessionPath);
            Assert.False(wrong.Ok);
            Assert.DoesNotContain("wrong-token-value", wrong.Detail);
            Assert.DoesNotContain(host.Token, wrong.Detail);

            // A missing token file fails clearly.
            File.Delete(tokenPath);
            var missingToken = await GhostSessionValidator.ValidatePublishedAsync(sessionPath);
            Assert.False(missingToken.Ok);
            Assert.Contains("token file", missingToken.Detail);

            // A missing or non-loopback record fails.
            var absent = await GhostSessionValidator.ValidatePublishedAsync(sessionPath + ".absent");
            Assert.False(absent.Ok);
            Assert.Contains("No valid ghost/v1 session record", absent.Detail);
            File.WriteAllText(sessionPath, """{"protocol":"ghost/v1","baseUrl":"http://192.168.1.50:8080","tokenFile":"t","host":"h","startedAtUnixMs":1}""");
            var nonLoopback = await GhostSessionValidator.ValidatePublishedAsync(sessionPath);
            Assert.False(nonLoopback.Ok);
        }
        finally
        {
            await host.StopAsync();
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task Session_record_validation_fails_after_the_host_stops()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bs-ghostval-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var sessionPath = Path.Combine(dir, "session.json");
        var tokenPath = Path.Combine(dir, "token");
        var host = new GhostApiHost(new GhostPerformanceSession(), tokenFilePath: tokenPath, port: 0);
        host.Start();
        GhostSessionStore.Write(sessionPath, tokenPath, host.BaseUrl);
        await host.StopAsync();
        File.WriteAllText(tokenPath, "unused-token"); // keep the token file so the HTTP check itself fails

        var validation = await GhostSessionValidator.ValidatePublishedAsync(sessionPath);

        Assert.False(validation.Ok);
        Assert.Contains("did not accept the published record", validation.Detail);
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
    }
}
