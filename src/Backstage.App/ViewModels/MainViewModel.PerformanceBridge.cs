using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using Backstage.Core;
using Backstage.Core.GhostPerformer;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Backstage.App.ViewModels;

/// <summary>One row in the manual Clone Hero song-selection fallback list.</summary>
public sealed record PerformanceSongCandidateRow(string SongId, string Display, string Detail)
{
    public override string ToString() => Display;
}

/// <summary>
/// Live Clone Hero song detection, manual song selection and stem status for Backstage's loopback
/// performance bridge. Clone Hero's currentsong.txt is metadata only; it never supplies a clock.
/// </summary>
public sealed partial class MainViewModel
{
    private PreparedSongStore? _sessionSongStore;
    private PerformanceBridgeCoordinator? _sessionBridge;
    private CancellationTokenSource? _currentSongWatchCts;
    private Task? _currentSongWatchTask;
    private bool _watcherSawCurrentSongFile;

    public ObservableCollection<PerformanceSongCandidateRow> SessionSongCandidates { get; } = new();
    public string[] SessionRoutingModes { get; } = PerformanceRoutingModeText.Labels.ToArray();

    [ObservableProperty] private string sessionPerformanceRouting = PerformanceRoutingModeText.Labels[0];
    [ObservableProperty] private bool sessionWatchCurrentSong = true;
    [ObservableProperty] private bool sessionAutoPrepareCloneHeroSong = true;
    [ObservableProperty] private string sessionCurrentSongFile = "";
    [ObservableProperty] private PerformanceSongCandidateRow? selectedSessionSong;
    [ObservableProperty] private string sessionSongLibraryStatus = "The Clone Hero song library has not been scanned yet. Start the session or refresh the song library after Clone Hero is found.";
    [ObservableProperty] private string sessionPerformanceStatus = "Waiting for song";
    [ObservableProperty] private string sessionPerformanceSong = "No Clone Hero song is loaded in Backstage yet.";
    [ObservableProperty] private string sessionPerformanceStems = "No audio stems are prepared yet.";
    [ObservableProperty] private string sessionPerformanceSync = "Sync status: Waiting for song. Routing mode: Normal Clone Hero.";
    [ObservableProperty] private string sessionPerformancePocketRemix = "No transport report from Pocket Remix Studio yet.";
    [ObservableProperty] private string sessionPerformanceNote = "Start the Performance Session, then select a song in Clone Hero. Clone Hero exports song metadata only; it does not report playback position, so synchronization is manual.";

    partial void OnSessionPerformanceRoutingChanged(string value)
    {
        SaveSessionPreferences();
        if (_sessionBridge is not null)
            _sessionBridge.UpdateRoutingMode(PerformanceRoutingModeText.Parse(value));
    }

    partial void OnSessionWatchCurrentSongChanged(bool value) => SaveSessionPreferences();
    partial void OnSessionAutoPrepareCloneHeroSongChanged(bool value) => SaveSessionPreferences();
    partial void OnSessionCurrentSongFileChanged(string value) => SaveSessionPreferences();

    private IReadOnlyList<string> GetPerformanceSongsFolders()
    {
        var folders = new List<string>();
        if (_install is not null)
        {
            if (!string.IsNullOrWhiteSpace(_install.SongsDir)) folders.Add(_install.SongsDir);
            foreach (var extra in _install.ExtraSongPaths) if (!string.IsNullOrWhiteSpace(extra)) folders.Add(extra);
        }
        else if (!string.IsNullOrWhiteSpace(_config.SongsFolderOverride))
        {
            folders.Add(_config.SongsFolderOverride!.Trim());
        }
        return folders.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private string? ResolveCurrentSongPath()
    {
        if (!string.IsNullOrWhiteSpace(SessionCurrentSongFile))
        {
            var overridePath = SessionCurrentSongFile.Trim();
            return File.Exists(overridePath) ? overridePath : overridePath;
        }
        return CurrentSongExport.Locate(_install?.ExePath);
    }

    /// <summary>Creates the prepared-song store and the bridge, then starts the background watcher.</summary>
    private void StartPerformanceBridge(GhostPerformanceSession session)
    {
        _sessionSongStore = new PreparedSongStore(BackstagePaths.PreparedSongsDir);
        _sessionBridge = new PerformanceBridgeCoordinator(session, _sessionSongStore, GetPerformanceSongsFolders);
        _sessionBridge.UpdateRoutingMode(PerformanceRoutingModeText.Parse(SessionPerformanceRouting));
        _watcherSawCurrentSongFile = false;
        _currentSongWatchCts = new CancellationTokenSource();
        var token = _currentSongWatchCts.Token;
        _currentSongWatchTask = Task.Run(() => RunCurrentSongWatcherAsync(token), token);
    }

    private async Task StopPerformanceBridgeAsync()
    {
        var cts = _currentSongWatchCts;
        var task = _currentSongWatchTask;
        _currentSongWatchCts = null;
        _currentSongWatchTask = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
        }
        if (task is not null) { try { await task; } catch { } }
        cts?.Dispose();
        _sessionBridge = null;
        _sessionSongStore?.Clear();
        _sessionSongStore = null;
        _watcherSawCurrentSongFile = false;
    }

