# GHOST_PERFORMER.md — Ghost Performer Architecture

Status: the architecture is selected **[PROPOSED]**; the first core module, session contract, CLI lab and synthetic tests are verified by CI at `235a29f` [CONFIRMED; GitHub Actions] and remain **[EXPERIMENTAL]** in scope. The loopback HTTP host, token file, event stream, client, Ghost Performer screen and Controller Center are verified by CI at `46807c1` [CONFIRMED] and remain **[EXPERIMENTAL]**. On 2026-12-21 the read-only audio capture adapters (Windows WASAPI loopback, Linux PulseAudio/PipeWire monitor through `pactl`/`parec`), the simulated capture source, the CLI `audio-capture` command, the Ghost Performer capture card and automatic real-device MIDI reconnect were added and compile in the workspace; Core tests pass there (181 passed) and simulated capture ran, but live capture on real Windows/Linux audio servers, real MIDI reconnect, physical hardware, Clone Hero gameplay and target-PC audio latency remain **UNVERIFIED** until tested on those machines.

Tags: **[CONFIRMED]** · **[REPORTED]** · **[ASSUMPTION]** · **[EXPERIMENTAL]** · **[PROPOSED]**.

---

## 1. Evidence used for the choice

| Fact | Status | Source |
| --- | --- | --- |
| Clone Hero's documented `currentsong.txt` export contains metadata placeholders such as `%s`, `%a`, `%b`, `%y`, `%g`, `%p`, `%c` and `%n`; it does not publish playback position. | [CONFIRMED] | Clone Hero Wiki, General Guides. |
| Microsoft WASAPI loopback captures the mix played to a render endpoint in shared mode. It is not a per-process capture. | [CONFIRMED] | Microsoft Learn, loopback recording. |
| `capture-system-or-process-audio` provides Windows process/application capture on build 20348+, PipeWire/PulseAudio capture on Linux, and Python wheels. Its Node/Electron SDK is planned, not shipped. | [REPORTED] | Project README. |
| Backstage is GPL-3.0-or-later, .NET 8 and WPF/Windows-first. | [CONFIRMED] | `LICENSE`, `AGENTS.md`, project files. |
| Pocket Remix Studio is marked `UNLICENSED`. | [CONFIRMED] | `../Pocket Remix Studio/Pocket Remix Studio/package.json`. |
| Pocket Remix listens to one selected MIDI input and its MIDI clock is output-only and timer-based. | [CONFIRMED] | Pocket Remix `js/midi-engine.js`, `server/live_input.py`. |
| Pocket Remix's server routes live input into its mixer; it already captures Windows loopback or Linux monitor sources. | [CONFIRMED] | Pocket Remix `server/live_input.py`, `docs/LIVE_INPUT_RESEARCH.md`. |
| Clone Hero has no documented public real-time playback API. | [CONFIRMED] | Clone Hero Wiki; no real-time endpoint found in the audit. |
| The physical Nektar LX25+, target-PC audio/GPU performance and native iPhone shell behavior are unverified. | [ASSUMPTION] | No physical test result exists yet. |

Rules kept from `AGENTS.md`: no game memory reads, injection, OCR, executable patching, game-file changes, copyrighted audio redistribution, telemetry, paid services or unverified hardware claims.

---

## 2. Options compared

| Option | License boundary | Non-invasive | Cross-platform | Failure isolation | Cost | Verdict |
| --- | --- | --- | --- | --- | --- | --- |
| A. Shared local performance service as the only engine | A shared binary used by an UNLICENSED app needs a clear boundary; linking is risky. | Good. | Needs a new cross-platform host. | One service failure stops everything. | Highest. | Keep as a later option if a Linux host is needed. |
| **B. Independent apps with a documented local API** | **Clean: each app keeps its own source and license. The protocol is a separate document.** | **Good: no game file changes.** | **Backstage stays Windows; Pocket Remix keeps Windows/Linux/iOS paths.** | **Good: either app can restart alone.** | **Medium: protocol versioning and independent clients.** | **Selected.** |
| C. Dedicated Ghost Performer companion component | Clean if it is a separate repository. | Good. | Good. | Good. | Extra install/process and a second update path. | Later step if the local API host must run without Backstage. |
| D. Direct integration into Clone Hero or Pocket Remix | Direct Clone Hero changes conflict with its closed-source EULA; copying Pocket Remix source into GPL code conflicts with `UNLICENSED`. | Poor for Clone Hero. | Poor. | Poor. | High. | Rejected for the first version. |

