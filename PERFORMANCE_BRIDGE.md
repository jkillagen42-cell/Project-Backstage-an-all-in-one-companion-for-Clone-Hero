# PERFORMANCE_BRIDGE.md — Clone Hero, Backstage and Pocket Remix Studio

This document describes the local performance bridge added on 2026-12-21. It lets Backstage
find Clone Hero charts, prepare their **original** audio files in a private cache, and serve them
only on the authenticated loopback API to Pocket Remix Studio. Pocket Remix Studio loads those
files into a dynamic instrument-stem mixer and can start, pause and nudge its own playback while
the user plays Clone Hero.

All statements use the project tags. Automated results are from this Linux workspace or Windows
CI. Physical results need the target PC and are tracked in [PHYSICAL_QUALIFICATION.md](PHYSICAL_QUALIFICATION.md).

## 1. Honest scope and what Clone Hero exposes

| Question | Finding | Status |
| --- | --- | --- |
| Does Clone Hero expose playback position, pause, restart, seek or song completion on a documented interface? | No. The supported metadata surface is the current-song export (`currentsong.txt`) plus the chart files on disk. No documented local API, file or setting reports playback position or transport state. | [CONFIRMED; Clone Hero v1.1 documented settings and chart format; no clock API exists in the project research] |
| Can `currentsong.txt` be used as a clock? | No. It names the current song and artist only. Backstage uses it for **song identification** only, never as a playback-position signal. | [CONFIRMED] |
| Can synchronization be automatic? | No reliable automatic clock exists, and no read-only audio correlation qualifies for automatic sync here. Synchronization is **manual** with visible confidence text, a user latency setting and nudge buttons. Drift is not measured. | [CONFIRMED; design limit] |
| Does Backstage or Pocket Remix mute Clone Hero? | No. Neither app changes Clone Hero's volume, audio endpoint or files. Routing modes guard **Pocket Remix's own** output and state clearly what the user must set in Clone Hero. | [CONFIRMED] |
| Are Clone Hero files modified? | Never. Backstage only reads chart folders and `.sng` files. It never patches, injects into or reads the memory of `Clone Hero.exe`. | [CONFIRMED] |

## 2. Local integration protocol (`ghost/v1`, performance extension)

The existing authenticated loopback host (`GhostApiHost`, `127.0.0.1` only) now exposes these
endpoints. Every request needs `X-Ghost-Token: <token>` or `Authorization: Bearer <token>`.
The per-run token stays in `%LOCALAPPDATA%\Backstage\ghost\token` and in the session record; it is
never logged, printed or put in a URL. Prepared audio requests use the header only.

| Method and path | Body | Response |
| --- | --- | --- |
| `GET /ghost/v1/perform/song` | — | Prepared song JSON, or `404` when no song is prepared. |
| `GET /ghost/v1/perform/candidates` | — | Array of scanned charts (`GhostSongCandidate`). Manual selection fallback. |
| `POST /ghost/v1/perform/select` | `{ "songId": "..." }` | Prepares that scanned chart; returns the prepared song or `404`/`400` with `{ "error": "..." }`. |
| `GET /ghost/v1/perform/audio/{songId}/{stemId}` | — | Raw bytes of one stem of the **currently prepared song** (`application/octet-stream`). Any other path, song id or stem id is rejected. |
| `POST /ghost/v1/perform/routing-mode` | `{ "mode": "NormalCloneHero" \| "LiveRemixPerformance" \| "Monitoring" }` | Updated `GhostPerformanceState`. |
| `POST /ghost/v1/perform/transport` | Pocket Remix transport report (below) | Updated `GhostPerformanceState` with Backstage-computed sync status. |

`GET /ghost/v1/state` includes a `performance` object, and `GET /ghost/v1/events` sends an SSE
`performance` event whenever the prepared song, routing mode, transport report or sync status
changes. Existing `state`, `clock`, `route` and `midi` endpoints are unchanged.

### Prepared song (`GhostPreparedSong`)

