# SECURITY.md — Security, Privacy and Licensing

Tags: **[CONFIRMED]** · **[REPORTED]** · **[ASSUMPTION]** · **[EXPERIMENTAL]** · **[PROPOSED]**.

---

## 1. Security principles

1. **Least privilege.** Backstage runs as a normal user. It does not request administrator rights for normal use [PROPOSED].
2. **No silent installs.** Backstage never installs kernel drivers, services or third-party programs without an explicit user action and clear explanation [PROPOSED].
3. **Treat every download as untrusted** until it is verified [PROPOSED].
4. **Never modify Clone Hero program files** [PROPOSED, aligned with the Clone Hero EULA].
5. **Back up before writing** to any file Backstage did not create [PROPOSED].
6. **No telemetry.** Backstage does not collect usage data, crash reports or identifiers [PROPOSED].
7. **Clear network footprint.** Only the endpoints listed in `ARCHITECTURE.md` §7 are contacted [PROPOSED].

---

## 2. Download security

| Rule | Detail | Tag |
| --- | --- | --- |
| HTTPS only | Reject `http://` URLs. Allow redirects only to HTTPS hosts. | PROPOSED |
| Known hosts | Chart files: `files.enchor.us` (from API fields). App updates: GitHub Releases. Clone Hero: official GitHub release assets. Everything else opens in the browser. | PROPOSED |
| SHA-256 always computed | Hash every download while streaming to disk; store it in the local database with the item. | PROPOSED |
| Source-published hashes | Compare when the source publishes one. Chorus Encore API v1 does not publish per-file hashes in the documented fields; Clone Hero publishes SHA-1 only for the game zip; Backstage's own releases publish SHA-256. | CONFIRMED (not published) / PROPOSED handling |
| No invented hashes | Backstage never shows "verified" when only a local fingerprint exists. It says "Hash recorded" or "Hash matches recorded". | PROPOSED |
| Repeat downloads | A second download of the same chart must match the recorded hash, or the user gets a clear warning. | PROPOSED |
| Size limits | Per-file maximum (for example 4 GB for community packs, 1 GB for a single chart) and free-space check before starting. | PROPOSED |
| Timeouts | Connect timeout and idle timeout; resume or retry with backoff; cancel is immediate. | PROPOSED |
| Temporary files | Downloads go to a dedicated temp folder and are deleted after install or failure. | PROPOSED |
| TLS validation | Use the OS certificate store via the platform HTTP client. Do not disable certificate checks. | PROPOSED |
| Update integrity | Velopack packages are checked by Velopack's own signature/hash mechanism before applying. Verify this in Phase 1. | ASSUMPTION |

---

## 3. Safe archive extraction

Only needed for `.zip`, `.7z` and `.rar` community packs (later phase). `.sng` files are validated as containers and installed as single files without extraction [EXPERIMENTAL; not yet built or test-run]. The payload is not unpacked or scanned for malware.

Rules, applied to every archive entry before writing anything:

1. **Normalise** the entry path. Reject absolute paths, drive letters, UNC paths, and `..` segments.
2. **Containment check:** the resolved destination path must stay inside the job's extraction folder.
3. **Reject links:** skip symbolic links, hard links, junctions and device files.
4. **Entry limits:** maximum number of entries (for example 20,000), maximum single file size, maximum total extracted size (for example 20 GB), maximum compression ratio per entry (for example 200:1) to stop zip bombs.
5. **Name limits:** reject or sanitise names with control characters, reserved Windows names (`CON`, `NUL`, `AUX`, `COM1`...), trailing dots or spaces, and names longer than 255 characters.
6. **Extract to a private temp folder** inside the job directory, then validate the result (exactly one song folder with a chart file, audio and `song.ini`; or a group of song folders) and move it into the library.
7. **No execution:** never run any file from an archive (`.exe`, `.bat`, `.cmd`, `.ps1`, `.lnk`, `.url`, scripts).
8. **Cleanup** on failure or cancel.
9. **Library for extraction:** SharpCompress (MIT) or another maintained library. Test every rule with purpose-built malicious archives in unit tests.

