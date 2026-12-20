# Project Backstage — Continuation Checkpoint

- Status: the newest pushes (`73a06ad` Backstage, `50c8775` Pocket Remix Studio) were waiting for CI when this checkpoint was written; the last confirmed CI pass is `46807c1` (Windows build, core and platform tests; Ubuntu core tests) [CONFIRMED; GitHub Actions]. Manual UI and physical-device verification are still pending.
- The Pocket Remix Studio desktop CI run on `50c8775` did not start: GitHub Actions reported failed billing ("recent account payments have failed or your spending limit needs to be increased"). This is a repository-owner blocker; fix it in GitHub's Billing settings and rerun [CONFIRMED; GitHub Actions].
- The Ghost Performer loopback API host, client, CLI command and Ghost Performer screen are verified by CI at `46807c1` [CONFIRMED].
- The Pocket Remix Studio ghost/v1 client lives in the separate UNLICENSED Pocket Remix repository (commit `0de7bcf`); its CI was still running when this checkpoint was written [pending].
- Stack: .NET 8, WPF, SQLite, Velopack and xUnit. No new dependencies were added (XInput is a Windows P/Invoke; WMI uses the existing System.Management; the loopback host uses TcpListener and Channels from the shared framework).
- The existing GitHub repository and its visibility remain unchanged.

## Current implementation