    private async Task RunCurrentSongWatcherAsync(CancellationToken token)
    {
        // Scan off the UI thread: a large Clone Hero library can contain many folders and .sng files.
        try
        {
            int count = await Task.Run(() => _sessionBridge?.RefreshLibrary(token) ?? 0, token);
            var candidates = _sessionBridge?.ListCandidates() ?? Array.Empty<GhostSongCandidate>();
            var status = candidates.Count == 0
                ? "No Clone Hero charts with supported audio were found. Check the Clone Hero songs folder, or prepare a song manually."
                : candidates.Count + " Clone Hero chart(s) found. Choose one manually, or select a song in Clone Hero when Export Current Song is on.";
            PostToUi(() => ApplySongCandidates(candidates, status));
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            PostToUi(() => SessionSongLibraryStatus = "The Clone Hero song library scan failed: " + ex.Message);
        }

        while (!token.IsCancellationRequested)
        {
            try
            {
                var bridge = _sessionBridge;
                if (bridge is not null && SessionWatchCurrentSong && SessionAutoPrepareCloneHeroSong)
                {
                    var path = ResolveCurrentSongPath();
                    bool exists = path is not null && File.Exists(path);
                    if (exists)
                    {
                        _watcherSawCurrentSongFile = true;
                        var text = CurrentSongExport.ReadText(path);
                        await bridge.UpdateFromCurrentSongTextAsync(text, token);
                    }
                    else if (_watcherSawCurrentSongFile)
                    {
                        // The export file disappeared: treat it as the song ending and unload safely.
                        _watcherSawCurrentSongFile = false;
                        await bridge.UpdateFromCurrentSongTextAsync("", token);
                    }
                }
                else if (bridge is not null && _watcherSawCurrentSongFile && !SessionWatchCurrentSong)
                {
                    _watcherSawCurrentSongFile = false;
                }
            }
            catch (OperationCanceledException) { break; }
            catch { /* the next tick retries; errors are visible through the performance note */ }
            try { await Task.Delay(750, token); }
            catch (OperationCanceledException) { break; }
        }
    }