```json
{
  "songId": "a1b2c3d4e5f6-0123456789abcdef",
  "title": "Chart title", "artist": "Chart artist",
  "sourceKind": "sng", "chartHash": "a1b2c3d4e5f6",
  "isCombinedMix": false,
  "stems": [
    { "id": "guitar", "key": "guitar", "label": "Lead guitar", "fileName": "guitar.ogg",
      "mimeType": "audio/ogg", "sizeBytes": 12345678, "isCombinedMix": false }
  ]
}
```

`stems` lists only files that really exist in the chart. A chart with one mixed audio file gets one
stem with `isCombinedMix: true`; Pocket Remix shows it as one **Master mix / Backing track**
channel and never invents isolated instruments.

### Pocket Remix transport report

```json
{ "connected": true, "songId": "...", "isPlaying": false, "ended": false,
  "positionMs": 0, "durationMs": 0, "latencyOffsetMs": 0, "clockSource": "manual" }
```

This reports **Pocket Remix's own** transport. Backstage derives:
`WaitingForSong` (no prepared song), `Loading`, `Ready` (loaded, paused), `ManualSynchronization`
(Live Remix Performance mode and Pocket Remix is playing), or `ConnectionLost` (disconnect or
failed report). `Synchronizing` and `Synchronized` exist in the shared enum for future use and are
**not** produced without a real clock. Backstage never calls manual sync "Synchronized".

## 3. Song discovery, chart resolution and import

- **Folders:** `CloneHeroSongScanner` walks the configured Clone Hero songs folders (install's
  `SongsDir` plus extra song paths, or the Backstage songs-folder override). Each chart folder is
  read for `song.ini` (or a `.chart` `[Song]` section fallback). Supported audio names, in
  precedence order, are `.opus`, `.ogg`, `.mp3`, `.wav`.
- **Channels:** `vocals`, `vocals_1`, `vocals_2`, `guitar`, `rhythm`, `bass`, `drums`,
  `drums_1`..`drums_4`, `keys`, `song`, `crowd`, `other`. Numbered drum/vocal versions replace the
  unnumbered file. Unlabelled single audio files and `song.*` are marked **combined**.
- **`.sng` packages:** the existing SNG reader now exposes entries and safe extraction helpers
  (`SngArchive`, `SngFile.Entries`, `CopyEntry`, `ReadEntryBytes`, `ExtractEntryToFile`). Entries
  are read read-only and never modified; archive paths and sizes are validated. Original SNG
  parsing was already validated against real charts (see `CHANGELOG.md`).
- **Song identity:** `chartHash[..12] + "-" + sha256(normalized full path)[..8]`. Two installations
  of the same song in different folders, or different `.sng` versions, stay distinct candidates so
  the manual list can show every version.
- **Current song:** `CurrentSongExport.Locate` finds Clone Hero's exported `currentsong.txt` next
  to the game (or uses the optional path override in the UI). The watcher polls every 750 ms.
  `CurrentSongExport.ReadAndNormalize` and `Match` use strict word-boundary phrase matching to
  resolve title and artist to one candidate. Ambiguous or unmatched metadata does not guess: it
  reports "select manually".
