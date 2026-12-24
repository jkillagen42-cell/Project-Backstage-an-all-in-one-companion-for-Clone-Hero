using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Backstage.Core;
using Backstage.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Backstage.App.ViewModels;

/// <summary>
/// Performance Session section: one saved preset represents the whole workstation setup, and one
/// readiness list shows what is running, connected and still unverified right now.
/// </summary>
public sealed partial class MainViewModel
{
    private PerformanceSessionStore? _sessionStore;

    public ObservableCollection<SessionPresetRow> SessionPresetRows { get; } = new();
    [ObservableProperty] private SessionPresetRow? selectedSessionPreset;
    [ObservableProperty] private string newSessionName = "";
    [ObservableProperty] private string sessionStatus = "Open this section to see saved Performance Sessions.";
    [ObservableProperty] private string sessionReadinessSummary = "";
    public ObservableCollection<SessionReadyRow> SessionReadyRows { get; } = new();
    [ObservableProperty] private string? settingsPocketRemixPath;
    [ObservableProperty] private string pocketRemixStatus = "";
    [ObservableProperty] private string pocketRemixDetail = "";

    public static readonly string[] SessionSections = { "Performance Session", "Pocket Remix Studio" };

    private PerformanceSessionStore SessionStore =>
        _sessionStore ??= new PerformanceSessionStore(BackstagePaths.SessionPresetsFile);

    /// <summary>
    /// Known default install locations of Pocket Remix Studio's desktop shell, including the
    /// owner-verified Responsive build path. Read-only checks; nothing is installed from here.
    /// </summary>
    public static IReadOnlyList<string> PocketRemixDefaultPaths { get; } = PocketRemixLocator.DefaultCandidates();

    private void RefreshSessionCenter()
    {
        try
        {
            SessionPresetRows.Clear();
            foreach (var preset in SessionStore.Presets)
                SessionPresetRows.Add(new SessionPresetRow(preset.Id, preset.Name, DescribePreset(preset), preset));
            if (SessionPresetRows.Count > 0 && SelectedSessionPreset is null)
                SelectedSessionPreset = SessionPresetRows[0];
        }
        catch (Exception ex)
        {
            SessionStatus = "Could not read the saved Performance Sessions: " + ex.Message;
        }
        RefreshSessionReadiness();
    }

    private string DescribePreset(PerformanceSessionPreset preset)
    {
        var parts = new List<string>
        {
            preset.ControllerModel,
            "routing " + preset.RoutingPolicy,
            preset.AutoStartLoopbackApi ? "auto-start Ghost API" : "manual Ghost API",
            preset.LaunchPocketRemix && preset.PocketRemixIntegration ? "launches Pocket Remix" : "Pocket Remix off",
        };
        if (preset.MidiDeviceKey is { Length: > 0 }) parts.Add("MIDI " + preset.MidiDeviceKey);
        if (Math.Abs(preset.UserOffsetMs) > 0.5) parts.Add("offset " + preset.UserOffsetMs.ToString("0") + " ms");
        return string.Join(" · ", parts);
    }

