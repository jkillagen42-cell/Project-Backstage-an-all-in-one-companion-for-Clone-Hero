# ARCHITECTURE.md — Proposed Architecture

Status: **[PROPOSED]** for Phase 1 and later. Phase 0 built no code. Final choices are confirmed at the start of Phase 1 after the experiments in `FEASIBILITY.md` §9.

Tags: **[CONFIRMED]** · **[REPORTED]** · **[ASSUMPTION]** · **[EXPERIMENTAL]** · **[PROPOSED]**.

---

## 1. Architecture goals

- Windows 11 first, single-user, local-first.
- Lightweight at idle: small memory use, no browser engine running in the background when hidden.
- One-click installer. In-place updates from GitHub Releases (Velopack).
- Clean separation between UI, core services and external systems, so each part can be tested.
- No writes to Clone Hero program files. All Backstage data stays in its own folder.
- Safe by default: verified downloads, safe extraction, backups before writes.
- Offline library browsing and launching.

---

## 2. Options considered

| Option | Stack | Weight | Reuse of `scan-chart` / npm | Windows device APIs | Updates | Verdict |
| --- | --- | --- | --- | --- | --- | --- |
| **A. .NET 8 + WPF** | C#, XAML, MVVM | Low–medium (~80–150 MB) | Needs a port or a JS bridge (EXPERIMENTAL) | Direct (SetupAPI/PnP, XInput, process) | Velopack (MIT), first-class | **Recommended** |
| B. Tauri 2 | Rust + TypeScript/React (WebView2) | Low | Good (Node sidecar or Rust) | Good with extra crates | Tauri updater; GitHub Releases | Good alternative if cross-platform matters |
| C. Electron + React | TypeScript, Chromium + Node | High (~150–300 MB+) | Best (direct npm use) | Limited, needs native modules | electron-updater | Only if reuse of Node tools outweighs weight |

Why Option A is recommended [PROPOSED]:
- The target is Windows 11 only. WPF is in the .NET runtime and is mature.
- Device detection and driver checks are plain Windows APIs.
- RB4InstrumentMapper (MIT) is a .NET project; its core can be reused or referenced if diagnostics or the legacy v1.0 path needs it.
- Velopack's most used path is .NET. It provides one-click install, delta updates and background updates from GitHub Releases [CONFIRMED, Velopack docs].
- Idle memory stays well below an Electron shell, which fits "lightweight background operation".
- Trade-off: `scan-chart` is TypeScript. Backstage would either (a) implement its own chart parser in C# following `chart-spec.enchor.us`, (b) run the `scan-chart` npm package in a small bundled Node sidecar (extra weight, EXPERIMENTAL), or (c) defer deep validation and use Chorus Encore's `notesData` plus simple local checks first. Option (c) is planned for the first release.

---

## 3. Container view

```text
+------------------------------ Backstage.App (WPF) ------------------------------+
|  Home checklist | Discover | Library | Downloads | Guitar | Stats | Settings     |
+-------------------------------------+-------------------------------------------+
                                      | calls
+------------------------------- Backstage.Core ----------------------------------+
|  GameLocator        SongSearchService       DownloadManager     LibraryIndexer   |
|  SettingsStore      InstallService          HealthChecker       PlaylistService  |
|  DeviceWatcher      DiagnosticsService      CalibrationService  StatsService     |
|  UpdateService      BackupService           SourceRegistry      RecommendationSvc|
+------+------------------+-------------------+------------------+------------------+
       |                  |                   |                  |
       v                  v                   v                  v
  Windows APIs      Chorus Encore API    Clone Hero folders   Local storage
  (PnP, process,    (api.enchor.us,      (Songs, settings.ini, %LOCALAPPDATA%
   XInput, files)    files.enchor.us)     read-only scores)    \Backstage
       |
       v (Phase 3, optional)
  RB4InstrumentMapper CLI  ->  virtual controller (ViGEmBus / vJoy)  ->  XInput
```

Project layout [PROPOSED]:

```text
/src
  Backstage.App/            WPF application (views, view models)
  Backstage.Core/           Services, domain models, interfaces
  Backstage.Platform/       Windows-specific adapters (PnP, process, XInput, file system)
  Backstage.Cli/            Headless tool for tests and diagnostics export
/tests
  Backstage.Core.Tests/     Unit tests for core rules
/docs                       Research and design documents (this repo)
```

