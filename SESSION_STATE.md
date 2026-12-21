# Project Backstage — Continuation Checkpoint

- Baseline at the start of this session: `origin/main` = `e9fc7ba` ("Record the coordinated bootstrapper CI result"), working tree clean, local branch `freebuff/6858ca9ba666716b4e18b315`. Both CI workflows passed on `e9fc7ba` (run 50577145434 "Build and test"; run 50577145449 "Windows installation candidate") [CONFIRMED; GitHub Actions].
- This session ran in a Linux workspace VM (Ubuntu 24.04, .NET SDK 8.0.428), not on the owner's Windows PC. Core code and tests ran here; the full solution compiles here with `-p:EnableWindowsTargeting=true`; WPF UI, Windows platform tests and hardware behavior must run on Windows CI or the target PC.
- This checkpoint's code and document changes are committed as `9cbeecc` on `main`. Both workflows passed on `9cbeecc` [CONFIRMED; GitHub Actions, 2026-12-21]: "Build and test" run 50761243626 (Windows job: build, core tests, Windows platform tests, UI section tests at 1080p/1440p; Ubuntu core job) and "Windows installation candidate" run 50761243823 (qualify + candidate: Velopack v0.1.0/v0.1.1 pack, clean per-user install, upgrade, downgrade, coordinated bootstrapper build, install/uninstall qualification, artifact upload). Artifact `backstage-windows-candidate`, 497,280,847 bytes, artifact zip SHA-256 digest `2fb8a4c4c8a883c5d001c232fa2ed9ca444f67e21d93097a1f9065c64afd969a`, artifact id 17421311100, from run 50761243823. The follow-up docs commit `7a50abf` also passed both workflows ("Build and test" run 50762327141; "Windows installation candidate" run 50762327132) [CONFIRMED; GitHub Actions, 2026-12-21], with artifact `backstage-windows-candidate` id 17421049063, 497,281,678 bytes, zip digest `sha256:ff9896a442dfcbe4299d6365eb14e3305f9080721716eafd2879509a9062d80b`. Exact per-suite CI test counts were not read from the logs; the workspace Core run was 181 passed, 0 failed. The latest commit on `main` after this record is a docs-only commit; its CI result is in the workflow history.
- The existing GitHub repository, its `main` branch and its visibility remain unchanged.

## What changed in this checkpoint (2026-12-21)

### Live-verified fixes (real Chorus Encore API and a real chart)
- **Chorus Encore live search was broken for every query.** The live API (2026-12-21) returns `chartId` as a JSON number (`393408`) and issue arrays as arrays of objects. `ChartResult` now reads numeric or string `chartId`/`year` and turns object issues into readable strings; old string payloads still parse. `Backstage.Cli search "Funk"` now returns 769 charts (first result FUNK FIGHT) instead of `InvalidResponse` [CONFIRMED; live run 2026-12-21].
- **Real `.sng` files were rejected by the validator.** In v1 files, index offsets are absolute file offsets; the first entry starts at the first byte of the data section (byte 980 in the 8,499,461-byte chart). The reader compared them with the data-section length. Fixed and covered by tests for valid absolute offsets, offsets before the data start, and entries past the end [CONFIRMED; byte-level check and live install 2026-12-21].
- **Live install test passed end to end in isolation:** `install ed07dc2df013a05977f916371fd6eea9 --songs <dir>` downloaded the real chart over HTTPS, validated it, wrote `iteachvader - Objection Funk.sng` atomically with SHA-256 `d2c045d96e171c0a05d5b39b97da2ebb41c7a75b4ec46141a10e88fe3eab9f89` recorded, the second run said "Already installed", and `library --songs <dir>` listed it with 0 problems. No Clone Hero or song files were added to the repository [CONFIRMED; workspace run].
- CLI `install --songs <dir>` now works without a Clone Hero install; `library` accepts `--songs <dir>`.

### New code for the last open feature requests
- **Automatic real-device MIDI reconnect:** `MidiReconnectWatch` (Core), `MidiInputMonitor.Disconnect()`/`TryReconnect()` (Platform), one-second presence checks in the Controller Center live MIDI test. Synthetic presence tests pass; a real Nektar LX25+ unplug/replug is still PENDING.
- **Read-only audio capture adapters:** `IAudioCaptureSource` and helpers (Core), Windows `WasapiLoopbackCaptureSource` (shared-mode loopback of the default playback device, built-in COM interop, no new packages), Linux `LinuxMonitorCaptureSource` (`pactl` discovery + `parec` raw stream), simulated source, Ghost Performer "Audio capture (read-only)" card, and CLI `audio-capture`.
- Simulated CLI capture: 10 blocks, 48,000 frames, peak 0.300, average RMS 0.033, 2 onsets, labelled SIMULATED [CONFIRMED; workspace run]. The Linux live path reports "pactl was not found on PATH" in this VM (no audio server); the Windows WASAPI path compiled but never ran. Both live paths remain UNVERIFIED until run on a real machine.

