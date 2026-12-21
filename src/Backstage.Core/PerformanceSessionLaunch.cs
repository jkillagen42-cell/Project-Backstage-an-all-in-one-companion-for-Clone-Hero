using Backstage.Core.GhostPerformer;

namespace Backstage.Core;

/// <summary>Optional window placement for an app launched by a Performance Session.</summary>
public enum SessionWindowPlacement
{
    LeaveAsOpened,
    Maximize,
    SecondMonitor,
    SecondMonitorMaximized,
}

/// <summary>Robust text mapping for saved window-placement preferences (never throws on bad input).</summary>
public static class SessionPlacementText
{
    public const string LeaveAsOpened = "leave";
    public const string Maximize = "maximize";
    public const string SecondMonitor = "second-monitor";
    public const string SecondMonitorMaximized = "second-monitor-maximized";

    public static readonly string[] Codes = { LeaveAsOpened, Maximize, SecondMonitor, SecondMonitorMaximized };
    public static readonly string[] Labels = { "Leave as opened", "Maximize", "Second monitor", "Second monitor, maximized" };

    public static string Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return LeaveAsOpened;
        var trimmed = code.Trim();
        foreach (var known in Codes)
            if (string.Equals(known, trimmed, StringComparison.OrdinalIgnoreCase)) return known;
        return LeaveAsOpened;
    }

    public static SessionWindowPlacement Parse(string? code) => Normalize(code) switch
    {
        Maximize => SessionWindowPlacement.Maximize,
        SecondMonitor => SessionWindowPlacement.SecondMonitor,
        SecondMonitorMaximized => SessionWindowPlacement.SecondMonitorMaximized,
        _ => SessionWindowPlacement.LeaveAsOpened,
    };

    public static string ToCode(SessionWindowPlacement placement) => placement switch
    {
        SessionWindowPlacement.Maximize => Maximize,
        SessionWindowPlacement.SecondMonitor => SecondMonitor,
        SessionWindowPlacement.SecondMonitorMaximized => SecondMonitorMaximized,
        _ => LeaveAsOpened,
    };

    public static string ToLabel(string? code) => Parse(code) switch
    {
        SessionWindowPlacement.Maximize => Labels[1],
        SessionWindowPlacement.SecondMonitor => Labels[2],
        SessionWindowPlacement.SecondMonitorMaximized => Labels[3],
        _ => Labels[0],
    };

    public static string FromLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return LeaveAsOpened;
        for (int i = 0; i < Labels.Length; i++)
            if (string.Equals(Labels[i], label.Trim(), StringComparison.OrdinalIgnoreCase)) return Codes[i];
        return Normalize(label);
    }
}

/// <summary>Text mapping for the audio routing mode shared by Backstage and Pocket Remix Studio.</summary>
public static class PerformanceRoutingModeText
{
    public static readonly string[] Labels =
    {
        "Normal Clone Hero",
        "Live Remix Performance",
        "Monitoring",
    };

    public static PerformanceRoutingMode Parse(string? labelOrCode)
    {
        if (string.IsNullOrWhiteSpace(labelOrCode)) return PerformanceRoutingMode.NormalCloneHero;
        var value = labelOrCode.Trim();
        if (value.StartsWith("live", StringComparison.OrdinalIgnoreCase)) return PerformanceRoutingMode.LiveRemixPerformance;
        if (value.StartsWith("monitor", StringComparison.OrdinalIgnoreCase)) return PerformanceRoutingMode.Monitoring;
        if (value.StartsWith("normal", StringComparison.OrdinalIgnoreCase)) return PerformanceRoutingMode.NormalCloneHero;
        return PerformanceRoutingMode.NormalCloneHero;
    }

    public static string ToLabel(PerformanceRoutingMode mode) => mode switch
    {
        PerformanceRoutingMode.LiveRemixPerformance => Labels[1],
        PerformanceRoutingMode.Monitoring => Labels[2],
        _ => Labels[0],
    };