    private void RefreshSessionReadiness()
    {
        SessionReadyRows.Clear();
        var problems = new List<string>();

        AddReadyRow("Ghost Performer loopback API",
            _ghostHost is not null ? "Running at " + _ghostHost.BaseUrl : "Stopped",
            _ghostHost is not null);
        if (_ghostHost is null) problems.Add("start the loopback API");

        var record = GhostSessionStore.Read(BackstagePaths.GhostSessionFile);
        AddReadyRow("Published Ghost session record",
            record is null ? "Not published" : record.BaseUrl + " (127.0.0.1 only)",
            record is not null);
        if (record is null) problems.Add("start the loopback API to publish it");

        AddReadyRow("Xbox Wireless Adapter",
            _adapter.State switch
            {
                DeviceStates.AdapterOk => "Detected, driver reported OK",
                DeviceStates.AdapterMissing => "Not detected",
                _ => _adapter.Message,
            },
            string.Equals(_adapter.State, DeviceStates.AdapterOk, StringComparison.OrdinalIgnoreCase));

        var midiPorts = WindowsMidiProbe.ListInputs();
        AddReadyRow("MIDI inputs (Windows winmm)",
            midiPorts.Count == 0 ? "None listed" : midiPorts.Count + ": " + string.Join(", ", midiPorts.Select(p => p.Name)),
            midiPorts.Count > 0);
        if (midiPorts.Count == 0) problems.Add("connect the Nektar LX25+ by USB");

        AddReadyRow("Clone Hero",
            _install is null ? "Not detected" : "Detected: " + _install.ExePath,
            _install is not null);
        if (_install is null) problems.Add("detect Clone Hero in Settings");

        var prsPath = FindPocketRemixExecutable();
        AddReadyRow("Pocket Remix Studio (desktop)",
            prsPath is null ? "Not found on this PC" : "Found: " + prsPath,
            prsPath is not null);
        if (prsPath is null) problems.Add("locate PocketRemixStudio.exe with Browse");

        AddReadyRow("Controller input",
            "Owner reports the Jaguar and Nektar LX25+ work; Backstage live input tests are not yet recorded on this PC",
            false);

        SessionReadinessSummary = problems.Count == 0
            ? "Every automated readiness check passes. Controller and MIDI input still need physical verification."
            : "Not ready: " + string.Join("; ", problems) + ".";
    }

    private void AddReadyRow(string name, string state, bool ready) =>
        SessionReadyRows.Add(new SessionReadyRow(name, state, ready ? "READY" : "PENDING"));

    /// <summary>
    /// Resolves the Pocket Remix Studio desktop executable with the saved path always first. A
    /// legacy "PocketRemixStudio-Backstage-1" saved path is migrated to the Responsive build when
    /// one exists; the migration is saved, so the newer path stays selected after a restart.
    /// </summary>
    private PocketRemixResolution ResolvePocketRemix()
    {
        var resolution = PocketRemixLocator.Resolve(_config.PocketRemixExecutable, PocketRemixDefaultPaths);
        if (resolution.MigratedFromLegacyPath && resolution.ExecutablePath is { Length: > 0 } migrated)
        {
            _config.PocketRemixExecutable = migrated;
            SettingsPocketRemixPath = migrated;
            SaveConfig();
        }
        return resolution;
    }

    public string? FindPocketRemixExecutable() => ResolvePocketRemix().ExecutablePath;

    private void RefreshPocketRemixInfo()
    {
        var resolution = ResolvePocketRemix();
        var path = resolution.ExecutablePath;
        SettingsPocketRemixPath = path is null
            ? (_config.PocketRemixExecutable is { Length: > 0 } saved ? "Saved path not found: " + saved : "No saved Pocket Remix Studio path.")
            : path + (resolution.FromSavedPath ? " (selected and saved)" : resolution.MigratedFromLegacyPath ? " (migrated from an older folder and saved)" : " (found automatically; choose Browse to save)");
        PocketRemixStatus = path is null
            ? "Pocket Remix Studio's desktop app was not found on this PC." + (string.IsNullOrWhiteSpace(resolution.Note) ? "" : " " + resolution.Note)
            : "Pocket Remix Studio found: " + path + (string.IsNullOrWhiteSpace(resolution.Note) ? "" : " — " + resolution.Note);
        PocketRemixDetail = path is null
            ? "Launch stays disabled until you locate PocketRemixStudio.exe with Browse, or install the desktop app from the project's own instructions. The browser PWA works with a manual address and token copy; use Open Pocket Remix Studio on the Ghost Performer section."
            : "When the Ghost Performer loopback API is running, Pocket Remix discovers it automatically through desktop:ghost-session (its main process reads %LOCALAPPDATA%\\Backstage\\ghost\\session.json) and connects with the per-run token. No token is passed on a command line. The saved path stays selected after restarting Backstage.";
    }

