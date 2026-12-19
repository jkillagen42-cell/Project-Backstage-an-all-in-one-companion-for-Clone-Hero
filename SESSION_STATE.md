# SESSION_STATE.md — Checkpoint

- Date: 2026-12-19
- Status: **PAUSED** by user request while other projects finish.
- Rule: do not start new work until the user says **"Resume Project Backstage."**
- Repository: `https://github.com/jkillagen42-cell/Project-Backstage-an-all-in-one-companion-for-Clone-Hero` (branch `main`).

---

## 1. Current phase and progress

| Phase | State |
| --- | --- |
| Phase 0 — Research and planning | Complete. Documents and issues pushed. |
| Phase 1 — Foundation and hardware validation | **In progress, paused early.** Clone Hero setup is done and launch-verified. Backup and data preservation are done. The .NET application has **not** been started: no source files were created before the pause. |

Rough Phase 1 progress: about 15–20 %. No application code exists yet.

---

## 2. Completed tasks (this session)

| # | Task | Result |
| --- | --- | --- |
| 1 | Synced the repository | Local `main` was at `5d35191`; no remote changes. |
| 2 | Read Phase 0 docs, AGENTS.md, issues and milestones | Done. Phase 1 issues are #1–#9 under milestone M1 (#2). |
| 3 | Backed up the old Clone Hero installation and data | Backup folder: `%LOCALAPPDATA%\Backstage\backups\clonehero\2026-12-19-pre-v1.1\` with `game-v1.0.0.4080\` (553 MB), `Documents-CloneHero\`, `LocalLow-CloneHero\`, `settings.ini.sha256`. |
| 4 | Downloaded Clone Hero v1.1.0.6169 (official Windows x64 zip) | File: `%TEMP%\backstage-ch\CloneHero-Win-x64.zip`, 906,528,655 bytes. SHA-1 `cc93fac2bac76dc22395701f46d074acd35e99f6` **matches** the published SHA-1. SHA-256 recorded: `d256b0a2278ae9104f6b8b9aff973ba7b9cabb65a15aabe57c84052718842f5a`. |
| 5 | Extracted the new build | `C:\Games\CloneHero-v1.1.0.6169\` (standalone zip, portable mode). Old install in `C:\Program Files\Clone Hero\` was **not** changed. |
| 6 | Verified that Clone Hero v1.1.0.6169 launches | Process ran for 22 s: title `Clone Hero`, about 499 MB, responding. Closed cleanly by the check. `Player.log` shows Direct3D 11 on RTX 3060 Ti and WASAPI audio. |
| 7 | Preserved old settings, songs and custom content | First run created `PlayerData\` and `GameData\` in the new game folder (portable mode). Copied `Documents\Clone Hero\settings.ini` to `PlayerData\settings.ini` (SHA-256 match: `7116b088…`). Copied `Songs\` and `Custom\` (both empty) into `PlayerData\`. The old `LocalLow` folder had **no** `scoredata.bin` and no profiles. |
| 8 | Saved a first-run template | `PlayerData.firstrun-template\` inside the new game folder (extra copy, not game data). |
| 9 | Research probes for the app (no code written) | Chorus Encore API, `.sng` header/metadata, Velopack rollback API, `vpk` CLI 1.2.161 (installed to `%TEMP%\dotnet-tools\vpk.exe`, outside the repo). |

---

## 3. Pending tasks (Phase 1, not started)

### 3.1 Clone Hero setup (remaining)
- Re-launch v1.1.0.6169 after the settings copy and confirm the old `settings.ini` is accepted or migrated (Q: mode/preservation check). `PlayerData\settings.ini` is the old v1.0 file (1,776 bytes); v1.1 also has `settings_schema.json`.
- Confirm the game still starts with a chart installed in `PlayerData\Songs` (after the install test).

### 3.2 Guitar connection (hardware blocked)
- Adapter was **not present** at every check (`USB\VID_045E&PID_02FE\425264`, status `Unknown`). No guitar was seen.
- Needs the user to: plug the Xbox Wireless Adapter into a USB port, turn on the guitar, press sync on the adapter, hold sync on the guitar. Then run the checks.
- Then confirm: adapter status `OK`, paired-device name/PnP ID, exact guitar model (Stratocaster or Jaguar — ask the user), and native mapping in Clone Hero v1.1's controller mapper (Q2, Q3, Q4).

### 3.3 Application foundation (not started)
- Create `NuGet.config` (the PC has only an offline NuGet source; add `https://api.nuget.org/v3/index.json`).
- Create `Directory.Build.props`, `Backstage.sln`, and projects:
  - `src/Backstage.Core` (net8.0): Chorus Encore client + rate limiter, download service (HTTPS only, SHA-256, size limit, temp files), `.sng` metadata reader/validator, file-name sanitiser, SQLite store (`Microsoft.Data.Sqlite`), settings store (`config.json`), chart install service, library scanner, diagnostics rules, release/rollback selection logic.
  - `src/Backstage.Platform` (net8.0-windows): `GameLocator` (registry + `C:\Games\*` + version.json + portable/typical data dirs + INI song paths), `WindowsDeviceProbe` (System.Management 8.0.0, WMI `Win32_PnPEntity`), `GameLauncher`, Clone Hero settings backup zip, Velopack update service.
  - `src/Backstage.App` (net8.0-windows WPF, self-contained win-x64 publish): CommunityToolkit.Mvvm 8.4.2, Velopack 1.2.161; custom `Program.Main` with `VelopackApp.Build().Run()` + `<StartupObject>`; six sections: Home, Discover, My Library, Guitar Setup, Settings, Update Centre; backstage theme (deep aubergine, velvet red, gold, cream); icon to generate in `Assets\backstage.ico`.
  - `src/Backstage.Cli` (net8.0-windows): `detect`, `diagnostics`, `search <text>`, `install <md5>`, `library`, `update-check`, `version`.
  - `tests/Backstage.Core.Tests` (xunit 2.9.3, xunit.runner.visualstudio 2.8.2, Microsoft.NET.Test.Sdk 17.12.0): fake `HttpMessageHandler`, synthetic `.sng` builder, temp folders.