- **Preparation cache:** `PreparedSongStore` writes copies to
  `%LOCALAPPDATA%\Backstage\ghost\songs\<songId>\` with a manifest, read-only attributes, and
  removes the previous prepared folder when a new song is selected or on clear. Limits: 1 GiB per
  stem file, 4 GiB total. Originals are opened read-only and never overwritten.
- **One active song:** the bridge prepares one song at a time. A new selection unloads the previous
  chart in Pocket Remix before the next chart loads. Missing, invalid or unsupported files produce
  an explicit error and no partial channel set.
- **Manual fallback:** the Performance Session screen lists all scanned charts in **Clone Hero song
  candidates** with **Refresh song library** and **Prepare selected song**. Preferences saved in
  `config.json` (`PerformanceSession`): `PerformanceRoutingMode`, `WatchCurrentSong`,
  `AutoPrepareCloneHeroSong`, `CurrentSongFilePath`.

**How to make Clone Hero export `currentsong.txt`:** in Clone Hero open **Settings > General** and
turn on **Export Current Song** (name per Clone Hero v1.1). Backstage cannot turn this on for you
because it never edits Clone Hero settings or files.

## 4. Pocket Remix Studio changes (v2.8.0 source candidate)

- **Dynamic original-stem mixer:** `js/audio-engine.js` now has mutable active stem keys.
  `setActiveStemKeys()` creates the channels that the prepared chart actually has (1 to 15
  channels). The legacy Vocals / Drums / Bass / Other four-stem path for demo songs, local files
  and AI-separated stems is unchanged. Each channel gets volume, mute, solo, level meter, waveform
  and per-channel FX target buttons. **Lead guitar**, **Rhythm guitar**, **Keys**, **Backing track**,
  individual **Drums 1–4** and vocals channels appear only when the chart contains them.
  Combined charts show one **Master mix** channel. No AI channel is invented or mislabelled as
  original. Local AI separation stays optional and still marks its output as **AI**.
- **Bridge controller:** new pure module `js/clone-hero-bridge.js` (tested in Node). It subscribes
  to the ghost/v1 state and SSE `performance` event, downloads stems with the token header, loads
  or unloads songs, applies routing guards, stores manual latency and nudges, and reports
  Pocket Remix's own transport with `clockSource: "manual"`.
- **Panel:** the new **Clone Hero Performance** panel shows connection, sync status label, current
  song, actual channel list, routing mode, latency compensation (`-5000..5000` ms, saved in
  `localStorage` as `prs_clonehero_latency_v1`), **Sync start**, **Pause Pocket Remix**, and
  **−50 / −10 / +10 / +50 ms** nudge buttons. Confidence text says manual synchronization only,
  no automatic clock and drift not measured.
- **Duplicate playback guard:** in **Normal Clone Hero** (default) and **Monitoring**, a loaded
  Clone Hero track is paused and locally muted at a dedicated routing gain node in Pocket Remix;
  Play, Restart-triggered playback and Sync start refuse to play and show the routing note. Only
  **Live Remix Performance** lets Pocket Remix play. Switching out of Live mode pauses and mutes
  Pocket Remix.
- **Nektar LX25+ profile:** a fifth built-in profile **LX25+ Clone Hero** (`lx25-clonehero`) is
  appended after the original four. Knobs 1–8 control Lead guitar, Rhythm guitar, Bass, Drums,
  Vocals, Keys, Backing track and Other. Pads, transport, keyboard zone (notes 48–72 in the app's
  default profile), wheels, footswitch and the master fader keep their existing mappings. Soft
  takeover stays off by default and optional. New stem actions cover guitar, rhythm, keys, song,
  crowd, vocals 1/2 and drums 1–4. The original `lx25-studio`, `lx25-live`, `lx25-sampler` and
  `universal` profiles are unchanged. The Backstage-side profile
  `settings\Nektar-LX25-Final.json` was not available in this workspace and is not modified.
- **Offline:** the bridge is inactive without a local Backstage session record. The PWA service
  worker keeps the new module in the app shell (`pocket-remix-v12`). Standalone Pocket Remix
  features do not need the network.

## 5. Audio routing and duplicate playback

| Mode | Who owns playback | Pocket Remix behavior | What Backstage/Pocket Remix can and cannot do |
| --- | --- | --- | --- |
| **A. Normal Clone Hero** (default) | Clone Hero | Track may load for inspection and mixing; transport stays paused and output is muted in Pocket Remix. | Cannot mute Clone Hero. No duplicate copy comes from Pocket Remix. |
| **B. Live Remix Performance** | Pocket Remix plays the prepared chart stems; Clone Hero keeps gameplay and game sounds. | Manual **Sync start**, pause and nudge are enabled. | Cannot mute Clone Hero or change its volume. The UI note tells the user to set Clone Hero's song and instrument music volumes to 0 **in Clone Hero's own settings**. If the user does not, two copies can be audible; this is stated, not hidden. |
| **C. Monitoring** | Clone Hero | Track may load for inspection; paused and muted in Pocket Remix. | Backstage shows status/levels only. No audio endpoint changes. |

No virtual audio cable, Windows volume-mixer change, endpoint switch or process manipulation is
performed. Existing Windows volume-mixer preferences stay untouched. Output runs through Pocket
Remix's existing master limiter path, so the routing gain does not create feedback or extra gain.

## 6. Nektar LX25+ and existing configuration

- All 35 learned mappings in the target PC's `Nektar-LX25-Final.json` (keyboard notes 60–84, both
  faders, transport, pads, wheels and both knob banks with INST = mixer/playback and MIXER = the
  eight FX knobs, master fader in both) are preserved because Backstage does not rewrite that file
  and the new profile is a **separate** built-in profile. The file was not accessible in this
  Linux workspace, so it was not inspected or edited [REPORTED; owner path].
- To use the new stem bank on the Nektar, select **LX25+ Clone Hero** in Pocket Remix MIDI >
  Profiles (or assign the new `stem.volume:*` / `stem.toggleMute:*` actions to a custom profile).
  Return to the existing profile for the original INST/MIXER FX behavior. Soft Takeover remains
  optional.

## 7. Setup (isolated candidate), rollback and reproducible builds

### Install the Backstage candidate without touching the working install

1. Keep `C:\workspace\Backstage-Working-Checkpoint-20261221-073730` and
   `C:\workspace\PocketRemixStudio-Responsive` unchanged.
2. From the CI artifact `backstage-windows-candidate` download either the setup or the portable zip.
3. Extract the portable zip to a new folder, for example `C:\workspace\Candidates\Backstage-0.1.3-portable\`.
4. Start `Backstage.App.exe` from that folder. Settings still live in `%LOCALAPPDATA%\Backstage`,
   so rollback means closing the candidate and starting the old executable again. The old
   `ghost\songs` cache can be deleted safely (it contains copies only).
5. Candidate version must be higher than the installed version; the workflow input `version`
   defaults to `0.1.2`. Dispatch it with a higher value such as `0.1.3` if Velopack rejects a
   duplicate version.

### Pocket Remix Studio candidate

- Source candidate archive: `candidates/pocket-remix-studio-2.8.0-clonehero-source.zip`
  (full modified source) and `candidates/pocket-remix-studio-2.8.0-clonehero.patch` (diff from
  commit `4493c0c`).
- This Linux workspace has no Wine, no Electron and no NSIS, so a Windows `.exe` was **not** built
  here. Do not overwrite `C:\workspace\PocketRemixStudio-Responsive`.
- Reproducible build on Windows with Node 20+:
  1. Extract the source archive to a new folder, for example `C:\workspace\Candidates\pocket-remix-2.8.0`.
  2. Run `npm ci`.
  3. Run `npm run test:midi` (Node tests) and optionally `npm run test:e2e`.
  4. Run `npm run dist:win`. Installers and the portable exe appear under `release\`
     (`Pocket Remix Studio Setup 2.8.0.exe`, `Pocket Remix Studio 2.8.0.exe`).
  5. Test the portable exe from its candidate folder before replacing the working copy.
- The local Pocket Remix modifications under
  `C:\workspace\Backstage-Working-Checkpoint-20261221-073730\responsive-source` were **not
  accessible** from this Linux VM. This patch is based on public Pocket Remix Studio `main`
  (`4493c0c`, v2.7.0). Before building the Windows candidate, compare that folder with the patch
  and keep any local-only changes [REPORTED; limitation].

### Backstage reproducible build

```
dotnet build Backstage.sln -c Release -p:EnableWindowsTargeting=true
dotnet test tests/Backstage.Core.Tests/Backstage.Core.Tests.csproj -c Release
```

Windows CI (`.github/workflows/windows-candidate.yml`) runs the full build, Core, Platform and UI
section tests, then packs the Velopack installer and portable zip and exercises install, upgrade
and uninstall on a Windows runner.

## 8. Automated verification (2026-12-21, Linux workspace)

| Suite | Result | What it covers |
| --- | --- | --- |
| `dotnet build Backstage.sln -c Release -p:EnableWindowsTargeting=true` | 0 errors | Whole solution compiles, including WPF app. |
| `tests/Backstage.Core.Tests` | 220 passed, 0 failed | Includes 11 new tests in `PerformanceBridgeTests.cs`: SNG mask/extraction and `SngBuilder` round-trip, folder stem scan and combined labels, missing/unsupported audio, SNG precedence and versions, prepared store copy/read-only/swap/limits, `currentsong.txt` normalization and matching, coordinator auto/manual/unload/transport honesty, host endpoints/auth/path traversal, preference round-trip, snapshot compatibility. |
| Pocket Remix `node --test tests/node/*.test.mjs` | 46 passed, 0 failed | New `clone-hero-bridge.test.mjs` (10 tests) and expanded `ghost-client.test.mjs` cover stem mapping, combined-track honesty, routing guards, manual sync/nudge, load/unload/stale-load cancellation, connection loss recovery, transport payload, new endpoints, token in header only. Updated MIDI tests confirm 5 profiles, the new Clone Hero profile, preserved existing profiles and stem actions. PWA test confirms offline app-shell coverage. |
| Pocket Remix syntax | OK | `node --input-type=module --check` on `app.js`, `audio-engine.js`, `clone-hero-bridge.js`, `ghost-client.js`, `midi-profiles.js`, `sw.js`. |
| Pocket Remix Chromium E2E | Not run here | Needs `npm ci` plus Playwright browsers; the one changed expectation (profile options 4 → 5) is updated but unverified in a browser in this workspace. |
| Physical / WPF / Electron / hardware | Not run here | Must run on the target PC. Use section 18 in `PHYSICAL_QUALIFICATION.md`. |

Not verified automatically in this workspace: real `.sng` charts with all stem layouts, real
`currentsong.txt` output, actual Web Audio decoding of every Clone Hero stem format in Chromium,
and target-PC timing. These are physical checklist items.

## 9. Files changed

Backstage: `src/Backstage.Core/Sng.cs`, `src/Backstage.Core/CloneHeroBridge.cs`,
`src/Backstage.Core/GhostPerformer/GhostPerformanceSession.cs`,
`src/Backstage.Core/GhostPerformer/GhostApiHost.cs`,
`src/Backstage.Core/PerformanceSessionLaunch.cs`, `src/Backstage.Core/Diagnostics.cs`,
`src/Backstage.App/ViewModels/MainViewModel*.cs`, `src/Backstage.App/MainWindow.xaml`,
`tests/Backstage.Core.Tests/PerformanceBridgeTests.cs`, `tests/Backstage.App.UiTests/MainWindowUiTests.cs`.

Pocket Remix Studio: `js/clone-hero-bridge.js` (new), `js/audio-engine.js`, `js/app.js`,
`js/ghost-client.js`, `js/midi-profiles.js`, `js/midi-engine.js`, `index.html`, `sw.js`,
`package.json`, `desktop/preload.js`, `desktop/main.js`, tests, and docs
(`docs/RELEASE_NOTES.md`, `docs/TESTING.md`, `README.md`).

## 10. Final candidate delivery (2026-12-21, Windows PC)

The previous Linux workspace was lost, so the Pocket Remix Studio 2.8.0 changes were rebuilt in this
pass on a local clone of `main` (`4493c0c`) and committed to branch `feature/performance-bridge-2.8.0`
(`faf0364`, then `e4e7f03` for the saved-profile migration that appends new built-in MIDI profiles).

- **Backstage branch:** `freebuff/6858ca9ba666716b4e18b315`. Added `Access-Control-Allow-Origin: *` and
  `OPTIONS` preflight handling (204) to the loopback `ghost/v1` host so Electron (`prs://app`) and browser
  origins can call it; routes still require the per-run token. New assertions in
  `tests/Backstage.Core.Tests/PerformanceBridgeTests.cs` (15 focused tests passed locally before the
  Windows CI run).
- **Pocket Remix Studio Windows x64 candidate (unsigned):** built on the Windows PC with
  `npx electron-builder --win nsis portable --x64 --publish never -c.win.signAndEditExecutable=false`
  (local symlink privilege blocked the default signing-tool extraction; `npm run dist:win` remains the
  normal command on CI). Artifacts are attached to the public pre-release
  `candidate-2.8.0-clonehero` in `jkillagen42-cell/Pocket-Remix-Studio` and copied to
  `C:\workspace\Candidates\PocketRemixStudio-2.8.0\`. The `candidate-windows.yml` workflow is on the
  feature branch; GitHub only allows `workflow_dispatch` from the default branch, so CI dispatch stays
  unavailable until the branch is merged (main was not modified).
- **Verification on the Windows PC:** 47 Node tests passed; standalone Playwright E2E passed 7/7;
  Clone Hero E2E passed 9 sections against a mock `ghost/v1` server; the packaged `win-unpacked`
  Electron smoke test passed (app version 2.8.0, `ghostPanel`, 3 routing options, manual-sync note,
  4 default strips, 5 MIDI profiles). The portable exe extraction exited 0 but its child smoke output
  was not captured.
- **Physical checks still pending:** real Backstage session + real `responsive-source` build, real
  Clone Hero charts and `.sng` files, `currentsong.txt` export, real audio output/timing, and the
  Nektar LX25+ hardware with the 35 learned mappings in `Nektar-LX25-Final.json`. That checkpoint file
  and `responsive-source` were not modified or compared.
- **Source package:** `candidates/pocket-remix-studio-2.8.0-clonehero-source.zip` and
  `candidates/pocket-remix-studio-2.8.0-clonehero.patch`; see `candidates/README.md` and
  `candidates/SHA256SUMS.txt` for the current hashes (updated 2026-12-22).

## 11. Live Windows qualification fixes (2026-12-22, target PC)

- **Why the UI kept showing the old Pocket Remix path.** The desktop and Start Menu shortcuts run
  `%LOCALAPPDATA%\ProjectBackstage\current\Backstage.App.exe` (build `0.1.0+b1852bb`, 2026-12-21).
  That installed build predates `PocketRemixLocator` (0 hits in its DLL) and never wrote the candidate
  path to `%LOCALAPPDATA%\Backstage\config.json` (file timestamp stayed at 2026-12-21 07:29). The
  0.1.3 portable candidate was not the process started by those shortcuts. Fix: use the one-click
  launcher in `C:\workspace\Candidates\Final-20261222\` (or the updated Backstage pre-release), and
  the Browse dialog now accepts both `Pocket Remix Studio.exe` and `PocketRemixStudio.exe` and opens
  in the saved executable's folder. The saved candidate path is shown as `(selected and saved)` and
  survives restart; regression test `Saved_candidate_path_named_PocketRemixStudio_wins_over_the_responsive_fallback_after_reload`.
- **Why Pocket Remix did not auto-connect at first.** Backstage wrote `ghost/session.json` with
  PascalCase keys (`Protocol`, `BaseUrl`, `TokenFile`), while Pocket Remix 2.8.0's main process read
  camelCase keys (`protocol`, `baseUrl`, `tokenFile`). The first real session start reported
  `WARNING: No connection ... within 8 s`. Fix: Backstage writes camelCase (and still reads old
  PascalCase records); Pocket Remix accepts both layouts through `desktop/ghost-session-record.cjs`
  (packaged in the app). Real re-test: **Connected: 1 authenticated event-stream client(s) subscribed**.
- **Single instance.** A second Backstage launch now exits quietly instead of leaving a blocking
  message box open. The first window keeps the named mutex.
- **Live results on this PC (2026-12-22):** local `dotnet test Backstage.sln -c Release`: Core 221,
  Platform 22, UI 1 passed; Pocket Remix 2.8.0 (branch `feature/performance-bridge-2.8.0`, commit
  `2baa444`): 53 Node tests, standalone Playwright E2E 7/7, Clone Hero E2E 9 sections, packaged
  Electron smoke passed. Real one-click session: all steps passed, Ghost API validated on
  `127.0.0.1`, Pocket Remix launched from the final candidate path and subscribed, Clone Hero v1.1
  launched from `C:\Games\CloneHero-v1.1.0.6169`; a second Start reported *already running / did not
  start a second instance* for both apps; Stop closed both apps gracefully and removed the token and
  session record. No stale processes or records remained.
- **Still pending physical checks:** the Clone Hero song folders on this PC currently hold 0 song
  files (`C:\Games\CloneHero-v1.1.0.6169\PlayerData\Songs` is empty), so real `.sng`/chart stem
  preparation, `currentsong.txt` export and audible stem playback were not tested. The Nektar LX25+
  hardware was not re-tested here; its exported 34 learned overrides and zone 60–84 are locked by
  `tests/node/nektar-dualbank.test.mjs` in Pocket Remix, and the Responsive dual-bank MIDI changes
  are now part of 2.8.0.