**Selected architecture [PROPOSED]:** independent applications communicating through a documented loopback-only local API. The reusable Ghost Performer engine lives in `src/Backstage.Core/GhostPerformer/` under GPL-3.0-or-later and is used by Backstage and the CLI. Pocket Remix keeps its own implementation of the protocol; no Pocket Remix source is copied into Backstage and no Backstage source is copied into Pocket Remix.

The local API carries session state, timing estimates, MIDI map metadata and control intents. It does not carry raw audio or raw MIDI streams, so a local socket delay cannot add audio latency. MIDI timing stays in the process that owns the MIDI device. [PROPOSED]

Planned endpoints (the HTTP host is not built yet; no network call is made today) [PROPOSED]:
- `GET /ghost/v1/state` — clock estimate, source, confidence, fallback, active song metadata and audio-route owner.
- `GET /ghost/v1/events` — server-sent JSON events for clock, route and mapping changes.
- `POST /ghost/v1/clock/anchor` — an app sends a verified anchor with source and confidence.
- `POST /ghost/v1/route/claim` — an app claims playback or capture on an output.
- `POST /ghost/v1/midi/intent` — a remote control asks for a performance action; the host decides whether to route it.

`GhostPerformanceSession` and `GhostApiCodec` (in `GhostPerformanceSession.cs`) now provide the in-process `/ghost/v1/state` contract model: a camel-case JSON snapshot with protocol version, song metadata, clock estimate, route decision and device/profile list [EXPERIMENTAL]. The loopback HTTP host, event stream and per-run token file are built in `GhostApiHost.cs` [EXPERIMENTAL; CI pending].

Implemented loopback host [EXPERIMENTAL; CI pending]:
- `GhostApiHost` binds `127.0.0.1` only (default ephemeral port; `--port N` for the CLI). It writes a random 32-byte hex token to `%LOCALAPPDATA%\Backstage\ghost\token` (Unix file mode: user read/write only) and deletes it on stop. Every request must send `Authorization: Bearer <token>` or `X-Ghost-Token`; comparison is constant-time. Limits: 16 KiB headers, 64 KiB body.
- `GET /ghost/v1/state[?output=<id>]` returns the snapshot JSON.
- `GET /ghost/v1/events` is a server-sent event stream. It sends an initial `state` event, then `clock`, `route` and `midi` events as they happen, with a keep-alive comment every 10 s. Events use one-line JSON data.
- `POST /ghost/v1/clock/anchor` requires `positionMs`, `source` (a `SyncSource` name) and `confidence`; `monotonicMs` is optional. Rejected anchors return 400.
- `POST /ghost/v1/route/claim` requires `owner` and `outputDeviceId`; `inputDeviceId`, `isPlaying`, `isCapturing` and `peakLevel` are optional. It returns the route decision.
- `POST /ghost/v1/midi/intent` requires `action` (a `PerformanceAction` name); `deviceId` defaults to `ghost-api`, `pressed` to true, `value` to 1 or 0. The host accepts an intent only when a MIDI device is connected and the named device is connected or is `ghost-api`; otherwise it returns 200 with `accepted: false` and a reason. Accepted intents publish a virtual `MidiActionEvent` (`IsVirtual: true`, source `ghost-api`) [PROPOSED host policy].
- `GhostApiClient` (same file) is the matching loopback client: token header, 10 s per-request timeout for state/anchors/route/intents, and an SSE reader for events.
- `Backstage.Cli ghost-host [--port N]` runs the host with a simulated session (metadata-only clock, virtual Nektar Impact LX25+) and prints the URL and token file path.
- The Backstage **Ghost Performer** screen starts/stops the host, sends a manual tap correction, claims route policies for Clone Hero, Pocket Remix and Ghost Performer capture, sends MIDI intents, disconnects/reconnects the simulated MIDI device, shows the event log and the state JSON, and opens Pocket Remix Studio's public PWA at `https://jkillagen42-cell.github.io/pocket-remix-studio-app/` [CONFIRMED, Pocket Remix README]. The clock starts metadata-only. A read-only **Audio capture** card starts/stops the platform capture source and shows source name, block and frame counts, RMS/peak level and onset count; it states that levels and onsets are status only and do not anchor the clock by itself [EXPERIMENTAL; built 2026-12-21, live capture unverified].
- One-click Performance Session (2026-12-21): **Start Performance Session** on Home or Performance Session ensures the loopback API runs, republishes and validates the session record with `GhostSessionValidator` (loopback only; token read from the token file, never shown), launches Pocket Remix Studio and waits up to 8 s for a local connection signal (`EventSubscriberCount > 0` or a new `AuthenticatedRequestCount` on `GhostApiHost`), then launches Clone Hero and optional read-only capture. Stop closes only session-owned apps and stops a session-owned capture and host. A connection signal confirms an authenticated local client; it is not proof of simultaneous operation being fully verified, synchronized playback or stem control, which stay physically untested. `GhostApiHost` sends a 2 s SSE keep-alive so a closed subscriber is noticed within about 2 s [EXPERIMENTAL; orchestrator tested with fakes, real run pending on the target PC].
- Pocket Remix Studio added its own ghost/v1 client in its own repository (`js/ghost-client.js`, commit `0de7bcf`, cached in `sw.js` and exposed on `window.pocketRemixStudio`); only the documented protocol is shared, never source code. It is not wired into the Pocket Remix UI or MIDI engine yet. Its CI was still running when this was written [pending].