    private void PostToUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }

    private void ApplySongCandidates(IReadOnlyList<GhostSongCandidate> candidates, string? status = null)
    {
        var previous = SelectedSessionSong?.SongId;
        SessionSongCandidates.Clear();
        foreach (var candidate in candidates)
        {
            var artist = string.IsNullOrWhiteSpace(candidate.Artist) ? "Unknown artist" : candidate.Artist;
            var display = candidate.Title + " — " + artist + (candidate.IsCombinedMix ? " (combined audio)" : " (" + candidate.StemCount + " stems)");
            var detail = (candidate.SourceKind == "sng" ? ".sng" : "folder") + " • " + candidate.StemCount
                + (candidate.IsCombinedMix ? " combined audio file" : " original audio files")
                + " • " + candidate.SourceLabel;
            SessionSongCandidates.Add(new PerformanceSongCandidateRow(candidate.SongId, display, detail));
        }
        if (previous is not null)
            SelectedSessionSong = SessionSongCandidates.FirstOrDefault(c => c.SongId == previous);
        if (status is not null) SessionSongLibraryStatus = status;
    }

    private void OnGhostPerformanceChanged(GhostPerformanceState state)
    {
        PostToUi(() => ApplyPerformanceState(state));
    }

    /// <summary>Updates the Performance Session rows from the authoritative session state.</summary>
    private void ApplyPerformanceState(GhostPerformanceState state)
    {
        SessionPerformanceStatus = state.SyncStatus switch
        {
            PerformanceSyncStatus.WaitingForSong => "Waiting for song",
            PerformanceSyncStatus.Loading => "Loading",
            PerformanceSyncStatus.Ready => "Ready",
            PerformanceSyncStatus.Synchronizing => "Synchronizing",
            PerformanceSyncStatus.Synchronized => "Synchronized",
            PerformanceSyncStatus.ManualSynchronization => "Manual synchronization",
            PerformanceSyncStatus.ConnectionLost => "Connection lost",
            _ => state.SyncStatus.ToString(),
        };

        var song = state.Song;
        if (song is null)
        {
            SessionPerformanceSong = "No Clone Hero song is loaded in Backstage yet.";
            SessionPerformanceStems = "No audio stems are prepared yet.";
        }
        else
        {
            var artist = string.IsNullOrWhiteSpace(song.Artist) ? "Unknown artist" : " by " + song.Artist;
            SessionPerformanceSong = song.Title + artist
                + " • " + (song.SourceKind == "sng" ? ".sng package" : "chart folder") + " (" + (song.ChartFileName ?? "chart") + ")"
                + (song.DurationMs is long ms ? " • chart length " + TimeSpan.FromMilliseconds(ms).ToString(@"m\:ss") : "")
                + (song.IsCombinedMix ? " • one combined audio file; no isolated stems were invented" : "");
            SessionPerformanceStems = string.Join("\n", song.Stems.Select((s, i) =>
                (i + 1) + ". " + s.Label + " — " + s.FileName + " (" + FormatBytes(s.SizeBytes) + (s.IsCombinedMix ? ", combined master track" : ", original chart audio") + ")"));
        }

        SessionPerformanceSync = "Sync status: " + SessionPerformanceStatus
            + ". Routing mode: " + PerformanceRoutingModeText.ToLabel(state.RoutingMode)
            + (state.RoutingMode == PerformanceRoutingMode.NormalCloneHero ? " (Clone Hero owns playback; Pocket Remix stays paused and muted)."
                : state.RoutingMode == PerformanceRoutingMode.LiveRemixPerformance ? " (Pocket Remix may play; manual sync only; set Clone Hero's song and instrument music volumes to 0 in Clone Hero's own settings)."
                : " (status only; Pocket Remix stays paused and muted).");

        var pocket = state.PocketRemix;
        SessionPerformancePocketRemix = pocket is null
            ? "No transport report from Pocket Remix Studio yet. The connection alone is not proof of playback or synchronization."
            : (pocket.Connected ? "Connected" : "Connection lost")
                + " • " + (pocket.IsPlaying ? "playing" : pocket.Ended ? "reached the end" : "paused or stopped")
                + " • position " + (pocket.PositionMs / 1000.0).ToString("0.0") + " s of " + (pocket.DurationMs / 1000.0).ToString("0.0") + " s"
                + " • latency compensation " + pocket.LatencyOffsetMs.ToString("0") + " ms"
                + " • clock source '" + pocket.ClockSource + "' (Pocket Remix's own transport, not a Clone Hero clock).";

        SessionPerformanceNote = state.Note;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return (bytes / (1024.0 * 1024 * 1024)).ToString("0.00") + " GiB";
        if (bytes >= 1024L * 1024) return (bytes / (1024.0 * 1024)).ToString("0.0") + " MiB";
        if (bytes >= 1024) return (bytes / 1024.0).ToString("0.0") + " KiB";
        return bytes + " bytes";
    }

    [RelayCommand]
    private async Task RefreshPerformanceLibraryAsync()
    {
        var bridge = _sessionBridge;
        if (bridge is null)
        {
            SessionSongLibraryStatus = "Start the Performance Session or the Ghost Performer loopback API first.";
            return;
        }
        SessionSongLibraryStatus = "Scanning Clone Hero charts (folder and .sng)…";
        try
        {
            var count = await Task.Run(() => bridge.RefreshLibrary());
            var candidates = bridge.ListCandidates();
            ApplySongCandidates(candidates, count == 0
                ? "No Clone Hero charts with supported audio were found in the Clone Hero songs folder."
                : count + " Clone Hero chart(s) found. Choose a chart manually, or select a song in Clone Hero when Export Current Song is on.");
        }
        catch (Exception ex)
        {
            SessionSongLibraryStatus = "The Clone Hero song library scan failed: " + ex.Message;
        }
    }

    [RelayCommand]
    private async Task PrepareSelectedSessionSongAsync()
    {
        var bridge = _sessionBridge;
        if (bridge is null)
        {
            SessionSongLibraryStatus = "Start the Performance Session or the Ghost Performer loopback API first.";
            return;
        }
        var selected = SelectedSessionSong;
        if (selected is null)
        {
            SessionSongLibraryStatus = "Pick a Clone Hero chart from the list first, then click Prepare selected song.";
            return;
        }
        SessionSongLibraryStatus = "Preparing \"" + selected.Display + "\"…";
        try
        {
            var selection = await bridge.SelectSongAsync(selected.SongId, CancellationToken.None);
            SessionSongLibraryStatus = selection.Detail;
        }
        catch (Exception ex)
        {
            SessionSongLibraryStatus = "Could not prepare the selected song: " + ex.Message;
        }
    }
}