- Planned package IDs: `ProjectBackstage` (Velopack installs to `%LOCALAPPDATA%\ProjectBackstage`; Backstage data stays in `%LOCALAPPDATA%\Backstage` so updates keep settings and songs).

### 3.4 Song discovery prototype (not started)
- Real search UI and CLI, filters (text, instrument, difficulty, genre, year, hide issues), result cards with album art, difficulty, genre, download availability.
- Test one authorised chart download and safe install into `PlayerData\Songs`.
- CLI test then verify Clone Hero still launches with the chart present (and check for `scorestats.json`, Q6).

### 3.5 Distribution (not started)
- `vpk pack --packId ProjectBackstage --packVersion 0.1.0 --mainExe Backstage.App.exe --shortcuts Desktop,StartMenu` (verify exact flags with `vpk pack --help`).
- Run the installer, check desktop shortcut, verify update check from the installed app.
- Push release assets (`*-Setup.exe`, `*-full.nupkg`, `releases.win.json`, etc.) to GitHub Releases; add `SHA256SUMS.txt`.
- Update verification and rollback: Velopack `GithubSource`; rollback with `IUpdateSource.GetReleaseFeed` → pick `VelopackAssetType.Full` with version < current → `new UpdateInfo(asset, isDowngrade: true)` → `DownloadUpdatesAsync` → `ApplyUpdatesAndRestart`. Optional full test: release v0.1.1 and confirm update + rollback on the installed app.

### 3.6 Verification and GitHub updates (not started)
- Run unit tests and CLI end-to-end checks.
- Update `RESEARCH.md` (answer Q1–Q8; add Phase 1 facts below), `README.md`, `ROADMAP.md`, `ARCHITECTURE.md`, `SECURITY.md` (new dependencies), `CHANGELOG.md`, `AGENTS.md`.
- Close issues #1–#9 as they complete; update milestone M1 (#2); comment hardware-limited items (#3, #9, #17/#19 if relevant).

---

## 4. Verified findings from this session

### Environment [CONFIRMED — observed]
- .NET SDK **11.0.100** is installed; .NET **8.0.34** runtime and WindowsDesktop runtime 8.0.x exist. Target `net8.0` / `net8.0-windows` on SDK 11 (restore pulls net8 targeting packs).
- Current user is **not** administrator. Do not use `Program Files` for writes; use `C:\Games\...` and `%LOCALAPPDATA%`.
- Disk free on `C:` at start: 42 GB (96 % used).
- `dotnet nuget list source` shows only "Microsoft Visual Studio Offline Packages". A repo `NuGet.config` with nuget.org is required for restore and tools.
- NuGet versions confirmed to exist: CommunityToolkit.Mvvm 8.4.2, Microsoft.Data.Sqlite 8.0.34, System.Management 8.0.0, Velopack 1.2.161, xunit 2.9.3, xunit.runner.visualstudio 4.0.2 (2.8.2 assumed safe), Microsoft.NET.Test.Sdk 18.13.0 (17.12.0 assumed safe).
- Tool installed outside repo: `%TEMP%\dotnet-tools\vpk.exe` (vpk 1.2.161).