Key NuGet packages [PROPOSED, licences in SECURITY.md]:
- `CommunityToolkit.Mvvm` (MIT) — MVVM helpers.
- `Microsoft.Data.Sqlite` (MIT) — local index database.
- `Velopack` (MIT) — installer and updates.
- `SharpCompress` (MIT) — archive reading (later, for zip/7z community packs).
- `System.Text.Json` (MIT, built in) — JSON.
- `Microsoft.Extensions.DependencyInjection` and `Logging` (MIT) — composition and local logs.

---

## 4. Main components

### 4.1 GameLocator

Finds Clone Hero and its data folders [CONFIRMED paths, PROPOSED logic]:
1. Check the uninstall registry entry for "Clone Hero" (`InstallLocation`) and `DisplayVersion`.
2. Check `%ProgramFiles%\Clone Hero`, `%LOCALAPPDATA%\Programs`, `C:\Games`, and user-chosen paths for `clonehero.exe`.
3. Read the file version of `clonehero.exe` as a second source.
4. Resolve the user data folder: Typical mode → `Documents\Clone Hero`; Portable mode → `PlayerData` beside the game.
5. Read `settings.ini` (read-only) for `[directories] path0..N` song paths.
6. Cache the result with a "Re-detect" button.

Output: `GameInstall { ExePath, Version, DataDir, SongsPaths, Mode }`.

Version gate [PROPOSED]:
- `>= 1.1.0.6085` → native Xbox One instruments available.
- `< 1.1` → guitar wizard offers the update path first; RB4InstrumentMapper shown as optional legacy path.

### 4.2 DeviceWatcher (guitar connection)

- Watches for device arrival/removal of the adapter (`VID_045E&PID_02FE`) and related controller devices using Windows device notifications, with a polling fallback every few seconds while the Guitar screen is open [PROPOSED; `Get-PnpDevice` read is confirmed to work, event-based watching is an ASSUMPTION to test].
- Reports states: `AdapterMissing`, `AdapterNotReady` (status not OK), `AdapterOk`, `GuitarUnknown`.
- Guitar-paired detection is an open question (Q2). Until it is answered, the wizard asks the user to confirm "My guitar is paired" after the sync steps [PROPOSED].
- Uses no admin rights for reads [ASSUMPTION to confirm].
- Stops polling when its screen is closed. Idle tray mode only listens for adapter arrival [PROPOSED].

### 4.3 DiagnosticsService (Phase 3, experimental)

- Starts `RB4InstrumentMapper.CLI.exe --mode vigem` as a child process if the user opts in and the mapper is installed [EXPERIMENTAL].
- Reads the virtual controller with XInput at a fixed poll rate; computes state transitions for frets, strum, whammy, tilt, Start, Select.
- Tests: press each fret, strum each direction, sweep whammy, tilt the guitar, hold notes, timed strum rhythm.
- Measures report intervals and jitter, not total latency. The wording in the UI says "input timing check" [PROPOSED].
- Stops the child process when done. Never installs drivers. If ViGEmBus or vJoy is missing, it explains the manual install and links to the official pages [PROPOSED].
- Fallback (always available): a guide to Clone Hero v1.1's built-in input viewer [CONFIRMED feature].

### 4.4 SourceRegistry and SongSearchService

`SourceRegistry` holds the list of chart sources:

| Source | Kind | Enabled by default | Notes |
| --- | --- | --- | --- |
| Chorus Encore | `IChartSource` (API) | Yes | API v1 at `api.enchor.us`, `source: "api"`. |
| Official Clone Hero | Link-out to launcher | Yes | No automated download. |
| RhythmVerse | Link-out search | Yes | Opens `rhythmverse.co` search in browser. |
| Library (local) | Local index | Yes | Always available offline. |
| Community sets (later) | Curated links | No | Fullcombo, Custom Songs Central, etc. |

`IChartSource` contract [PROPOSED]:
- `SearchAsync(ChartQuery query, CancellationToken ct)` → page of `ChartSummary`.
- `GetDownloadPlanAsync(ChartSummary chart)` → one or more `DownloadItem` with URL, expected size if known, SHA-256 if known, kind (`.sng` or archive).
- Locally defined fields only: title, artist, album, genre, year, charter, length, instruments, difficulties, intensities, NPS, flags, issues, album art URL, source, sourceId, chartHash, md5.

Chorus Encore client [PROPOSED]:
- One shared `RateLimiter`: token bucket of 1 request per second (well under 50 per 30 s), maximum 1 search in flight.
- On 429: wait per `Retry-After` (or default 30 s).
- On 503: wait `Retry-After` or `X-Search-Backoff-Ms`, increase wait after each retry.
- On 504: do not retry the same query; tell the user to narrow the search.
- On 400: log the message list and show a friendly error.
- Timeouts with `HttpClient`; TLS only.
- Caching: search results cached for a short time (for example 5 minutes) and chart metadata persisted in SQLite for offline display.
- Decade filter: built locally from the `year` field (for example 1990–1999) if the API year filter is a single value [ASSUMPTION Q8].

