# Project Backstage — Continuation Checkpoint

- Status: first-song flow draft is present and the .NET solution builds and passes its tests in CI for commit `92649a6` [CONFIRMED; GitHub Actions]. Manual UI and physical-device verification are still pending.
- Stack: .NET 8, WPF, SQLite, Velopack and xUnit. No new dependencies were added.
- The existing GitHub repository and its visibility remain unchanged.

## Current implementation

- The solution contains Core, Platform, CLI, WPF App, Core tests and Windows platform tests.
- The first-song UI draft includes Chorus Encore search, filters, paging, cancellation, `.sng` installation, a library scan, Clone Hero discovery/launch, and settings backup/restore.
- Safe download and `.sng` validation code includes synthetic regression tests.
- A Windows build/test and Ubuntu Core-test workflow exists. For commit `92649a6`, the Windows job (build, core tests and platform tests) and the Ubuntu `core-linux` job (core tests) passed [CONFIRMED; GitHub Actions]. The exact test counts were not read from the run logs.
- An experimental Ghost Performer core module (`Backstage.Core.GhostPerformer/`, `GHOST_PERFORMER.md`, `GhostPerformerTests.cs`) is present in the working tree. It has not yet been verified by CI.
- The remaining requested milestones—simulated device states, large-library responsiveness, update recovery, unified controller setup, and MIDI mapping—are not implemented.

## Verification boundary

- The solution builds and the core and platform tests pass in CI on Windows and the core tests pass in CI on Ubuntu for `92649a6` [CONFIRMED]. The WPF screens themselves have not been checked by a person or a UI test.
- No real chart or song asset is included in the repository. A live authorized chart install and Clone Hero scan have not been verified.
- The Rock Band 4 Jaguar and Xbox Wireless Adapter are the requested hardware target. Physical pairing, guitar input, and Nektar Impact LX25+ behavior remain unverified.
- Simulation must be clearly labelled as simulated; it cannot be used to claim physical compatibility.

## Continuation order

1. Verify and commit the experimental Ghost Performer core through CI before relying on it.
2. Implement simulated controller and adapter states with deterministic tests.
3. Keep large libraries responsive and measure synthetic-library behavior.
4. Add safe app-update recovery and rollback tests.
5. Unify controller setup while preserving Jaguar-specific guidance.
6. Implement MIDI Learn and saved MIDI-to-Clone Hero mappings; label the Nektar input path experimental until physically verified.
7. Commit and push the verified milestones to the existing repository. Publish a release only after the final release build and checks pass.

Issues #1–#9 and `ROADMAP.md` were reviewed as references for the existing foundation scope. CI results for `92649a6` are recorded above; physical checks, manual UI checks, live chart installs and releases remain unverified.