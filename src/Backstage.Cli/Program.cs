using System.Reflection;
using System.Text;
using Backstage.Core;
using Backstage.Core.GhostPerformer;
using Backstage.Platform;

namespace Backstage.Cli;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var argsList = args.ToList();
        string cmd = argsList.Count > 0 ? argsList[0].ToLowerInvariant() : "help";
        var rest = argsList.Skip(1).ToList();

        try
        {
            return cmd switch
            {
                "detect" => Detect(),
                "diagnostics" => Diagnostics(),
                "search" => await SearchAsync(rest),
                "install" => await InstallAsync(rest),
                "library" => Library(rest),
                "backup-settings" => BackupSettings(),
                "update-check" => await UpdateCheckAsync(rest),
                "update" => await UpdateAsync(rest),
                "rollback" => await RollbackAsync(rest),
                "ghost-lab" => GhostLab(rest),
                "ghost-host" => await GhostHostAsync(rest),
                "audio-capture" => await AudioCaptureAsync(rest),
                "controller-center" => ControllerCenter(rest),
                "package-manifest" => PackageManifest(rest),
                "version" => Version(),
                _ => Help(cmd),
            };
        }
        catch (ChorusException ex)
        {
            Console.Error.WriteLine($"ERROR ({ex.Kind}): {ex.Message}");
            return 1;
        }
        catch (DownloadException ex)
        {
            Console.Error.WriteLine($"ERROR ({ex.Kind}): {ex.Message}");
            return 1;
        }
        catch (Exception ex) when (ex is InvalidDataException or FileNotFoundException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 1;
        }
    }

    private static int Help(string cmd)
    {
        if (cmd == "help") { PrintHelp(); return 0; }
        Console.Error.WriteLine($"Unknown command: {cmd}");
        PrintHelp();
        return 2;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            Backstage CLI - headless tools for Project Backstage

            Usage:
              Backstage.Cli detect                                    Find Clone Hero, its version and data folders
              Backstage.Cli diagnostics                               Show health checks (Clone Hero, adapter, library)
              Backstage.Cli search <text> [--page N] [--per-page N]   Search Chorus Encore (one general search)
              Backstage.Cli install <md5> [--no-video] [--force] [--songs <dir>]
                                                                      Download and install a chart
              Backstage.Cli library [--songs <dir>]                   Scan the Songs folder and list installed charts
              Backstage.Cli backup-settings                           Back up Clone Hero settings, profiles and scores (zip)
              Backstage.Cli update-check [--channel X]                Check GitHub Releases for a Backstage update
              Backstage.Cli update                                    Download the newest Backstage update and restart
              Backstage.Cli rollback [--to X.Y.Z]                     Roll back the installed Backstage to an older release
              Backstage.Cli ghost-lab [--json]                        Run the simulated Ghost Performer lab (no hardware)
              Backstage.Cli ghost-host [--port N]                     Run the loopback-only Ghost Performer API (127.0.0.1)
              Backstage.Cli audio-capture [--probe] [--seconds N] [--simulated] [--device NAME] [--json]
                                                                      Read-only audio capture test (WASAPI loopback / Pulse monitor)
              Backstage.Cli controller-center [--model X] [--json]     Read-only Controller Center diagnosis (no changes)
              Backstage.Cli package-manifest <path>                   Validate the installer's Pocket Remix package manifest
              Backstage.Cli version                                   Print the Backstage version

            Exit codes: 0 success, 1 error, 2 usage.
            """);
    }

    private static BackstageConfig LoadConfig() => new SettingsStore(BackstagePaths.ConfigFile).Load();

    private static CloneHeroInstall? FindInstall(BackstageConfig cfg, string? songsOverride)
    {
        var install = GameLocator.Detect(cfg.CloneHeroExePath);
        if (install is null)
        {
            // An explicit --songs folder is enough for headless chart work (install, library scan).
            if (string.IsNullOrWhiteSpace(songsOverride)) return null;
            var songsPath = Path.GetFullPath(songsOverride);
            return new CloneHeroInstall
            {
                SongsDir = songsPath,
                DataDir = Path.GetDirectoryName(songsPath) ?? songsPath,
                Version = "",
            };
        }
        var songs = !string.IsNullOrWhiteSpace(songsOverride) ? songsOverride : cfg.SongsFolderOverride;
        if (string.IsNullOrWhiteSpace(songs)) return install;
        return new CloneHeroInstall
        {
            ExePath = install.ExePath, GameDir = install.GameDir, Version = install.Version, VersionSource = install.VersionSource,
            IsPortable = install.IsPortable, DataDir = install.DataDir, SongsDir = songs!, ExtraSongPaths = install.ExtraSongPaths,
            SettingsIniPath = install.SettingsIniPath, ScoreDir = install.ScoreDir,
        };
    }

    private static int Detect()
    {
        var cfg = LoadConfig();
        var all = GameLocator.DetectAll(cfg.CloneHeroExePath);
        if (all.Count == 0)
        {
            Console.WriteLine("Clone Hero not found.");
            Console.WriteLine(@"Searched: registry uninstall entries, C:\Games, Program Files, %LOCALAPPDATA%\Programs.");
            Console.WriteLine("Next step: install Clone Hero from https://clonehero.net or pick its folder in Backstage Settings.");
            return 0;
        }
        var best = all[0];
        Console.WriteLine($"Best install: {best.ExePath}");
        Console.WriteLine($"  Version: {best.Version} (source: {best.VersionSource})");
        Console.WriteLine($"  Mode: {best.Mode}");
        Console.WriteLine($"  Data folder: {best.DataDir}");
        Console.WriteLine($"  Songs folder: {best.SongsDir}");
        Console.WriteLine($"  settings.ini: {best.SettingsIniPath} ({(File.Exists(best.SettingsIniPath) ? "exists" : "missing")})");
        Console.WriteLine($"  Extra song paths: {(best.ExtraSongPaths.Count == 0 ? "(none)" : string.Join("; ", best.ExtraSongPaths))}");
        Console.WriteLine($"  Score folder: {best.ScoreDir}");
        Console.WriteLine($"  Native guitar support (v1.1+): {(best.MeetsNativeGuitarGate ? "yes" : "no - update Clone Hero")}");
        if (all.Count > 1)
        {
            Console.WriteLine("Other installs found:");
            foreach (var i in all.Skip(1)) Console.WriteLine($"  {i.ExePath} (v{i.Version}, {i.Mode})");
        }
        return 0;
    }

    private static int Diagnostics()
    {
        var cfg = LoadConfig();
        var install = FindInstall(cfg, null);
        var adapter = WindowsDeviceProbe.CheckAdapter();
        int songs = 0;
        if (install is not null && Directory.Exists(install.SongsDir))
        {
            try { songs = LibraryScanner.Scan(install.SongsDir).Songs.Count; } catch { }
        }
        var checks = DiagnosticsRules.Evaluate(install, adapter, songs);
        Console.WriteLine("Backstage diagnostics");
        Console.WriteLine($"  Adapter device check: {adapter.State} - {adapter.Message}");
        foreach (var c in checks)
            Console.WriteLine($"  [{c.Status,-10}] {c.Name}: {c.Detail}");
        return 0;
    }

    private static async Task<int> SearchAsync(List<string> rest)
    {
        string? text = null; int page = 1; int perPage = 10;
        for (int i = 0; i < rest.Count; i++)
        {
            switch (rest[i])
            {
                case "--page" when i + 1 < rest.Count: page = int.Parse(rest[++i]); break;
                case "--per-page" when i + 1 < rest.Count: perPage = int.Parse(rest[++i]); break;
                default: text = text is null ? rest[i] : text + " " + rest[i]; break;
            }
        }
        using var client = new ChorusClient();
        var res = await client.SearchAsync(text ?? "*", page, perPage);
        Console.WriteLine($"Found {res.Found} of {res.OutOf} charts (page {res.Page}, {res.SearchTimeMs:0} ms) for \"{(string.IsNullOrWhiteSpace(text) ? "*" : text)}\"");
        foreach (var c in res.Data)
        {
            var len = c.SongLengthMs is { } ms ? TimeSpan.FromMilliseconds(ms).ToString(@"m\:ss") : "?:??";
            Console.WriteLine($"  {c.DisplayName} - {c.DisplayArtist} | album: {c.Album ?? "-"} | genre: {c.Genre ?? "-"} | year: {c.Year ?? "-"} | charter: {c.DisplayCharter} | {len} | guitar {Diff(c.DiffGuitar)} | issues: {(c.HasIssues ? "yes" : "no")}");
            Console.WriteLine($"      md5 {c.Md5 ?? "-"}  page https://www.enchor.us/chart/{c.Md5}");
        }
        return 0;
    }

    private static string Diff(int? d) => d switch { null => "?", < 0 => "none", _ => d.ToString()! };

    private static async Task<int> InstallAsync(List<string> rest)
    {
        string? md5 = null; bool noVideo = false; bool force = false; string? songsOverride = null;
        for (int i = 0; i < rest.Count; i++)
        {
            switch (rest[i])
            {
                case "--no-video": noVideo = true; break;
                case "--force": force = true; break;
                case "--songs" when i + 1 < rest.Count: songsOverride = rest[++i]; break;
                default: md5 ??= rest[i]; break;
            }
        }
        if (string.IsNullOrWhiteSpace(md5)) { Console.Error.WriteLine("Usage: install <md5> [--no-video] [--force] [--songs <dir>]"); return 2; }
        md5 = md5.Trim().ToLowerInvariant();
        if (md5.Length != 32 || !md5.All(c => Uri.IsHexDigit(c))) { Console.Error.WriteLine("md5 must be 32 hex characters."); return 2; }

        var cfg = LoadConfig();
        var install = FindInstall(cfg, songsOverride);
        if (install is null) { Console.Error.WriteLine("Clone Hero not found. Use --songs <dir> or install Clone Hero first."); return 1; }
        var songs = install.SongsDir;
        Directory.CreateDirectory(songs);

        using var store = LibraryStore.Open(BackstagePaths.DatabaseFile);
        var existing = store.FindByMd5(md5);
        if (existing is not null && !force && File.Exists(existing.FullPath))
        {
            Console.WriteLine($"Already installed: {existing.FileName} (md5 {md5}). Use --force to download again.");
            return 0;
        }

        // Look up chart metadata for a clear file name. One rate-limited request.
        ChartResult? meta = null;
        try
        {
            using var client = new ChorusClient();
            var res = await client.SearchAdvancedAsync(new Dictionary<string, object?>
            {
                ["hash"] = md5,
            }, 1, 1);
            meta = res.Data.FirstOrDefault(c => string.Equals(c.Md5, md5, StringComparison.OrdinalIgnoreCase)) ?? res.Data.FirstOrDefault();
        }
        catch (ChorusException ex)
        {
            Console.WriteLine($"Note: metadata lookup failed ({ex.Kind}: {ex.Message}). Continuing with md5 as file name.");
        }

        var url = meta?.GetSngUrl(noVideo) ?? (noVideo ? $"https://files.enchor.us/{md5}_novideo.sng" : $"https://files.enchor.us/{md5}.sng");
        var jobDir = Path.Combine(BackstagePaths.DownloadsDir, md5);
        var tempFile = Path.Combine(jobDir, md5 + ".sng");
        Directory.CreateDirectory(jobDir);

        Console.WriteLine($"Downloading {url} ...");
        var dl = new SafeDownloader();
        long lastReport = 0;
        DownloadResult result;
        try
        {
            result = await dl.DownloadAsync(url, tempFile, new DownloadOptions { RecordedSha256 = existing?.Sha256 },
                new Progress<long>(b => { if (b - lastReport >= 1_000_000) { lastReport = b; Console.WriteLine($"  {b / 1024.0 / 1024.0:0.0} MB"); } }));
        }
        catch (DownloadException ex)
        {
            Console.Error.WriteLine($"ERROR ({ex.Kind}): {ex.Message}");
            return 1;
        }

        InstallResult installed;
        try
        {
            installed = ChartInstaller.InstallFile(tempFile, songs, artist: meta?.Artist, title: meta?.Name, md5: md5, hashStatus: result.HashStatus, overwriteSameMd5: force, store: store);
        }
        finally
        {
            try
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
                if (Directory.Exists(jobDir) && !Directory.EnumerateFileSystemEntries(jobDir).Any()) Directory.Delete(jobDir);
            }
            catch { }
        }

        if (result.RecordedHashMismatch) Console.WriteLine("WARNING: the downloaded file differs from the hash recorded on the earlier download.");

        store.UpsertInstalled(new InstalledChart
        {
            FileName = installed.FileName, FullPath = installed.FullPath, Md5 = md5,
            Name = installed.Metadata.Name, Artist = installed.Metadata.Artist, Album = installed.Metadata.Album,
            Genre = installed.Metadata.Genre, Year = installed.Metadata.Year, Charter = installed.Metadata.Charter,
            SongLengthMs = installed.Metadata.SongLengthMs, SizeBytes = result.Bytes, Sha256 = result.Sha256, InstalledAt = DateTimeOffset.Now,
        });

        Console.WriteLine($"Installed: {installed.FullPath}");
        Console.WriteLine($"  {installed.Metadata.Name} - {installed.Metadata.Artist} (charter: {installed.Metadata.Charter ?? "?"})");
        Console.WriteLine($"  Size: {result.Bytes:N0} bytes");
        Console.WriteLine($"  SHA-256: {result.Sha256} ({result.HashStatus})");
        Console.WriteLine("  Next: start Clone Hero and run Settings > General > Scan Songs.");
        return 0;
    }

    private static int Library(List<string> rest)
    {
        string? songsOverride = null;
        for (int i = 0; i < rest.Count; i++)
            if (rest[i] == "--songs" && i + 1 < rest.Count) songsOverride = rest[++i];
        var cfg = LoadConfig();
        var install = FindInstall(cfg, songsOverride);
        if (install is null) { Console.Error.WriteLine("Clone Hero not found."); return 1; }
        var result = LibraryScanner.Scan(install.SongsDir);
        Console.WriteLine($"Library: {install.SongsDir}");
        Console.WriteLine($"  {result.Songs.Count} song(s), {result.Problems.Count} problem(s)");
        foreach (var s in result.Songs)
            Console.WriteLine($"  [{(s.IsFile ? ".sng" : "folder")}] {s.Name ?? "?"} - {s.Artist ?? "?"} | charter: {s.Charter ?? "?"}{(s.Problem is null ? "" : " | PROBLEM: " + s.Problem)}");
        if (result.Problems.Count > 0)
        {
            Console.WriteLine("Problems:");
            foreach (var p in result.Problems) Console.WriteLine($"  {p.Folder}: {p.Problem}");
        }
        return 0;
    }

    private static int BackupSettings()
    {
        var cfg = LoadConfig();
        var install = FindInstall(cfg, null);
        if (install is null) { Console.Error.WriteLine("Clone Hero not found."); return 1; }
        using var store = LibraryStore.Open(BackstagePaths.DatabaseFile);
        var r = SettingsBackup.Backup(install, BackstagePaths.SettingsBackupsDir, store, "cli backup");
        Console.WriteLine($"Clone Hero data backed up: {r.ZipPath}");
        Console.WriteLine($"  SHA-256: {r.Sha256}");
        return 0;
    }

    private static async Task<int> UpdateCheckAsync(List<string> rest)
    {
        string? channel = null;
        for (int i = 0; i < rest.Count - 1; i++) if (rest[i] == "--channel") channel = rest[i + 1];
        var svc = new VelopackUpdateService();
        var r = await svc.CheckAsync(channel);
        Console.WriteLine($"Current: {r.CurrentVersion ?? "(not installed)"}");
        Console.WriteLine(r.Message);
        if (r.TargetVersion is not null) Console.WriteLine($"Target: {r.TargetVersion} ({r.FileName})");
        return 0;
    }

    private static async Task<int> UpdateAsync(List<string> _)
    {
        var svc = new VelopackUpdateService();
        var r = await svc.DownloadAndRestartAsync(p => Console.WriteLine($"  {p}%"));
        Console.WriteLine(r.Message);
        return r.Applied ? 0 : 1;
    }

    private static async Task<int> RollbackAsync(List<string> rest)
    {
        string? to = null;
        for (int i = 0; i < rest.Count - 1; i++) if (rest[i] == "--to") to = rest[i + 1];
        var svc = new VelopackUpdateService();
        var r = await svc.RollbackAsync(to, p => Console.WriteLine($"  {p}%"));
        Console.WriteLine(r.Message);
        return r.Applied ? 0 : 1;
    }

    private static int GhostLab(List<string> rest)
    {
        bool json = rest.Contains("--json", StringComparer.OrdinalIgnoreCase);
        Console.WriteLine("Ghost Performer virtual lab (SIMULATED; synthetic signals only)");
        Console.WriteLine("No physical MIDI device, Clone Hero audio or target-PC capture was used.");

        const int rate = 8000;
        var random = new Random(42);
        var reference = new float[2000];
        for (int i = 0; i < reference.Length; i++) reference[i] = (float)(random.NextDouble() * 2 - 1) * 0.4f;
        int delay = 40;
        var capture = new float[reference.Length];
        for (int i = delay; i < capture.Length; i++)
            capture[i] = reference[i - delay] + (float)(random.NextDouble() - 0.5) * 0.01f;
        var correlation = AudioSyncProbe.FindLag(reference, capture, rate, 400);
        Console.WriteLine($"Correlation: lag={correlation.LagSamples} samples ({correlation.LagMs:0.00} ms; expected {delay * 1000.0 / rate:0.00} ms), confidence={correlation.Confidence:0.000}, reliable={correlation.IsReliable}");

        double[] expected = { 100, 370, 510, 920 };
        var pulses = new float[(int)(rate * 1.5)];
        foreach (var onset in expected)
        {
            var start = (int)(onset / 1000.0 * rate);
            var length = (int)(0.08 * rate);
            for (int i = 0; i < length && start + i < pulses.Length; i++)
            {
                var envelope = Math.Min(1.0, i / (rate * 0.004));
                pulses[start + i] += (float)(0.4 * envelope * Math.Sin(2 * Math.PI * 440.0 * i / rate));
            }
        }
        var onsets = AudioSyncProbe.DetectOnsets(pulses, rate, threshold: 0.02, minGapMs: 60);
        int matched = 0;
        double worst = 0;
        foreach (var ms in expected)
        {
            double best = double.MaxValue;
            foreach (var found in onsets) best = Math.Min(best, Math.Abs(found - ms));
            if (best <= 25) matched++;
            if (best < double.MaxValue) worst = Math.Max(worst, best);
        }
        Console.WriteLine($"Onsets: found={onsets.Count}, matched={matched}/{expected.Length}, worst matched error={worst:0.0} ms");

        var session = new GhostPerformanceSession(() => 0);
        session.SetSong("Synthetic Test Song", "Synthetic Artist", "Synthetic Charter", "0123456789abcdef0123456789abcdef");
        session.Midi.Devices.Connect("virtual-lx25", "Virtual Nektar Impact LX25+", "Nektar (simulated)", isVirtual: true);
        session.Midi.AddProfile(new MidiProfile
        {
            Id = "virtual-live",
            DeviceId = "virtual-lx25",
            Mappings =
            {
                new MidiMapping
                {
                    Source = GhostMidiKeys.ForMessage(MidiMessageKind.NoteOn, 0, 36),
                    Action = PerformanceAction.StrumDown,
                },
                new MidiMapping
                {
                    Source = GhostMidiKeys.ForMessage(MidiMessageKind.ControlChange, 0, 7),
                    Action = PerformanceAction.Whammy,
                    DeadZone = 0.05,
                    Sensitivity = 1.2,
                },
            },
        });
        var strum = session.ProcessMidi(new MidiEvent("virtual-lx25", 1000, MidiMessageKind.NoteOn, 0, 36, 100));
        var whammy = session.ProcessMidi(new MidiEvent("virtual-lx25", 2000, MidiMessageKind.ControlChange, 0, 7, 96));
        Console.WriteLine($"MIDI (virtual): strum events={strum.Count}, whammy events={whammy.Count}, whammy value={(whammy.Count > 0 ? whammy[0].Value.ToString("0.00") : "none")}");
        session.ClaimRoute(new AudioRouteClaim(AudioOwner.CloneHero, "speakers", null, true, false, 0.4));
        session.ClaimRoute(new AudioRouteClaim(AudioOwner.PocketRemix, "speakers", null, true, false, 0.4));
        session.Anchor(1000, SyncSource.AudioCorrelation, 0.95, 0);
        var snapshot = session.Snapshot("speakers");
        Console.WriteLine($"Route: active={snapshot.Route.ActiveOwner}, duplicate={snapshot.Route.DuplicatePlaybackPrevented}, muted=[{string.Join(", ", snapshot.Route.MutedOwners)}]");
        Console.WriteLine($"Clock: quality={snapshot.Clock.Quality}, source={snapshot.Clock.Source}, confidence={snapshot.Clock.Confidence:0.000}");
        if (json) Console.WriteLine(GhostApiCodec.Serialize(snapshot));
        Console.WriteLine("End of simulated lab. These numbers are synthetic, not physical measurements.");
        return 0;
    }

    private static async Task<int> GhostHostAsync(List<string> rest)
    {
        int port = 0;
        for (int i = 0; i < rest.Count - 1; i++)
            if (rest[i] == "--port" && int.TryParse(rest[i + 1], out var parsed)) port = parsed;

        var session = new GhostPerformanceSession(() => Environment.TickCount64);
        session.SetSong("Synthetic Test Song", "Synthetic Artist", "Synthetic Charter", "0123456789abcdef0123456789abcdef");
        session.Midi.Devices.Connect("virtual-lx25", "Virtual Nektar Impact LX25+", "Nektar (simulated)", isVirtual: true);

        await using var host = new GhostApiHost(session, tokenFilePath: BackstagePaths.GhostTokenFile, port: port);
        host.Start();
        Console.WriteLine($"Ghost Performer loopback API (simulated session): {host.BaseUrl}");
        Console.WriteLine($"Token file: {host.TokenFilePath}");
        Console.WriteLine("Endpoints: GET /ghost/v1/state, GET /ghost/v1/events, POST /ghost/v1/clock/anchor, POST /ghost/v1/route/claim, POST /ghost/v1/midi/intent");
        Console.WriteLine("Loopback only, token required on every request. No physical audio or MIDI device is used. Press Ctrl+C to stop.");

        using var wait = new ManualResetEventSlim(false);
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            wait.Set();
        };
        wait.Wait();
        await host.StopAsync();
        return 0;
    }

    private static int ControllerCenter(List<string> rest)
    {
        bool json = rest.Contains("--json", StringComparer.OrdinalIgnoreCase);
        string? model = null;
        for (int i = 0; i < rest.Count - 1; i++) if (rest[i] == "--model") model = rest[i + 1];

        var cfg = LoadConfig();
        var install = FindInstall(cfg, null);
        var kind = ControllerCatalog.Parse(string.IsNullOrWhiteSpace(model) ? cfg.GuitarModel : model);
        var snapshot = WindowsControllerProbe.Probe(install);
        var report = ControllerCenterRules.Evaluate(snapshot, kind);

        Console.WriteLine($"Controller Center: {ControllerCatalog.DisplayName(kind)} (read-only; physical input and firmware state are unverified)");
        Console.WriteLine(report.Summary);
        Console.WriteLine($"Connection: {report.Connection.Title} - {report.Connection.Detail}");
        Console.WriteLine("Health:");
        foreach (var c in report.Health)
            Console.WriteLine($"  [{c.Status,-10}] {c.Name}: {c.Detail}");
        Console.WriteLine("Pairing wizard:");
        foreach (var s in report.Wizard)
            Console.WriteLine($"  [{s.Status,-7}] {s.Title}");
        Console.WriteLine("Repair plan (the app asks before installing, opening Windows Update or restarting):");
        foreach (var a in report.Repairs)
            Console.WriteLine($"  - {a.Title}{(a.RequiresConfirmation ? " (asks first)" : "")}{(a.RequiresAdmin ? " (UAC)" : "")}: {a.Description}");
        if (json)
        {
            var options = new System.Text.Json.JsonSerializerOptions
            {
                WriteIndented = true,
                Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
            };
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(report, options));
        }
        return 0;
    }

    private static async Task<int> AudioCaptureAsync(List<string> rest)
    {
        bool probe = false, simulated = false, json = false;
        int seconds = 3;
        string? device = null;
        for (int i = 0; i < rest.Count; i++)
        {
            switch (rest[i])
            {
                case "--probe": probe = true; break;
                case "--simulated": simulated = true; break;
                case "--json": json = true; break;
                case "--seconds" when i + 1 < rest.Count: int.TryParse(rest[++i], out seconds); break;
                case "--device" when i + 1 < rest.Count: device = rest[++i]; break;
            }
        }
        seconds = Math.Clamp(seconds, 1, 30);

        await using IAudioCaptureSource source = simulated
            ? new SimulatedAudioCaptureSource(realtime: true, maxBlocks: seconds * 10)
            : OperatingSystem.IsLinux() ? new LinuxMonitorCaptureSource(device) : AudioCaptureSources.CreateDefault();

        if (!json)
        {
            Console.WriteLine("Audio capture source: " + source.Info.Name);
            Console.WriteLine($"  Platform: {source.Info.Platform}; loopback: {(source.Info.IsLoopback ? "yes" : "no")}; simulated: {(source.Info.IsSimulated ? "yes" : "no")}");
            Console.WriteLine("  " + source.Info.Note);
        }
        if (probe)
        {
            if (json) Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(source.Info));
            return 0;
        }

        try { await source.StartAsync(); }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 1;
        }

        long blocks = 0, frames = 0;
        double peak = 0, sumRms = 0;
        int onsets = 0;
        var counter = new AudioOnsetCounter();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        try
        {
            while (!cts.IsCancellationRequested)
            {
                var block = await source.ReadAsync(cts.Token);
                if (block is null) break;
                blocks++;
                frames += block.Samples.Length / Math.Max(1, block.Channels);
                var levels = AudioLevelMeter.Measure(block.Samples);
                if (levels.Peak > peak) peak = levels.Peak;
                sumRms += levels.Rms;
                onsets += counter.Observe(block);
            }
        }
        catch (OperationCanceledException) { }
        await source.StopAsync();
        double averageRms = blocks > 0 ? sumRms / blocks : 0;

        if (json)
        {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
            {
                source = source.Info, blocks, frames, peak, rms = averageRms, onsets,
                simulated = source.Info.IsSimulated, live = !source.Info.IsSimulated, latencyMeasured = false,
            }));
        }
        else
        {
            Console.WriteLine($"Captured {blocks} block(s), {frames} frame(s) in up to {seconds} s: peak {peak:0.000}, average RMS {averageRms:0.000}, {onsets} onset(s).");
            Console.WriteLine(source.Info.IsSimulated
                ? "Result: SIMULATED synthetic audio. No real device was captured."
                : "Result: live adapter run on this machine. Levels and onsets are status only; latency and clock anchoring are not measured here.");
            if (blocks == 0)
            {
                var note = source switch
                {
                    WasapiLoopbackCaptureSource w when !string.IsNullOrWhiteSpace(w.LastError) => w.LastError,
                    LinuxMonitorCaptureSource l when !string.IsNullOrWhiteSpace(l.LastError) => l.LastError,
                    WasapiLoopbackCaptureSource => "No packets arrived. WASAPI loopback sends data only while the default playback device is playing audio.",
                    _ => null,
                };
                if (note is not null) Console.WriteLine("Capture note: " + note);
            }
        }
        return blocks > 0 ? 0 : 1;
    }

    private static int PackageManifest(List<string> rest)
    {
        if (rest.Count == 0 || string.IsNullOrWhiteSpace(rest[0]))
        {
            Console.Error.WriteLine("Usage: package-manifest <path to pocket-remix-manifest.json>");
            return 2;
        }
        var path = rest[0];
        if (!File.Exists(path))
        {
            Console.Error.WriteLine("The manifest file was not found: " + path);
            return 1;
        }

        PocketRemixPackageManifest manifest;
        try { manifest = PocketRemixPackageCodec.Deserialize(File.ReadAllText(path)); }
        catch (InvalidDataException ex)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 1;
        }

        var problems = PocketRemixPackageCodec.Validate(manifest);
        var state = PocketRemixPackageCodec.GetState(manifest);
        Console.WriteLine("Pocket Remix Studio package manifest: " + path);
        Console.WriteLine($"  Format: {manifest.Format}");
        Console.WriteLine($"  Version: {(string.IsNullOrWhiteSpace(manifest.Version) ? "(missing)" : manifest.Version)}");
        Console.WriteLine($"  Licence: {manifest.License} (kept separate; never relicensed as GPL)");
        Console.WriteLine($"  Installer: {(string.IsNullOrWhiteSpace(manifest.Url) ? "(missing)" : manifest.Url)}");
        Console.WriteLine($"  SHA-256: {(string.IsNullOrWhiteSpace(manifest.Sha256) ? "(not pinned; a published checksum asset is required)" : manifest.Sha256)}");
        Console.WriteLine($"  Checksum asset: {(manifest.ChecksumAsset ?? "(none)")}");
        Console.WriteLine(state.IsAvailable
            ? "  State: AVAILABLE — the bootstrapper may offer the optional task."
            : "  State: UNAVAILABLE — the bootstrapper refuses to install Pocket Remix Studio unverified.");

        if (problems.Count > 0)
        {
            foreach (var problem in problems) Console.Error.WriteLine("  PROBLEM: " + problem);
            return 1;
        }
        return 0;
    }

    private static int Version()
    {
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        Console.WriteLine($"Project Backstage {v?.ToString(3) ?? "0.0.0"}");
        return 0;
    }
}