### Clone Hero [CONFIRMED — observed]
- Official Windows asset for v1.1.0.6169 is `CloneHero-Win-x64.zip` from `clonehero-game/releases` tag `v1.1.0.6169-final`; it extracts to a `Windows - Standalone/` folder (portable, no installer).
- First run creates `PlayerData\` (settings.ini, settings_schema.json, Logs) and `GameData\` beside `Clone Hero.exe` → **portable mode**.
- Game version is in `Clone Hero_Data\version.json` → `{ "version": "v1.1.0.6169-final", "hash": "..." }`. The exe `FileVersion` is the Unity version (`2021.3.45.8976527`) — do **not** use it for the game version.
- Launch verified on the RTX 3060 Ti with Direct3D 11 and WASAPI; process title "Clone Hero"; about 499 MB RAM after load.

### Chorus Encore API v1 [CONFIRMED — live probes, 2026-12-19]
- `POST https://api.enchor.us/v1/search` returns **HTTP 201** with body keys: `found`, `out_of`, `page`, `data`, `search_time_ms`.
- Result fields include: `name`, `artist`, `album`, `genre`, `year` (string), `charter`, `song_length`, `albumArtMd5`, `md5`, `chartHash`, `chartId`, `diff_guitar` (-1 = none, 0–6 tier), `diff_bass`, `diff_drums`, `diff_keys`, `diff_guitarghl`, `hasVideoBackground`, `modifiedTime`, `folderIssues`, `metadataIssues`, `chartName`, `chartAlbum`, etc.
- `notesData` fields: `instruments`, `drumType`, `hasSoloSections`, `hasLyrics`, `hasVocals`, `hasForcedNotes`, `hasTapNotes`, `hasOpenNotes`, `has2xKick`, `hasFlexLanes`, `chartIssues` (array, empty when clean), `noteCounts`, `maxNps` (`{instrument, difficulty, nps, time}`), `trackHashes`, `tempoMapHash`, `tempoMarkerCount`, `effectiveLength`.
- Advanced search (`/v1/search/advanced`): `year` (and other text fields) **must include `exact` and `exclude` booleans**; `{ "value": "2005" }` alone returns HTTP 400. Working example: `{"instrument":"guitar","difficulty":"expert","year":{"value":"2005","exact":false,"exclude":false},"page":1,"per_page":2,"source":"api"}` → 201, `found` 1971. `hasIssues:false` works (58,234 found for guitar/expert).
- `GET https://files.enchor.us/<md5>.sng` works (Pathkeeper `78ae689b179ce07dac4d1b8acfcaded4` → HTTP 200, 3,953,166 bytes).
- Search with `"search": "*"` returns newest charts; `per_page` up to 250.

### `.sng` format [CONFIRMED — spec + real file bytes]
- Bytes 0–5: `SNGPKG` (hex `53 4E 47 50 4B 47`). Bytes 6–9: version `uint32` = 1. Bytes 10–25: 16-byte mask. Offset 26: metadata length `uint64` (M). Offset 34: metadata count `uint64`. Then pairs: `int32` key length, UTF-8 key, `int32` value length, UTF-8 value (e.g. `name`, value `Pathkeeper`). Offset `34 + M`: file index length, count, entries. Metadata can be read without unpacking even though file data is masked.
- Validation baseline: magic + version 1 + sane metadata length/count within file length + `name` key present.

### Velopack [CONFIRMED — docs]
- WPF needs custom `Program.Main` calling `VelopackApp.Build().Run()` before `App.Run()`, plus `<StartupObject>` in the csproj (sample `velopack/samples/CSharpWpf`).
- Rollback: use `AllowVersionDowngrade = true` for downgrade checks, or exact-version: `IUpdateSource.GetReleaseFeed(logger, appId, channel)` → find `VelopackAsset` with `Type == VelopackAssetType.Full` → `new UpdateInfo(asset, isDowngrade)` → `DownloadUpdatesAsync` → `ApplyUpdatesAndRestart`. Explicit apply is required for downgrades.
- `vpk pack` flags seen in help: `--packId/-u`, `--packVersion/-v`, `--packDir/-p`, `--mainExe/-e`, `--packTitle`, `--packAuthors`, `--icon/-i`, `--shortcuts`, `--releaseNotes`, `--outputDir/-o`, `--delta`, `--channel/-c`. `vpk upload github` exists (`--repoUrl --token --publish --merge`).

### Hardware (still blocked)
- Xbox Wireless Adapter not present in `Get-PnpDevice -PresentOnly` and WMI-era checks; only "XBOX Synthetic Gamepad Bus" and "Steam Xbox Controller Enhanced Features Driver" appeared. Guitar model detection patterns are unverified.

---

## 5. Unverified findings and open questions