    public static string ToCode(PerformanceRoutingMode mode) => mode.ToString();
}

/// <summary>
/// Startup preferences for the one-click Performance Session. They are saved in Backstage's own
/// config.json and default to the user's last successful configuration.
/// </summary>
public sealed class PerformanceSessionPreferences
{
    public bool LaunchCloneHero { get; set; } = true;
    public bool LaunchPocketRemix { get; set; } = true;
    public bool StartAudioCapture { get; set; }
    public string CloneHeroWindowPlacement { get; set; } = SessionPlacementText.LeaveAsOpened;
    public string PocketRemixWindowPlacement { get; set; } = SessionPlacementText.LeaveAsOpened;
    public string? LastSuccessfulUtc { get; set; }
    /// <summary>Audio routing mode: NormalCloneHero, LiveRemixPerformance or Monitoring.</summary>
    public string PerformanceRoutingMode { get; set; } = nameof(Backstage.Core.GhostPerformer.PerformanceRoutingMode.NormalCloneHero);
    /// <summary>Watch Clone Hero's currentsong.txt metadata export for song changes.</summary>
    public bool WatchCurrentSong { get; set; } = true;
    /// <summary>Prepare the detected chart automatically. Manual selection always stays available.</summary>
    public bool AutoPrepareCloneHeroSong { get; set; } = true;
    /// <summary>Optional override path for currentsong.txt; empty uses the detected Clone Hero locations.</summary>
    public string? CurrentSongFilePath { get; set; }

    public void Normalize()
    {
        CloneHeroWindowPlacement = SessionPlacementText.Normalize(CloneHeroWindowPlacement);
        PocketRemixWindowPlacement = SessionPlacementText.Normalize(PocketRemixWindowPlacement);
        LastSuccessfulUtc = string.IsNullOrWhiteSpace(LastSuccessfulUtc) ? null : LastSuccessfulUtc!.Trim();
        PerformanceRoutingMode = PerformanceRoutingModeText.ToCode(PerformanceRoutingModeText.Parse(PerformanceRoutingMode));
        CurrentSongFilePath = string.IsNullOrWhiteSpace(CurrentSongFilePath) ? null : CurrentSongFilePath!.Trim();
    }
}

/// <summary>Result of resolving the Pocket Remix Studio desktop executable.</summary>
public sealed record PocketRemixResolution(
    string? ExecutablePath,
    bool FromSavedPath,
    bool MigratedFromLegacyPath,
    bool SavedPathMissing,
    bool UsesLegacyPath,
    string Note);

/// <summary>
/// Resolves the Pocket Remix Studio desktop executable. A saved path that exists always wins, so
/// the version the user selected stays selected after a restart. A saved path in the old
/// "PocketRemixStudio-Backstage-1" folder is migrated to a known newer location when one exists,
/// and the caller reports and saves that change; it never silently selects an older folder.
/// </summary>
public static class PocketRemixLocator
{
    public const string LegacyFolderMarker = "PocketRemixStudio-Backstage-1";
    public const string ResponsiveFolderMarker = "PocketRemixStudio-Responsive";

    /// <summary>The owner-verified Responsive executable path on the target Windows PC [REPORTED].</summary>
    public const string VerifiedResponsiveDefault = @"C:\workspace\PocketRemixStudio-Responsive\PocketRemixStudio.exe";

