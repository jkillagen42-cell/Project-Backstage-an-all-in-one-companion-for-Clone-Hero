# Project Backstage — Continuation Checkpoint

- Session baseline: `origin/main` = `b1852bb` ("Record CI results for 7a50abf and the latest candidate artifact"), working tree clean. Both CI workflows passed on `b1852bb` (Build and test run 50763328623; Windows installation candidate run 50763328754, artifact `backstage-windows-candidate` id 17421996006) [CONFIRMED; GitHub Actions 2026-12-21].
- This session runs in a Linux workspace VM (Ubuntu 24.04, .NET SDK 8.0.428), not on the owner's Windows 11 PC. Core logic and tests run here; the full solution compiles here with `-p:EnableWindowsTargeting=true`. WPF UI, Windows platform code and physical behavior must run on Windows CI or the target PC.
- Backup of all tracked files taken before editing: `backup/pre-performance-session-20261221/` (97 files; excluded from git; restore with `git checkout b1852bb -- <path>` or copy from the backup).
- This checkpoint's verified code commit: `ca48ae28388364fe928c894877e79934b0635cb5` on `main`; both CI workflows passed (see CI below). A docs-only commit records these results on top.

## Owner-reported results (latest mission message, 2026-12-21) [REPORTED; not yet re-observed by this workspace]

- Rock Band 4 Xbox One Fender Jaguar (firmware recovered earlier) was physically tested successfully in Clone Hero. Do not flash it again.
- Nektar Impact LX25+ has working dual-bank MIDI mappings: the Inst button selects the original mixer controls; the Mixer button selects the individual FX controls. Soft Takeover is optional; immediate response works when it is disabled.
- Backstage and Pocket Remix Studio have an established, verified local Ghost Performer connection.
- Verified application paths: Clone Hero `C:\Games\CloneHero-v1.1.0.6169\Clone Hero.exe`; latest working Pocket Remix Studio `C:\workspace\PocketRemixStudio-Responsive\PocketRemixStudio.exe`.
- A read-only check of Backstage's config previously showed the older `PocketRemixStudio-Backstage-1` path. The new resolver migrates that legacy path to the Responsive path when it exists, saves it and does not silently revert.
- These facts are recorded as owner-reported in `PHYSICAL_QUALIFICATION.md`; rows not explicitly reported stay PENDING.

## What changed in this checkpoint (one-click Performance Session)

### New behavior
- **Start Performance Session** and **Stop Performance Session** buttons on Home and Performance Session (prominent cards, shared `SessionRunStatus` and `SessionRunSteps`).
- Start sequence: re-check stored paths (`RefreshDetection`, Pocket Remix resolver) → check adapter and MIDI inputs (read-only) → start Ghost Performer loopback API via existing `EnsureGhostHostStarted` → republish and validate `ghost/session.json` (`GhostSessionValidator`, loopback only, token read from file, never displayed) → launch Pocket Remix Studio via existing launch logic (saved path auto-persisted, duplicate prevented, placement applied) → wait up to 8 s for a local authenticated connection signal (`EventSubscriberCount > 0` or new `AuthenticatedRequestCount`) → launch Clone Hero via `GameLauncher.Launch` (duplicate prevented, placement applied) → optional read-only audio capture via existing `EnsureAudioCaptureStartedAsync`.
- Stop: asks only session-owned apps to close (`CloseMainWindow`, 8 s wait, PID + start time + exe path verified), stops session-owned capture, stops session-owned host and removes the token and session record. No force-kill; open prompts are reported as warnings. Apps, host or capture started outside the session are left running.
- Repeated start/stop requests while one is running are rejected (`PerformanceSessionOrchestrator` busy gate + command `CanExecute`). A second Backstage instance exits via `SingleInstanceGuard` (named mutex `Local\ProjectBackstage.App.SingleInstance`, `Program.cs`).
- Preferences auto-saved in `config.json` `PerformanceSession`: `LaunchCloneHero` (true), `LaunchPocketRemix` (true), `StartAudioCapture` (false), `CloneHeroWindowPlacement` and `PocketRemixWindowPlacement` (`leave`, `maximize`, `second-monitor`, `second-monitor-maximized`), `LastSuccessfulUtc`. Last successful start becomes the default configuration.
- `PocketRemixLocator` in Core: saved path that exists always wins; legacy `PocketRemixStudio-Backstage-1` saved path migrates to a known non-legacy candidate (Responsive) when present; missing saved path falls back with a visible note; no legacy defaults. `FindPocketRemixExecutable`, readiness rows, Browse, launch and presets use it. Applying a session preset no longer overwrites an existing saved Pocket Remix path.
- Fixed `OnSelectedSectionChanged`: Performance Session readiness now refreshes on navigation (`value == "Performance Session"`, previously the non-existent `"Session"`).
- `GhostApiHost`: added `AuthenticatedRequestCount`, `EventSubscriberCount`; SSE keep-alive lowered from 10 s to 2 s so closed subscribers are noticed sooner.
- `GameLauncher.LaunchExecutable` added for Pocket Remix Studio (direct start from its own folder, `UseShellExecute = false`, returns process handle for ownership and placement).
- Row wording: "Controller input" readiness row now says owner reports Jaguar and LX25+ work while Backstage live input tests are not yet recorded.