Filter mapping [PROPOSED]:

| UI filter | Chorus Encore request |
| --- | --- |
| Free text | `search` (general) or advanced text fields |
| Instrument | `instrument` |
| Difficulty | `difficulty` |
| Intensity range | `minIntensity`, `maxIntensity` |
| Length range | `minLength`, `maxLength` |
| Genre / year / artist / album / charter | advanced `{ value, exact, exclude }` |
| Hide charts with issues | `hasIssues: false` |
| Lyrics / video / solos / tap notes | `hasLyrics`, `hasVideoBackground`, `hasSoloSections`, `hasTapNotes` |
| Sort | `sort { type, direction }` |

### 4.5 DownloadManager and InstallService

Download pipeline [PROPOSED]:

```text
Queued -> Downloading -> Verifying -> Extracting (only archives) -> Installing -> Installed
                              |                |                         |
                           Failed           Failed                    Failed -> Retry / Cancel / Open source page
```

Rules:
- Temporary files go to `%LOCALAPPDATA%\Backstage\downloads\<jobId>\`.
- HTTPS only. Redirects allowed only to HTTPS hosts (Chorus Encore files redirect within its CDN) [ASSUMPTION: redirect chain stays HTTPS].
- Compute SHA-256 while streaming to disk. If the source publishes a hash, compare it. Chorus Encore API does not publish a SHA-256 for `.sng` files in the fields read in Phase 0 [CONFIRMED: not in docs]. Backstage therefore records the first-seen SHA-256 as a local fingerprint and shows "Hash recorded" instead of "Hash verified by source" [PROPOSED].
  - Exception: when the user downloads the same chart again, the new hash must match the recorded hash, otherwise Backstage warns [PROPOSED].
- `.sng` install: validate the file header and size, then move atomically into the library folder with a safe file name (sanitised title, no path separators). One file, no extraction [PROPOSED].
- Archive install (later): extraction rules in SECURITY.md §3. After extraction, verify the folder has a chart file, audio and `song.ini`; then move into the library.
- Folder naming: `Artist - Title [Charter]` with collisions adding `(2)`. The user can choose a template later [PROPOSED].
- Partial or failed installs are cleaned up. The library is never left half-written: write to a hidden `.backstage-tmp` folder inside the target, then rename into place [PROPOSED].
- Concurrency: 1 chart at a time by default (polite to the host), up to 3 user-configurable [PROPOSED].
- "Smaller install" option: when `hasVideoBackground` is true, offer the `_novideo.sng` URL [CONFIRMED URL exists].
- After installs: update the local index and set a "library changed since last scan" flag to show the rescan reminder [PROPOSED].

### 4.6 LibraryIndexer and HealthChecker

Local index [PROPOSED]:
- Walk each song path folder. A song is `{ folder or .sng file }`.
- For folders: read `song.ini` as text (UTF-8 with fallback), collect file names, sizes and modification times. For `.sng`: read metadata only (see below).
- Store in SQLite tables: `songs`, `song_parts` (difficulty/instrument), `song_files`, `sources`, `playlists`, `playlist_items`, `favorites`, `downloads`, `play_history`, `settings_backups`, `schema_version`.
- Incremental updates: skip folders whose newest modification time and size match the index. Full rescan available.
- Watch the library folder for changes while running (debounced) so songs added by Bridge or Chart Manager appear automatically [PROPOSED].
- `.sng` metadata reading: the `.sng` format stores `song.ini` keys as metadata inside the file [CONFIRMED, chart-spec]. A small reader is needed; `parse-sng` (MIT, npm) is the reference implementation [CONFIRMED licence]. This is one place where the stack choice matters (C# vs Node).

Health checks [PROPOSED]:
- Missing chart file (`notes.chart`/`notes.mid`), missing audio, missing `song.ini`.
- Unreadable `song.ini` (no `[song]` section, no `name`).
- Folder with more than one chart file or more than one song.
- Empty folder inside `Songs`.
- Metadata conflicts (folder name vs `song.ini` title) — informational only.
- Duplicate candidates: same `md5`/`chartHash` (when known from the source), or same normalised artist + title; show both and let the user choose.
- Deep note validation (Phase 2+): optional; use `scan-chart` rules for charts that give problems in-game, or Chorus Encore `notesData.hasIssues` for remote charts.

Repair helpers [PROPOSED]: preview first, backup affected files to `%LOCALAPPDATA%\Backstage\backups\repairs\<timestamp>\`, then act. Never touch Clone Hero program files.

### 4.7 SettingsStore

- Reads Clone Hero `settings.ini` as INI text without rewriting unrelated keys.
- Writes only when Clone Hero is closed (process check) and only after copying the file to `backups\settings\<timestamp>-settings.ini`.
- Initial writes limited to `[offsets] audio` and `video` (calibration helper) [PROPOSED].
- Keeps Backstage's own settings in `%LOCALAPPDATA%\Backstage\config.json`.

### 4.8 LaunchService

- Starts `clonehero.exe` with `UseShellExecute = false` and the working directory set to the game folder [PROPOSED].
- Refuses to launch if the exe is missing; offers Re-detect.
- Records launch time and game version for the session summary.
- Optional tray actions: Launch Clone Hero, Open Songs folder, Open Backstage.

### 4.9 StatsService and RecommendationService (Phase 4, experimental)

- Data sources, in order of preference [PROPOSED]:
  1. `scorestats.json` (if confirmed) — read new files, store normalised plays in SQLite `play_history`.
  2. Import from a community `scoredata.bin` exporter (optional, user-initiated, GPL-3.0 tool is separate).
  3. Manual session entry — not planned.
- Metrics: plays, time played, accuracy, FC/PFC counts if present, score changes, per instrument/difficulty, most played, best, needs practice.
- Recommendations are rule-based and explainable ("You scored 92% on this chart 3 times — try 95% speed in practice mode"). No cloud, no ML [PROPOSED].
- Multiple player profiles: local profiles in SQLite; a profile switch on the Home screen and in Stats [PROPOSED].

### 4.10 UpdateService (Backstage itself)

- Velopack `UpdateManager` with `GithubSource` pointing at this repository's GitHub Releases [CONFIRMED supported].
- Channels: `stable` (default) and `beta` (optional opt-in).
- Checks at most once per day, or on demand from Settings > Updates / the title-bar Updates button.
- Downloads in the background; installs on restart or on user click ("Restart to update").
- Delta packages for small downloads; full package fallback [CONFIRMED, Velopack].
- Verifies the downloaded package with its hash/signature as provided by Velopack's release metadata [ASSUMPTION: Velopack verifies package integrity; verify in Phase 1].
- Every update and rollback attempt is recorded in the update journal (`UpdateRecovery.Begin` before the download, `MarkApplying` before the restart, best-effort so journaling never blocks an update) and `Program.Main` runs `UpdateRecovery.CompleteStartup` on each launch; the Update Centre reports completed, interrupted, pending, failed or rolled-back outcomes from it [EXPERIMENTAL; CI pending].
- Release notes shown from the GitHub release body [PROPOSED].
- Never updates Clone Hero by overwriting files; Clone Hero updates are a separate guided flow (§4.1).
- Windows installation candidate: `.github/workflows/windows-candidate.yml` runs the full qualification gates (build, core tests, platform tests, dependency audit) on the exact commit, then packs v0.1.0 and the candidate release with Velopack (`--packId ProjectBackstage`, channel `win`), clean-installs v0.1.0 silently on the runner, upgrades in place to the candidate, downgrades back, verifies the per-user layout and uninstall entry and that `%LOCALAPPDATA%\Backstage` user data survives every step, and uploads both installers with a `SHA256SUMS.txt` manifest as a workflow artifact. It never publishes a GitHub Release or a feed update; a production release stays gated on completed qualification. CI passed at `7ef18a6` and later [CONFIRMED; GitHub Actions].
- Coordinated two-app bootstrapper: `installer/BackstageStudio.iss` is one Inno Setup installer that runs after its files are in place. It bundles the Velopack Backstage setup under `payload\BackstageSetup.exe` and installs it per-user without elevation, then offers **Pocket Remix Studio** as an unchecked task. Pocket Remix is never bundled: `installer/tools/Install-BackstageStudio.ps1` downloads the official installer from Pocket Remix's own GitHub release, accepts only HTTPS on an official GitHub release host, and checks the installer's SHA-256 against `installer/pocket-remix-manifest.json` (a pinned hash or the release's `SHA256SUMS.txt`); with no verifiable hash it refuses the optional component. Pocket Remix keeps its own licence and uninstaller. Logs go to Inno's `/LOG` and `%LOCALAPPDATA%\Backstage\logs\installer.log`; a failed optional step uninstalls Backstage again so nothing is half-installed, and the bootstrapper uninstaller runs Backstage's uninstaller while `%LOCALAPPDATA%\Backstage` is preserved. The manifest is validated in code and CI (`PocketRemixPackage*`, `Backstage.Cli package-manifest`), and CI installs, inspects and uninstalls the bootstrapper on the runner [EXPERIMENTAL; CI pending].
- Packaging boundary: the bootstrapper's own uninstaller removes only the bootstrapper files and the shortcut it created; Backstage and Pocket Remix each keep their own uninstaller. No Clone Hero, song, chart or audio file is bundled, and `%LOCALAPPDATA%\Backstage` user data is never deleted by an upgrade, rollback or uninstall.

### 4.11 Ghost Performer integration (selected)

See `GHOST_PERFORMER.md`. The selected option is independent applications that talk through a documented loopback-only local API. The reusable engine lives in `src/Backstage.Core/GhostPerformer/` and is GPL-3.0-or-later. No Pocket Remix source is copied into Backstage; Pocket Remix keeps its own protocol client under its own licence. The API carries session state, timing estimates, map metadata and control intents, never raw audio or raw MIDI streams. [PROPOSED; core types and synthetic tests are EXPERIMENTAL]

- Playback position comes from audio correlation or onset anchors, then chart timing, manual tap and a clearly labelled metadata-only fallback. Clone Hero's `currentsong.txt` remains metadata only [CONFIRMED]. No game memory reads, injection, OCR or executable patching.
- MIDI supports several connected inputs, editable JSON profiles with import/export, banks selected by program change, macros, momentary modifiers, MIDI Learn, virtual devices and reconnect profile restoration. Live performance controls and Clone Hero controls stay in separate domains. [EXPERIMENTAL]
- Audio routing allows one playback owner per output and flags duplicate playback, loopback feedback and summed-peak clipping. Original stems and preloaded song data come first; Demucs stays optional. [EXPERIMENTAL]
- The loopback API host (`GhostApiHost`, `GhostApiClient`), per-run token file, event stream, CLI `ghost-host` and the Backstage Ghost Performer screen are built in the code draft [EXPERIMENTAL]. When the host starts it publishes a discovery record (`GhostSessionStore.Write` → `%LOCALAPPDATA%\Backstage\ghost\session.json`, protocol `ghost/v1`, base URL, host name, token-file path, `StartedAtUnixMs`; loopback base URL enforced, atomic write) and removes it on stop. Pocket Remix Studio's desktop shell (from version with `desktop:ghost-session`) reads that record and its token file itself, so no address or token is copied manually and no token reaches a command line [EXPERIMENTAL; owner reports a verified local connection on the target PC, this workspace has not re-run it]. `GhostSessionValidator` (Core) re-reads the published record, checks loopback only and the token file, and calls `GET /ghost/v1/state` with the per-run token; token values are never shown. The host exposes `AuthenticatedRequestCount` and `EventSubscriberCount` as local connection signals for the one-click session (no request data or token is logged) and sends an SSE keep-alive every 2 s. Read-only Windows WASAPI loopback and Linux `pactl`/`parec` capture adapters are built [EXPERIMENTAL; simulated run passed, live capture unverified]. Physical latency behaviour remains unverified.

### 4.11a Pocket Remix Studio section (coordinated launch)

A dedicated section finds the Pocket Remix Studio desktop app through `PocketRemixLocator` (Core): a saved `config.json` `PocketRemixExecutable` path that exists always wins, so the selected build stays selected after restarting. A saved legacy `PocketRemixStudio-Backstage-1` path is migrated to a known non-legacy candidate (the owner-verified `C:\workspace\PocketRemixStudio-Responsive\PocketRemixStudio.exe` on that PC) when one exists; the migration is saved and shown. A missing saved path falls back only with a visible note; known defaults never include the legacy folder [EXPERIMENTAL; resolver unit-tested, real config migration to confirm on the target PC]. The section explains the discovery flow and offers one Launch action: it starts the loopback API if needed, republishes the session record, saves the resolved path and starts the exe once (already-running check; no duplicate instance). Backstage never launches a token on a command line and never installs Pocket Remix from here. The same launch path is reused by the one-click Performance Session.

### 4.13 Performance Session

One saved preset stands for the whole workstation setup: session name, controller model and connection path, controller and MIDI profile ids, Windows MIDI device identity (`winmm` device key), auto-reconnect preference, audio input and output ids, routing policy (`single-owner`), duplicate-playback protection, user latency offset (a user value, never a measured one), Ghost Performer auto-start, Pocket Remix launch target and integration preference, Clone Hero target path, free notes and a last-known-device list that is always stale history [EXPERIMENTAL]. `PerformanceSessionCodec` (JSON with enum converter, legacy-JSON migration with defaults) and `PerformanceSessionStore` (`%LOCALAPPDATA%\Backstage\sessions\presets.json`; atomic write, corrupt-file backup) are in `Backstage.Core/UnifiedSession.cs` with tests in `UnifiedSessionTests`. The section shows a live readiness list: loopback API, published session record, adapter, winmm MIDI inputs, Clone Hero install, Pocket Remix install and a controller-input row that states the owner reports the Jaguar and LX25+ work while Backstage live input tests are not yet recorded on the PC.

**One-click startup and shutdown (2026-12-21):** `PerformanceSessionOrchestrator` (Core, behind `IPerformanceSessionOperations`) drives Start and Stop; the app adapter (`MainViewModel.PerformanceSession.cs`) calls the existing Ghost Performer, Pocket Remix, `GameLauncher` and capture code instead of duplicating it. Start: re-check stored paths, adapter and MIDI inputs (read-only) → ensure the loopback API → republish and validate the session record → launch Pocket Remix Studio once and wait up to 8 s for a local connection signal (`EventSubscriberCount > 0` or a new authenticated request) → launch Clone Hero once → optional read-only capture. Missing Clone Hero, Ghost API failure or record validation failure stop startup; missing adapter/MIDI, missing Pocket Remix or a Pocket Remix/audio-capture failure are warnings. Stop: `SessionProcesses.CloseGracefullyAsync` asks only processes this session started (PID, start time and exe path verified) to close via `CloseMainWindow` and waits up to 8 s; it never calls `Kill`. It then stops session-owned capture and host. Preferences (`PerformanceSession` in `config.json`) and the last successful start time save automatically; optional window placement (`user32` `SetWindowPos`/`ShowWindow`, second monitor or maximize) only moves the launched app's own window. [EXPERIMENTAL; Core orchestrator covered by fake-operation tests; Windows platform and UI tests passed in CI on `ca48ae2`; real app launches, placement, close prompts and physical behaviour await the target PC.]

### 4.12 Controller Center (unified)

The Controller Setup section becomes the **Controller Center**. It brings the Jaguar–Clone Hero setup guide and the controller lab into one screen [PROPOSED; core rules and probes are EXPERIMENTAL until CI and physical checks pass].

| Part | Where | Behaviour |
| --- | --- | --- |
| Rules and advice | `Backstage.Core/ControllerCenter.cs` (`ControllerCenterRules`, `ControllerProbeFactory`) | Deterministic health checks, pairing wizard, native-versus-legacy path, mapping recommendations, firmware advice and repair plan. No hardware is touched. |
| Windows probe | `Backstage.Platform/WindowsControllerProbe.cs` | Read-only WMI/registry probe: both official adapter IDs (`02E6` original model 1713, `02FE` slim model 1790), driver problem code/version, `mt7612US` and `xboxgip` service state, `XboxGipSvc` (Xbox Accessory Management Service) state and StartMode, paired "Xbox compatible game controller", RB4InstrumentMapper/ViGEmBus install entries, MIDI devices. No admin rights, no writes. |
| Live XInput test | `Backstage.Platform/XInputProbe.cs`, `XInputDecoder` in Core | Polls XInput slots 0–3 (every 50 ms while the test is on) and decodes the virtual Xbox 360 controller that RB4InstrumentMapper creates in ViGEmBus guitar mode: frets, both strums (D-pad), whammy (right stick X), tilt (right stick Y positive half), pickup switch (left trigger 1–5), lower-fret flag (L3), Start/Back. Clone Hero v1.1 native input is not exposed to XInput; physical input stays unverified. |
| Simulated live test | `VirtualHardwareLab`, `ControllerSession` | Software-only tests of frets, strum, whammy, tilt, Star Power, pickup switch, duplicate-input fault, disconnect/reconnect and saved-profile restore. Always labelled simulated. |
| Saved profiles | `ControllerProfileStore` | JSON profiles in `%LOCALAPPDATA%\Backstage\controllers\profiles.json`; atomic write, corrupt-file backup, restore by controller kind on (simulated) reconnect. |
| MIDI Learn and MIDI profiles | `MidiPerformanceEngine`, `MidiLearnSession`, `MidiProfileTemplates`, `MidiProfileCodec` | Assumed five-fret/six-fret templates, simulated Nektar Impact LX25+ device, MIDI Learn capture of a Note On/CC, editable JSON import/export and save to `%LOCALAPPDATA%\Backstage\controllers\midi-profile.json`. Physical MIDI input is unverified. |
| Duplicate inputs and latency | `DuplicateInputDetector`, `ControllerLatencyProbe` | Flags repeated presses without release, chatter within 60 ms, releases without a press and repeated axis samples. Latency values are software timing estimates, never end-to-end latency. |
| Repair actions | `ControllerRepairRunner` in Platform | Opens Device Manager, Windows Update, Bluetooth settings or `joy.cpl`; opens official ViGEmBus/RB4InstrumentMapper installer downloads, official firmware instructions/download, Clone Hero; or restarts the PC. The UI confirms before installing, downloading firmware, opening Windows Update or restarting, and mentions UAC when admin rights apply. No registry writes. |

Rules:
- Prefer the native Clone Hero v1.1+ path; show RB4InstrumentMapper with ViGEmBus only for Clone Hero older than 1.1 or when the user chooses the legacy path. Running the mapper beside Clone Hero v1.1 is untested [ASSUMPTION].
- The Jaguar firmware version cannot be read from Windows with documented tools; the pairing and input test is the check. Backstage only opens the official instructions/download after confirmation and never runs `HmxGuitarFlashTool.exe`.
- Every health result keeps "physical verification: unverified" separate from simulated results.
- A "Live MIDI input (real device)" card runs the winmm live test against a chosen Windows MIDI port; every result keeps the simulated lab, the real-device path and physical verification separate. Repair-plan Run buttons announce the repair title to screen readers, and status columns wrap instead of clipping at higher display scaling [EXPERIMENTAL].
- MIDI advice carries the verified Clone Hero facts: e-kits are mapped by the game's own MIDI mapper (Quick Setup; per-note velocity thresholds; no second Backstage mapping path, which would create duplicate inputs); keyboard play and auto-strum are the game's own features (default keys, Gamepad Mode, All Taps) that Backstage recommends without sending keystrokes or strums itself [CONFIRMED, Clone Hero Wiki].

---

## 5. Storage layout

```text
%LOCALAPPDATA%\Backstage\
  config.json                 user settings (paths, channels, UI preferences)
  library.db                  SQLite index, playlists, favourites, play history
  controllers\
    profiles.json             saved controller profiles (kind, path, auto-reconnect)
    midi-profile.json         saved MIDI Learn profile (assumed templates and edits)
  sessions\
    presets.json              saved Performance Session presets (whole-workstation setups)
  ghost\
    token                     per-run loopback API token (user-only; removed on stop)
    session.json              published discovery record (base URL, host, token-file path)
  logs\                       rolling local logs (no telemetry, auto-pruned)
  cache\
    search\                   cached source results (expiring)
    images\                   album art thumbnails
  downloads\                  temporary download jobs (cleaned after install)
  backups\
    settings\                 dated copies of Clone Hero settings.ini
    library\                  library backup zips and manifests
    repairs\                  per-repair backups
  exports\                    diagnostic bundles, lists for the user