    public static IReadOnlyList<string> DefaultCandidates() => new[]
    {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Pocket Remix Studio", "Pocket Remix Studio.exe"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PocketRemixStudio", "Pocket Remix Studio.exe"),
        Path.Combine(AppContext.BaseDirectory, "Pocket Remix Studio", "Pocket Remix Studio.exe"),
        VerifiedResponsiveDefault,
    };

    public static PocketRemixResolution Resolve(string? savedPath, IEnumerable<string>? candidates = null, Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        savedPath = string.IsNullOrWhiteSpace(savedPath) ? null : savedPath.Trim();
        var list = (candidates ?? DefaultCandidates())
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim())
            .ToList();
        // Known defaults never include the legacy Backstage-1 folder; older builds are not offered.
        var preferred = list
            .Where(c => !IsLegacy(c) && fileExists(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (savedPath is not null)
        {
            if (fileExists(savedPath))
            {
                if (IsLegacy(savedPath))
                {
                    var newer = preferred.FirstOrDefault(c => !string.Equals(c, savedPath, StringComparison.OrdinalIgnoreCase));
                    if (newer is not null)
                        return new PocketRemixResolution(newer, false, true, false, false,
                            "The saved Pocket Remix Studio path pointed to an older folder (" + savedPath + "). Backstage switched to " + newer + " and saved it; the older folder is not selected again.");
                }
                return new PocketRemixResolution(savedPath, true, false, false, IsLegacy(savedPath),
                    IsLegacy(savedPath)
                        ? "The saved path still points to the older " + LegacyFolderMarker + " folder, and no newer known location exists. Backstage kept your saved path. Use Browse to select the Responsive build."
                        : "");
            }

            var fallback = preferred.FirstOrDefault(c => !string.Equals(c, savedPath, StringComparison.OrdinalIgnoreCase));
            if (fallback is not null)
                return new PocketRemixResolution(fallback, false, false, true, false,
                    "The saved Pocket Remix Studio path was not found (" + savedPath + "). Using " + fallback + " instead; choose Browse to save the new path.");
            return new PocketRemixResolution(null, false, false, true, false,
                "The saved Pocket Remix Studio path was not found (" + savedPath + "). Choose Browse to locate PocketRemixStudio.exe.");
        }

        var found = preferred.FirstOrDefault();
        if (found is not null)
            return new PocketRemixResolution(found, false, false, false, false, "Found at a known location: " + found);
        return new PocketRemixResolution(null, false, false, false, false, "Pocket Remix Studio's desktop app was not found on this PC.");
    }

    private static bool IsLegacy(string path) =>
        path.Contains(LegacyFolderMarker, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Result of checking the published ghost/v1 session record against the live loopback host.</summary>
public sealed record GhostSessionValidation(bool Ok, string Detail);

/// <summary>
/// Reads the published local session record, checks that it is loopback only and that its token
/// file exists, then asks the local host for state with the per-run token. Token values are never
/// returned in the detail text.
/// </summary>
public static class GhostSessionValidator
{
    public static async Task<GhostSessionValidation> ValidatePublishedAsync(string sessionPath, CancellationToken ct = default)
    {
        var record = GhostSessionStore.Read(sessionPath);
        if (record is null)
            return new GhostSessionValidation(false, "No valid ghost/v1 session record was published at " + sessionPath + ".");
        if (!GhostSessionStore.IsLoopbackBaseUrl(record.BaseUrl))
            return new GhostSessionValidation(false, "The session record does not use a loopback 127.0.0.1 address.");
        if (string.IsNullOrWhiteSpace(record.TokenFile) || !File.Exists(record.TokenFile))
            return new GhostSessionValidation(false, "The session token file listed in the record is missing.");

        string token;
        try { token = File.ReadAllText(record.TokenFile).Trim(); }
        catch (Exception ex) { return new GhostSessionValidation(false, "The session token file could not be read (" + ex.Message + ")."); }
        if (token.Length == 0)
            return new GhostSessionValidation(false, "The session token file is empty.");

        try
        {
            using var client = new GhostApiClient(record.BaseUrl, token);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            var state = await client.GetStateAsync(timeout.Token);
            if (!string.Equals(state.Protocol, GhostPerformanceSession.Protocol, StringComparison.Ordinal))
                return new GhostSessionValidation(false, "The host answered with protocol '" + state.Protocol + "' instead of ghost/v1.");
            return new GhostSessionValidation(true,
                "Validated: " + record.BaseUrl + " answered GET /ghost/v1/state with ghost/v1 using the per-run token (loopback only; token not shown).");
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            return new GhostSessionValidation(false,
                "The ghost/v1 host did not accept the published record (" + ex.GetType().Name + "). Authentication failed or the host is not reachable.");
        }
    }
}

public enum SessionStepStatus { Ok, Warning, Failed, Skipped }

public sealed record SessionStep(string Key, string Title, SessionStepStatus Status, string Detail);

/// <summary>What the computer-side checks found before a one-click start begins.</summary>
public sealed record SessionStartupContext(
    string? CloneHeroExePath,
    string CloneHeroProblem,
    string? PocketRemixExecutable,
    string PocketRemixNote,
    bool AdapterOk,
    string AdapterDetail,
    IReadOnlyList<string> MidiInputs);

public sealed record SessionStartResult(bool Started, bool StartedWithWarnings, string Summary, IReadOnlyList<SessionStep> Steps);

public sealed record SessionStopResult(bool StoppedCleanly, string Summary, IReadOnlyList<SessionStep> Steps);

public sealed record SessionGhostStartOutcome(bool Ok, bool AlreadyRunning, string Detail);

public sealed record SessionRecordOutcome(bool Ok, string Detail);

public sealed record SessionLaunchOutcome(bool Ok, bool AlreadyRunning, string Detail);

public sealed record SessionConnectionOutcome(bool Connected, bool Supported, string Detail);

public sealed record SessionAppCloseResult(string AppKey, string AppName, bool Owned, bool Closed, string Detail);

public sealed record SessionCaptureStopOutcome(bool Stopped, string Detail);

public sealed record SessionServiceStopOutcome(bool Ok, string Detail);

/// <summary>
/// Side effects the one-click Performance Session needs. The app implements this by calling the
/// existing Ghost Performer host, Pocket Remix launcher and GameLauncher code; tests use a fake.
/// </summary>
public interface IPerformanceSessionOperations
{
    Task<SessionGhostStartOutcome> EnsureGhostHostAsync(CancellationToken ct);
    Task<SessionRecordOutcome> PublishAndValidateRecordAsync(CancellationToken ct);
    Task<SessionLaunchOutcome> EnsurePocketRemixAsync(string executablePath, SessionWindowPlacement placement, CancellationToken ct);
    Task<SessionConnectionOutcome> WaitForPocketConnectionAsync(TimeSpan timeout, CancellationToken ct);
    Task<SessionLaunchOutcome> EnsureCloneHeroAsync(string cloneHeroExePath, SessionWindowPlacement placement, CancellationToken ct);
    Task<string?> StartAudioCaptureAsync(CancellationToken ct);
    Task<IReadOnlyList<SessionAppCloseResult>> CloseSessionOwnedAppsAsync(CancellationToken ct);
    Task<SessionCaptureStopOutcome> StopAudioCaptureAsync(CancellationToken ct);
    Task<SessionServiceStopOutcome> StopGhostHostAsync(CancellationToken ct);
}

/// <summary>
/// One-click Performance Session startup and shutdown. Start checks stored paths and devices,
/// starts Ghost Performer, publishes and validates the local session record, launches Pocket Remix
/// Studio and verifies its local connection where supported, launches Clone Hero and optionally
/// starts read-only audio capture. Stop closes only session-owned apps and services, asks apps to
/// close gracefully and never force-terminates anything. One request runs at a time.
/// </summary>
public sealed class PerformanceSessionOrchestrator
{
    public static readonly TimeSpan DefaultPocketConnectWait = TimeSpan.FromSeconds(8);

    private readonly IPerformanceSessionOperations _ops;
    private readonly TimeSpan _pocketConnectWait;
    private readonly object _gate = new();
    private bool _busy;
    private bool _active;

    public PerformanceSessionOrchestrator(IPerformanceSessionOperations ops, TimeSpan? pocketConnectWait = null)
    {
        _ops = ops ?? throw new ArgumentNullException(nameof(ops));
        _pocketConnectWait = pocketConnectWait ?? DefaultPocketConnectWait;
    }

    public bool IsBusy { get { lock (_gate) return _busy; } }

    /// <summary>True while a started session still has session-owned apps or services to stop.</summary>
    public bool IsActive { get { lock (_gate) return _active; } }

    public async Task<SessionStartResult> StartAsync(
        SessionStartupContext context,
        PerformanceSessionPreferences preferences,
        Action<SessionStep>? onStep = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(preferences);
        lock (_gate)
        {
            if (_busy)
                return new SessionStartResult(false, false, "A Performance Session request is already in progress. Wait for it to finish.", Array.Empty<SessionStep>());
            _busy = true;
        }

        var steps = new List<SessionStep>();
        void Report(SessionStep step) { steps.Add(step); onStep?.Invoke(step); }
        bool sessionOwnsSomething = false;
        int warnings = 0;

        try
        {
            // 1. Stored application paths.
            string? cloneHero = null;
            if (preferences.LaunchCloneHero)
            {
                if (string.IsNullOrWhiteSpace(context.CloneHeroExePath) || !string.IsNullOrWhiteSpace(context.CloneHeroProblem))
                {
                    Report(new SessionStep("clone-hero-path", "Clone Hero path", SessionStepStatus.Failed,
                        string.IsNullOrWhiteSpace(context.CloneHeroProblem) ? "Clone Hero executable was not found." : context.CloneHeroProblem));
                    return new SessionStartResult(false, false,
                        "Could not start the Performance Session: Clone Hero was not found. Set its folder in Settings, then try again.", steps);
                }
                cloneHero = context.CloneHeroExePath;
                Report(new SessionStep("clone-hero-path", "Clone Hero path", SessionStepStatus.Ok, cloneHero));
            }
            else
            {
                Report(new SessionStep("clone-hero-path", "Clone Hero path", SessionStepStatus.Skipped, "Launch Clone Hero is off in the startup preferences."));
            }

            string? pocketRemix = null;
            if (preferences.LaunchPocketRemix)
            {
                if (string.IsNullOrWhiteSpace(context.PocketRemixExecutable))
                {
                    warnings++;
                    Report(new SessionStep("pocket-remix-path", "Pocket Remix Studio path", SessionStepStatus.Warning,
                        AppendNote("Pocket Remix Studio executable was not found. Continuing without it; use Browse in the Pocket Remix Studio section to locate PocketRemixStudio.exe.", context.PocketRemixNote)));
                }
                else
                {
                    pocketRemix = context.PocketRemixExecutable;
                    Report(new SessionStep("pocket-remix-path", "Pocket Remix Studio path", SessionStepStatus.Ok,
                        AppendNote(pocketRemix, context.PocketRemixNote)));
                }
            }
            else
            {
                Report(new SessionStep("pocket-remix-path", "Pocket Remix Studio path", SessionStepStatus.Skipped, "Launch Pocket Remix Studio is off in the startup preferences."));
            }

            // 2. Devices (read-only checks; missing devices are warnings, not fatal).
            if (context.AdapterOk)
            {
                Report(new SessionStep("adapter", "Xbox Wireless Adapter", SessionStepStatus.Ok, context.AdapterDetail));
            }
            else
            {
                warnings++;
                Report(new SessionStep("adapter", "Xbox Wireless Adapter", SessionStepStatus.Warning,
                    context.AdapterDetail + " The session can still start; connect the adapter and re-check."));
            }
            if (context.MidiInputs.Count > 0)
            {
                Report(new SessionStep("midi-inputs", "MIDI inputs", SessionStepStatus.Ok,
                    context.MidiInputs.Count + " MIDI input(s) listed: " + string.Join(", ", context.MidiInputs)));
            }
            else
            {
                warnings++;
                Report(new SessionStep("midi-inputs", "MIDI inputs", SessionStepStatus.Warning,
                    "No MIDI inputs are listed by Windows. The session can still start; connect the Nektar LX25+ by USB and re-check."));
            }

            // 3. Ghost Performer loopback API.
            var ghost = await _ops.EnsureGhostHostAsync(ct);
            if (!ghost.Ok)
            {
                Report(new SessionStep("ghost-host", "Ghost Performer loopback API", SessionStepStatus.Failed, ghost.Detail));
                return new SessionStartResult(false, false,
                    "Could not start the Performance Session: the Ghost Performer loopback API did not start. " + ghost.Detail, steps);
            }
            if (!ghost.AlreadyRunning) sessionOwnsSomething = true;
            Report(new SessionStep("ghost-host", "Ghost Performer loopback API", SessionStepStatus.Ok, ghost.Detail));

            // 4. Publish and validate the local session record.
            var record = await _ops.PublishAndValidateRecordAsync(ct);
            if (!record.Ok)
            {
                Report(new SessionStep("ghost-record", "Published session record", SessionStepStatus.Failed, record.Detail));
                lock (_gate) _active = _active || sessionOwnsSomething;
                return new SessionStartResult(false, false,
                    "The Performance Session stopped: the local session record was not valid. " + record.Detail, steps);
            }
            Report(new SessionStep("ghost-record", "Published session record", SessionStepStatus.Ok, record.Detail));

            // 5. Pocket Remix Studio and its local connection check.
            if (pocketRemix is not null)
            {
                var pocketPlacement = SessionPlacementText.Parse(preferences.PocketRemixWindowPlacement);
                var launch = await _ops.EnsurePocketRemixAsync(pocketRemix, pocketPlacement, ct);
                if (!launch.Ok)
                {
                    warnings++;
                    Report(new SessionStep("pocket-remix-launch", "Pocket Remix Studio", SessionStepStatus.Warning, "Not launched: " + launch.Detail));
                }
                else
                {
                    if (!launch.AlreadyRunning) sessionOwnsSomething = true;
                    Report(new SessionStep("pocket-remix-launch", "Pocket Remix Studio", SessionStepStatus.Ok, launch.Detail));
                    var connection = await _ops.WaitForPocketConnectionAsync(_pocketConnectWait, ct);
                    if (connection.Connected)
                        Report(new SessionStep("pocket-remix-connection", "Pocket Remix connection", SessionStepStatus.Ok, connection.Detail));
                    else if (!connection.Supported)
                        Report(new SessionStep("pocket-remix-connection", "Pocket Remix connection", SessionStepStatus.Skipped, connection.Detail));
                    else
                    {
                        warnings++;
                        Report(new SessionStep("pocket-remix-connection", "Pocket Remix connection", SessionStepStatus.Warning, connection.Detail));
                    }
                }
            }

            // 6. Clone Hero.
            bool cloneHeroOk = true;
            if (cloneHero is not null)
            {
                var clonePlacement = SessionPlacementText.Parse(preferences.CloneHeroWindowPlacement);
                var game = await _ops.EnsureCloneHeroAsync(cloneHero, clonePlacement, ct);
                if (!game.Ok)
                {
                    cloneHeroOk = false;
                    warnings++;
                    Report(new SessionStep("clone-hero", "Clone Hero", SessionStepStatus.Failed, "Not launched: " + game.Detail));
                }
                else
                {
                    if (!game.AlreadyRunning) sessionOwnsSomething = true;
                    Report(new SessionStep("clone-hero", "Clone Hero", SessionStepStatus.Ok, game.Detail));
                }
            }
            else if (!preferences.LaunchCloneHero)
            {
                Report(new SessionStep("clone-hero", "Clone Hero", SessionStepStatus.Skipped, "Launch Clone Hero is off in the startup preferences."));
            }

            // 7. Optional read-only audio capture.
            if (preferences.StartAudioCapture)
            {
                var captureError = await _ops.StartAudioCaptureAsync(ct);
                if (captureError is null)
                    Report(new SessionStep("audio-capture", "Read-only audio capture", SessionStepStatus.Ok,
                        "Started. Levels and onsets are status only; the playback clock is not anchored from capture."));
                else
                {
                    warnings++;
                    Report(new SessionStep("audio-capture", "Read-only audio capture", SessionStepStatus.Warning, "Did not start: " + captureError));
                }
            }
            else
            {
                Report(new SessionStep("audio-capture", "Read-only audio capture", SessionStepStatus.Skipped, "Audio capture is off in the startup preferences."));
            }

            lock (_gate) _active = _active || sessionOwnsSomething || ghost.Ok;

            string summary;
            if (cloneHeroOk)
            {
                summary = warnings == 0
                    ? "Performance Session started. All steps passed. Select a song in Clone Hero. Synchronized playback has not been physically verified."
                    : "Performance Session started with " + warnings + " warning(s). Review the steps below. Synchronized playback has not been physically verified.";
            }
            else
            {
                summary = "Performance Session started with errors: Clone Hero did not launch. Review the steps below, then stop the session or try again.";
            }
            return new SessionStartResult(cloneHeroOk, cloneHeroOk && warnings > 0, summary, steps);
        }
        catch (OperationCanceledException)
        {
            lock (_gate) _active = _active || sessionOwnsSomething;
            return new SessionStartResult(false, false, "Performance Session startup was cancelled.", steps);
        }
        catch (Exception ex)
        {
            lock (_gate) _active = _active || sessionOwnsSomething;
            return new SessionStartResult(false, false, "Performance Session startup failed: " + ex.Message, steps);
        }
        finally
        {
            lock (_gate) _busy = false;
        }
    }

    public async Task<SessionStopResult> StopAsync(Action<SessionStep>? onStep = null, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_busy)
                return new SessionStopResult(false, "A Performance Session request is already in progress. Wait for it to finish.", Array.Empty<SessionStep>());
            if (!_active)
                return new SessionStopResult(true, "No Performance Session is running.", Array.Empty<SessionStep>());
            _busy = true;
        }

        var steps = new List<SessionStep>();
        void Report(SessionStep step) { steps.Add(step); onStep?.Invoke(step); }
        int warnings = 0;
        try
        {
            // 1. Ask session-owned apps to close. A close prompt or unsaved work is respected.
            var closes = await _ops.CloseSessionOwnedAppsAsync(ct);
            if (closes.Count == 0)
                Report(new SessionStep("apps-stop", "Applications", SessionStepStatus.Skipped, "No applications were started by this Performance Session."));
            foreach (var close in closes)
            {
                var status = !close.Owned ? SessionStepStatus.Skipped : close.Closed ? SessionStepStatus.Ok : SessionStepStatus.Warning;
                if (status == SessionStepStatus.Warning) warnings++;
                Report(new SessionStep("app-" + close.AppKey, close.AppName, status, close.Detail));
            }

            // 2. Stop read-only audio capture.
            var capture = await _ops.StopAudioCaptureAsync(ct);
            Report(new SessionStep("capture-stop", "Read-only audio capture", capture.Stopped ? SessionStepStatus.Ok : SessionStepStatus.Skipped, capture.Detail));

            // 3. Stop the Ghost Performer loopback API.
            var ghost = await _ops.StopGhostHostAsync(ct);
            if (!ghost.Ok) warnings++;
            Report(new SessionStep("ghost-stop", "Ghost Performer loopback API", ghost.Ok ? SessionStepStatus.Ok : SessionStepStatus.Warning, ghost.Detail));

            lock (_gate) _active = false;
            var summary = warnings == 0
                ? "Performance Session stopped. Session-owned applications and services were closed gracefully; nothing was force-closed."
                : "Performance Session stopped with " + warnings + " warning(s). Some windows may still be open or prompts may need an answer. Backstage never force-closes an application.";
            return new SessionStopResult(warnings == 0, summary, steps);
        }
        catch (Exception ex)
        {
            lock (_gate) _active = false;
            return new SessionStopResult(false, "Performance Session stop hit an error: " + ex.Message, steps);
        }
        finally
        {
            lock (_gate) _busy = false;
        }
    }

    private static string AppendNote(string text, string? note) =>
        string.IsNullOrWhiteSpace(note) ? text : text + " — " + note.Trim();
}