### Verification in this workspace
- Core tests: 181 passed, 0 failed (Release, net8.0, .NET SDK 8.0.428; includes new tests for live Chorus shapes, real `.sng` offsets, MIDI reconnect, capture parser/meter/simulated source).
- Solution build: `dotnet build Backstage.sln -c Release -p:EnableWindowsTargeting=true` succeeded, 0 errors, 2 existing warnings (`MainViewModel.SessionCenter.cs(319,24)` async-without-await).
- CLI checks: `search "Funk"`, `install` (real chart), duplicate `install`, `library --songs`, `audio-capture --simulated`, `audio-capture --probe`, `package-manifest installer/pocket-remix-manifest.json` (AVAILABLE state), `ghost-lab` — all ran here with the results above.
- Not run here: Windows platform tests, WPF UI tests, the Velopack/Inno candidate workflow, any physical device. These ran in GitHub Actions on the Windows runner for `9cbeecc` (all passed, see above); physical devices still need the target PC.
- Candidate artifact for the owner's PC: latest run 50762327132 (`https://github.com/jkillagen42-cell/Project-Backstage-an-all-in-one-companion-for-Clone-Hero/actions/runs/50762327132`) → artifact `backstage-windows-candidate` (id 17421049063, digest `sha256:ff9896a442dfcbe4299d6365eb14e3305f9080721716eafd2879509a9062d80b`) → unzip → run `candidate/BackstageStudio-Setup-0.1.1.exe` (per-user, no admin). Earlier run 50761243823 holds the same code from `9cbeecc` (artifact id 17421311100, digest `sha256:2fb8a4c4c8a883c5d001c232fa2ed9ca444f67e21d93097a1f9065c64afd969a`). Backstage source is identical in both runs.

## Hardware status reported by the owner (2026-12-21 message) [REPORTED, not yet seen by Backstage]

- PDP Xbox One Fender Jaguar Rock Band 4 guitar paired wirelessly to the Xbox Wireless Adapter on the Windows PC.
- Jaguar USB VID_0E6F&PID_0170; firmware v6.02; adapter VID_045E&PID_02FE (slim, model 1790).
- Windows shows the Jaguar as a child device of the wireless adapter; the guitar light is solid; the adapter also connected a regular Xbox controller.
- Firmware recovery completed its native write; Windows later detected the normal Jaguar. **Do not flash the guitar again.**
- Clone Hero v1.1.0.6169 is installed at `C:\Games\CloneHero-v1.1.0.6169\` and launches. Old install: `C:\Program Files\Clone Hero\`.
- Clone Hero v1.1 supports the Jaguar natively; RB4InstrumentMapper is not needed for normal play. Do not change drivers or registry without a verified need.
- Backstage-side detection, input monitoring and in-game control tests still need one physical step at a time; every row in `PHYSICAL_QUALIFICATION.md` stays PENDING except the owner-reported pairing rows.

## Remaining work / blockers

1. **Done for `9cbeecc`:** pushed and both CI workflows passed; candidate artifact built. Download the artifact from run 50761243823 for the PC install below.
2. **Physical qualification on the target Windows PC** (`PHYSICAL_QUALIFICATION.md`). Install the candidate build, then test one control group at a time: adapter/adapter probe, Jaguar detection in Controller Center, XInput live test (does the native Jaguar appear?), Clone Hero v1.1 input viewer, then each control (frets, solo frets, strum up/down, whammy, tilt, Start/Back, D-pad) in both Backstage and Clone Hero.
3. **Audio capture on real machines:** run `Backstage.Cli audio-capture --seconds 3` (or the Ghost Performer card) while music plays on the Windows PC; on Linux run it under a real PulseAudio/PipeWire session. Record results; real capture is unverified.
4. **Real MIDI hardware:** Nektar Impact LX25+ discovery, live input, MIDI Learn, auto-reconnect after unplug/replug.
5. **Clone Hero recognition** of the installed `.sng` (Scan Songs) and in-game play; only then can the first-song flow be called complete.
6. **Pocket Remix Studio:** its release repository and Actions were billing-blocked; the optional bootstrapper step and the ghost/v1 link remain untested against the real desktop app. This is external to this repository.
7. **Release:** no GitHub Release exists and no release-publishing workflow exists in the repository; the CI candidate workflow produces a workflow artifact (`backstage-windows-candidate`, containing `BackstageStudio-Setup-<version>.exe`, Velopack setups and `SHA256SUMS.txt`). Publish a release only when release authorization is established and checks pass.
8. **Open GitHub issues #1–#25** remain open; add status notes where the mission requires issue updates.

## Continuation order

1. Confirm CI runs for the pushed commit are green; fix any Windows-only compile/test failure the same day.
2. Download the latest candidate artifact from the Windows installation candidate run and install it on the target PC (one-click bootstrapper, per-user).
3. Open Backstage: Home detection (Clone Hero v1.1.0.6169 at `C:\Games\CloneHero-v1.1.0.6169\`), Controller Center "Diagnose and Repair" (adapter OK, paired Jaguar child device), Start XInput live test, then Clone Hero input viewer. Record real results per row in `PHYSICAL_QUALIFICATION.md`.
4. Test the Ghost Performer audio capture card and the live MIDI auto-reconnect.
5. Discover: search, filters, paging, install one chart, launch Clone Hero, Scan Songs, confirm the chart appears.
6. Keep every simulated result labelled simulated; never convert a physical row to PASSED without a recorded run on the target PC.