Bind to `127.0.0.1` only. Use a random per-run token file readable only by the user. No cloud endpoint, account or telemetry. [PROPOSED]

---

## 3. Playback synchronization

Clone Hero's `currentsong.txt` is metadata only [CONFIRMED]. Backstage therefore never treats it as a playback clock.

Order of preference [PROPOSED]:

1. **Audio correlation** [EXPERIMENTAL]: compare captured output audio with a reference window and find the lag. The core probe is `AudioSyncProbe.FindLag`. Its result is an anchor with `SyncSource.AudioCorrelation`.
2. **Audio fingerprint** [PROPOSED]: a future probe over a small local fingerprint index. Not implemented yet; it is not claimed as available.
3. **Onset detection** [EXPERIMENTAL]: `AudioSyncProbe.DetectOnsets` finds energy rises in synthetic or captured audio and anchors `SyncSource.AudioOnset`.
4. **Chart timing** [PROPOSED]: when no audio capture is available, chart time can anchor a short estimate. It is labelled `SyncSource.ChartTiming` and decays quickly.
5. **Manual tap correction** [EXPERIMENTAL]: the user corrects the position. It anchors `SyncSource.ManualTap` and is always visible as a manual clock.
6. **Metadata-only fallback** [EXPERIMENTAL]: shows the known song metadata and says playback position is unknown. It never pretends to know the current time.

`GhostPerformanceClock` (in `GhostPerformanceClock.cs`) applies these rules:
- The default extrapolation limit is 4000 ms. A longer gap marks the estimate stale (`SyncFallback.StaleAnchor`) and lowers confidence.
- Confidence decays with a 2.5 s half-life (1 s for a manual tap).
- Quality is `High` at confidence 0.75 or more, `Medium` at 0.4 or more, otherwise `Low`. No anchor returns `Unavailable`.
- A user offset is clamped to ±5000 ms and is shown separately.
- Every estimate carries its source, confidence, drift, offset, fallback and a plain-English note.

Capture sources are read-only:
- Windows: a WASAPI loopback render capture, with a system-mix limit explained in the UI [CONFIRMED that it is a mix, not per-process]. Built as `WasapiLoopbackCaptureSource` in `Backstage.Platform/AudioCaptureSources.cs`: shared-mode loopback of the default playback device, 32-bit float or 16-bit PCM mix format, built-in COM interop, no added package [EXPERIMENTAL; compiled in the workspace 2026-12-21, never run on Windows yet].
- Linux: a PulseAudio/PipeWire monitor source [REPORTED]. Built as `LinuxMonitorCaptureSource`: `pactl get-default-sink` + `pactl list short sources` to pick the default sink's `.monitor` source, then `parec --format=float32le --rate=48000 --channels=2 --raw`; when `pactl`/`parec` or an audio server is absent it explains why it cannot start [EXPERIMENTAL; discovery and parser unit-tested, live capture not run because the workspace VM has no audio server].
- Virtual testing: generated synthetic audio and a deterministic capture copy [EXPERIMENTAL]. `SimulatedAudioCaptureSource` generates 440 Hz bursts and silence and is labelled SIMULATED; `Backstage.Cli audio-capture --simulated` ran in the workspace (10 blocks, 48,000 frames, peak 0.300, 2 onsets) [CONFIRMED; workspace run 2026-12-21].
- Common interface: `IAudioCaptureSource` (`StartAsync`, `ReadAsync`, `StopAsync`) with `AudioCaptureBlock`, `AudioLevelMeter`, `AudioOnsetCounter` and `PulseAudioParsing` in `Backstage.Core/GhostPerformer/AudioCapture.cs` [EXPERIMENTAL]. `Backstage.Cli audio-capture [--probe] [--seconds N] [--simulated] [--device NAME] [--json]` runs a source headless.
- Automatic real-device MIDI reconnect (Controller Center live MIDI test): `MidiReconnectWatch` polls the winmm device list once per second; on disappearance it releases held notes and closes the port, and when the same device name returns it reopens the port with the original logical device key so the MIDI profile keeps applying [EXPERIMENTAL; unit-tested with synthetic presence lists, real Nektar LX25+ unplug/replug unverified].
- No memory reads, injection, OCR, or executable patching.

