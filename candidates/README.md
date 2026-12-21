# Windows candidates — 2026-12-21

Isolated candidates for the Clone Hero performance bridge. Existing installations were not touched.

## Pocket Remix Studio 2.8.0 (Windows x64, unsigned)

Source commit: `jkillagen42-cell/Pocket-Remix-Studio` branch `feature/performance-bridge-2.8.0` at `e4e7f03`
(on top of `main` `4493c0c`). Built and smoke-tested on the Windows PC on 2026-12-21.

Direct downloads (public GitHub pre-release `candidate-2.8.0-clonehero`):

- Installer: <https://github.com/jkillagen42-cell/Pocket-Remix-Studio/releases/download/candidate-2.8.0-clonehero/Pocket-Remix-Studio-Setup-2.8.0-x64.exe>
- Portable exe: <https://github.com/jkillagen42-cell/Pocket-Remix-Studio/releases/download/candidate-2.8.0-clonehero/Pocket-Remix-Studio-Portable-2.8.0-x64.exe>
- Source ZIP: <https://github.com/jkillagen42-cell/Pocket-Remix-Studio/releases/download/candidate-2.8.0-clonehero/pocket-remix-studio-2.8.0-clonehero-source.zip>
- Patch from `4493c0c`: <https://github.com/jkillagen42-cell/Pocket-Remix-Studio/releases/download/candidate-2.8.0-clonehero/pocket-remix-studio-2.8.0-clonehero.patch>
- Checksums: <https://github.com/jkillagen42-cell/Pocket-Remix-Studio/releases/download/candidate-2.8.0-clonehero/SHA256SUMS.txt>

Release page: <https://github.com/jkillagen42-cell/Pocket-Remix-Studio/releases/tag/candidate-2.8.0-clonehero>

Local copies on this PC: `C:\workspace\Candidates\PocketRemixStudio-2.8.0\` (installer, portable exe,
`SHA256SUMS.txt`, `source\` ZIP and patch).

### Install and start (without replacing the working Pocket Remix install)

1. Do not overwrite `C:\workspace\PocketRemixStudio-Responsive`.
2. Portable test: copy `Pocket-Remix-Studio-Portable-2.8.0-x64.exe` to the candidate folder and run it.
3. Installer test: run `Pocket-Remix-Studio-Setup-2.8.0-x64.exe` and pick a separate install folder, or
   copy `release\win-unpacked` from a build to a separate folder and run `Pocket Remix Studio.exe`.
4. Start Backstage 0.1.3 candidate first, confirm the Ghost Performer loopback API is running, then
   start Pocket Remix 2.8.0. Open the **Clone Hero Performance** panel on the Remix view.
5. Choose **Live Remix Performance** only when Pocket Remix should play. Lower Clone Hero song and
   instrument music volumes to 0 in Clone Hero's own settings to avoid two audible copies.
6. Synchronization is manual: **Sync start**, **Pause Pocket Remix**, latency slider and nudges.
   There is no automatic clock and drift is not measured.

### Rollback

Close Pocket Remix 2.8.0 and start the existing `C:\workspace\PocketRemixStudio-Responsive\PocketRemixStudio.exe`
again. The candidate only adds `prs_clonehero_latency_v1` in local storage and keeps the old profiles
plus the new built-in `lx25-clonehero` profile. Backstage rollback: close the 0.1.3 candidate and start the
existing working Backstage executable; the safe-to-delete cache is `%LOCALAPPDATA%\Backstage\ghost\songs`.

## Backstage 0.1.3 (Windows x64)

The branch `freebuff/6858ca9ba666716b4e18b315` adds CORS/preflight headers to the `ghost/v1` host so
Pocket Remix Studio can call it from Electron and browser origins. Commit `67e13b2`. Built by the existing
GitHub Actions workflow `windows-candidate.yml` (run `50890274945`: 220 Core tests and 22 Windows platform
tests passed). Direct downloads (public pre-release `candidate-0.1.3-clonehero`):

- Installer: <https://github.com/jkillagen42-cell/Project-Backstage-an-all-in-one-companion-for-Clone-Hero/releases/download/candidate-0.1.3-clonehero/BackstageStudio-Setup-0.1.3.exe>
- Portable ZIP: <https://github.com/jkillagen42-cell/Project-Backstage-an-all-in-one-companion-for-Clone-Hero/releases/download/candidate-0.1.3-clonehero/Backstage-0.1.3-portable-win-x64.zip>
- Checksums: <https://github.com/jkillagen42-cell/Project-Backstage-an-all-in-one-companion-for-Clone-Hero/releases/download/candidate-0.1.3-clonehero/BACKSTAGE-0.1.3-SHA256SUMS.txt>

Release page: <https://github.com/jkillagen42-cell/Project-Backstage-an-all-in-one-companion-for-Clone-Hero/releases/tag/candidate-0.1.3-clonehero>

Local copies on this PC: `C:\workspace\Candidates\Backstage-0.1.3-cors-20261221\`. The workflow artifact
`backstage-windows-candidate` is also attached to run `50890274945`. Keep `C:\workspace\Backstage-Working-Checkpoint-20261221-073730`,
`C:\workspace\Candidates\Backstage-0.1.3` and `settings\Nektar-LX25-Final.json` untouched. Rollback is
closing the candidate and starting the previous Backstage executable; `%LOCALAPPDATA%\Backstage` data is shared.

## Checksums (source package)

See [SHA256SUMS.txt](SHA256SUMS.txt) in this folder (same hashes as the release `SHA256SUMS.txt`).

## Not yet verified (physical checks pending)

Real Backstage session on the target PC with the real `responsive-source` build, real Clone Hero charts
and `.sng` files, Clone Hero `currentsong.txt` export, real audio output and latency, Nektar LX25+
hardware with all 35 learned mappings in `Nektar-LX25-Final.json`, and Clone Hero/Pocket Remix timing.
The preserved `responsive-source` folder was not compared in this pass.