### Files
- New: `src/Backstage.Core/PerformanceSessionLaunch.cs` (preferences, placement text, `PocketRemixLocator`, `GhostSessionValidator`, orchestrator and operation contracts), `src/Backstage.Platform/SessionApplications.cs` (`OwnedProcess`, `SessionProcesses.CloseGracefullyAsync`, `WindowPlacement`), `src/Backstage.Platform/SingleInstanceGuard.cs`, `src/Backstage.App/ViewModels/MainViewModel.PerformanceSession.cs`, `tests/Backstage.Core.Tests/PerformanceSessionStartupTests.cs`, `tests/Backstage.Platform.Tests/SessionAndSingleInstanceTests.cs`.
- Edited: `src/Backstage.App/ViewModels/MainViewModel.cs`, `MainViewModel.SessionCenter.cs`, `MainViewModel.GhostPerformer.cs`, `src/Backstage.App/Program.cs`, `src/Backstage.App/MainWindow.xaml`, `src/Backstage.Core/LibraryStore.cs` (config field), `src/Backstage.Core/GhostPerformer/GhostApiHost.cs`, `src/Backstage.Platform/GameLauncher.cs`, `tests/Backstage.App.UiTests/MainWindowUiTests.cs`, `.github/workflows/windows-candidate.yml` (candidate 0.1.2 + portable zip), `installer/BackstageStudio.iss` (default 0.1.2), docs.
- No new NuGet packages. No network endpoints added. No Clone Hero files touched. No firmware, driver, MIDI hardware preset, audio endpoint or Windows security setting changed.

### Verification in this workspace
- `dotnet build Backstage.sln -c Release -p:EnableWindowsTargeting=true`: succeeded, 0 warnings, 0 errors.
- `dotnet test tests/Backstage.Core.Tests/Backstage.Core.Tests.csproj -c Release --no-build`: 209 passed, 0 failed (181 before; 28 new tests: 25 orchestrator/helper + 3 host/validation tests; existing tests unchanged).
- Not run here (Linux): Windows platform tests (`SessionAndSingleInstanceTests`), WPF UI tests (including the Home/Performance Session control check), the Velopack/Inno candidate build, any real launch of Clone Hero or Pocket Remix Studio, any physical device, WASAPI capture, window placement on real monitors, real close prompts, real single-instance test. The Windows platform tests, WPF UI tests and candidate build ran in GitHub Actions and passed on `ca48ae2` (see CI); physical behaviour is still unverified.

### CI (recorded 2026-12-21)
- Verified code commit: `ca48ae28388364fe928c894877e79934b0635cb5` (`main`). On the first push (`3f1f15a`) the "Build and test" UI step failed because a second UI test method created a second WPF `Application` in the same test process; the session-control checks were merged into the existing single-App section test and the rerun passed.
- "Build and test" run 50806864645: success. `windows` job success (build 0 warnings/0 errors; Core tests; Platform tests; UI 1080p/1440p section tests including Start/Stop buttons and preference controls); `core-linux` job success.
- "Windows installation candidate" run 50806864712: success. `qualify` job success and `candidate` job success: portable zip, v0.1.0 clean install, upgrade with user data preserved, downgrade back to v0.1.0, Pocket Remix package manifest validation, coordinated installer qualification (install, shortcut, log, uninstall keeps data), SHA-256 manifest, upload.
- Artifact `backstage-windows-candidate`: id 17439288697, size 565,574,843 bytes, digest `sha256:224b5bf8f57182aec071abd6ffb7402a81c3473aafe24433356dc775cd3927e1`, created 2026-12-21T13:08:56Z, expires 2027-03-21T13:04:34Z. Expected contents: `candidate/BackstageStudio-Setup-0.1.2.exe`, `portable/Backstage-0.1.2-portable-win-x64.zip`, `releases/ProjectBackstage-win-Setup.exe`, `releases/ProjectBackstage-0.1.2-full.nupkg`, `releases-old/` and `SHA256SUMS.txt`. Download from the run page (GitHub sign-in required); no GitHub Release is published.
- Run links: https://github.com/jkillagen42-cell/Project-Backstage-an-all-in-one-companion-for-Clone-Hero/actions/runs/50806864645 and https://github.com/jkillagen42-cell/Project-Backstage-an-all-in-one-companion-for-Clone-Hero/actions/runs/50806864712.