| Item | Status |
| --- | --- |
| Old v1.0 `settings.ini` accepted in v1.1 portable `PlayerData` | UNVERIFIED — needs re-launch and check. |
| Guitar model PnP name/ID after pairing; adapter `OK` status | UNVERIFIED — adapter not plugged in. |
| Native RB4 mapping (frets, strum, whammy, tilt) in v1.1 on this PC | UNVERIFIED — no hardware. |
| `scorestats.json` per play (Q6) | UNVERIFIED. |
| Rescan without clicks / CLI options (Q7) | UNVERIFIED. |
| Chorus Encore `year` filter as decade range; preview permission (Q8, Q9) | UNVERIFIED (year substring works for a single year). |
| RB4InstrumentMapper beside Clone Hero v1.1 (Q10) | UNVERIFIED. Not needed for the native path. |
| Velopack actual update + rollback on an installed build | NOT BUILT / NOT TESTED. |
| Exact `xunit.runner.visualstudio` and `Microsoft.NET.Test.Sdk` versions that restore | UNVERIFIED. |
| Which model guitar the user owns (Stratocaster or Jaguar) | NOT ANSWERED — ask on resume. |

---

## 6. Current installation paths

| Item | Path |
| --- | --- |
| Old Clone Hero install (v1.0.0.4080-final, Typical, untouched) | `C:\Program Files\Clone Hero\Clone Hero.exe` |
| Old Clone Hero user data (untouched) | `C:\Users\ilike\Documents\Clone Hero\` (`settings.ini`, `Songs\` empty, `Custom\`, `Logs\`, `Screenshots\`) |
| Old score/cache folder (untouched) | `C:\Users\ilike\AppData\LocalLow\srylain Inc_\Clone Hero\` (`songcache.bin`, logs; no `scoredata.bin`) |
| New Clone Hero install (v1.1.0.6169, portable) | `C:\Games\CloneHero-v1.1.0.6169\Clone Hero.exe` |
| New Clone Hero data (portable) | `C:\Games\CloneHero-v1.1.0.6169\PlayerData\` (`settings.ini` copied from old, `Songs\`, `Custom\`, `Logs\`, `settings_schema.json`) |
| New Clone Hero scores folder | `C:\Games\CloneHero-v1.1.0.6169\GameData\` (empty) |
| First-run template (extra) | `C:\Games\CloneHero-v1.1.0.6169\PlayerData.firstrun-template\` |
| Clone Hero backup | `C:\Users\ilike\AppData\Local\Backstage\backups\clonehero\2026-12-19-pre-v1.1\` |
| Downloaded official zip (temp) | `C:\Users\ilike\AppData\Local\Temp\backstage-ch\CloneHero-Win-x64.zip` |
| vpk tool (temp) | `C:\Users\ilike\AppData\Local\Temp\dotnet-tools\vpk.exe` |
| Probe files (temp, safe to delete) | `%TEMP%\ch-search.json`, `ch-adv*.json`, `ch-one.json`, `test-chart.sng`, `sng-headers.txt` |
| Backstage data root (planned, only backups exist) | `C:\Users\ilike\AppData\Local\Backstage\` |

Existing unrelated folders in `C:\Games\` (`MultiplayerDirector`, `OBS`, `STP-TPW`) were not touched.

---

## 7. Exact next steps to resume

1. Say "Resume Project Backstage" (the user must do this).
2. Re-read this file, `AGENTS.md`, and Phase 1 issues #1–#9.
3. Ask the user: (a) guitar model (Stratocaster or Jaguar), (b) to plug in the adapter and pair the guitar when hardware checks are needed.
4. Create `NuGet.config` (nuget.org), `Directory.Build.props`, solution and the five projects listed in §3.3.
5. Write Core services and tests first; run `dotnet test`.
6. Write Platform (GameLocator, WindowsDeviceProbe, GameLauncher, backup, Velopack update service), CLI, then WPF App with the six sections.
7. Run CLI end-to-end: `detect`, `diagnostics`, `search "Pathkeeper"`, `install 78ae689b179ce07dac4d1b8acfcaded4`, `library`.
8. Re-launch `C:\Games\CloneHero-v1.1.0.6169\Clone Hero.exe` briefly to confirm preserved settings and the installed chart; check for `scorestats.json`.
9. Publish self-contained win-x64, run `vpk pack` (packId `ProjectBackstage`, version `0.1.0`, shortcuts Desktop+StartMenu), run the Setup.exe, verify the desktop shortcut, `%LOCALAPPDATA%\ProjectBackstage`, and verified launch. Create GitHub release `v0.1.0` with all `vpk` assets + `SHA256SUMS.txt`.
10. Verify update/rollback (optionally release `v0.1.1` to test update and rollback on the installed app).
11. Update docs and GitHub issues/milestone M1, commit, push.
12. Optional cleanup: delete `%TEMP%\backstage-ch\`, probe files, and `%TEMP%\dotnet-tools\`.

---

## 8. Process state at pause

- All background commands from this session are finished (download exit code 0).
- No `Clone Hero`, `Backstage`, `vpk`, `RB4InstrumentMapper` or `dotnet` processes are running from this session.
- Git working tree was clean before this checkpoint commit. No source code files were created.
