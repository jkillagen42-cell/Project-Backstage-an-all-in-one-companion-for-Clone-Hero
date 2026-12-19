# Project Backstage — Continuation Checkpoint

- Status: first-song flow draft is present; build and test verification are pending.
- Stack: .NET 8, WPF, SQLite, Velopack and xUnit. No new dependencies were added.
- The existing GitHub repository and its visibility remain unchanged.

## Current implementation

- The solution contains Core, Platform, CLI, WPF App, Core tests and Windows platform tests.
- The first-song UI draft includes Chorus Encore search, filters, paging, cancellation, `.sng` installation, a library scan, Clone Hero discovery/launch, and settings backup/restore.
- Safe download and `.sng` validation code includes synthetic regression tests.
- A Windows build/test and Ubuntu Core-test workflow exists. It has not run yet.
- The remaining requested milestones—simulated device states, large-library responsiveness, update recovery, unified controller setup, and MIDI mapping—are not implemented.

## Verification boundary

- No CI result or successful application build is available yet.
- No real chart or song asset is included in the repository. A live authorized chart install and Clone Hero scan have not been verified.
- The Rock Band 4 Jaguar and Xbox Wireless Adapter are the requested hardware target. Physical pairing, guitar input, and Nektar Impact LX25+ behavior remain unverified.
- Simulation must be clearly labelled as simulated; it cannot be used to claim physical compatibility.

## Continuation order

1. Finish and verify the first-song flow; address CI failures before proceeding.
2. Implement simulated controller and adapter states with deterministic tests.
3. Keep large libraries responsive and measure synthetic-library behavior.
4. Add safe app-update recovery and rollback tests.
5. Unify controller setup while preserving Jaguar-specific guidance.
6. Implement MIDI Learn and saved MIDI-to-Clone Hero mappings; label the Nektar input path experimental until physically verified.
7. Commit and push the verified milestones to the existing repository. Publish a release only after the final release build and checks pass.

Issues #1–#9 and `ROADMAP.md` were reviewed as references for the existing foundation scope. No physical checks, release, or verified test results are claimed.