```

Clone Hero folders (never modified except as agreed):
- Songs go to `Documents\Clone Hero\Songs\...` or a separate Backstage songs folder that the user adds to Clone Hero's song paths.
- `settings.ini`: read; written only with backup and closed game.
- Scores and cache in `AppData\LocalLow\srylain Inc_\Clone Hero`: read copies only.

---

## 6. Key data flows

### 6.1 First run

1. Start app → `GameLocator.Detect()`.
2. Read Clone Hero `settings.ini`, song paths, version.
3. `DeviceWatcher.StartLite()` for adapter presence.
4. Show Home checklist with the first incomplete step.
5. If Clone Hero not found → offer official zip or launcher.

### 6.2 Search and install one song

```text
User types query
  -> SongSearchService (Chorus Encore client, rate-limited)
  -> ChartSummary list -> UI cards
User clicks Install (optionally "no video")
  -> InstallService builds DownloadItem (URL, target name)
  -> DownloadManager streams to downloads\<jobId>\file.sng, hashing SHA-256
  -> Validate .sng; move into library folder atomically
  -> LibraryIndexer adds entry
  -> UI: Installed + "Launch Clone Hero and scan songs"
```

### 6.3 Calibration write (later)

```text
User sets audio offset X ms
  -> LaunchService.IsRunning? if yes: block with message
  -> SettingsStore.BackupSettingsIni()
  -> SettingsStore.UpdateKey("[offsets]", "audio", X)
  -> Verify by re-reading file
  -> UI: "Saved. Start Clone Hero."