- The solution contains Core, Platform, CLI, WPF App, Core tests and Windows platform tests.
- The first-song UI draft includes Chorus Encore search, filters, paging, cancellation, `.sng` installation, a library scan, Clone Hero discovery/launch, and settings backup/restore.
- Safe download and `.sng` validation code includes synthetic regression tests.
- A Windows build/test and Ubuntu Core-test workflow exists. For commit `2deb995` the Windows job (build, core tests and platform tests) and the Ubuntu `core-linux` job (core tests) passed [CONFIRMED; GitHub Actions]. The exact test counts were not read from the run logs.
- The selected Ghost Performer architecture is independent apps with a documented loopback-only local API [PROPOSED; `GHOST_PERFORMER.md`]. The experimental core module (`Backstage.Core.GhostPerformer/`, `GhostPerformerTests.cs`), the in-process `ghost/v1` snapshot contract (`GhostPerformanceSession`) and the `ghost-lab` CLI command are verified by CI at `2deb995`.
- The simulated controller and adapter lab (`SimulatedHardware.cs`, `SimulatedHardwareTests.cs`) is verified by CI at `2deb995`. All of its states and mappings are labelled simulated. It now also models the Jaguar pickup switch and a duplicate-input fault.
- The progress/cancellable library scan, synthetic-library benchmark harness and update recovery journal are verified by CI at `870d034` on Windows and Linux. MIDI qualification groundwork (`GhostMidiLab.cs`) is verified by CI at `2deb995` on Windows and Linux.
- The unified Controller Center (after `2deb995`, CI-passed at `78bd5c8`) replaces Controller Setup: `ControllerCenter.cs` rules (health checks, pairing wizard, native-versus-legacy advice, mapping recommendations, Jaguar firmware guidance, repair plan with confirmation flags, duplicate-input detection, software latency estimate, saved profiles with simulated reconnect restore, XInput decoding), `WindowsControllerProbe` (read-only WMI/registry probe for both adapter IDs, driver, services `mt7612US`/`xboxgip`/`XboxGipSvc`, paired controller, legacy tools and MIDI devices), `XInputProbe` (live read of the mapper's virtual Xbox 360 controller), `ControllerRepairRunner`, `ControllerCenterTests` and `WindowsControllerProbeTests`, the Controller Center WPF page and `controller-center` CLI command. CI at `78bd5c8` passed on Windows and Linux; physical checks and manual UI checks remain pending.
- Commit `98053fa` (Backstage) added real Windows MIDI discovery through winmm (`WindowsMidiProbe`), the `MidiInputMonitor`/`MidiInputPort` live input path, adapter-driver health fixes and `XInputProbe.TryReadRaw`; commit `ae7705e` added the Performance Session section (`UnifiedSession.cs` codec/store, readiness checklist, saved presets), the Pocket Remix Studio section with a one-click launch, the `GhostSessionStore` discovery record and documentation. Commit `3f864a6` added the Windows installation candidate workflow; commit `73a06ad` added `PHYSICAL_QUALIFICATION.md`. None of these were built or test-run in this workspace; CI on them is pending [UNVERIFIED].
- The Ghost Performer loopback API host (`GhostApiHost.cs`: `127.0.0.1` only, per-run token file, `GET /ghost/v1/state`, `GET /ghost/v1/events` SSE, `POST /ghost/v1/clock/anchor`, `POST /ghost/v1/route/claim`, `POST /ghost/v1/midi/intent`), `GhostApiClient`, `GhostApiHostTests.cs`, `Backstage.Cli ghost-host` and the Backstage Ghost Performer screen are verified by CI at `46807c1`. When the host starts it publishes `%LOCALAPPDATA%\Backstage\ghost\session.json` (CI pending). Pocket Remix Studio's desktop shell reads that record through `desktop:ghost-session` (commit `50c8775`); this link is untested against the real desktop app [EXPERIMENTAL]. The Windows/Linux audio capture adapters are not built yet.
- The remaining requested work: automatic real-device MIDI reconnect, the coordinated two-app bootstrapper, capture adapters, installer qualification, the Pocket Remix CI rerun after the billing fix, and physical hardware qualification.

## Verification boundary

- The solution builds and the core and platform tests pass in CI on Windows and the core tests pass in CI on Ubuntu for `46807c1` [CONFIRMED]. The WPF screens themselves have not been checked by a person or a UI test, including the Controller Center and Ghost Performer screens at 1080p/1440p and Windows display scaling.
- The Pocket Remix Studio ghost/v1 client is in the separate UNLICENSED repository (commit `0de7bcf`); its CI was still running when this checkpoint was written [pending]. It is not wired into the Pocket Remix UI or MIDI engine yet.
- No real chart or song asset is included in the repository. A live authorized chart install and Clone Hero scan have not been verified.
- The Rock Band 4 Jaguar and Xbox Wireless Adapter are the requested hardware target. Physical pairing, guitar input, firmware state, the XInput live path and Nektar Impact LX25+ behavior remain unverified.
- Audio capture adapters, gameplay synchronization and real Pocket Remix compatibility runs are unverified; tests use synthetic audio and a simulated client only.
- Simulation must be clearly labelled as simulated; it cannot be used to claim physical compatibility.
- The Velopack installed-app update, abrupt process kill and real v0.1.0 to v0.1.1 release path remain unverified; the update recovery journal logic is tested with synthetic files only.

## Continuation order

1. Verify and commit the experimental Ghost Performer core through CI before relying on it.
2. Build the loopback local API host and contract tests with a simulated client.
3. Add the Backstage Ghost Performer screen and keyboard/scale checks.
4. Build, test and fix the Ghost Performer loopback host, client, CLI and screen in CI; do not claim it passed until CI runs on a commit that contains it.
5. Keep large libraries responsive and measure synthetic-library behavior.
6. Add safe app-update recovery and rollback tests.
7. Physically check the Jaguar, adapter, driver/service readout (including `XboxGipSvc`), pairing wizard, firmware guidance, XInput live test and Nektar LX25+ on the target PC; also check the screens at 1080p/1440p and Windows scaling.
8. Add Windows/Linux capture adapters, a Pocket Remix Studio ghost/v1 client in its own repository, virtual MIDI end-to-end runs and physical hardware qualification; label the Nektar/Jaguar/game path unverified until tested.
9. Commit and push the verified milestones to the existing repository when authorized. Publish a release only after the final release build and checks pass.

Issues #1–#9 and `ROADMAP.md` were reviewed as references for the existing foundation scope. CI results for `46807c1` are recorded above; physical checks, manual UI checks, live chart installs and releases remain unverified.