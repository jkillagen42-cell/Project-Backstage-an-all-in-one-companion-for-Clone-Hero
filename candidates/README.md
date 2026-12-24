# Windows candidates — Clone Hero performance bridge (updated 2026-12-24)

Isolated candidates for the Clone Hero performance bridge. Existing installations were not touched.

> **2026-12-24 update:** The Pocket Remix candidate branch now includes the reconnect fix
> (`d7e7d15`): the bridge rediscovers a restarted Backstage session instead of staying in
> `ConnectionLost`. A rebuilt Windows candidate is in
> `C:\workspace\Candidates\Qualified-20261224\PocketRemixStudio-2.8.0-reconnect\`
> (`Pocket Remix Studio.exe`, portable exe, SHA256SUMS, patch) and the Backstage config points
> to it. Full results: `QUALIFICATION-20261224.md`. No stable release was published; existing
> pre-release assets under `candidate-2.8.0-clonehero` remain the previous build.

## Pocket Remix Studio 2.8.0 (Windows x64, unsigned)

Source commit: `jkillagen42-cell/Pocket-Remix-Studio` branch `feature/performance-bridge-2.8.0` at `d7e7d15`
(reconnect fix on top of `2baa444`, on top of `main` `4493c0c`). The first Windows build was
smoke-tested on 2026-12-22; the reconnect rebuild was qualified on 2026-12-24.

Direct downloads (public GitHub pre-release `candidate-2.8.0-clonehero`):

- Installer: <https://github.com/jkillagen42-cell/Pocket-Remix-Studio/releases/download/candidate-2.8.0-clonehero/Pocket-Remix-Studio-Setup-2.8.0-x64.exe>
- Portable exe: <https://github.com/jkillagen42-cell/Pocket-Remix-Studio/releases/download/candidate-2.8.0-clonehero/Pocket-Remix-Studio-Portable-2.8.0-x64.exe>
- Source ZIP: <https://github.com/jkillagen42-cell/Pocket-Remix-Studio/releases/download/candidate-2.8.0-clonehero/pocket-remix-studio-2.8.0-clonehero-source.zip>
- Patch from `4493c0c`: <https://github.com/jkillagen42-cell/Pocket-Remix-Studio/releases/download/candidate-2.8.0-clonehero/pocket-remix-studio-2.8.0-clonehero.patch>
- Checksums: <https://github.com/jkillagen42-cell/Pocket-Remix-Studio/releases/download/candidate-2.8.0-clonehero/SHA256SUMS.txt>

Release page: <https://github.com/jkillagen42-cell/Pocket-Remix-Studio/releases/tag/candidate-2.8.0-clonehero>

Local copies on this PC: `C:\workspace\Candidates\Qualified-20261224\` (reconnect rebuild
`PocketRemixStudio-2.8.0-reconnect\Pocket Remix Studio.exe`, portable
`Pocket-Remix-Studio-Portable-2.8.0-reconnect-x64.exe`, `SHA256SUMS.txt` and
`Pocket-Remix-Studio-2.8.0-reconnect.patch`); the previous build remains in
`C:\workspace\Candidates\PocketRemixStudio-2.8.0\` and
`C:\workspace\Candidates\Final-20261222\PocketRemixStudio-2.8.0\` for rollback.

### What changed on 2026-12-24

- **Reconnect after a Backstage session restart:** `createGhostReconnectController` in
  `js/ghost-client.js` retries session discovery every 3 s without overlapping ticks and
  stops once connected; `js/app.js` starts it at startup. This fixes Pocket Remix staying in
  `ConnectionLost` after Backstage Stop/Start published a new loopback URL and token.
  `tests/node/ghost-reconnect.test.mjs` adds 3 focused regression tests; the full Node suite
  is 56 passed, 0 failed. Rebuilt with `npm run dist:win` and qualified on this PC.

### What changed on 2026-12-22

- **Responsive Nektar LX25+ dual-bank MIDI changes ported:** `fxBankKnob1`–`fxBankKnob8` and an
  optional `fxBankFader` control group ("FX bank (Mixer button)"), additive bank learning, a pickup
  reset when the hardware bank (Inst ↔ Mixer) changes, `lastKnobBank` in the MIDI snapshot, and an
  unchanged first-CC response with soft takeover off. `tests/fixtures/Nektar-LX25-Final.json` (34
  learned overrides plus keyboard zone 60–84) and `tests/node/nektar-dualbank.test.mjs` lock it.
- **Backstage session record compatibility:** accepts both camelCase (`protocol`, `baseUrl`,
  `tokenFile`) and PascalCase (`Protocol`, `BaseUrl`, `TokenFile`) records via
  `desktop/ghost-session-record.cjs`, which is included in the packaged app. This fixed real
  auto-discovery (`Connected: 1 authenticated event-stream client(s) subscribed`).
- **Running totals:** 53 Node tests pass; standalone Playwright E2E 7/7; Clone Hero E2E 9 sections;
  packaged Electron smoke test passed (app 2.8.0, `ghostPanel`, 3 routing options, manual-sync note,
  4 default strips, 5 MIDI profiles).

### Install and start (without replacing the working Pocket Remix install)

1. Do not overwrite `C:\workspace\PocketRemixStudio-Responsive`.
2. Easiest: double-click `C:\Users\ilike\Desktop\Backstage.lnk` (target
   `C:\workspace\Candidates\Final-20261222\Backstage-0.1.3\Backstage.App.exe`), then click
   **Start Performance Session** in Backstage. Backstage reads `PocketRemixExecutable` from
   `%LOCALAPPDATA%\Backstage\config.json` (saved to the `Qualified-20261224` rebuild).
3. Manual start: run `Pocket Remix Studio.exe` from
   `C:\workspace\Candidates\Qualified-20261224\PocketRemixStudio-2.8.0-reconnect\`, or run
   the previous build in `C:\workspace\Candidates\Final-20261222\PocketRemixStudio-2.8.0\`
   for rollback.
4. Choose **Live Remix Performance** only when Pocket Remix should play. Lower Clone Hero song and
   instrument music volumes to 0 in Clone Hero's own settings to avoid two audible copies.
5. Synchronization is manual: **Sync start**, **Pause Pocket Remix**, latency slider and nudges.
   There is no automatic clock and drift is not measured.

### Rollback

Close Pocket Remix 2.8.0 and start the existing `C:\workspace\PocketRemixStudio-Responsive\PocketRemixStudio.exe`
again. The candidate keeps the old profiles plus the new built-in `lx25-clonehero` profile and the
`prs_clonehero_latency_v1` local-storage key. Backstage rollback: close the candidate and start the
previous Backstage executable; safe to delete `%LOCALAPPDATA%\Backstage\ghost\songs`.

## Backstage 0.1.3 (Windows x64)

Branch `freebuff/6858ca9ba666716b4e18b315` adds: CORS/preflight on the authenticated loopback `ghost/v1`
host; camelCase `ghost/session.json` (still reads PascalCase); Browse accepts `Pocket Remix Studio.exe`
and `PocketRemixStudio.exe` and opens in the saved folder; a second launch exits quietly.

Direct downloads (public pre-release `candidate-0.1.3-clonehero`):

- Portable ZIP: <https://github.com/jkillagen42-cell/Project-Backstage-an-all-in-one-companion-for-Clone-Hero/releases/download/candidate-0.1.3-clonehero/Backstage-0.1.3-portable-win-x64.zip>
- Checksums: <https://github.com/jkillagen42-cell/Project-Backstage-an-all-in-one-companion-for-Clone-Hero/releases/download/candidate-0.1.3-clonehero/BACKSTAGE-0.1.3-SHA256SUMS.txt>

Release page: <https://github.com/jkillagen42-cell/Project-Backstage-an-all-in-one-companion-for-Clone-Hero/releases/tag/candidate-0.1.3-clonehero>

Local copies on this PC: `C:\workspace\Candidates\Final-20261222\Backstage-0.1.3\Backstage.App.exe` and
`C:\workspace\Candidates\Backstage-0.1.3-cors-20261221\`. The corrected desktop shortcut
`C:\Users\ilike\Desktop\Backstage.lnk` (and `Backstage Studio.lnk`, Start Menu `Backstage.lnk`)
now targets this candidate executable. Keep `C:\workspace\Backstage-Working-Checkpoint-20261221-073730`,
`C:\workspace\Candidates\Backstage-0.1.3` and `settings\Nektar-LX25-Final.json` untouched.

Local verification on 2026-12-22: `dotnet test Backstage.sln -c Release` 221 Core + 22 Platform + 1 UI
passed. Real one-click session: all steps passed, Ghost API validated on `127.0.0.1`, Pocket Remix
launched from the final candidate and connected, Clone Hero v1.1 launched, second Start did not launch
duplicates, Stop closed both apps gracefully and removed the token and session record.

Local verification on 2026-12-24: clean start from the desktop shortcut launched the reconnect rebuild
in `Qualified-20261224`, all steps passed, one authenticated Ghost client connected, and Stop closed
session-owned Clone Hero and Pocket Remix gracefully and removed the token and session record. Folder,
`.sng` and mixdown playback were measured with WASAPI loopback; mute/solo, FX, pause, manual Sync start,
latency/nudges and duplicate-playback guard passed. Edit `config.json` only while Backstage is closed;
a running instance rewrites it from memory on Stop. Full details in `QUALIFICATION-20261224.md`.

## Backup and remaining physical checks

- Pre-change backups: `C:\workspace\Backups\pre-final-20261221-235943\` (Backstage data, Pocket Remix
  user data, Nektar export, `PocketRemixStudio-Responsive` app copy) and
  `C:\workspace\Backups\pre-qualification-20261224\config-before-reconnect-candidate.json`.
- 2026-12-24 confirmed on this PC: real folder/`.sng` preparation and playback, per-stem controls,
  FX, manual timing controls, loopback audio measurements, reconnect, clean start and graceful stop,
  and Nektar detection plus one real hardware CC event (other mapped controls via the app simulator).
- Remaining physical checks: human listening check on the output device; physical Nektar controls
  and Inst/Mixer bank switching; Jaguar guitar pairing/gameplay and simultaneous guitar + Nektar use.
- Real limitation: automatic synchronization is not available because Clone Hero exposes metadata but
  not playback position/transport; manual synchronization remains the supported option.