## Remaining work / blockers

1. **Physical one-click session qualification** on the Windows PC (section 17 of `PHYSICAL_QUALIFICATION.md`): install the 0.1.2 candidate or run the portable zip (does not touch the working install), then test in this order:
   - Open Backstage. Confirm the Pocket Remix Studio row shows `C:\workspace\PocketRemixStudio-Responsive\PocketRemixStudio.exe` and that `config.json` now stores the Responsive path.
   - Click **Start Performance Session** with Clone Hero, Pocket Remix Studio and Ghost Performer not running. Confirm each step reads OK, both apps open, and the Pocket Remix connection step says a local client connected (or reports a warning).
   - In Clone Hero, select a song and confirm the Jaguar and the LX25+ dual-bank mappings still work (Inst = original mixer controls, Mixer = individual FX controls).
   - Click **Start** again while everything is running: confirm nothing launches twice.
   - Click **Stop Performance Session**: confirm both apps close (or show a prompt that Backstage respects and reports); Ghost Performer stops; no unrelated app closes.
   - Change preferences (for example audio capture on, second-monitor placement), restart Backstage and confirm they persist and that the Responsive Pocket Remix path is still selected.
   - Missing controller / missing app / Pocket Remix connection failure: watch for the stated warning or error.
   - Synchronized playback and stem control are not claimed and remain untested.
2. **Windows CI** for this checkpoint: passed on `ca48ae2` (runs 50806864645 and 50806864712); the earlier UI failure on `3f1f15a` was fixed by moving the checks into the existing single-App UI test.
3. Older pending items remain: live WASAPI audio capture, live MIDI reconnect with real Nektar hardware, Clone Hero recognition of a newly installed `.sng`, Pocket Remix optional bootstrapper download (external billing block), GitHub Releases (none published; no release authorization), issues #11/#13–#16 and #20–#25 not built.
4. Docs/issue updates: GitHub issues and milestones were last updated for `9cbeecc`; no issue updates were requested for this mission.

## Rollback

- Keep the currently working Backstage installation untouched; the 0.1.2 candidate installs per-user as a normal Velopack upgrade. Roll back by running the previously working setup (for example `releases-old/ProjectBackstage-win-Setup.exe` or the earlier 0.1.1 setup) or by uninstalling/reinstalling the older version; `%LOCALAPPDATA%\Backstage` data is preserved. The new `config.json` field is additive and older builds ignore it.
- Portable candidate: unzip `portable/Backstage-0.1.2-portable-win-x64.zip` to a separate folder and run `Backstage.App.exe`; it shares `%LOCALAPPDATA%\Backstage` data (back it up first) and does not replace the installed app.
- Source rollback: `git revert` this mission's commits (`3f1f15a`, `ca48ae2`, and the docs-only results commit), or restore files from `backup/pre-performance-session-20261221/`. The backup also contains the pre-change docs and workflow.
- Before running the candidate, copy `%LOCALAPPDATA%\Backstage\config.json` to a safe place so the saved Pocket Remix path migration can be inspected and undone if needed.

## Final candidate delivery — Clone Hero performance bridge (2026-12-21, Windows PC)

