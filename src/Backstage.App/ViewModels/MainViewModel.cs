using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using Backstage.Core;
using Backstage.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Backstage.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly SettingsStore _settings = new(BackstagePaths.ConfigFile);
    private BackstageConfig _config;
    private readonly VelopackUpdateService _updates = new();
    private readonly ChorusClient _chorus = new();
    private readonly ChartInstallService _chartInstaller = new();
    private CancellationTokenSource? _operationCancellation;
    private CancellationTokenSource? _libraryScanCancellation;

    private CloneHeroInstall? _install;
    private AdapterStatus _adapter = new(DeviceStates.AdapterMissing, null, null, null, "Not checked yet.");

    public bool IsInstalledCopy => _updates.IsInstalled;

    public MainViewModel()
    {
        _config = _settings.Load();
        var sessionPrefs = _config.PerformanceSession ?? new PerformanceSessionPreferences();
        sessionPrefs.Normalize();
        _sessionPreferencesLoading = true;
        SessionPreferLaunchCloneHero = sessionPrefs.LaunchCloneHero;
        SessionPreferLaunchPocketRemix = sessionPrefs.LaunchPocketRemix;
        SessionPreferAudioCapture = sessionPrefs.StartAudioCapture;
        SessionCloneHeroPlacement = SessionPlacementText.ToLabel(sessionPrefs.CloneHeroWindowPlacement);
        SessionPocketRemixPlacement = SessionPlacementText.ToLabel(sessionPrefs.PocketRemixWindowPlacement);
        SessionPerformanceRouting = PerformanceRoutingModeText.ToLabel(PerformanceRoutingModeText.Parse(sessionPrefs.PerformanceRoutingMode));
        SessionWatchCurrentSong = sessionPrefs.WatchCurrentSong;
        SessionAutoPrepareCloneHeroSong = sessionPrefs.AutoPrepareCloneHeroSong;
        SessionCurrentSongFile = sessionPrefs.CurrentSongFilePath ?? "";
        _sessionPreferencesLoading = false;
        Sections = new[] { "Home", "Discover", "My Library", "Controller Center", "Performance Session", "Ghost Performer", "Pocket Remix Studio", "Settings", "Update Centre" };
        SelectedSection = "Home";
        ControllerModels = new[]
        {
            "Jaguar", "Stratocaster", "Riffmaster", "MIDI keyboard (Nektar Impact LX25+)", "Drum kit", "Other controller",
        };
        SelectedControllerModel = ControllerModels.Contains(_config.GuitarModel) ? _config.GuitarModel : "Jaguar";
        UpdateChannel = _config.UpdateChannel;
        Channels = new[] { "stable", "beta" };
        Instruments = new[] { "Any", "guitar", "bass", "drums", "keys", "guitarghl" };
        Difficulties = new[] { "Any", "expert", "hard", "medium", "easy" };
        SettingsExePath = _config.CloneHeroExePath;
        SettingsSongsFolder = _config.SongsFolderOverride;
        AppVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.1.0";
    }

    [ObservableProperty] private string[] sections;
    [ObservableProperty] private string selectedSection;

    [ObservableProperty] private string appVersion;
    [ObservableProperty] private string statusLine = "Starting...";

    // Home
    [ObservableProperty] private string cloneHeroTitle = "Looking for Clone Hero...";
    [ObservableProperty] private string cloneHeroDetail = "";
    [ObservableProperty] private string adapterTitle = "Checking adapter...";
    [ObservableProperty] private string adapterDetail = "";
    [ObservableProperty] private string controllerTitle = "Controller: not verified";
    [ObservableProperty] private string controllerDetail = "Adapter and controller checks need the hardware. Nothing here is claimed until it is tested.";
    [ObservableProperty] private string launchStatus = "";
    public ObservableCollection<CheckRow> Checks { get; } = new();

    // Discover
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private string artistFilter = "";
    [ObservableProperty] private string charterFilter = "";
    [ObservableProperty] private string genreFilter = "";
    [ObservableProperty] private string yearFilter = "";
    [ObservableProperty] private string instrumentFilter = "Any";
    [ObservableProperty] private string difficultyFilter = "Any";
    public string[] Instruments { get; }
    public string[] Difficulties { get; }
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool installNoVideo;
    [ObservableProperty] private string discoverStatus = "Type a song, artist or charter and press Search. Results come from Chorus Encore (api.enchor.us).";
    [ObservableProperty] private string discoverPageInfo = "";
    public ObservableCollection<ResultRow> Results { get; } = new();
    private SearchResponse? _lastResponse;
    private int _page = 1;
    private ChorusErrorKind? _lastError;

    // Library
    public ObservableCollection<InstalledRow> LibraryRows { get; } = new();
    [ObservableProperty] private string librarySummary = "Open this section to scan the Songs folder.";
    [ObservableProperty] private string libraryProgress = "";
    [ObservableProperty] private string libraryProblems = "";

    // Controller setup
    [ObservableProperty] private string[] controllerModels;
    [ObservableProperty] private string selectedControllerModel;
    [ObservableProperty] private string controllerGuide = "";
    [ObservableProperty] private string controllerProbeStatus = "";
    [ObservableProperty] private string controllerSimulatedState = "";

    // Settings
    [ObservableProperty] private string? settingsExePath;
    [ObservableProperty] private string? settingsSongsFolder;
    [ObservableProperty] private string settingsMessage = "";
    [ObservableProperty] private DetectedInstallRow? selectedDetectedInstall;
    [ObservableProperty] private SettingsBackupRow? selectedSettingsBackup;
    public ObservableCollection<DetectedInstallRow> DetectedInstalls { get; } = new();
    public ObservableCollection<SettingsBackupRow> SettingsBackups { get; } = new();
    [ObservableProperty] private string[] channels;
    [ObservableProperty] private string updateChannel;

    // Update centre
    [ObservableProperty] private string updateStatus = "";
    [ObservableProperty] private string updateNotes = "";
    [ObservableProperty] private bool hasUpdate;
    [ObservableProperty] private bool canRollback;
    [ObservableProperty] private string currentVersionText = "";

    partial void OnSelectedSectionChanged(string value)
    {
        if (value == "My Library") _ = RefreshLibraryAsync();
        if (value == "Controller Center") { RefreshControllerCenter(); _ = DiagnoseControllerAsync(); }
        else { StopControllerCenterLive(); }
        if (value == "Ghost Performer") { RefreshGhostState(); RefreshGhostLocalEndpointInfo(); }
        if (value == "Pocket Remix Studio") RefreshPocketRemixInfo();
        if (value == "Performance Session") RefreshSessionCenter();
        if (value == "Settings") RefreshSettingsBackups();
        if (value == "Update Centre" && UpdateStatus.Length == 0)
            UpdateStatus = UpdateStartupReport.Last is { } startup && startup.Outcome != UpdateStartupOutcome.Normal
                ? startup.Message
                : "Press Check for updates to ask GitHub Releases for the newest version.";
    }

    partial void OnSelectedControllerModelChanged(string value)
    {
        UpdateControllerGuide();
        if (_config.GuitarModel != value) { _config.GuitarModel = value; SaveConfig(); }
        if (SelectedSection == "Controller Center") RefreshControllerCenter();
    }

    partial void OnUpdateChannelChanged(string value)
    {
        if (_config.UpdateChannel != value) { _config.UpdateChannel = value; SaveConfig(); }
    }

    private void SaveConfig()
    {
        try { _settings.Save(_config); } catch (Exception ex) { StatusLine = "Could not save settings: " + ex.Message; }
    }

    public async Task InitializeAsync()
    {
        UpdateTitle();
        RefreshDetection();
        await UpdateCheckAsync(quiet: true);
    }

    private void UpdateTitle()
    {
        CurrentVersionText = $"Installed version: {_updates.CurrentVersion ?? AppVersion}" + (_updates.IsInstalled ? "" : " (running outside the installer, updates disabled)");
        CanRollback = _updates.IsInstalled && ReleaseSelection.IsDowngrade(_updates.CurrentVersion ?? "0.1.0", "0.1.0");
    }

    // ---------- Home ----------

    [RelayCommand]
    private void RefreshDetection()
    {
        var installs = GameLocator.DetectAll(_config.CloneHeroExePath);
        DetectedInstalls.Clear();
        foreach (var install in installs)
        {
            var version = string.IsNullOrWhiteSpace(install.Version) ? "unknown version" : "v" + install.Version;
            DetectedInstalls.Add(new DetectedInstallRow(install.ExePath, $"{version} · {install.Mode} · {install.ExePath}"));
        }

        var selected = string.IsNullOrWhiteSpace(_config.CloneHeroExePath)
            ? installs.FirstOrDefault()
            : installs.FirstOrDefault(install => SamePath(install.ExePath, _config.CloneHeroExePath));
        SelectedDetectedInstall = selected is null
            ? null
            : DetectedInstalls.FirstOrDefault(row => SamePath(row.ExePath, selected.ExePath));
        _install = ApplySongsFolderOverride(selected);
        _adapter = WindowsDeviceProbe.CheckAdapter();

        if (_install is null)
        {
            CloneHeroTitle = "Clone Hero: not found";
            CloneHeroDetail = "Install Clone Hero from clonehero.net, or pick its Clone Hero.exe folder in Settings.";
        }
        else
        {
            CloneHeroTitle = $"Clone Hero v{_install.Version} found ({_install.Mode})";
            CloneHeroDetail = $"{_install.ExePath}\nData: {_install.DataDir}\nSongs: {_install.SongsDir}"
                + (_install.MeetsNativeGuitarGate ? "\nNative Xbox One guitar support: available (v1.1+)." : "\nNative Xbox One guitar support: NOT available (older than v1.1). Update Clone Hero.");
        }

        AdapterTitle = "Xbox Wireless Adapter: " + _adapter.State;
        AdapterDetail = _adapter.Message + " Guitar pairing and Clone Hero input remain unverified.";
        ControllerTitle = SelectedControllerModel + ": physical state not verified";
        ControllerDetail = SelectedControllerModel switch
        {
            "Jaguar" => "Rock Band 4 Jaguar: a firmware update may be needed before pairing with the Xbox Wireless Adapter. Physical pairing and Clone Hero mapping are not verified.",
            "Stratocaster" => "Rock Band 4 Stratocaster: no firmware update is needed. Physical pairing and Clone Hero mapping are not verified.",
            "Riffmaster" => "PDP Riffmaster: connect by USB cable or dongle (assumed). Physical connection and Clone Hero mapping are not verified.",
            "MIDI keyboard (Nektar Impact LX25+)" => "MIDI keyboard: Clone Hero's native MIDI support applies to drum kits; a general MIDI keyboard may need keyboard-input translation. Nektar LX25+ behavior is not verified.",
            "Drum kit" => "Drum kit: Clone Hero supports MIDI drum kits natively. Mapping and latency are not verified by Backstage.",
            _ => "Other controller: Windows must list it as a game controller. Clone Hero mapping is not verified.",
        };
        if (SelectedSection == "Controller Center") { UpdateControllerGuide(); RefreshControllerCenter(); }

        Checks.Clear();
        foreach (var c in DiagnosticsRules.Evaluate(_install, _adapter, 0))
            Checks.Add(new CheckRow(c.Status, c.Name, c.Detail));
        if (SelectedSection == "Settings") RefreshSettingsBackups();
    }

    [RelayCommand]
    private void LaunchCloneHero()
    {
        if (_install is null) { LaunchStatus = "Clone Hero was not found. Use Re-detect or set the folder in Settings."; return; }
        try
        {
            if (GameLauncher.IsRunning(_install.ExePath)) { LaunchStatus = "Clone Hero is already running."; return; }
            GameLauncher.Launch(_install);
            LaunchStatus = $"Started Clone Hero v{_install.Version}. Use Settings > General > Scan Songs there after installing new charts.";
        }
        catch (Exception ex) { LaunchStatus = "Could not start Clone Hero: " + ex.Message; }
    }

    [RelayCommand]
    private void OpenSongsFolder()
    {
        if (_install is null) { LaunchStatus = "Clone Hero was not found."; return; }
        try
        {
            Directory.CreateDirectory(_install.SongsDir);
            Process.Start(new ProcessStartInfo { FileName = _install.SongsDir, UseShellExecute = true });
        }
        catch (Exception ex) { LaunchStatus = "Could not open the folder: " + ex.Message; }
    }

    // ---------- Discover ----------

    [RelayCommand]
    private void CancelOperation()
    {
        _operationCancellation?.Cancel();
        _libraryScanCancellation?.Cancel();
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        _operationCancellation = new CancellationTokenSource();
        _page = 1;
        _lastError = null;
        DiscoverStatus = "Searching Chorus Encore...";
        Results.Clear();
        try
        {
            var res = await SearchPageAsync(_page, _operationCancellation.Token);
            _lastResponse = res;
            FillResults(res);
        }
        catch (OperationCanceledException)
        {
            DiscoverStatus = "Search cancelled.";
        }
        catch (ChorusException ex)
        {
            _lastError = ex.Kind;
            DiscoverStatus = DescribeChorusError(ex);
        }
        finally
        {
            _operationCancellation.Dispose();
            _operationCancellation = null;
            IsBusy = false;
            UpdatePaging();
        }
    }

    [RelayCommand]
    private async Task NextPageAsync()
    {
        if (IsBusy || _lastResponse is null) return;
        IsBusy = true;
        _operationCancellation = new CancellationTokenSource();
        try
        {
            var res = await SearchPageAsync(_page + 1, _operationCancellation.Token);
            _page++;
            _lastResponse = res;
            FillResults(res);
        }
        catch (OperationCanceledException) { DiscoverStatus = "Search cancelled."; }
        catch (ChorusException ex) { DiscoverStatus = DescribeChorusError(ex); }
        finally
        {
            _operationCancellation.Dispose();
            _operationCancellation = null;
            IsBusy = false;
            UpdatePaging();
        }
    }

    [RelayCommand]
    private async Task PrevPageAsync()
    {
        if (IsBusy || _lastResponse is null || _page <= 1) return;
        IsBusy = true;
        _operationCancellation = new CancellationTokenSource();
        try
        {
            var res = await SearchPageAsync(_page - 1, _operationCancellation.Token);
            _page--;
            _lastResponse = res;
            FillResults(res);
        }
        catch (OperationCanceledException) { DiscoverStatus = "Search cancelled."; }
        catch (ChorusException ex) { DiscoverStatus = DescribeChorusError(ex); }
        finally
        {
            _operationCancellation.Dispose();
            _operationCancellation = null;
            IsBusy = false;
            UpdatePaging();
        }
    }

    private Task<SearchResponse> SearchPageAsync(int page, CancellationToken cancellationToken)
    {
        bool advanced = !string.IsNullOrWhiteSpace(ArtistFilter)
            || !string.IsNullOrWhiteSpace(CharterFilter)
            || !string.IsNullOrWhiteSpace(GenreFilter)
            || !string.IsNullOrWhiteSpace(YearFilter)
            || (InstrumentFilter != "Any" && !string.IsNullOrWhiteSpace(InstrumentFilter))
            || (DifficultyFilter != "Any" && !string.IsNullOrWhiteSpace(DifficultyFilter));
        if (!advanced) return _chorus.SearchAsync(SearchText, page, 10, ct: cancellationToken);

        var fields = new Dictionary<string, object?>();
        static object TextFilter(string value) => new { value, exact = false, exclude = false };
        if (!string.IsNullOrWhiteSpace(SearchText)) fields["name"] = TextFilter(SearchText.Trim());
        if (!string.IsNullOrWhiteSpace(ArtistFilter)) fields["artist"] = TextFilter(ArtistFilter.Trim());
        if (!string.IsNullOrWhiteSpace(CharterFilter)) fields["charter"] = TextFilter(CharterFilter.Trim());
        if (!string.IsNullOrWhiteSpace(GenreFilter)) fields["genre"] = TextFilter(GenreFilter.Trim());
        if (!string.IsNullOrWhiteSpace(YearFilter)) fields["year"] = TextFilter(YearFilter.Trim());
        if (InstrumentFilter != "Any") fields["instrument"] = InstrumentFilter;
        if (DifficultyFilter != "Any") fields["difficulty"] = DifficultyFilter;
        return _chorus.SearchAdvancedAsync(fields, page, 10, cancellationToken);
    }

    private void FillResults(SearchResponse res)
    {
        Results.Clear();
        foreach (var c in res.Data) Results.Add(new ResultRow(c));
        DiscoverStatus = res.Data.Count == 0
            ? $"No charts found for \"{SearchText}\". Try fewer words."
            : $"Showing {res.Data.Count} of {res.Found} charts (total listed: {res.OutOf}). Charters keep their charts; only free charts listed on Chorus Encore appear here.";
    }

    private void UpdatePaging()
    {
        if (_lastResponse is null) { DiscoverPageInfo = ""; return; }
        int total = Math.Max(0, _lastResponse.Found);
        int pages = Math.Max(1, (int)Math.Ceiling(total / 10.0));
        DiscoverPageInfo = $"Page {_page} of {pages}";
        CanPrev = _page > 1;
        CanNext = _page < pages;
    }

    [ObservableProperty] private bool canPrev;
    [ObservableProperty] private bool canNext;

    private static string DescribeChorusError(ChorusException ex) => ex.Kind switch
    {
        ChorusErrorKind.BadRequest => "Chorus Encore rejected the search: " + ex.Message,
        ChorusErrorKind.RateLimited => "Chorus Encore rate limit reached. " + ex.Message,
        ChorusErrorKind.BackendBusy => "Chorus Encore is busy. " + ex.Message,
        ChorusErrorKind.SearchTooLong => ex.Message,
        ChorusErrorKind.Network => "Could not reach Chorus Encore. Check the internet connection and try again.",
        ChorusErrorKind.InvalidResponse => "Chorus Encore sent an unexpected response. Try again later.",
        _ => "Chorus Encore returned an error: " + ex.Message,
    };

    [RelayCommand]
    private async Task InstallResultAsync(ResultRow? row)
    {
        if (row is null || IsBusy) return;
        if (_install is null) { DiscoverStatus = "Clone Hero was not found. Install it or set the folder in Settings first."; return; }
        if (!row.CanInstall) { row.Status = "This result has no valid chart identifier."; return; }

        row.Status = "Preparing download...";
        IsBusy = true;
        _operationCancellation = new CancellationTokenSource();
        try
        {
            using var store = LibraryStore.Open(BackstagePaths.DatabaseFile);
            var progress = new Progress<long>(bytes => row.Status = $"Downloading... {bytes / 1024.0 / 1024.0:0.0} MB");
            var result = await _chartInstaller.InstallAsync(row.Chart, _install.SongsDir,
                BackstagePaths.DownloadsDir, store, InstallNoVideo, progress, _operationCancellation.Token);
            row.Status = result.AlreadyInstalled
                ? $"Already installed: {result.FileName}."
                : $"Installed: {result.FileName} ({result.HashStatus}). Open Clone Hero and run Scan Songs.";
        }
        catch (OperationCanceledException)
        {
            row.Status = "Download cancelled; the partial file was removed.";
        }
        catch (DownloadException ex) when (ex.Kind == DownloadErrorKind.Cancelled)
        {
            row.Status = "Download cancelled; the partial file was removed.";
        }
        catch (Exception ex)
        {
            row.Status = "Install failed: " + ex.Message;
        }
        finally
        {
            _operationCancellation.Dispose();
            _operationCancellation = null;
            IsBusy = false;
        }
    }

    // ---------- Library ----------

    [RelayCommand]
    private async Task RefreshLibraryAsync()
    {
        if (IsBusy) return;
        if (_install is null)
        {
            LibraryRows.Clear();
            LibrarySummary = "Clone Hero was not found.";
            LibraryProblems = "";
            LibraryProgress = "";
            return;
        }

        IsBusy = true;
        var songsDir = _install.SongsDir;
        LibrarySummary = "Scanning " + songsDir;
        LibraryProgress = "Starting scan...";
        _libraryScanCancellation = new CancellationTokenSource();
        var token = _libraryScanCancellation.Token;
        try
        {
            var progress = new Progress<LibraryScanProgress>(p =>
                LibraryProgress = $"{p.SongsFound} song(s), {p.Problems} problem(s): {p.CurrentPath}");
            var scan = await Task.Run(() => LibraryScanner.Scan(songsDir, token, progress), token);
            LibraryRows.Clear();
            foreach (var s in scan.Songs)
                LibraryRows.Add(new InstalledRow(s.Name ?? "?", s.Artist ?? "?", s.Charter ?? "?", s.IsFile ? ".sng" : "folder", s.Problem));
            LibrarySummary = $"{scan.Songs.Count} song(s) in {songsDir}";
            LibraryProblems = scan.Problems.Count == 0 ? "" : "Problems:\n" + string.Join("\n", scan.Problems.Select(p => $"{p.Folder}: {p.Problem}"));
            LibraryProgress = "";
        }
        catch (OperationCanceledException)
        {
            LibrarySummary = "Library scan cancelled. Showing the previous results.";
            LibraryProgress = "";
        }
        catch (Exception ex)
        {
            LibrarySummary = "Library scan failed: " + ex.Message;
            LibraryProgress = "";
        }
        finally
        {
            _libraryScanCancellation?.Dispose();
            _libraryScanCancellation = null;
            IsBusy = false;
        }
    }

    // ---------- Controller Setup ----------

    private void UpdateControllerGuide()
    {
        ControllerGuide = SelectedControllerModel switch
        {
            "Jaguar" => """
                Rock Band 4 Jaguar with the Xbox Wireless Adapter for Windows
                Adapter status: Backstage only reports whether Windows sees the adapter. Pairing and Clone Hero input are NOT verified.
                Firmware: a Jaguar needs a firmware update only if it will not pair with the Xbox One wireless receiver (Harmonix instructions). Check pairing first; do not update if the guitar already pairs and works.
                Sync steps:
                1. Plug the adapter into a USB port on the PC. Wait a few seconds.
                2. Press the sync button on the adapter; its light starts to flash.
                3. Turn the guitar on.
                4. Hold the sync button on the guitar (near the D-pad on the Jaguar) until the Xbox button light flashes quickly.
                5. Wait for both lights to stay solid.
                If it does not sync: Windows Settings > Bluetooth & other devices > Add Bluetooth or other device > Everything else > hold guitar sync > choose "Xbox compatible game controller". Restart the PC and try again if it still fails.
                Native mapping: Clone Hero v1.1+ supports Xbox One guitars natively. Verify every fret, strum, whammy, tilt, pickup switch and Star Power in Clone Hero's input viewer; Backstage has not verified them.
                """,
            "Stratocaster" => """
                Rock Band 4 Stratocaster with the Xbox Wireless Adapter for Windows
                Adapter status: Backstage only reports whether Windows sees the adapter. Pairing and Clone Hero input are NOT verified.
                Firmware: no firmware update needed for the Stratocaster.
                Sync steps:
                1. Plug the adapter into a USB port on the PC. Wait a few seconds.
                2. Press the sync button on the adapter; its light starts to flash.
                3. Turn the guitar on.
                4. Hold the sync button on the guitar (near the power light on the Stratocaster) until the Xbox button light flashes quickly.
                5. Wait for both lights to stay solid.
                If it does not sync: Windows Settings > Bluetooth & other devices > Add Bluetooth or other device > Everything else > hold guitar sync > choose "Xbox compatible game controller".
                Native mapping: Clone Hero v1.1+ supports Xbox One guitars natively. Verify every fret, strum, whammy, tilt and Star Power in Clone Hero's input viewer; Backstage has not verified them.
                """,
            "Riffmaster" => """
                PDP Riffmaster
                Connection: connect the USB cable or dongle directly to the PC. The Xbox Wireless Adapter is not required for the wired connection.
                Clone Hero mapping: mode and button mapping are not verified by Backstage. Check every fret, strum, whammy, tilt and Star Power in Clone Hero's input viewer.
                Disconnect or reconnect: if Clone Hero stops seeing the controller, unplug it, wait a few seconds, reconnect it and check the input viewer again.
                """,
            "MIDI keyboard (Nektar Impact LX25+)" => """
                MIDI keyboard (Nektar Impact LX25+) - EXPERIMENTAL
                Connection: connect the keyboard by USB. Windows must list it as a MIDI input before Backstage can see it in the planned local API.
                Clone Hero: native MIDI support applies to drum kits. A general MIDI keyboard may need keyboard-input translation; verify each note in Clone Hero's input viewer.
                Physical Nektar LX25+ behavior, velocity response and latency are not verified by Backstage.
                """,
            "Drum kit" => """
                MIDI drum kit
                Connection: connect the drum kit's USB or MIDI interface. Windows must list the MIDI input.
                Clone Hero: Clone Hero supports MIDI drum kits natively. Verify every pad and note in Clone Hero's input viewer.
                Mapping, velocity and latency are not verified by Backstage.
                """,
            _ => """
                Other controller
                Connection: plug in the USB controller or dongle. Windows should list it as a game controller.
                Clone Hero: choose the controller in Clone Hero's input settings and verify each button in its input viewer.
                Mapping and physical behavior are not verified by Backstage.
                """,
        };
        ControllerProbeStatus = $"{AdapterTitle}\n{AdapterDetail}";
        ControllerSimulatedState = DescribeSimulatedController(SelectedControllerModel);
    }

    private string DescribeSimulatedController(string selection)
    {
        SimulatedControllerModel? model = selection switch
        {
            "Jaguar" => SimulatedControllerModel.Rb4Jaguar,
            "Stratocaster" => SimulatedControllerModel.Rb4Stratocaster,
            "Riffmaster" => SimulatedControllerModel.Riffmaster,
            "Other controller" => SimulatedControllerModel.GenericUsbGuitar,
            _ => null,
        };
        if (model is null)
            return "Simulated lab: this controller type is not modelled yet. Physical connection and mapping are not checked by Backstage.";
        var lab = new VirtualHardwareLab();
        lab.AddController("selected", model.Value);
        lab.SetAdapterState(_adapter.IsOk ? SimulatedLinkState.Connected : SimulatedLinkState.AdapterMissing);
        var connected = lab.Connect("selected");
        return connected
            ? $"Simulated lab: {selection} connects. This is a software simulation, not a physical check."
            : $"Simulated lab: {selection} shows '{lab.Detect().Controllers[0].Link}' because the adapter probe reports '{_adapter.State}'. This is simulated, not a physical check.";
    }

    [RelayCommand]
    private void ProbeAdapter()
    {
        _adapter = WindowsDeviceProbe.CheckAdapter();
        AdapterTitle = "Xbox Wireless Adapter: " + _adapter.State;
        AdapterDetail = _adapter.Message;
        ControllerProbeStatus = $"{AdapterTitle}\n{AdapterDetail}";
        ControllerSimulatedState = DescribeSimulatedController(SelectedControllerModel);
        _controllerSnapshot = _controllerSnapshot with { Adapter = _adapter };
        if (SelectedSection == "Controller Center") RefreshControllerCenter();
    }

    // ---------- Settings ----------

    [RelayCommand]
    private void UseSelectedDetectedInstall()
    {
        if (SelectedDetectedInstall is null) return;
        SettingsExePath = SelectedDetectedInstall.ExePath;
        SaveSettings();
    }

    [RelayCommand]
    private void SaveSettings()
    {
        _config.CloneHeroExePath = string.IsNullOrWhiteSpace(SettingsExePath) ? null : SettingsExePath!.Trim();
        _config.SongsFolderOverride = string.IsNullOrWhiteSpace(SettingsSongsFolder) ? null : SettingsSongsFolder!.Trim();
        SaveConfig();
        SettingsMessage = "";
        RefreshDetection();
        if (!SettingsMessage.StartsWith("Songs folder override could not be used:", StringComparison.Ordinal))
            SettingsMessage = "Saved to " + BackstagePaths.ConfigFile;
    }

    private static bool SamePath(string first, string second)
    {
        try { return string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    private CloneHeroInstall? ApplySongsFolderOverride(CloneHeroInstall? install)
    {
        var overridePath = _config.SongsFolderOverride;
        if (install is null || string.IsNullOrWhiteSpace(overridePath)) return install;
        try
        {
            return new CloneHeroInstall
            {
                ExePath = install.ExePath,
                GameDir = install.GameDir,
                Version = install.Version,
                VersionSource = install.VersionSource,
                IsPortable = install.IsPortable,
                DataDir = install.DataDir,
                SongsDir = Path.GetFullPath(overridePath),
                ExtraSongPaths = install.ExtraSongPaths,
                SettingsIniPath = install.SettingsIniPath,
                ScoreDir = install.ScoreDir,
            };
        }
        catch (Exception ex)
        {
            SettingsMessage = "Songs folder override could not be used: " + ex.Message;
            return install;
        }
    }

    [RelayCommand]
    private void BackUpSettings()
    {
        if (_install is null) { SettingsMessage = "Clone Hero was not found."; return; }
        try
        {
            SettingsBackupResult result;
            using (var store = LibraryStore.Open(BackstagePaths.DatabaseFile))
                result = SettingsBackup.Backup(_install, BackstagePaths.SettingsBackupsDir, store, "Backstage Settings screen");
            SettingsMessage = $"Clone Hero data backed up to {result.ZipPath} (SHA-256 {result.Sha256[..12]}...).";
            RefreshSettingsBackups();
        }
        catch (Exception ex) { SettingsMessage = "Backup failed: " + ex.Message; }
    }

    private void RefreshSettingsBackups()
    {
        SettingsBackups.Clear();
        SelectedSettingsBackup = null;
        if (_install?.SettingsIniPath is not { Length: > 0 } settingsPath) return;
        try
        {
            using var store = LibraryStore.Open(BackstagePaths.DatabaseFile);
            foreach (var backup in store.GetSettingsBackups().Where(b => SamePath(b.SourcePath, settingsPath)))
                SettingsBackups.Add(new SettingsBackupRow(backup.Path, backup.CreatedAt, backup.Note));
        }
        catch (Exception ex)
        {
            SettingsMessage = "Could not load settings backups: " + ex.Message;
        }
    }

    [RelayCommand]
    private void RestoreSelectedSettings()
    {
        if (_install is null) { SettingsMessage = "Clone Hero was not found."; return; }
        var selectedBackup = SelectedSettingsBackup;
        if (selectedBackup is null) { SettingsMessage = "Select a Clone Hero data backup first."; return; }
        if (MessageBox.Show("Restore settings.ini from the selected Clone Hero data backup? The current settings file will first be backed up.",
            "Restore Clone Hero settings", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        try
        {
            SettingsRestoreResult result;
            using (var store = LibraryStore.Open(BackstagePaths.DatabaseFile))
                result = SettingsBackup.Restore(_install, selectedBackup.Path,
                    BackstagePaths.SettingsBackupsDir, store);
            SettingsMessage = $"Settings restored from {result.BackupZipPath}.";
            RefreshSettingsBackups();
        }
        catch (Exception ex) { SettingsMessage = "Restore failed: " + ex.Message; }
    }

    // ---------- Update Centre ----------

    [RelayCommand]
    private async Task UpdateCheckAsync() => await UpdateCheckAsync(quiet: false);

    private async Task UpdateCheckAsync(bool quiet)
    {
        if (!_updates.IsInstalled)
        {
            CurrentVersionText = $"Running version {AppVersion} outside the installer. Updates and rollback need the installed copy.";
            if (!quiet) UpdateStatus = "This copy was not installed by Setup.exe, so in-place updates are not available here.";
            HasUpdate = false;
            return;
        }
        UpdateStatus = "Checking GitHub Releases...";
        var r = await _updates.CheckAsync(UpdateChannel == "beta" ? "beta" : null);
        CurrentVersionText = $"Installed version: {r.CurrentVersion}";
        UpdateStatus = r.Message;
        Notes = r.Notes ?? "";
        UpdateNotes = r.Notes ?? "";
        HasUpdate = r.IsUpdate;
        CanRollback = _updates.IsInstalled && ReleaseSelection.IsDowngrade(r.CurrentVersion ?? "0.1.0", "0.1.0");
    }

    [ObservableProperty] private string notes = "";

    [RelayCommand]
    private async Task DownloadAndRestartAsync()
    {
        if (!HasUpdate) return;
        UpdateStatus = "Downloading...";
        var r = await _updates.DownloadAndRestartAsync(p => UpdateStatus = $"Downloading... {p}%");
        UpdateStatus = r.Message;
    }

    [RelayCommand]
    private async Task RollbackAsync()
    {
        if (!CanRollback) return;
        UpdateStatus = "Preparing rollback...";
        var r = await _updates.RollbackAsync("0.1.0", p => UpdateStatus = $"Downloading... {p}%");
        UpdateStatus = r.Message;
    }

    [RelayCommand]
    private void OpenLink(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try { Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }); } catch { }
    }
}

public sealed record CheckRow(string Status, string Name, string Detail);

public sealed partial class ResultRow : ObservableObject
{
    public ResultRow(ChartResult chart) { Chart = chart; }
    public ChartResult Chart { get; }
    public string Title => Chart.DisplayName;
    public string Artist => Chart.DisplayArtist;
    public string Meta => string.Join("  |  ", new[]
    {
        Chart.Album, Chart.Genre, Chart.Year, "charter: " + Chart.DisplayCharter,
        Chart.SongLengthMs is { } ms ? TimeSpan.FromMilliseconds(ms).ToString(@"m\:ss") : null,
        Chart.DiffGuitar is >= 0 and var g ? $"guitar {g}" : null,
        Chart.HasIssues ? "has known issues" : "no known issues",
    }.Where(s => !string.IsNullOrWhiteSpace(s)));
    public string WebUrl => $"https://www.enchor.us/chart/{Chart.Md5}";
    public bool CanInstall => !string.IsNullOrWhiteSpace(Chart.Md5);
    public string ChartPageUrl => WebUrl;
    [ObservableProperty] private string status = "";
}

public sealed record InstalledRow(string Name, string Artist, string Charter, string Type, string? Problem)
{
    public string Highlight => Problem is null ? "" : "Problem: " + Problem;
}

public sealed record DetectedInstallRow(string ExePath, string Display);

public sealed record SettingsBackupRow(string Path, DateTimeOffset CreatedAt, string? Note)
{
    public string Display => $"{CreatedAt.LocalDateTime:g} — {System.IO.Path.GetFileName(Path)}" + (string.IsNullOrWhiteSpace(Note) ? "" : $" ({Note})");
}