```

### 6.4 Backstage update

```text
UpdateService.CheckAsync() every 24h or on demand
  -> GitHub Releases (stable/beta) via Velopack
  -> If newer: notify in UI
  -> Download -> ApplyUpdatesAndRestart on user action
```

---

## 7. External interfaces

| Interface | Use | Auth | Limits / notes |
| --- | --- | --- | --- |
| `https://api.enchor.us/v1/search`, `/search/advanced` | Chart search | None | 50 req / 30 s per IP; 2 searches at a time; handle 429/503/504 [CONFIRMED]. |
| `https://files.enchor.us/<md5>.sng`, `_novideo.sng`, `<albumArtMd5>.jpg` | Chart file, no-video chart, album art | None | Public URLs from API fields [CONFIRMED]. |
| `https://www.enchor.us/chart/<md5>` | Chart page and preview (open in browser) | None | [CONFIRMED]. |
| `https://rhythmverse.co/...` | Open search in browser | None | No documented API [CONFIRMED]. |
| `https://api.github.com/repos/<owner>/<repository>/releases` | Backstage updates and release notes | None (public) | Unauthenticated rate limit 60/hour per IP; cache [CONFIRMED standard GitHub limit]. |
| `https://github.com/clonehero-game/releases/releases/...` | Clone Hero official zip | None | About 906 MB; verify published SHA-1. |
| `https://clonehero.net/...` | Links to EULA, releases, launcher | None | Open in browser. |
| Windows PnP / SetupAPI | Adapter and device status | None for reads | No admin for status reads [ASSUMPTION Q]. |
| XInput | Read virtual controller for diagnostics | None | Works only with a mapped virtual pad [EXPERIMENTAL]. |
| `127.0.0.1` loopback local API | Ghost Performer state, server-sent events and control intents between Backstage, the CLI and other local apps | Per-run token file (`%LOCALAPPDATA%\Backstage\ghost\token`) | Loopback only (`GhostApiHost` binds `127.0.0.1`); not an external network call; implemented in the code draft, CI pending [EXPERIMENTAL]. |