- **Backstage:** branch `freebuff/6858ca9ba666716b4e18b315` adds CORS/`OPTIONS` handling to `GhostApiHost` (unblocks Electron/browser `ghost/v1` calls), updates `PerformanceBridgeTests`, and stores the Pocket Remix source package in `candidates/`. The existing `windows-candidate.yml` workflow builds `backstage-windows-candidate` on the branch (artifact on the branch run). The earlier `candidates/` folder from the lost Linux workspace was rebuilt from the new PRS commit; `responsive-source` and `Nektar-LX25-Final.json` were not touched or compared.
- **Pocket Remix Studio 2.8.0:** rebuilt on `jkillagen42-cell/Pocket-Remix-Studio` branch `feature/performance-bridge-2.8.0` (`faf0364`, `e4e7f03` on `4493c0c`): dynamic 1–15 original-stem mixer, `js/clone-hero-bridge.js`, Clone Hero Performance panel, routing/duplicate-playback guard, manual sync start + latency nudges, LX25+ Clone Hero profile, saved-profile migration, and `discoverGhostSession` fix. Windows x64 installer and portable exe are in the public pre-release `candidate-2.8.0-clonehero` and at `C:\workspace\Candidates\PocketRemixStudio-2.8.0\`.
- **Verified on this PC:** Backstage CORS focused tests 15 passed (earlier local run); PRS Node tests 47 passed; standalone Playwright E2E 7/7; Clone Hero E2E 9 sections; packaged `win-unpacked` smoke test passed. **Pending physical checks:** real Backstage↔Pocket Remix session, real Clone Hero charts/`.sng`/`currentsong.txt`, audible output and timing, Nektar LX25+ hardware, and installing the NSIS setup alongside existing installs.
- **Rollback:** close the candidates and start the existing `C:\workspace\PocketRemixStudio-Responsive\PocketRemixStudio.exe` and the previous Backstage executable; safe to delete `%LOCALAPPDATA%\Backstage\ghost\songs`.

## Live Windows qualification — 2026-12-22 (target PC)

- **Backup before changes:** `C:\workspace\Backups\pre-final-20261221-235943\` (Backstage data, Pocket Remix user data, Nektar export, `PocketRemixStudio-Responsive` app copy). Protected folders and `Nektar-LX25-Final.json` were not modified.
- **Launcher path cause:** desktop and Start Menu shortcuts run `%LOCALAPPDATA%\ProjectBackstage\current\Backstage.App.exe` (build `0.1.0+b1852bb`), which predates `PocketRemixLocator` and never saved the selected path. `BrowsePocketRemixExecutable` now also accepts `PocketRemixStudio.exe` and opens in the saved folder. The final candidate folder has `Start Backstage.lnk` and `Start-Backstage.cmd`.
- **Session record cause:** Backstage wrote PascalCase keys and Pocket Remix read camelCase only; the first real session start warned `No connection ... within 8 s`. Backstage now writes camelCase (reads both), and Pocket Remix accepts both via `desktop/ghost-session-record.cjs` (packaged). Real re-test: all session steps passed and Pocket Remix subscribed (`1 authenticated event-stream client`).
- **Single instance:** a second Backstage launch now exits quietly; repeated Start reports already running and does not launch duplicates.
- **Nektar LX25+:** Responsive dual-bank source (`fxBankKnob1`–`8`, `fxBankFader`, additive learning, bank-switch pickup reset, immediate response with soft takeover off) was ported into Pocket Remix 2.8.0 (`js/midi-profiles.js`, `js/midi-engine.js`, `js/app.js`). The exported `Nektar-LX25-Final.json` (34 overrides + keyboard zone 60–84) is a test fixture; `tests/node/nektar-dualbank.test.mjs` locks it.
- **Real tests (2026-12-22):** Backstage local `dotnet test Backstage.sln -c Release`: Core 221, Platform 22, UI 1 passed. Pocket Remix 2.8.0 branch `feature/performance-bridge-2.8.0` commit `2baa444`: 53 Node tests, E2E 7/7 + 9 sections, packaged smoke passed. Real session: start, authenticated connection, second Start no duplicates, Stop closed PRS and Clone Hero, removed token/session record, no stale processes.
- **Final folder:** `C:\workspace\Candidates\Final-20261222\` with `Backstage-0.1.3\Backstage.App.exe`, `PocketRemixStudio-2.8.0\PocketRemixStudio.exe`, `Start Backstage.lnk`, `Start-Backstage.cmd`, `README.md`, `SHA256SUMS.txt`.
- **Still pending physical checks:** Clone Hero songs folder currently has 0 song files (`PlayerData\Songs` empty), so real `.sng`/chart stem preparation, `currentsong.txt` export and audible playback/timing are untested. Nektar LX25+ hardware and FX-bank learning on hardware are untested here.