---

## 4. Local data safety

- Clone Hero is never written to while its process is running [PROPOSED].
- `settings.ini` writes:
  - only for keys the user changed in a Backstage screen (initially `[offsets]` audio and video);
  - only after copying the file to `%LOCALAPPDATA%\Backstage\backups\settings\`;
  - preserve all other lines and sections byte-for-byte where possible;
  - verify by re-reading after writing; restore the backup on mismatch.
- `scoredata.bin`, `songcache.bin`, game files and game logs: read-only [PROPOSED].
- Draft settings restore validates the archive manifest and SHA-256, caps `settings.ini` at 16 MiB, refuses to run while Clone Hero is active, backs up current settings, atomically replaces and re-reads only `settings.ini` [EXPERIMENTAL; tests added but not run]. Profiles and score files are not part of restore.
- Library repairs: backup first, preview changes, act only on user confirmation [PROPOSED].
- Library backup: zip of the index export, playlists, favourites, settings copies and a manifest with SHA-256 of each song file if a full backup is chosen.
- Backstage's own config and database are plain local files; no secrets are stored (there are no accounts or API keys) [PROPOSED].
- One-click Performance Session (2026-12-21): the Ghost token stays in its per-run token file; it is never put on a command line, in status text, in test output or in logs. Session-record validation reads the token file and calls only the loopback address [EXPERIMENTAL; unit-tested].
- Stop closes only applications launched by the current session: PID, start time and executable path are checked before a `CloseMainWindow` request (WM_CLOSE). Backstage never force-terminates a process; an open close or save prompt is reported and preserved. Apps started before the session, and a loopback API or audio capture started outside the session, are left running [EXPERIMENTAL; Core flow tested with fakes, Windows process handling tested only for refusal and already-closed cases].
- Startup preferences are stored in `config.json` (`PerformanceSession`). Optional second-monitor or maximize placement uses `user32` `EnumDisplayMonitors`/`SetWindowPos`/`ShowWindow` on the launched app's own main window only; it changes no registry, driver, audio endpoint or app setting [EXPERIMENTAL].

---

## 5. Privileged operations

Backstage needs no admin rights in its normal flow [PROPOSED]. Cases where admin rights may come up, and the rule for each:

| Case | Rule |
| --- | --- |
| Installing ViGEmBus or vJoy (legacy mapper / experimental diagnostics) | Backstage does not install them. It shows what they are, links to official releases, and asks the user to install manually. |
| Updating a Typical Clone Hero install in `C:\Program Files\Clone Hero` | Backstage does not write there. It guides the user to the official launcher/installer or offers a user-folder portable install. |
| Code signing | Not required to run; see §8. |

---

## 6. Updates and supply chain
- **Backstage updates:** Velopack from GitHub Releases of this repository [CONFIRMED supported]. Stable and beta channels. Release assets are produced only by the repository's GitHub Actions release workflow from tagged commits [PROPOSED].
- **Branch and release protection:** releases are cut from tags on `main`; the workflow uses the repository's `GITHUB_TOKEN` with minimal permissions [PROPOSED].
- **Dependency hygiene:** pin NuGet versions in `Directory.Packages.props`; commit the lock file; enable NuGet audit for known vulnerabilities; review new packages for licence, maintenance and size before adding [PROPOSED].
- **Build provenance:** publish SHA-256 checksums of release assets and a release notes body that lists changes [PROPOSED].
- **Coordinated bootstrapper:** one Inno Setup installer installs Backstage and optionally Pocket Remix Studio [EXPERIMENTAL; CI passed at `adc9ee6` and `e9fc7ba`]. Rules:
  - Backstage's setup is bundled and runs per-user without elevation.
  - Pocket Remix Studio is never bundled, copied or relicensed. It is downloaded at install time from its own official GitHub release, only after the user ticks an unchecked, clearly described task.
  - The download must be HTTPS on an official GitHub release host. Its SHA-256 must match a pinned value in `installer/pocket-remix-manifest.json` or an entry in the release's published checksum asset. With no verifiable hash, the optional component is refused and nothing is installed for it. Backstage never invents a hash.
  - Every step is logged to `%LOCALAPPDATA%\Backstage\logs\installer.log` and to Inno Setup's own log.
  - If the optional step fails after Backstage installed, Backstage is uninstalled again so the machine is not left half-installed. User data in `%LOCALAPPDATA%\Backstage` is preserved.
  - The bootstrapper uninstaller runs Backstage's own uninstaller and preserves `%LOCALAPPDATA%\Backstage`; Pocket Remix keeps its own uninstaller.
  - No Clone Hero, song, chart or audio file is bundled [CONFIRMED by the installer file list].
- **Code signing:** a code-signing certificate costs money (not free), so v1.0 may ship unsigned. Unsigned installers can show a Windows SmartScreen warning. This is documented honestly for users; signing can be added later without changing the architecture [PROPOSED].

---

## 7. Privacy

| Item | Behaviour |
| --- | --- |
| Telemetry / analytics | None [PROPOSED]. |
| Crash reports | Not uploaded. Local logs only [PROPOSED]. |
| Accounts | None required [PROPOSED]. |
| Network calls | Chorus Encore API and files; GitHub Releases for Backstage and Clone Hero; pages the user opens in the browser [PROPOSED]. |
| Search text | Sent to `api.enchor.us` to perform the search. Chorus Encore's privacy page says search text can appear in its API logs [CONFIRMED]. Backstage discloses this on first use [PROPOSED]. |
| IP address | Naturally visible to Chorus Encore, GitHub and any site opened in the browser. |
| Local data | Stays in `%LOCALAPPDATA%\Backstage` and the Clone Hero song folder. |
| Diagnostic bundle | Created only on user request; user reviews it; device IDs masked; never sent automatically [PROPOSED]. |
| Audio capture (read-only) | Captures only the default output: Windows WASAPI loopback (system mix, not one process) or the Linux default sink's PulseAudio/PipeWire monitor through `pactl`/`parec`. Captured samples stay in memory for RMS/peak and onset status; they are not written to disk, played back or sent over any network [EXPERIMENTAL; adapters built 2026-12-21, live capture unverified]. |

---

## 8. Licensing

### 8.1 Backstage's licence

**GPL-3.0-or-later** (see `LICENSE`) [PROPOSED, adopted for Phase 0].

Reasons:
- The closest existing tools are GPL-3.0 (Bridge, Clone Hero Companion, old Chorus, Onyx). If Backstage reuses any of their code or bundles Onyx (GPL-3.0), Backstage must be GPL-compatible.
- MIT/BSD/Apache-2.0 dependencies can all be used in a GPL-3.0 project.
- It keeps the project and any community forks open.

Alternative if the project decides never to reuse GPL code: MIT. Do not mix GPL code into an MIT project.

### 8.2 Dependency and third-party licence review

| Component / project | Licence | Use in Backstage | Compatibility notes |
| --- | --- | --- | --- |
| Clone Hero | Proprietary freeware, EULA (last updated 2021-02-04) | Not bundled, not modified. Downloaded by the user from official sources, or located on the PC. Launched as a separate process. | EULA forbids redistribution, modification, reverse engineering. [CONFIRMED] |
| Official Clone Hero Launcher | Closed source; no public repository found | Optional: download by user and run; or link to it. | Do not bundle. [CONFIRMED as of 2026-12-19] |
| RB4InstrumentMapper | MIT | Optional helper for legacy Clone Hero v1.0 and experimental diagnostics; may reference Core as a library. | MIT is GPL-compatible. Latest v5.3.0 (2025-07-31). [CONFIRMED] |
| ViGEmBus | BSD-3-Clause | Not bundled. User-installed driver if needed. | Archived (2023). [CONFIRMED] |
| vJoy | Open source (check repository licence before bundling) | Not bundled. Optional alternative driver. | Licence must be checked before any redistribution. |
| Velopack | MIT | Installer and in-place updates. | Supports GitHub Releases and delta updates. [CONFIRMED] |
| Inno Setup | Inno Setup License (free, source-available; permits free and commercial use and redistribution of compiled installers) | Coordinated bootstrapper for the Windows installation candidate only. | Used to build the installer, not linked into Backstage. [CONFIRMED project licence page] |
| Pocket Remix Studio | UNLICENSED (its own repository) | Separate application: never bundled, copied into Backstage, or relicensed. The bootstrapper may download its official installer after explicit user consent and a SHA-256 check. | Keeps its own licence, package and uninstaller. [CONFIRMED] |
| SharpCompress | MIT | Archive extraction (later). | [CONFIRMED] |
| scan-chart (npm) | MIT (npm metadata); repository has no licence file | Possible reference/port for chart validation (later). | Confirm with the author before copying code. [CONFIRMED npm licence] |
| parse-sng (npm) | MIT | Reference for `.sng` metadata reading. | [CONFIRMED npm licence] |
| Onyx | GPL-3.0 | Optional Rock Band conversion helper (later), if needed. | GPL-3.0 matches Backstage's licence. [CONFIRMED] |
| AvaloniaUI | MIT | Only if chosen as UI framework. | Not needed for WPF. [CONFIRMED] |
| .NET 8, WPF, CommunityToolkit.Mvvm, Microsoft.Data.Sqlite | MIT | Core stack. | [CONFIRMED standard Microsoft/.NET Foundation licences; check each package at adoption] |
| Bridge | GPL-3.0 | Reference for Chorus Encore client behaviour; do not copy code unless Backstage stays GPL-3.0. | [CONFIRMED] |
| Clone Hero Companion | GPL-3.0 | Reference only. | [CONFIRMED] |
| Chart Manager | MIT | Reference only. Bundles Onyx (GPL-3.0) and 7-Zip (LGPL). | [CONFIRMED] |
| YARG | LGPL-3.0 | Not embedded. Out of scope. | [CONFIRMED] |
| YARC Launcher | YARG Licence (custom) | Not embedded. | [CONFIRMED] |
| Custom Songs Central / Fullcombo / RhythmIdol / charter sites | Content licences vary | Link-out only; no bundling. | Check each source before automated use. |

**Action for every dependency added in code:** record name, version, licence and purpose in `SECURITY.md` (or a generated `THIRD-PARTY-NOTICES.md`) in the same pull request [PROPOSED].

**2026-12-21 note:** the MIDI reconnect watch and the read-only audio capture adapters added no new NuGet package. They use the .NET shared framework (`System.Threading.Channels`, COM interop on Windows) and existing Linux system tools (`pactl`, `parec` from pulseaudio-utils) that are started as child processes [CONFIRMED; `Directory.Packages.props` unchanged].

### 8.3 Content rules for song sources

- No copyrighted game charts ripped from commercial games (Guitar Hero, Rock Band, Fortnite Festival, etc.). This matches RhythmVerse's policy against gameplay-specific commercial content [CONFIRMED, RhythmVerse policy].
- No extraction of audio from YouTube or streaming services.
- No torrent or piracy sources.
- Only charts that charters or the Clone Hero team publish for free through the sources listed in `RESEARCH.md` §4.
- Official Clone Hero charts: link to the official launcher; do not mirror.
- Attribute charters everywhere a chart is shown.
- Honour removals: if a source removes a chart, stop offering it.

---

## 9. Reporting a security problem

Until a dedicated security contact is set up, report problems by opening a private GitHub security advisory on this repository (Security tab > Report a vulnerability). Do not include personal data or song files in reports. This section will be updated when the app ships [PROPOSED].

---

## 10. Security checklist for each release

- [ ] No new network endpoint without a documented reason in `ARCHITECTURE.md`.
- [ ] No telemetry or account code introduced.
- [ ] Download and archive safety tests pass (path traversal, bombs, links, reserved names).
- [ ] `settings.ini` backup-and-verify test passes.
- [ ] No admin rights requested in the normal flow.
- [ ] No Clone Hero or song files bundled in the repository or installer.
- [ ] Licences of new dependencies recorded.
- [ ] Release assets include SHA-256 checksums.