No other external network calls. No analytics, crash upload, ads or account services [PROPOSED].

---

## 8. Configuration and logging

- Backstage config: JSON, versioned, with migration on upgrade [PROPOSED].
- Logs: local files, rolling (for example 5 files × 2 MB), levels Info/Warn/Error, secrets never logged. Search text is not logged by Backstage [PROPOSED].
- Diagnostic bundle: versions, OS build, device friendly names with instance IDs masked, last 200 log lines, library counts. User reviews before saving. Nothing is sent automatically [PROPOSED].

---

## 9. Testing strategy (from Phase 1)

- Unit tests for: INI parsing and safe key update, filter mapping, rate limiter and error mapping, archive path safety, `.sng` validation, folder naming and collisions, health rules, duplicate normalisation.
- Contract tests against Chorus Encore with recorded sample responses (small, polite, run manually) [PROPOSED].
- Manual hardware checks on the user's PC for adapter, sync, Clone Hero v1.1 mapping and diagnostics.
- Automated UI section tests (`tests/Backstage.App.UiTests`, Windows-only, run in the CI Windows job): the real `MainWindow` is created on an STA thread at 1920×1080 and 2560×1440, every section template is switched in and measured (non-zero rendered size, section title present, buttons present), and every Button, ComboBox and TextBox must carry visible text or an automation name. Windows display scaling (100 %/125 %/150 %) and Narrator behaviour still need a physical check [EXPERIMENTAL].

---

## 10. Decisions to confirm at Phase 1 start

| # | Decision | Default proposal |
| --- | --- | --- |
| D1 | Stack: .NET 8 + WPF vs Tauri vs Electron | .NET 8 + WPF |
| D2 | UI theming library (native WPF styles vs a MIT component library) | Decide during prototype |
| D3 | Deep chart parser: own C# parser vs Node sidecar `scan-chart` vs defer | Defer; use API `notesData` first |
| D4 | Diagnostics input source: RB4InstrumentMapper CLI vs Core library vs guide-only | Prototype CLI first (option B) |
| D5 | Clone Hero install: official launcher vs managed portable zip vs both | Both, launcher shown first |
| D6 | Library location: Clone Hero default `Documents\Clone Hero\Songs` vs Backstage folder | Default to Clone Hero's Songs folder; offer custom |
| D7 | `.sng` metadata reader approach | Own small reader or `parse-sng` rules |