If precise sync cannot be reached, Backstage keeps working in manual-tap or metadata-only mode and labels it clearly. [PROPOSED]

---

## 4. MIDI architecture

`MidiPerformanceEngine` (in `GhostMidi.cs`) upgrades the single-input design [EXPERIMENTAL]:
- Any number of connected inputs via `MidiDeviceRegistry`; each device resolves its own profile and state.
- Virtual devices are first-class (`isVirtual`) for automated tests.
- Profiles are editable JSON (`MidiProfileCodec`), can be imported/exported, and are validated before use.
- Each mapping has a source key (`note:channel:note`, `cc:channel:controller`, `pitchbend:channel` or `program:channel`), action, domain, bank, min/max, dead zone, velocity threshold, sensitivity, invert and optional modifier source.
- Banks switch with a MIDI program change (`Data1` is the zero-based bank index, clamped to the profile's bank count).
- Macros emit a group of actions from one source and release them together.
- Modifiers are momentary sources: a mapping only fires while its modifier note is held. Releases always fire, so a modifier release cannot leave a stuck action.
- MIDI Learn arms one action and accepts the next note or CC from any device or a chosen device.
- Repeated note-on is ignored, note-off is emitted once, and disconnect releases every held action before forgetting the device.
- A remembered profile is restored when the same device id reconnects.
- `ControlDomain.LivePerformance` and `ControlDomain.CloneHero` are separate values. Callers can send normal Clone Hero controls to a different sink from live performance controls.

MIDI clock (`GhostMidiClock`) is 24 pulses per quarter note, output-only and timer-based. It is not sample-accurate [PROPOSED].

Physical Nektar Impact LX25+ behavior, actual Windows MIDI driver timing and simultaneous hardware devices remain unverified.

---

## 5. Audio routing and processing

`AudioRoutePlanner` (in `GhostAudioSync.cs`) is a policy planner, not an audio driver [EXPERIMENTAL]:
- One playing owner per output. Priority is Clone Hero, then Ghost Performer, then Pocket Remix, then other.
- Other playing apps on that output are listed as muted, so duplicate playback is prevented.
- A loopback capture of an output where another owner is playing is flagged as a feedback-loop risk.
- Summed peaks above 0.98 are flagged as a clipping risk.
- The note says the preview does not claim device-level mixing.

Pocket Remix's existing live-input mixer is not changed by this module. When both apps run, the local API reports the route plan; Pocket Remix must not play the same song audio through the same output while Clone Hero owns that output [PROPOSED].

Song audio preference (`SongAudioPolicy`) [PROPOSED]:
1. Original stems if present.
2. Preloaded song data if present.
3. Optional Demucs fallback if installed; it is clearly labelled and never blocks gameplay.
4. Loopback capture as the last fallback.

No audio is redistributed, and no copyrighted audio is included in this repository.

---

## 6. Virtual qualification laboratory

Implemented synthetic tests are in `tests/Backstage.Core.Tests/GhostPerformerTests.cs` [EXPERIMENTAL; CI passed at `235a29f`]:
- Clock fresh/stale/fallback, metadata-only, manual tap, offset clamping, reset and invalid anchors.
- Two MIDI inputs at once, repeated note-on, note-off release, velocity threshold, dead zone, sensitivity, invert.
- Bank switching, macros, modifiers, disconnect cleanup, reconnect profile restoration, MIDI Learn, isolated domains.
- JSON profile round trip, import validation and invalid JSON.
- Correlation with a known 5 ms delay, onset detection on generated bursts, duplicate-playback muting, loopback feedback, clipping risk and stem preference.
- Protocol session snapshot with a labelled metadata-only clock, duplicate-playback route plan, device/profile state and camel-case JSON contract; synthetic audio-correlation anchor through the session.
- Loopback API contract tests in `GhostApiHostTests.cs`: token-required state, Unix user-only token file, 404 for unknown paths, clock anchor, route claims with muted owner, MIDI intent accept/reject, and the initial/live server-sent events [EXPERIMENTAL; CI passed at `46807c1`].
- `Backstage.Cli ghost-lab [--json]` runs the simulated lab and prints synthetic correlation, onset, virtual MIDI, route and clock results; it says clearly that no physical hardware was used. [EXPERIMENTAL]
- Simulated MIDI discovery and reconnect, bounded live event diagnostics, a software latency estimate and assumed five-fret/six-fret Clone Hero templates are tested in `GhostMidiLabTests.cs`; physical Nektar LX25+, MIDI driver and Clone Hero latency remain unverified. [EXPERIMENTAL; CI passed at `2deb995`]

Still needed before large implementation [PROPOSED]:
- Run the built Windows WASAPI loopback and Linux monitor adapters on real audio servers and record the results; both are unverified live.
- Synthetic full-song timing runs with jitter, dropped blocks, silence and repeated sections.
- Virtual MIDI device end-to-end runs through the CLI.
- Pocket Remix client compatibility run on Windows and Linux.
- Backstage UI screen and keyboard navigation checks on Windows (including the new audio capture card).
- Physical Nektar LX25+ (including automatic reconnect), Jaguar/adapter, Clone Hero gameplay and target-PC latency checks. None of these are verified yet.

---

## 7. Phases

| Phase | Work | Exit evidence |
| --- | --- | --- |
| G0 (this change) | Fix the existing baseline, add the cross-platform Ghost Performer core types and synthetic tests, and record this design. | CI passes for the core tests; no hardware claim. |
| G1 | Local API host in the CLI and Backstage, token file, versioned JSON contract, state/event endpoints. | Contract tests between host and a simulated client. CI passed at `46807c1`; Pocket Remix client added separately, not wired yet. |
| G2 | Backstage Ghost Performer screen: sync source/quality/fallback, manual correction, offset, MIDI Learn, profile import/export, route plan. | Core + Windows tests; UI checks at 1080p/1440p. |
| G3 | Windows WASAPI loopback adapter and Linux monitor adapter behind a capture interface. | Synthetic and live capture runs labelled by platform. Status 2026-12-21: built behind `IAudioCaptureSource`; simulated CLI run passed; live capture runs on Windows and Linux are still pending. |
| G4 | Pocket Remix client for the documented API, with duplicate-playback guard. | Pocket Remix test run and manual check; its own license and code stay separate. |
| G5 | Virtual MIDI lab and end-to-end synthetic gameplay qualification. | Recorded test results and a qualification report. |
| G6 | Optional iPhone remote control over the same local API; physical hardware qualification. | Physical test notes, kept separate from simulated results. |

---

## 8. License and privacy notes

- Backstage stays GPL-3.0-or-later. No new dependencies were added for the core module.
- Pocket Remix Studio is `UNLICENSED`; only the documented protocol is shared, not source.
- The local API is loopback only; no external network call, account, telemetry or paid service is added.
- Audio capture is read-only and stays in memory for level/onset status; nothing captured is written to disk, played back or sent anywhere. No new dependencies were added for the capture adapters (built-in .NET channels and COM interop; `pactl`/`parec` are existing system tools on Linux).
- Clone Hero is observed only through its documented metadata export and read-only system audio capture. Its program files are never modified.


## 9. Performance bridge extension (2026-12-21)

`GhostApiHost` now takes an optional `IGhostPerformanceBridge` and exposes the performance
endpoints documented in [PERFORMANCE_BRIDGE.md](PERFORMANCE_BRIDGE.md): prepared song, candidates,
manual selection, prepared-stem audio bytes, routing mode and Pocket Remix transport reports,
plus `performance` SSE events. All requests stay on `127.0.0.1` with the per-run header token.
The bridge prepares one chart at a time from read-only chart folders or `.sng` archives.
Synchronization is manual because Clone Hero has no documented playback clock. [EXPERIMENTAL;
Core tests pass; physical checks pending.]
