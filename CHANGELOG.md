# Changelog

All notable changes to this repository are listed here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).
Versioning follows [Semantic Versioning](https://semver.org/); the experimental app draft currently reports 0.1.0.

## [Unreleased]

### Changed (update recovery, 2026-12-20)
- The real update flow now records the recovery journal: `VelopackUpdateService.DownloadAndRestartAsync` and `RollbackAsync` call `UpdateRecovery.Begin` before downloading (best-effort; a journaling failure never blocks the update), `MarkApplying` just before `ApplyUpdatesAndRestart`, and `Program.Main` calls `UpdateRecovery.CompleteStartup(BackstagePaths.DataRoot, version)` on every startup. The Update Centre shows the startup outcome (completed, interrupted, pending, failed, rolled back) instead of silently ignoring it. The real Velopack install/restart path itself is exercised by the installation-candidate workflow, not by a unit test.
- The Windows installation candidate workflow now exercises the whole install lifecycle on the CI runner with the verified Velopack CLI flags (`--packId ProjectBackstage` matching `VelopackUpdateService.AppId` — the previous `-u Backstage` was wrong and would have broken install detection; `--packVersion`, `--packDir`, `--mainExe`, `--packTitle`, `--channel`): packs v0.1.0 and the candidate v0.1.1 from the same commit, seeds `%LOCALAPPDATA%\Backstage` user data, clean-installs v0.1.0 silently, verifies the per-user layout (`current\Backstage.App.exe`, `Update.exe`, `sq.version`, per-user uninstall registry entry, no elevation needed), upgrades in place to v0.1.1, downgrades back to v0.1.0, and verifies the seeded config and library markers survive each step. It produces `SHA256SUMS.txt` for exactly the assets it built and uploads both installers as the artifact. Real installs on the runner are not the same as a physical Windows 11 machine; `PHYSICAL_QUALIFICATION.md` rows 14–16 stay pending.
- CI now reports failing test names as job annotations on failure (previously a failing core test run left only an exit code).
- Fixed the Platform compile error that broke the Windows job (`parsed.Value` on a non-nullable record in `WindowsMidiProbe`), and fixed two wrong `UnifiedSessionTests` assertions (a duplicate preset saved with a reused id, and an adapter-state branch mismatch).
- Verification: not built or test-run in this workspace; CI on these changes is pending [UNVERIFIED].

### Added (Performance Session, Pocket Remix launch and live MIDI, 2026-12-19)
- Added the **Performance Session** section: one saved preset per workstation setup (controller model and connection path, controller and MIDI profile ids, Windows MIDI device key, auto-reconnect, audio input/output ids, `single-owner` routing policy, duplicate-playback protection, user latency offset, Ghost Performer auto-start, Pocket Remix launch target and integration preference, Clone Hero target path, notes, last-known-device history) plus a live readiness list (loopback API, published session record, adapter, winmm MIDI inputs, Clone Hero install, Pocket Remix install, permanent UNVERIFIED controller-input row). `Backstage.Core/UnifiedSession.cs` now holds `PerformanceSessionPreset`, `PerformanceSessionCodec` (legacy-JSON migration with defaults) and `PerformanceSessionStore` (atomic write, corrupt-file backup) with tests in `UnifiedSessionTests.cs`.
- Added a live readiness checklist to the Performance Session section and a **Pocket Remix Studio** section: default/saved desktop-app detection, one Launch action that starts the loopback API, republishes the session record and starts the exe (never a token on a command line), export/import/duplicate/delete for session presets and a Browse flow that saves the Pocket Remix path into `config.json`. Nothing launches or changes anything until the user clicks; Pocket Remix's absence is explained instead of a broken button.
- Ghost Performer session discovery: `GhostSessionStore` publishes `%LOCALAPPDATA%\Backstage\ghost\session.json` (protocol `ghost/v1`, loopback-only base URL, host, token-file path, atomic write, user-only mode on Unix) when the host starts and deletes it on stop; the Ghost Performer screen shows the published record. Pocket Remix Studio (separate UNLICENSED repo) reads that record through its new `desktop:ghost-session` IPC and `discoverGhostSession`/`connectGhostClient` clients; no source crosses the licence boundary. This link is [EXPERIMENTAL]: it is untested against the real desktop app until Pocket Remix is installed on the target machine.
- Real Windows MIDI (read-only discovery stays; the new live path): `WindowsMidiProbe.ListInputs`/`QueryMidiPorts` (winmm) and `MidiInputMonitor`/`MidiInputPort` route real Note On/Off, CC, pitch bend and program change messages through `MidiPerformanceEngine` and the Ghost session, publish them for MIDI Learn, run duplicate-input detection on live events and release held notes on stop or disconnect. The Controller Center's live MIDI test now uses the real port selected in the UI. Physical Nektar Impact LX25+ input and latency remain unverified.
- Adapter health fixes: a leftover driver record when the adapter is unplugged is no longer reported healthy (problem code −1 → INFO, new test); the Windows-reported `ConfigManagerErrorCode` is surfaced directly; the `xboxgip` service restart advice no longer fires while the adapter itself is OK; pairing text follows the official set-up order (guitar on first, then adapter button, then guitar button) and mentions the Xbox Accessories app reset for an adapter that never becomes ready.
- Added the Windows installation candidate workflow (`.github/workflows/windows-candidate.yml`): qualification gates (build, core tests, Windows platform tests, dependency audit) on the exact commit, then a self-contained Velopack-packed Windows installer uploaded as a workflow artifact with a `SHA256SUMS.txt` manifest. It does not publish a Release or a feed update. The workflow has not run yet [EXPERIMENTAL].
- Verification: none of the 2026-12-19 additions in this block were built or test-run in this workspace yet; CI on them is pending [UNVERIFIED]. Physical Jaguar, adapter, RB4InstrumentMapper, LX25+ and Pocket Remix Studio behaviour stay unverified.

### Added (Controller Center, 2026-12-19)
- Replaced the Controller Setup section with a unified **Controller Center**: model picker, one-click Diagnose and Repair, health checks, pairing wizard, native-versus-legacy connection advice, mapping recommendations, firmware guidance, live test, saved profiles and MIDI Learn.
- Added `Backstage.Core/ControllerCenter.cs` (`ControllerCenterRules`, `ControllerProbeFactory`, `ControllerProfileStore`, `ControllerSession`, `DuplicateInputDetector`, `ControllerLatencyProbe`, `XInputDecoder`): read-only health checks for adapter, driver, `mt7612US`/`xboxgip` services, paired controller, Clone Hero version gate, RB4InstrumentMapper/ViGEmBus and MIDI devices; Jaguar pairing wizard and firmware guidance; the Clone Hero v1.1+ native path is preferred over RB4InstrumentMapper with ViGEmBus; repair actions mark whether they need confirmation and admin rights; duplicate-input and software-latency estimates; saved profiles restore by controller kind on simulated reconnect; XInput decoding matches RB4InstrumentMapper's ViGEmBus guitar output (frets A/B/Y/X/LB, D-pad strums, right stick X whammy, right stick Y positive-half tilt, left-trigger pickup switch, L3 lower-fret flag).
- Added read-only Windows probes: `WindowsDeviceProbe` now checks both official adapter hardware IDs (`VID_045E&PID_02E6` original model 1713 and `VID_045E&PID_02FE` slim model 1790); `WindowsControllerProbe` reads driver problem code/version, services, paired "Xbox compatible game controller", legacy tool install entries and MIDI devices through WMI/registry; `XInputProbe` polls XInput slots 0–3 (the mapper's virtual Xbox 360 controller); `ControllerRepairRunner` opens Device Manager, Windows Update, Bluetooth settings, `joy.cpl`, the official installer/firmware links or restarts the PC only after the UI confirms. No registry writes and no silent installs.
- Extended `VirtualHardwareLab` with the Jaguar pickup switch (`SetPickupSwitch`) and a duplicate-input fault (`SetDuplicateInputFault`); added simulated MIDI Learn, five-fret/six-fret templates, JSON import/export and saving to `%LOCALAPPDATA%\Backstage\controllers\midi-profile.json`. Added `Backstage.Cli controller-center [--model X] [--json]`.
- Added `ControllerCenterTests` (core rules, wizard, firmware, mapping, repair confirmations, duplicate detection, latency, profiles/reconnect, XInput decoding) and read-only platform probe smoke tests.
- Verification: these changes were not built or test-run in this workspace; CI has not run on them yet. Physical Jaguar, Xbox Wireless Adapter, RB4InstrumentMapper and Nektar Impact LX25+ behavior and the live XInput path remain unverified.
- Xbox Accessory Management Service (`XboxGipSvc`) read-only check: `WindowsControllerProbe` reads the service state and StartMode through WMI `Win32_Service`; the Controller Center reports a disabled service as a warning with guidance to restore Manual (Trigger Start) or reset the Xbox Accessories app, opens Services on request, and never modifies Windows. Tested with a synthetic snapshot in `ControllerCenterTests`.
- CI run on `7da646b` failed: Platform build error (`AdapterWhereClause` not qualified) and one reversed assertion in `ControllerCenterTests`; fixed in commit `78bd5c8`, which passed the Windows (build, core and platform tests) and Ubuntu core-test CI jobs [CONFIRMED; GitHub Actions].
- Added the Ghost Performer loopback API host (`GhostApiHost.cs`): binds `127.0.0.1` only, random per-run token written to `%LOCALAPPDATA%\Backstage\ghost\token` (user read/write on Unix, removed on stop) and required on every request; `GET /ghost/v1/state`, `GET /ghost/v1/events` (server-sent events), `POST /ghost/v1/clock/anchor`, `POST /ghost/v1/route/claim`, `POST /ghost/v1/midi/intent`; 16 KiB header and 64 KiB body limits; 400/401/404/405 JSON errors. Added `GhostApiClient` (token header, timeouts, SSE reader) and contract tests in `GhostApiHostTests.cs`.
- Added `Backstage.Cli ghost-host [--port N]` and the Backstage **Ghost Performer** screen: start/stop host, manual tap correction, route policy claims, MIDI intents with simulated MIDI device reconnect, event log, state JSON and a button to open Pocket Remix Studio's public PWA. The clock starts metadata-only; no audio capture adapter or Pocket Remix ghost client exists yet.
- CI has not run on the Ghost Performer host/UI changes yet [UNVERIFIED].
- CI run on `46807c1` passed the Windows job (build, core tests and platform tests) and the Ubuntu core-test job [CONFIRMED; GitHub Actions]. This covers the Controller Center, `XboxGipSvc` check, Ghost Performer loopback API host/client/screen and `GhostApiHostTests`.
- Pocket Remix Studio (separate UNLICENSED repository, commit `0de7bcf`) added its own `js/ghost-client.js` client for the documented ghost/v1 protocol and `tests/node/ghost-client.test.mjs`, cached it in `sw.js` and exposed it on `window.pocketRemixStudio`; no Backstage source was copied. It is not wired into the Pocket Remix UI or MIDI engine yet; its CI was still running when this entry was written [pending].

### Added (Ghost Performer architecture and core, 2026-12-19)
- Selected independent apps with a documented loopback-only local API (`GHOST_PERFORMER.md`), so Backstage stays GPL-3.0-or-later and no Pocket Remix `UNLICENSED` source is copied.
- Added `Backstage.Core.GhostPerformer`: `GhostPerformanceClock` (anchors, confidence, drift, user offset and labelled fallbacks), `MidiPerformanceEngine` (multiple devices, JSON profiles, banks, macros, modifiers, MIDI Learn, reconnect and isolated control domains), `AudioSyncProbe` (synthetic correlation and onset detection), `AudioRoutePlanner`, `SongAudioPolicy` and the timer-based `GhostMidiClock`.
- Added synthetic xUnit tests in `GhostPerformerTests.cs`. The CI run at `235a29f` passed on Windows (build, core tests and platform tests) and Linux (core tests) [CONFIRMED; GitHub Actions]; physical hardware, Clone Hero gameplay, the local API host and Windows/Linux audio capture adapters remain unverified.
- Added the in-process `ghost/v1` snapshot contract (`GhostPerformanceSession`, `GhostApiCodec`) and synthetic tests; the loopback HTTP host, event stream and token file are not built yet.
- Added `Backstage.Cli ghost-lab [--json]`, a clearly labelled simulated lab for synthetic correlation, onsets, virtual MIDI and route/clock state.
- Added the software-only controller and adapter lab (`SimulatedHardware.cs`: `VirtualHardwareLab`, `SimulatedController`, `SimulatedControllerMap`, `SimulatedDiagnostics`) with deterministic tests in `SimulatedHardwareTests.cs`. It simulates RB4 Stratocaster, RB4 Jaguar, Riffmaster and generic controllers, adapter/driver/unpaired/intermittent link states, multiple controllers, low battery, stuck frets, unresponsive strum, whammy, tilt, simultaneous presses, assumed Clone Hero mappings and disconnect recovery without virtual drivers. Every result is labelled simulated; physical hardware stays unverified. The CI run at `235a29f` passed on Windows and Linux.
- Added progress and cancellation to `LibraryScanner.Scan`, a background WPF library scan with progress text and the existing Cancel button, and synthetic-library benchmarks (`LibraryBenchmark.cs`: `SyntheticLibrary`, `LibrarySearch`, `LibraryBenchmark`) for 100 to 50,000 songs with tests in `LibraryBenchmarkTests.cs`. No real chart is downloaded; timings are synthetic measurements. The CI run at `e490ec1` passed on Windows and Linux.
- Added the software-only update recovery journal (`UpdateRecovery.cs`: `UpdateJournal`, `UpdateRecovery`, `UpdateRecoveryTests.cs`) that records a pending update or rollback, verifies a downloaded release's SHA-256 when published, detects an interrupted apply on the next startup and keeps Backstage's settings and library in its own data folder across isolated uninstall/reinstall. The Velopack install, abrupt process kill and the real v0.1.0 to v0.1.1 release path are not exercised; they need a published release build. The CI run at `e490ec1` passed on Windows and Linux.
- Unified Controller Setup: replaced the Guitar Setup section with Controller Setup for Jaguar, Stratocaster, Riffmaster, MIDI keyboard (Nektar Impact LX25+), drum kit and other controllers, with per-controller guidance, disconnect/reconnect guidance and a clearly labelled simulated lab line that stays separate from physical checks. The CI run at `870d034` passed on Windows and Linux. Manual WPF checks at 1080p/1440p and Windows display scaling are still pending.
- Added MIDI qualification groundwork (`GhostMidiLab.cs`): simulated device discovery, reconnect and missing-device release (`MidiDeviceDiscovery`), bounded live event diagnostics (`MidiEventLog`), a software latency probe (`MidiLatencyProbe`), and assumed five-fret/six-fret Clone Hero profiles (`MidiProfileTemplates`), with tests in `GhostMidiLabTests.cs`. Physical Nektar Impact LX25+, MIDI driver and Clone Hero latency are not verified. The CI run at `2deb995` passed on Windows and Linux.

### Fixed (baseline repair, 2026-12-19)
- `SafeDownloader` removes only the destination folder it created, so a failed or cancelled download no longer deletes an existing empty folder. Restored the stricter cleanup assertions in `DownloadAndSngTests`.

### Added (Phase 1 checkpoint, 2026-12-19)
- `SESSION_STATE.md`: pause checkpoint with progress, paths, verified findings and resume steps.

### Phase 1 implementation draft [EXPERIMENTAL; not built or test-run]
- Added the WPF first-song flow for Chorus Encore search, safe `.sng` download/validation/install, library scan, cancellation and settings-path overrides.
- Added settings backup/restore logic with a running-game guard, checksum/size checks, an automatic safety backup and UI confirmation; restore targets only `settings.ini`.
- Added core and Windows-platform regression tests and a Windows/Linux CI workflow. The workflow ran on commit `92649a6`: the Windows build, core tests and platform tests passed, and the Ubuntu core tests passed [CONFIRMED; GitHub Actions]. Jaguar, adapter, Nektar MIDI, Clone Hero input mapping and all physical-device checks remain unverified. No release was built or published.

### Hardware and end-to-end verification boundary
- Physical Jaguar/adapter pairing, MIDI behavior, and Clone Hero chart scanning remain unverified. No game or chart assets are included in this repository.

## [0.0.1] — 2026-12-19 — Phase 0: Research and planning

### Added
- `README.md`: project overview, first-song setup path, document index, product rules.
- `RESEARCH.md`: verified findings on hardware, drivers, Clone Hero (v1.1.0.6169), data locations, song format, Chorus Encore API v1, RhythmVerse, other song sources, existing apps, open questions and sources.
- `BRAINSTORMING.md`: existing software comparison, feature brainstorm (including extra ideas), prioritised feature list and UX concept.
- `FEASIBILITY.md`: feasibility ratings, hardware and data-source risks, effort estimate, ordered Phase 1 experiments.
- `ARCHITECTURE.md`: proposed .NET 8 + WPF architecture, components, storage layout, data flows, external interfaces, update design, decisions to confirm.
- `ROADMAP.md`: P0–P3 feature priorities, Phase 0–5 plan with exit criteria, milestone mapping.
- `SECURITY.md`: download and archive safety rules, local data safety, privacy, licensing review, release checklist.
- `AGENTS.md`: rules for AI agents and contributors.
- `LICENSE`: GNU General Public License v3.0.
- `.gitignore`.

### Findings recorded
- Clone Hero v1.1 supports Xbox One Rock Band 4 instruments natively; physical device detection and mapping remain unverified.
- Chorus Encore API v1 is public, keyless and rate-limited (50 requests per 30 s, 2 concurrent searches).
- RhythmVerse has no public API documentation yet; use link-out first.

### Repository
- The existing repository has milestones M0–M4 and issues #1–#26 covering research and planned product features.

### Not done in this phase
- No application code was written (Phase 0 scope).
- No hardware tests were run (the adapter was not active and the guitar was not connected).

### Notes
- Facts, assumptions and experimental ideas are tagged throughout the documents.
- No hardware tests were run (the adapter was not active and the guitar was not connected).