    [RelayCommand]
    private void SaveSessionPreset()
    {
        var name = string.IsNullOrWhiteSpace(NewSessionName) ? "Session " + DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm") : NewSessionName.Trim();
        var preset = CaptureCurrentState(name);
        try
        {
            SessionStore.Save(preset);
            NewSessionName = "";
            SessionStatus = "Saved Performance Session \"" + name + "\". It stores last-known device state; current device state is always re-checked.";
        }
        catch (Exception ex)
        {
            SessionStatus = "Could not save the session: " + ex.Message;
        }
        RefreshSessionCenter();
    }

    private PerformanceSessionPreset CaptureCurrentState(string name)
    {
        var preset = new PerformanceSessionPreset
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = name,
            ControllerModel = SelectedControllerModel,
            AutoStartLoopbackApi = _ghostHost is not null,
            LaunchPocketRemix = FindPocketRemixExecutable() is not null,
            PocketRemixExecutable = FindPocketRemixExecutable() ?? _config.PocketRemixExecutable,
            CloneHeroExePath = _config.CloneHeroExePath,
            MidiProfileId = null,
        };
        // Last-known device memory: what was seen when the preset was saved. Never current state.
        foreach (var port in WindowsMidiProbe.ListInputs())
            preset.LastKnownDevices.Add(new SessionDeviceMemory(
                WindowsMidiProbe.DeviceKey(port), port.Name, "Listed", DateTimeOffset.UtcNow.ToString("o")));
        return preset;
    }

    [RelayCommand]
    private void DuplicateSessionPreset()
    {
        if (SelectedSessionPreset is null) { SessionStatus = "Select a session to duplicate first."; return; }
        PerformanceSessionPreset copy;
        try
        {
            // Serialize round-trip is the copy: the preset is a class, not a record.
            copy = PerformanceSessionCodec.Deserialize(PerformanceSessionCodec.Serialize(SelectedSessionPreset.Preset));
        }
        catch (Exception ex) { SessionStatus = "Could not duplicate the session: " + ex.Message; return; }
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Name = copy.Name + " (copy)";
        try
        {
            SessionStore.Save(copy);
            SessionStatus = "Duplicated session \"" + SelectedSessionPreset.Name + "\".";
        }
        catch (Exception ex) { SessionStatus = "Could not duplicate the session: " + ex.Message; }
        RefreshSessionCenter();
    }

    [RelayCommand]
    private void DeleteSessionPreset()
    {
        if (SelectedSessionPreset is null) { SessionStatus = "Select a session to delete first."; return; }
        var removed = SessionStore.Remove(SelectedSessionPreset.Id);
        SessionStatus = removed ? "Deleted session \"" + SelectedSessionPreset.Name + "\"." : "The selected session was not found.";
        RefreshSessionCenter();
    }

    /// <summary>Applies a saved preset: controller model, saved paths, optional auto-start of the loopback API.</summary>
    [RelayCommand]
    private void ApplySessionPreset()
    {
        if (SelectedSessionPreset is null) { SessionStatus = "Select a session to apply first."; return; }
        var preset = SelectedSessionPreset.Preset;
        try
        {
            if (ControllerModels.Contains(preset.ControllerModel)) SelectedControllerModel = preset.ControllerModel;
            if (preset.CloneHeroExePath is { Length: > 0 } && _config.CloneHeroExePath != preset.CloneHeroExePath)
            {
                _config.CloneHeroExePath = preset.CloneHeroExePath;
                _settings.Save(_config);
            }
            // Never replace a saved Pocket Remix Studio executable that still exists with an older preset path.
            if (preset.PocketRemixExecutable is { Length: > 0 } presetPocketRemix
                && !string.Equals(_config.PocketRemixExecutable, presetPocketRemix, StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrWhiteSpace(_config.PocketRemixExecutable) || !File.Exists(_config.PocketRemixExecutable))
                && File.Exists(presetPocketRemix))
            {
                _config.PocketRemixExecutable = presetPocketRemix;
                _settings.Save(_config);
            }
            if (preset.AutoStartLoopbackApi && _ghostHost is null) StartGhostHost();
            SessionStatus = "Applied session \"" + preset.Name + "\". Last-known device list is stale data: current devices are re-checked in the readiness list.";
        }
        catch (Exception ex)
        {
            SessionStatus = "Could not apply the session: " + ex.Message;
        }
        RefreshSessionCenter();
    }

    [RelayCommand]
    private void ExportSessionPreset()
    {
        if (SelectedSessionPreset is null) { SessionStatus = "Select a session to export first."; return; }
        try
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                FileName = SelectedSessionPreset.Name + ".session.json",
                Filter = "Backstage Performance Session (*.session.json)|*.session.json|JSON (*.json)|*.json",
            };
            if (dialog.ShowDialog() == true)
            {
                File.WriteAllText(dialog.FileName, PerformanceSessionCodec.Serialize(SelectedSessionPreset.Preset));
                SessionStatus = "Exported \"" + SelectedSessionPreset.Name + "\" to " + dialog.FileName + ".";
            }
        }
        catch (Exception ex) { SessionStatus = "Could not export the session: " + ex.Message; }
    }

    [RelayCommand]
    private void ImportSessionPreset()
    {
        try
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Backstage Performance Session (*.session.json)|*.session.json|JSON (*.json)|*.json" };
            if (dialog.ShowDialog() != true) return;
            var preset = PerformanceSessionCodec.Deserialize(File.ReadAllText(dialog.FileName));
            var problems = PerformanceSessionCodec.Validate(preset);
            if (problems.Count > 0) { SessionStatus = "Import rejected: " + string.Join(" ", problems); return; }
            preset.Id = Guid.NewGuid().ToString("N");
            preset.Name = preset.Name + " (imported)";
            SessionStore.Save(preset);
            SessionStatus = "Imported \"" + preset.Name + "\" from " + dialog.FileName + ".";
        }
        catch (Exception ex) { SessionStatus = "Could not import the session: " + ex.Message; }
        RefreshSessionCenter();
    }

    [RelayCommand]
    private void BrowsePocketRemixExecutable()
    {
        try
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                // The upstream installer names the exe "Pocket Remix Studio.exe"; unpacked and
                // candidate builds (for example PocketRemixStudio.exe) must be selectable too.
                Filter = "Pocket Remix Studio (*.exe)|Pocket Remix Studio.exe;PocketRemixStudio.exe|Programs (*.exe)|*.exe",
                Title = "Locate the Pocket Remix Studio desktop app",
                CheckFileExists = true,
            };
            if (Directory.Exists(Path.GetDirectoryName(_config.PocketRemixExecutable ?? "")))
                dialog.InitialDirectory = Path.GetDirectoryName(_config.PocketRemixExecutable);
            if (dialog.ShowDialog() != true) return;
            _config.PocketRemixExecutable = dialog.FileName;
            _settings.Save(_config);
            RefreshPocketRemixInfo();
            RefreshSessionReadiness();
            SessionStatus = "Pocket Remix Studio path saved in Backstage's own config (" + dialog.FileName + "). It is not launched yet and stays selected after restarting.";
        }
        catch (Exception ex) { SessionStatus = "Could not save the Pocket Remix Studio path: " + ex.Message; }
    }

    /// <summary>
    /// Launch Pocket Remix Studio: ensures the loopback API runs and the session record is published,
    /// then starts the desktop app. The token is only ever handed over through the session record's
    /// token-file path read by Pocket Remix's own main process — never on a command line. Shared by
    /// the Pocket Remix screen and the one-click Performance Session.
    /// </summary>
    [RelayCommand]
    private async Task LaunchPocketRemixStudio()
    {
        var outcome = await EnsurePocketRemixRunningAsync(trackOwnership: false, SessionWindowPlacement.LeaveAsOpened, CancellationToken.None);
        var exe = FindPocketRemixExecutable();
        if (outcome.Ok)
        {
            PocketRemixStatus = outcome.AlreadyRunning
                ? "Pocket Remix Studio is already running" + (exe is null ? "." : " from " + exe + ".") + " Backstage did not start a second instance. If it does not pick up the current Ghost Performer session, restart it once."
                : "Pocket Remix Studio launched from " + exe + ". It discovers the loopback session automatically through desktop:ghost-session and authenticates with the per-run token. " + outcome.Detail;
        }
        else
        {
            PocketRemixStatus = "Pocket Remix Studio was not launched: " + outcome.Detail;
        }
        RefreshSessionReadiness();
    }

    internal async Task<SessionLaunchOutcome> EnsurePocketRemixRunningAsync(bool trackOwnership, SessionWindowPlacement placement, CancellationToken ct)
    {
        var exe = FindPocketRemixExecutable();
        if (exe is null)
        {
            RefreshPocketRemixInfo();
            return new SessionLaunchOutcome(false, false, "Pocket Remix Studio was not found. Browse to PocketRemixStudio.exe first, or open the browser PWA from the Ghost Performer section.");
        }
        if (_ghostHost is null)
        {
            var ghost = EnsureGhostHostStarted();
            if (!ghost.Ok || _ghostHost is null)
                return new SessionLaunchOutcome(false, false, "the Ghost Performer loopback API could not be started. " + GhostStatus);
        }
        try
        {
            // Republish so a Pocket Remix instance that started after Backstage reads a fresh record.
            GhostSessionStore.Write(BackstagePaths.GhostSessionFile, _ghostHost.TokenFilePath ?? "", _ghostHost.BaseUrl);
        }
        catch (Exception ex)
        {
            return new SessionLaunchOutcome(false, false, "the session record could not be written (" + ex.Message + ").");
        }

        // Auto-save the verified executable so the Responsive build stays selected after a restart.
        if (!string.Equals(_config.PocketRemixExecutable, exe, StringComparison.OrdinalIgnoreCase))
        {
            _config.PocketRemixExecutable = exe;
            SettingsPocketRemixPath = exe + " (selected and saved)";
            SaveConfig();
        }

        if (GameLauncher.IsRunning(exe))
            return new SessionLaunchOutcome(true, true, "Already running from " + exe + ". Backstage did not start a second instance and did not change its window.");

        System.Diagnostics.Process? process;
        try
        {
            process = GameLauncher.LaunchExecutable(exe);
        }
        catch (Exception ex)
        {
            return new SessionLaunchOutcome(false, false, "could not start " + exe + ": " + ex.Message);
        }
        if (trackOwnership) TrackOwnedProcess("pocket-remix", "Pocket Remix Studio", process, exe);

        var detail = "Launched from " + exe + ". It discovers the loopback session automatically through desktop:ghost-session; the token is never on a command line.";
        if (process is not null && placement != SessionWindowPlacement.LeaveAsOpened)
        {
            var placed = await WindowPlacement.ApplyAsync(process, placement, TimeSpan.FromSeconds(8), ct);
            detail += " " + placed.Detail;
        }
        PocketRemixStatus = detail;
        return new SessionLaunchOutcome(true, false, detail);
    }

    [RelayCommand]
    private void RecheckSessionReadiness() => RefreshSessionCenter();
}

public sealed record SessionPresetRow(string Id, string Name, string Summary, PerformanceSessionPreset Preset)
{
    public string Display => Name + " — " + Summary;
}

public sealed record SessionReadyRow(string Name, string State, string Status);
