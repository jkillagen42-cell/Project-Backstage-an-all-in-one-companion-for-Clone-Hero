# RESEARCH.md — Phase 0 Findings

Research date: 2026-12-19.
Tags: **[CONFIRMED]** primary source or direct observation · **[REPORTED]** credible third party, not primary-checked · **[ASSUMPTION]** needs a test · **[EXPERIMENTAL]** idea, not known to work · **[PROPOSED]** Backstage design choice.

---

## 1. Target hardware and verification boundary

The requested controller target is a Rock Band 4 Jaguar with the Xbox Wireless Adapter for Windows [REPORTED, user-selected]. No unique device identifiers, local profile details, or machine-specific inventory are retained in this document.

**Owner-reported target-PC status (2026-12-21) [REPORTED, owner message; not yet re-checked by Backstage]:** the PDP Xbox One Fender Jaguar (USB model ID VID_0E6F&PID_0170, firmware v6.02) is paired wirelessly with the slim Xbox Wireless Adapter (VID_045E&PID_02FE). Windows shows the Jaguar as a child device of the adapter, the guitar light is solid, and the adapter also connected a regular Xbox controller. A firmware recovery completed its native write and Windows then detected the normal Jaguar; the owner asks that it not be flashed again. Clone Hero v1.1.0.6169 is installed at `C:\Games\CloneHero-v1.1.0.6169\` and launches (older install: `C:\Program Files\Clone Hero\`). RB4InstrumentMapper is not needed for normal v1.1 play. Clone Hero v1.1 native Xbox One instrument support uses Windows GameInput; the v1.1 release notes list GameInput controller-detection fixes [REPORTED; clonehero.net release notes]. Which Windows input API exposes the adapter-paired Jaguar for read-only monitoring beside Clone Hero is still unverified (Q2/Q4).

- The adapter can be inspected read-only through Windows Plug and Play [PROPOSED; implementation is under test].
- Adapter status, physical pairing, and Clone Hero input mapping remain **UNVERIFIED** until tested with the actual hardware.
- Official Harmonix guidance identifies both the Fender Stratocaster and Fender Jaguar as Xbox Wireless Adapter models; the PDP Riffmaster uses its own dongle [CONFIRMED, Harmonix support].

---

## 2. Hardware research

### 2.1 Compatibility with Windows and Clone Hero

- An Xbox One Rock Band 4 wireless guitar (Stratocaster or Jaguar) needs a **Microsoft Xbox Wireless Adapter for Windows**. It does not use Bluetooth, and it does not work with the Xbox 360 wireless receiver [CONFIRMED, Harmonix support article; RB4InstrumentMapper README].
- Windows 10 (Anniversary Edition or later) and Windows 11 are supported by the adapter [CONFIRMED, Xbox Support compatibility table].
- **Clone Hero v1.x (before v1.1):** needs third-party software, RB4InstrumentMapper, to read the guitar [CONFIRMED, Clone Hero Wiki and RB4InstrumentMapper README].
- **Clone Hero v1.1 and later:** Xbox One instruments work natively. The official v1.1 release post (2026-04-30) says: "Xbox One instruments are now supported natively in Clone Hero, with no third-party software like RB4InstrumentMapper required. Compatible instruments include the Madcatz RB4 Stratocaster, RB4 Jaguar and the PDP Riffmaster." The PTB 4 devlog (2026-02-17) says the same [CONFIRMED, official Clone Hero site].
- The Clone Hero wiki still describes the RB4InstrumentMapper path on some pages. Wiki pages can lag behind releases. For Backstage, the v1.1 release post is the deciding source [CONFIRMED vs. REPORTED conflict noted].

**Result:** The recommended path is to use Clone Hero v1.1 or newer, where supported Xbox One instruments work natively and RB4InstrumentMapper is not normally needed [PROPOSED, based on CONFIRMED release note].

### 2.2 The Xbox Wireless Adapter and its driver

- Windows has an inbox driver for the adapter. In Device Manager it usually appears as **"Xbox Wireless Adapter for Windows"** (under Network adapters) or as a system device [REPORTED, Microsoft Q&A; Xbox Support].
- If the driver is missing or failed, Device Manager often shows **"XBOX ACC"** or an unknown device. The driver file involved is `xboxgip.sys` [REPORTED, Microsoft Q&A].
- Adapter hardware IDs: original adapter (model 1713) `USB\VID_045E&PID_02E6`; slim/revision adapter (model 1790) `USB\VID_045E&PID_02FE` [REPORTED, Microsoft Q&A and USB ID databases]. Both are official adapters; Backstage's read-only probe checks both.
- Windows services involved: the adapter driver service is `mt7612US` (`mt7612us.sys`) and the Xbox Game Input Protocol driver service is `xboxgip` (`xboxgip.sys`, display name "Xbox Game Input Protocol Driver") [REPORTED, Windows service databases]. Backstage reads their state through WMI `Win32_SystemDriver` (read-only).
- Xbox Accessory Management Service: service name `XboxGipSvc` (`XboxGipSvc.dll`, hosted in `svchost.exe`), display name "Xbox Accessory Management Service". Windows defaults it to Manual (Trigger Start) [REPORTED, Windows service databases]. Security hardening baselines set it to Disabled; Tenable/Syxsense notes that Xbox accessories may not function when it is disabled [REPORTED, Tenable audit item 5.42]. Community and Microsoft Q&A reports also cover the service hanging on "Starting" and resetting the Xbox / Xbox Accessories apps helping [REPORTED]. Backstage reads State and StartMode through WMI `Win32_Service` (read-only) and reports a disabled service with guidance to set it back to Manual (Trigger Start); it never changes the service [PROPOSED].
- Fix steps reported by Microsoft and community sources [REPORTED]:
  1. Check Windows Update > Advanced options > Optional updates > Driver updates.
  2. In Device Manager, uninstall the adapter entry, unplug the adapter, restart, and plug it back in.
  3. Try another USB port (directly on the PC, not through an unpowered hub).
- Windows Plug and Play exposes the adapter hardware ID `VID_045E&PID_02FE`; Backstage's read-only probe must report only what the current device records show [PROPOSED].

### 2.3 Pairing (sync) steps

Official Harmonix and RB4InstrumentMapper steps [CONFIRMED]:
1. Plug the adapter into the PC.
2. Press the button on the adapter. Its light starts to flash.
3. Turn on the guitar.
4. Press and hold the sync button on the guitar until the Xbox button light flashes quickly. On the Stratocaster the sync button is near the power light; on the Jaguar it is near the D-pad [CONFIRMED, Harmonix].
5. Wait for both lights to stay solid.

If the guitar does not sync [CONFIRMED, RB4InstrumentMapper README; Clone Hero Wiki]:
- Open Windows Settings > Bluetooth & other devices > Add Bluetooth or other device > **Everything else**.
- Hold the guitar sync button until the Xbox light flashes quickly.
- Choose **"Xbox compatible game controller"** when it appears.
- Restart the PC and try again if it still fails.

Model-specific facts:
- **Stratocaster:** no firmware update needed [CONFIRMED, Harmonix].
- **Jaguar:** needs a firmware update before it can pair with an Xbox One wireless receiver [CONFIRMED, Harmonix; RB4InstrumentMapper README].
- A Jaguar has a second set of frets for solo play; both sets are part of the controller.
- **PDP Riffmaster:** uses its own USB dongle, not the Xbox Wireless Adapter [CONFIRMED, RB4InstrumentMapper README].

### 2.4 Community utilities

| Tool | What it does | Licence | Status |
| --- | --- | --- | --- |
| [RB4InstrumentMapper](https://github.com/TheNathannator/RB4InstrumentMapper) | Reads Xbox One instrument packets and makes a virtual controller (ViGEmBus or vJoy) for games such as Clone Hero | MIT | Active. Latest release v5.3.0 (2025-07-31), asset `RB4InstrumentMapperInstaller-x64.exe` [CONFIRMED, GitHub release API]. Last code push 2026-07-20. |
| [ViGEmBus](https://github.com/ViGEm/ViGEmBus) | Virtual gamepad kernel driver used by RB4InstrumentMapper | BSD-3-Clause | Archived (last push 2023-11-02); still used by the mapper. Latest release v1.22.0 (2023-11-02), asset `ViGEmBus_1.22.0_x64_x86_arm64.exe` [CONFIRMED, GitHub release API]. |
| vJoy | Alternative virtual joystick driver | See project | Requires manual device setup (16 buttons, 1 POV, X/Y/Z axes). |
| [PlasticBand](https://github.com/TheNathannator/PlasticBand) | Documentation of instrument packet formats | See repository | Research reference. |
| Santroller | Open-source replacement firmware for guitar controllers | Open source | Not needed for a stock RB4 guitar. Clone Hero v1.1.0.6169 adds native support for "Santroller 2" devices. |
| Clone Hero input viewer | Built-in live input view, ghost-input counter, hold durations | Part of Clone Hero | Added in v1.1. No extra software. |

Notes:
- RB4InstrumentMapper requires administrator rights to install ViGEmBus or vJoy [CONFIRMED]. Backstage must not install kernel drivers silently.
- The Clone Hero wiki notes that on some Windows systems the Windows GameInput driver stops RB4InstrumentMapper from working [REPORTED, wiki page "All First-Party Guitars"]. This is another reason to prefer the native v1.1 path.
- RB4InstrumentMapper needs an always-running helper process when it is used [CONFIRMED, wiki]. Again, the native v1.1 path avoids this.

### 2.4a RB4InstrumentMapper guitar output (ViGEmBus mode) and Jaguar firmware

Mapping source: `RB4InstrumentMapper.Core/Mapping/Mappers/ViGEm/GuitarViGEmMapper.cs` and `Parsing/Packets/Guitar/XboxGuitarInput.cs` on `main`, read 2026 [CONFIRMED, source code]:
- Frets: Green → Xbox 360 A, Red → B, Yellow → Y, Blue → X, Orange → LB.
- Solo/lower frets: the mapper ORs upper and lower frets, so either set presses the same fret; lower fret presses also set the "lower fret flag" on L3 (left stick click).
- Strum up/down → D-pad up/down. Whammy → right stick X (rest is the negative end). Tilt → right stick Y, positive half only since v5.3.0. Menu → Start, Options → Back. D-pad → D-pad.
- Jaguar pickup switch → left trigger, divided into five positions.
- Clone Hero v1.1 auto-maps guitar controls in ViGEmBus guitar mode [CONFIRMED, RB4InstrumentMapper README].

Jaguar firmware update [CONFIRMED, Harmonix instructions re-hosted by the Clone Hero wiki; original help page archived]:
- The Clone Hero wiki says the Jaguar needs a firmware update to work with the Xbox One receiver; the RB4InstrumentMapper README says the same.
- No documented way to read the Jaguar firmware version from Windows was found. The pairing and input test is the practical check [ASSUMPTION].
- The firmware tool (`HmxGuitarFlashTool.exe`) runs on Windows only; the instructions say the firmware cannot be applied using a Mac.
- Steps: download the firmware, remove the pickguard (slide the neck clasp up, fold the neck back, pull the pickguard up from the notch), connect microUSB (port next to the D-pad), click Ready, hold the large Red and Blue frets plus Xbox Guide until complete; on failure click Retry and hold the buttons again.
- Official links: instructions `https://wiki.clonehero.net/books/guides-and-tutorials/page/rock-band-4-jaguar-firmware-update`, firmware `https://bit.ly/xb1jaguarfw`, archived Harmonix page `https://web.archive.org/web/20230127151105/https://harmonix.zendesk.com/hc/en-us/articles/115004839308-MANDATORY-Xbox-One-Jaguar-guitar-controller-firmware-update` [CONFIRMED, wiki page].
- Backstage must ask before installing the firmware and must not run the flash tool itself [PROPOSED].

### 2.5 Automatic guitar detection and connection

What Backstage can detect without extra hardware [PROPOSED]:
1. **Adapter present / missing / driver error.** Query Windows Plug and Play device records for both official adapter IDs (`VID_045E&PID_02E6` and `VID_045E&PID_02FE`), and read the status, driver problem code, driver version and the `mt7612US`/`xboxgip` service state. Backstage's Windows probe reads these through WMI, read-only, with no admin rights [REPORTED for the IDs and service names; ASSUMPTION to confirm that WMI reads work as a normal user].
2. **Adapter revisions.** Gen 1 and Gen 2 adapters look the same to software. Both work [REPORTED, RB4InstrumentMapper README].
3. **Guitar paired.** After a guitar syncs, Windows lists an "Xbox compatible game controller" device, and Clone Hero v1.1 shows the instrument. The exact PnP ID or device interface of a paired RB4 guitar is **not yet documented here** [ASSUMPTION; test in Phase 3].
4. **Clone Hero version.** Read the file version of `clonehero.exe` or its registry entry. If it is below 1.1, show the "update Clone Hero" step and offer RB4InstrumentMapper as an optional legacy path [PROPOSED].
5. **Clone Hero running or closed.** Check the process list before touching any file [PROPOSED].

A "connection wizard" can therefore show a live checklist: Adapter detected → Driver OK → Guitar paired → Clone Hero version OK → Ready. Each failed step gets one plain instruction [PROPOSED].

### 2.6 Testing frets, strum, whammy, tilt and latency

- The cheapest and most reliable test is **Clone Hero's own input viewer** (v1.1): it shows real-time input, input counts, ghost inputs and hold durations for guitar [CONFIRMED, v1.1 release post]. Backstage can guide the user to it and show what "good" looks like [PROPOSED].
- A **built-in Backstage diagnostic** needs the guitar input stream. Options [EXPERIMENTAL]:
  - **Option A — reuse RB4InstrumentMapper CLI.** Start `RB4InstrumentMapper.CLI.exe --mode vigem` as a child process, then read the virtual controller with XInput. Show live fret, strum, whammy, tilt, and button state in Backstage. Pros: reuses a maintained MIT tool. Cons: needs the mapper and a compatible virtual-controller driver, and might conflict with Clone Hero v1.1 native reading (test needed).
  - **Option B — reuse RB4InstrumentMapper.Core** (MIT, .NET Framework 4.7.2) as a library in a Backstage helper. Pros: no child process. Cons: .NET Framework dependency; needs a .NET 8 build later.
  - **Option C — decode packets in Backstage.** Highest effort. Not recommended.
- **Whammy and tilt:** these are analog axes. The diagnostic should show them as a moving bar and let the user confirm full travel [EXPERIMENTAL until tested with the guitar].
- **Latency:**
  - Backstage cannot measure true end-to-end latency (guitar → adapter → Windows → Clone Hero → display) with software only. No extra hardware will be required [CONFIRMED limitation].
  - Backstage can measure what it can see: time between input state changes in its own process, input jitter, and missed inputs during a timed strum test [EXPERIMENTAL].
  - Clone Hero has a calibration tool (Settings > Gameplay > Calibration), a "Get Hardware Latency" button, and audio/video offset settings [CONFIRMED, Clone Hero Wiki].
  - Offset values are stored in the `[offsets]` section of `settings.ini` [CONFIRMED, Clone Hero format documentation].
  - Backstage can offer a calibration helper that writes `[offsets] audio` and `video` in `settings.ini`. It must only do this when Clone Hero is closed, and must make a backup first [PROPOSED].

### 2.7 Common problems and repair options

| Problem | Reported fix | Tag |
| --- | --- | --- |
| Adapter not recognised / "XBOX ACC" | Windows Update optional drivers; uninstall entry in Device Manager, replug, restart; another USB port | REPORTED |
| Guitar does not sync with the sync button | Windows Settings > Add device > "Everything else" method; restart PC | CONFIRMED (README/wiki) |
| Jaguar does not pair | Install the Harmonix Jaguar firmware update | CONFIRMED |
| Guitar disconnects often | Reseat adapter in a different USB port; check batteries; keep the guitar close to the adapter | ASSUMPTION (general wireless advice, not from a primary source) |
| Strum bar double-hits or misses | Worn strum switches. Repair needs opening the guitar and replacing switches | REPORTED (community knowledge; verify with a teardown guide before advising) |
| Fret buttons stick or miss | Dirt or worn contacts. Clean or replace the fret board | REPORTED |
| Whammy or tilt not responding | Map and calibrate the axis in Clone Hero's control mapper | CONFIRMED (mapper has axis calibration) |
| Screen says "Press Start", nothing works | Press Start on the guitar, then select a profile with the Green fret | CONFIRMED (Clone Hero Wiki) |

Backstage should present these as a guided troubleshooter. It should not promise repairs. It should never suggest opening the guitar unless the user asks to see repair guides [PROPOSED].

No additional hardware is required for any part of the flow. RB4InstrumentMapper (if ever used for diagnostics or for Clone Hero v1.0) needs only software [CONFIRMED].

---

## 3. Clone Hero research

### 3.1 Latest official stable release

| Item | Value | Tag |
| --- | --- | --- |
| Version | **v1.1.0.6169** ("V1.1 fourth hotfix") | CONFIRMED |
| Date | 2026-12-10 | CONFIRMED |
| GitHub release | `clonehero-game/releases`, tag `v1.1.0.6169-final` | CONFIRMED |
| Windows asset | `CloneHero-Win-x64.zip`, 906,528,655 bytes (about 906 MB) | CONFIRMED (GitHub API) |
| Official SHA-1 for the zip | `cc93fac2bac76dc22395701f46d074acd35e99f6` | CONFIRMED (clonehero.net release page) |
| SHA-256 of the zip | Not published by the Clone Hero site as of 2026-12-19 | CONFIRMED (not present) |
| Official Launcher (Windows) | `chlauncher-setup.exe`; SHA-256 `f8b4c5385e2e32ba4eb783e1d54cfa3ab4d3c73ca6724593e6a836b5de031910` | CONFIRMED (clonehero.net/launcher) |
| Platforms | Windows x64, macOS, Linux, Android, iOS (TestFlight) | CONFIRMED |
| Price / source | Free, closed source. No public game source code. | CONFIRMED |

Release history context [CONFIRMED, clonehero.net]:
- v1.0.0.4080 — 2022-11-29.
- v1.1.0.6085 — 2026-05-01, "Leaderboards release": native Xbox One instruments, input viewer, simulated frames, song favourites, leaderboards, 6-fret keys, new launcher features.
- Hotfixes: v1.1.0.6135 (2026-05-31), v1.1.0.6142 (2026-06-01), v1.1.0.6161 (2026-11-13), v1.1.0.6169 (2026-12-10).
- The team says Clone Hero is now in long-term support (bug fixes only) while they work on a next game, StrikeLine [CONFIRMED, v1.1 release post].

The official **Clone Hero Launcher** [CONFIRMED features, v1.1 release post]:
- Downloads and manages game builds, including switching between stable and PTB.
- Browses and downloads official Clone Hero charts.
- Has a leaderboards-mode shortcut.
- Shows live Twitch streams.
- Edits in-game settings for each install.
- No public source repository was found for the launcher on GitHub (the `clonehero-game` organisation lists only `releases`) [CONFIRMED as of 2026-12-19].

**Checksum note:** Clone Hero publishes SHA-1 for game zips, not SHA-256. Backstage will use SHA-256 for its own downloads and update packages. For the game zip, Backstage can verify the published SHA-1, and record its own SHA-256 after the first verified download [PROPOSED]. Backstage must not invent a SHA-256 that the publisher has not published.

### 3.2 Automatic installation and configuration

- Windows install modes [CONFIRMED, Clone Hero Wiki]:
  - **Typical:** game in `C:\Program Files\Clone Hero`; settings, songs, profiles in `Documents\Clone Hero`.
  - **Portable:** everything inside the game folder (`PlayerData`, `GameData`).
- Songs and `settings.ini` must be writable. Install folders under Program Files are protected, so a portable install must go to a user-writable folder such as `C:\Games\Clone Hero` [CONFIRMED, Clone Hero Wiki].
- The official EULA (last updated 2021-02-04) [CONFIRMED]:
  - The licence is personal and non-commercial.
  - The user must not distribute, sell, rent, or host the application.
  - The user must not modify, make derivative works of, disassemble or reverse engineer any part of the application.
- **What this means for Backstage** [PROPOSED]:
  - Never bundle Clone Hero. Download only from the official GitHub release assets, or guide the user to the official launcher.
  - Never patch, unpack, or edit game files.
  - Launch `clonehero.exe` as a separate process.
  - Ask the user to accept the EULA on the official source page or in the official installer. Backstage can show a link to the EULA.

### 3.3 Controller mapping and calibration

- **Controls** [CONFIRMED, Clone Hero Wiki]:
  - Press Space on the main menu to open the control mapper.
  - "Assign Controller" then press a button on the guitar.
  - Map Green, Red, Yellow, Blue, Orange, both strum directions, Whammy, Tilt, Start, Select.
  - Axis calibration in the mapper handles tilt, whammy and analog sticks.
- **With RB4InstrumentMapper (ViGEmBus mode), Clone Hero maps a guitar automatically** [CONFIRMED, RB4InstrumentMapper README].
- **With Clone Hero v1.1 native Xbox One support:** the release post says "Controller calibration and remapping are also available directly in the controller mapper for these instruments" [CONFIRMED]. Whether default bindings are fully automatic for the Stratocaster and Jaguar is not stated in the release post [ASSUMPTION: auto-mapped; test in Phase 3].
- **Calibration** [CONFIRMED, Clone Hero Wiki]:
  - Settings > Gameplay > Calibration.
  - Calibration tool: strum to audio and visual cues; the game averages the offsets.
  - "Get Hardware Latency" for the audio offset.
  - Manual audio offset and video offset.
  - Per-song offset exists in the pause menu under Song Options.
- **Profiles:** scores are stored per instrument; all profiles share the same score set [CONFIRMED, Clone Hero Wiki "How to Play"]. Multiple named profiles exist in the game.
- **Native MIDI input for e-kits** [CONFIRMED, Clone Hero Wiki "Drum Mapping Guide"]:
  - Clone Hero has a built-in MIDI mapper for e-kits: set the profile's Controller setting to Drums, open MIDI Settings, select the kit in Input Device, then run Quick Setup.
  - Quick Setup maps by detection, not by fixed note numbers: Red pad = snare, Yellow pad = high tom, Blue pad = middle tom, Green pad = low tom, Orange = kick, Yellow cymbal = hi-hat, Blue cymbal = ride, Green cymbal = crash. With Lefty Flip the layout is mirrored and the green cymbal is reused as the red cymbal.
  - The MIDI mapper supports multiple MIDI notes per mapping and per-note velocity thresholds.
  - Connect the kit by USB-B (printer cable) or from its MIDI Out to a MIDI-to-USB cable. On Windows, close other software that can claim the MIDI input, or use MIDI loopback software such as loopMIDI.
  - Open and closed hi-hat inputs should both be mapped to Yellow Cymbal; Start or Select can optionally be mapped from the kit in the Mappings menu.
- **Keyboard play** [CONFIRMED, Clone Hero Wiki "Keyboard and Gamepads"]: the keyboard is Clone Hero's default controller. Default bindings: Green `A`, Red `S`, Yellow `J`, Blue `K`, Orange `L`, strum up/down `Up`/`Down`, Start/Pause `Enter`, Select/Star Power `H`, whammy `;`. Bindings are changed in the control mapper (Space on the main menu). A keyboard can only be assigned to player 1, and a guitar that emulates a keyboard cannot be combined with a separate keyboard player.
- **Auto-strum** [CONFIRMED, Clone Hero Wiki]: Gamepad Mode (profile settings) makes the game strum every time a fret button is pressed; since v1.1, releasing a fret also hits the following note when it is timed properly. The All Taps song modifier turns every note into a tap note, so no strum is needed. Backstage recommends these built-in game features rather than sending its own keystrokes or strums.
- **Simulated Frames:** v1.1 can process input as if the game ran at a higher frame rate (multiplier 1–8). The release post calls it a way to get lower input delay on weaker hardware [CONFIRMED feature; performance depends on the user's system].

### 3.4 Song formats and folder structure

A Clone Hero song folder [CONFIRMED, chart-spec.enchor.us and Clone Hero Wiki]:

```text
My Song/
  notes.chart        (or notes.mid)   required
  song.ini                            required
  song.opus          (or song.ogg / song.mp3, or stems: guitar.opus, bass.opus, ...)  required
  album.png          (or album.jpg)   optional
  background.jpg                      optional
  video.webm                          optional
```

Rules:
- Each song needs its own folder inside `Songs` (or any folder added in Clone Hero's song path list). Group folders are allowed.
- A folder must not be empty of a chart, and must not contain two songs.
- If both `notes.chart` and `notes.mid` exist, the game reads `notes.mid` [CONFIRMED, chart-spec].
- `.sng` is a single-file song format created by the Clone Hero team. Clone Hero and YARG read `.sng` directly without unpacking [CONFIRMED, chart-spec.enchor.us]. Chorus Encore serves charts as `.sng`.
- `song.ini` is `key = value` text in one `[song]` section. Useful keys: `name`, `artist`, `album`, `genre`, `year`, `charter`, `song_length` (ms), `diff_guitar`, `diff_bass`, `diff_drums`, `diff_guitarghl`, `preview_start_time`, `preview_end_time`, `album_track`, `playlist_track` [CONFIRMED, chart-spec / song.ini guide].
- Typical chart difficulty values are 0–6 (0 = beginner/none, 6 = expert). Experts rate charts by difficulty tier; Chorus Encore uses "intensity" [CONFIRMED range; mapping details vary].
- Supported audio files include `.ogg`, `.opus` and `.mp3` [REPORTED; chart-spec lists more].

### 3.5 Configuration files and data locations (Windows)

| Data | Location | Tag |
| --- | --- | --- |
| Settings | `%USERPROFILE%\Documents\Clone Hero\settings.ini` | CONFIRMED |
| Songs | `%USERPROFILE%\Documents\Clone Hero\Songs` (default) | CONFIRMED |
| Custom content | `%USERPROFILE%\Documents\Clone Hero\Custom` | CONFIRMED |
| Logs | `%USERPROFILE%\Documents\Clone Hero\Logs` | CONFIRMED (observed) |
| Screenshots | `%USERPROFILE%\Documents\Clone Hero\Screenshots` | CONFIRMED (observed) |
| Scores and song cache (scores, cache) | `%USERPROFILE%\AppData\LocalLow\srylain Inc_\Clone Hero` (`scoredata.bin`, `songcache.bin`) | CONFIRMED (wiki) |
| Portable mode | `PlayerData` (songs, settings, profiles) and `GameData` (scores) inside the game folder | CONFIRMED |

Common `settings.ini` sections include `[video]`, `[servers]`, `[custom]`, `[online]`, `[audio]`, `[offsets]`, `[game]`, `[volume]`, `[directories]`, and `[streamer]` [CONFIRMED, Clone Hero format documentation].
- Extra song folders can be added in-game (Settings > General > Manage Song Paths, since v1.0) or by adding `path1=`, `path2=` under `[directories]` [CONFIRMED, Clone Hero Wiki].
- **Rule for Backstage:** read `settings.ini` freely. Write it only with a backup, only when Clone Hero is closed, and only for keys Backstage owns or the user explicitly changed [PROPOSED].

### 3.6 Integrations and statistics

- **Official Leaderboards** (v1.1): scores submitted from the game in Leaderboards mode; profiles visible at `leaderboards.clonehero.net` [CONFIRMED, release post].
- **No documented public API** was found for Clone Hero Leaderboards or for local game data [CONFIRMED as of 2026-12-19, searched].
- **Local score file:** `scoredata.bin` is an undocumented binary file. A community exporter exists ([coolcarp/clonehero-score-exporter](https://github.com/coolcarp/clonehero-score-exporter), GPL-3.0, 2024) that reads `scoredata.bin` and `songcache.bin` [REPORTED]. Reading it is not reverse engineering the game program, but the format can change without notice [ASSUMPTION].
- **Per-play stats:** the Clone Hero Companion README says Clone Hero writes `scorestats.json` after every song [REPORTED; not checked]. If true, this is the best low-risk source for performance statistics [EXPERIMENTAL until tested on v1.1.0.6169].
- **Other observation methods** [REPORTED]:
  - CHSplit reads values directly from the Clone Hero process (memory reading). Fragile; not recommended for Backstage.
  - Old tools used OCR on screenshots. Unreliable; not recommended.
- **Logs:** Clone Hero writes session logs to `Documents\Clone Hero\Logs` and Unity logs to `LocalLow\...\Clone Hero\Player.log` [CONFIRMED, observed]. These can help diagnose crashes locally [PROPOSED].
- **Twitch:** the official launcher shows live Clone Hero streams. Not needed in Backstage.

### 3.7 How Backstage can manage Clone Hero without modifying its files

Rules [PROPOSED, based on the EULA and data locations above]:
1. Backstage keeps all of its own data in `%LOCALAPPDATA%\Backstage` (database, cache, backups, download queue, logs).
2. Backstage installs songs only into the Clone Hero `Songs` folder (or a user-chosen extra song folder), each in its own folder or as a `.sng` file.
3. Backstage never edits `clonehero.exe`, game data, DLLs, or `songcache.bin`.
4. Backstage reads `settings.ini` and `scoredata.bin` read-only. Any write to `settings.ini` needs a backup and a closed game.
5. Backstage can be the installer for the official game zip: download from the official release, check the published hash, extract to a user-chosen folder, and start Clone Hero. It does not modify the extracted game.
6. Backstage tells the user to run **Scan Songs** after library changes, or offers a one-click "launch and remind" step.

---

## 4. Song discovery research

### 4.1 Source comparison

| Source | What it is | Access | Free charts | Search and filters | Download | Status |
| --- | --- | --- | --- | --- | --- | --- |
| **Chorus Encore** (`enchor.us`) | Search engine for community five-fret charts (Clone Hero, YARG, etc.). Made by "Geo" (Geomitron), also author of Bridge. About 89,000 charts listed on the home page on 2026-12-19. | Public API v1, no key. | Yes. Charters apply and are reviewed. | Rich API: general and advanced search. | Direct `.sng` from `files.enchor.us` | Active. Active development (Bridge updated 2026-12-13). |
| **RhythmVerse** (`rhythmverse.co`) | Index of rhythm-game files across many games and formats. Lists 98,430 Clone Hero files (search result, 2026-12-19). | Website. API described as "coming soon". No public API docs found. | Free registration; links to charters' files or hosted files. | Website filters. | Links to author hosts (Google Drive, Mediafire, direct, etc.) | Active. |
| **Official Clone Hero charts** | Songs made by the Clone Hero charting team. 13 new songs in v1.1, more promised. | Official launcher "Song Downloads". | Yes. | Launcher browsing only. | Launcher | Active. |
| **Fullcombo** (`fullcombo.net`) | Original music written and charted by community composers. 642 original songs. | Website. | Yes. Every download free. | Browse by artist; difficulty tiers; FC tracking. | Website download | Active. |
| **Custom Songs Central** (`customsongscentral.com`) | Community setlists and packs (for example Carpal Tunnel Hero 3 with 700 songs). | Blog pages with direct links to CDN, Google Drive or other hosts. | Yes, packs are free. | No API. Packs only. | Large `.rar` archives, multiple hosts | Active, low post frequency. |
| **RhythmIdol** (`rhythmidol.com`) | Curated K-pop chart index for Clone Hero and Rocksmith. 841 Clone Hero charts. | Website. | Links to charters. | Basic filters (part, difficulty, year, lyrics, video). | Links to charter pages | Active. |
| **Charter sites** | Individual charter sites (for example buldy.eu, keagandunn, mathysclonehero.ch). | Website or Google Drive. | Yes. | None. | Direct links and archives | Varies. |
| **Old Chorus** (`chorus.fightthe.pw`) | Earlier chart search site by Paturages. | — | — | — | — | Archived (last push 2025-02-22). Do not depend on it. |
| **YARG / YARC Launcher** | Alternate open-source game and its official setlists. | YARC Launcher. | Yes. | None. | Launcher | Active. Out of scope for Clone Hero, but reads the same song folders. |

### 4.2 Chorus Encore: verified API details

Source: official API docs at `docs.enchor.us` (v1). All [CONFIRMED]:

- Base: `https://api.enchor.us/v1`. Send `POST` with a JSON body. Include `"source": "api"` (or leave `source` out).
- **No API keys.** Version 1 gets no breaking changes; breaking changes come in a new version, announced in the Chorus Encore Discord first.
- Limits:
  - 50 requests per 30 seconds per IP address across the whole API; above that: HTTP 429.
  - 2 searches at a time per IP (general and advanced together), or 1 while the server is busy.
  - An advanced search runs only while no other search from the same IP runs.
  - Busy: HTTP 503 with `Retry-After` (seconds) and `X-Search-Backoff-Ms` (ms). Wait at least that long, and longer after each further 503.
  - Search runs too long: HTTP 504. Change the search; do not resend it.
  - Invalid body: HTTP 400 with a list of problems.
- `POST /search` (general):
  - `search` (required; `*` or empty finds everything), `page` (required, from 1), `per_page` (1–250, default 10).
  - `instrument`: `guitar`, `guitarcoop`, `rhythm`, `bass`, `drums`, `keys`, `guitarghl`, `guitarcoopghl`, `rhythmghl`, `bassghl`.
  - `difficulty`: `expert`, `hard`, `medium`, `easy`.
  - `drumType`, `drumsReviewed`.
  - `sort`: `{ type, direction }`; type is `name`, `artist`, `album`, `genre`, `year`, `charter`, `length`, or `modifiedTime`.
- `POST /search/advanced`:
  - Text fields `name`, `artist`, `album`, `genre`, `year`, `charter`, each `{ value, exact, exclude }`.
  - `instrument` may list several instruments separated by commas.
  - `minLength`, `maxLength` (minutes); `minIntensity`, `maxIntensity`; `minAverageNPS`, `maxAverageNPS`, `minMaxNPS`, `maxMaxNPS`.
  - `modifiedAfter` (date); `hash`, `chartHash`, `trackHash`.
  - Feature filters: `hasSoloSections`, `hasForcedNotes`, `hasOpenNotes`, `hasTapNotes`, `hasLyrics`, `hasVocals`, `hasRollLanes`, `has2xKick`, `hasIssues`, `hasVideoBackground`, `modchart`.
- Result fields include: `chartId`, `md5`, `chartHash` (BLAKE3), `groupId`, `name`, `artist`, `album`, `genre`, `year`, `charter`, `song_length` (ms), all `diff_*` ratings, `albumArtMd5`, `hasVideoBackground`, `modifiedTime`, and `notesData` (instruments, difficulties, note counts, issues found by `scan-chart`).
- **Live API shape checked on 2026-12-21** from the workspace (`POST /v1/search` and `/v1/search/advanced`, body includes `"source":"api"`): responses are HTTP 201 JSON. `chartId` is a JSON **number** (for example `393408`), while `md5`, `chartHash`, `year` and the name fields are strings. `folderIssues` entries are objects `{folderIssue, description}`; `notesData.chartIssues` entries are objects `{instrument, difficulty, noteIssue, description}`; `notesData.issues` is an array (strings or objects). `notesData` also carries `drumType`, `hasFlexLanes`, `noteCounts`, `maxNps`, `trackHashes`, `tempoMapHash`, `tempoMarkerCount` and `effectiveLength`. `per_page: 2` returned duplicate rows for the same `chartId`/`md5` with different `modifiedTime`, so result lists can contain repeated charts [CONFIRMED; live responses saved and inspected 2026-12-21]. The client must accept numeric and string ids and object issue entries; older string payloads must still parse.
- Downloads:
  - Chart: `https://files.enchor.us/<md5>.sng`
  - Without video: `https://files.enchor.us/<md5>_novideo.sng` (exists only if `hasVideoBackground` is true)
  - Album art: `https://files.enchor.us/<albumArtMd5>.jpg`
  - Web page: `https://www.enchor.us/chart/<md5>`
  - **Live check 2026-12-21:** `https://files.enchor.us/ed07dc2df013a05977f916371fd6eea9.sng` downloaded over HTTPS (8,499,461 bytes; SHA-256 `d2c045d96e171c0a05d5b39b97da2ebb41c7a75b4ec46141a10e88fe3eab9f89`). The file is `.sng` v1: 6-byte magic `SNGPKG`, 4-byte version, 16-byte XOR mask, 8-byte metadata length, length-prefixed metadata, 8-byte file-index length, index, 8-byte file-data length, then file data. **Index entries store `(length, offset)` where `offset` is an absolute offset from the start of the file**: entries were `notes.chart` (101,351 bytes at 980), `album.jpg` (63,432 at 102,331), `video.mp4` (7,050,870 at 165,763) and `song.opus` (1,282,828 at 7,216,633); the data section starts at byte 980 and ends at file size. The earlier reader treated offsets as relative to the data section and rejected every real chart [CONFIRMED; byte-level inspection 2026-12-21]. `metadata` holds `name`, `artist`, `album`, `genre`, `year`, `song_length`, `charter` (may contain Clone Hero color markup such as `<color=#fc2f2f>J</color>`) and other keys [CONFIRMED; same file].
- Chart files are stored on Cloudflare R2. The website has no accounts, no cookies and no analytics; searches go to `api.enchor.us` and search text can appear in server logs [CONFIRMED, Chorus Encore privacy page].
- **Backstage must respect the limits.** Use one shared request queue, stay well below 50 requests per 30 seconds (for example 1 request per second), honour `Retry-After` and backoff headers, and cache results locally [PROPOSED].

### 4.3 Chart metadata available for filtering

| User filter | Chorus Encore support | How Backstage can do it |
| --- | --- | --- |
| Artist, title, album, charter | Yes (general + advanced) | API fields |
| Genre | Yes (`genre` exact/contains) | API field; local fallback if genre is empty |
| Decade / year | Yes (`year` field, `sort` by year) | Year text filter; decade = 10-year range [ASSUMPTION: year filter accepts a single year or text; test in Phase 1] |
| Difficulty | Yes (`difficulty` plus `diff_*` intensity) | API `difficulty`, `minIntensity`/`maxIntensity` |
| Instrument | Yes (single or list) | API `instrument` |
| Song length | Yes (`minLength`, `maxLength`) | API |
| Note density (NPS) | Yes (average and max NPS) | API |
| Has lyrics, vocals, video, solos, tap notes, etc. | Yes (boolean flags) | API |
| Known chart issues | Yes (`hasIssues`) | API `hasIssues` and `notesData` |
| Quality reviewed (drums) | Yes (`drumsReviewed`) | API |
| Charter review status | Site-wide: charters are admitted through an application and guidelines process | Treat listed charts as reviewed at a basic level; show issue flags |

Genres and years come from each chart's `song.ini`, so they are only as complete as the charter made them. Show "unknown genre/year" as a category instead of hiding it [ASSUMPTION about data quality; measure in Phase 2].

### 4.4 Difficulty and quality indicators

- `diff_*` values (0–6) are the charter's own difficulty rating per instrument [CONFIRMED, chart-spec].
- Chorus Encore "intensity" and NPS come from `scan-chart` analysis of the notes [CONFIRMED, API docs]. This is more objective than `diff_*`.
- **Chart issues:** `notesData` includes issues found by `scan-chart` [CONFIRMED, API docs; scan-chart docs mention checks such as chart folder issues, unsorted or duplicate notes, and more]. The full list was not read in Phase 0 [ASSUMPTION: `hasIssues` covers things like missing star power, short leading silence, bad end event; the MoonScraper issue list mentions such checks].
- **Local health:** Backstage can check the user's own library for missing `song.ini`, missing chart file, missing audio, duplicate charts, and folders with more than one song [PROPOSED]. Deep chart validation needs a parser (see `FEASIBILITY.md`).

### 4.5 Previews

- Chorus Encore shows chart previews on the website (credits list "Chart Preview Support") [CONFIRMED].
- The API docs read in Phase 0 do not document a preview endpoint for third-party apps [CONFIRMED: not documented].
- Options for Backstage [PROPOSED]:
  - Open the chart page on `enchor.us` in the browser for previews ("Preview on Chorus Encore").
  - Play a local audio preview of songs already installed in the library (the user already has those files) [CONFIRMED feasible].
  - For remote previews, only use a documented or clearly permitted method. Do not download and re-host audio. This is [EXPERIMENTAL] until permission or a documented method exists.

### 4.6 Licensing and copyright rules

- Backstage does not host, bundle or distribute any songs, charts or audio [PROPOSED policy].
- Backstage only stores metadata (titles, artists, hashes, source links) and downloads files from the source the user chose [PROPOSED policy].
- Chorus Encore: community charts, reviewed charter applications; chart files hosted on Cloudflare R2; charters keep their charts on their own Google Drive folders [CONFIRMED]. The API docs allow third-party apps to search with `source: "api"` and no key [CONFIRMED]. Backstage should still be polite, cache results, attribute charters, and stop using the API if asked [PROPOSED].
- RhythmVerse: does not host most content; links to where authors host it. It forbids indexing "gameplay-specific commercial content" (charts, tempo maps, exclusive audio from commercial games) [CONFIRMED, RhythmVerse copyright policy]. No public API yet [CONFIRMED, FAQ/about].
- Audio copyright belongs to the artists and labels. A chart is a charter's work, but the audio in it may be copyrighted. Users download at their own responsibility from the charters' chosen hosts. Backstage must not provide tools to bypass copyright (no YouTube rippers, no paid game chart extraction, no torrent search) [PROPOSED policy].
- Official Clone Hero charts are distributed by the Clone Hero team through the official launcher [CONFIRMED]. Backstage should not mirror them.
- Chart takedown: if a chart disappears from Chorus Encore, Backstage's cached link should expire. Re-check availability before download and handle 404 cleanly [PROPOSED].

### 4.7 Reliability

- Chorus Encore is run by one main developer and funded through Patreon; API limits exist and are "subject to change" [CONFIRMED, API docs and Patreon page]. It is a single point of failure. Backstage must keep working offline and show clear errors when the API is down [PROPOSED].
- RhythmVerse is community-run and funded by Patreon/donations; it has no published API contract [CONFIRMED].
- Direct download hosts (Google Drive, Mediafire, Dropbox) can require browser interaction or quota. Bridge and Chart Manager both report handling many hosts, and Chart Manager opens MEGA links in the browser instead [REPORTED]. Backstage should support direct `.sng` first and clearly say when a link must be opened in the browser [PROPOSED].
- `scan-chart` (npm, MIT, v8.0.3) is the reference chart parser, validated against 40,000 charts [CONFIRMED, npm and chart-spec]. Note: the GitHub repository has no licence file, but the npm package declares MIT [CONFIRMED via npm registry]. Treat the licence as MIT and record it; confirm with the author before copying code [PROPOSED].

---

## 5. Existing software comparison

| App | Licence | What it does | What it does not do (relevant gaps) |
| --- | --- | --- | --- |
| **Bridge** (`Geomitron/Bridge`) | GPL-3.0 | Desktop client for Chorus Encore: search, multi-select queue, download to folder or `.sng`, cancel/retry, in-app update, themes, advanced search, chart issue scanner. Electron + Angular. | No guitar connection, no Clone Hero install/update, no diagnostics, no stats, no RhythmVerse, no library cleanup beyond downloading. |
| **Chart Manager** (`xlzipx/clone-hero-chart-manager`) | MIT | Electron + React. Searches Chorus Encore and RhythmVerse, previews, one-click install, library management, Spotify playlist import, setlists, duplicate compare, Rock Band conversion (Onyx), offline catalog, music player, game launcher, auto-update. | No guitar adapter / diagnostics / calibration, no Clone Hero install or update, no performance stats or practice features. |
| **Clone Hero Companion** (`Cr4zySh4rk/clone-hero-companion`) | GPL-3.0 | Music videos and synced lyrics for charts, library manager, Chorus Encore/RhythmVerse downloader, Spotify import, setlists, duplicate finder, play stats from `scorestats.json`, read-only CH Leaderboards view, cloud sync. | Not local-first by default (accounts and cloud features), no guitar setup or diagnostics, no Clone Hero installer. |
| **Clone Sidekick** (`Insanity404/Clone-Sidekick`) | GPL-3.0 | Self-hosted web app: search Chorus Encore, preview charts in browser, queue downloads into the Songs folder, library view. | Runs as a local web server; no guitar hardware features. |
| **CHmon** (`Lordakius/CHmon`) | GPL-3.0 | Rust song and mod manager. | Niche, terminal/TUI style; no guitar setup. |
| **Chorus (old)** (`Paturages/chorus`) | GPL-3.0 | Old web chart search engine. | Archived. |
| **Clone Hero Launcher** (official) | Closed source | Installs and manages Clone Hero builds, official charts, settings, leaderboards shortcut. | Official only; no community chart search, no RhythmVerse, no library tools, no guitar diagnostics. |
| **YARG + YARC Launcher** | LGPL-3.0 (game); launcher under YARG Licence | Open-source Rock Band-style game with vocals; reads the same song folders and `.sng`. | Different game; not a Clone Hero companion. |
| **RB4InstrumentMapper** | MIT | Xbox One instrument → virtual controller mapper for Windows. | Not needed with Clone Hero v1.1 natively; no setup wizard for Clone Hero, no diagnostics UI. |
| **ScoreSpire** | Closed | Third-party Clone Hero score tracker. | Shut down; official Clone Hero Leaderboards replaced it [CONFIRMED, Clone Hero blog]. |
| **Fullcombo** | Website | Original free music charts with FC tracking. | Not a desktop companion. |

**Gaps that Backstage can fill** [PROPOSED]:
1. One guided flow from adapter → guitar → Clone Hero version → first song → play.
2. Clone Hero install and update inside the same app (official source only).
3. Guitar diagnostics and calibration help.
4. Performance statistics and practice suggestions from local data.
5. Search across Chorus Encore plus official/community sources, with clear licensing.
6. Library health, duplicates, backups, and offline browsing.
7. Still lightweight: works with the tray, no account, no telemetry.

**Reuse before rebuild** [PROPOSED]:
- Search and downloads: Chorus Encore API v1 (reuse the service; follow the same model as Bridge).
- Chart scanning: prefer reusing `scan-chart` (MIT on npm) or its rules; do not rewrite the chart spec from memory.
- Rock Band conversions: Onyx (GPL-3.0) only if Backstage stays GPL-3.0.
- Xbox One input: RB4InstrumentMapper (MIT) for the legacy path and possibly for diagnostics; prefer Clone Hero v1.1 native support.
- Updates: Velopack (MIT).
- Archives: SharpCompress (MIT), or a well-maintained equivalent.
- Clone Hero installs: official Launcher or official GitHub release assets.

---

## 6. Open questions for Phase 1 and later

| # | Question | Phase | How to test |
| --- | --- | --- | --- |
| Q1 | Which exact RB4 guitar model is in use (Stratocaster, Jaguar)? | Phase 1 | **Answered:** Rock Band 4 Fender Jaguar (owner, 2026-12-21; firmware v6.02). |
| Q2 | Does Windows list the paired guitar as a PnP device with a stable ID? | Phase 3 | **Partly answered:** owner reports Windows shows the Jaguar as a child of the wireless adapter. Backstage's read-only PnP probe has not yet run on that PC. |
| Q3 | Does the adapter show `OK` status when plugged into the target Windows system? | Phase 1 | Plug in the adapter, run the read-only PnP check again. |
| Q4 | Does Clone Hero v1.1.0.6169 auto-map all guitar controls (frets, strum, whammy, tilt) on Windows 11 build 26300? | Phase 3 | Update to v1.1, pair, open the mapper, check each control. |
| Q5 | Does `CloneHero-Win-x64.zip` extract cleanly to a user folder and run in portable mode? | Phase 1 | Download from official release, verify SHA-1, extract, run. |
| Q6 | Does Clone Hero write `scorestats.json` per play in v1.1.0.6169? Where? What format? | Phase 4 | Play one song, inspect the data folder. |
| Q7 | Can Backstage trigger a song rescan without user clicks? | Phase 1 | Check for command-line options or file-watch behaviour. If not, show a reminder. |
| Q8 | Does Chorus Encore's `year` filter accept a decade range or only text? | Phase 2 | Send a test request with `source: "api"`. |
| Q9 | Does Chorus Encore allow a third-party preview method? | Phase 2 | Look for docs; ask the maintainer. Until then, link out. |
| Q10 | Can RB4InstrumentMapper run beside Clone Hero v1.1 without conflict (for diagnostics)? | Phase 3 | Start the mapper, open Clone Hero, check input. |
| Q11 | Is the app account able to open issues or push to the repository? | Phase 0 | Tested: yes. `main` was pushed; 5 milestones and 26 issues were created. See `CHANGELOG.md`. |

---

## 7. Sources

Primary sources checked on 2026-12-19:
- Clone Hero releases and posts: `clonehero.net/releases`, `clonehero.net/releases/v1.1.0.6169`, `clonehero.net/2026/04/30/ch-v1.1-release.html`, `clonehero.net/2026/02/17/ch-leaderboards-ptb-4-release-devlog.html`, `clonehero.net/launcher`, `clonehero.net/eula`, `clonehero.net/releases/v1.1.0.6085`.
- GitHub: `github.com/clonehero-game/releases` (API: latest release v1.1.0.6169-final and asset sizes), `github.com/TheNathannator/RB4InstrumentMapper`, `github.com/Geomitron/Bridge`, `github.com/Geomitron/scan-chart`, `github.com/xlzipx/clone-hero-chart-manager`, `github.com/ViGEm/ViGEmBus`.
- Clone Hero Wiki: Adding Custom Songs, Installation, Data Locations, Controls, How to Play, Calibrating Audio and Video, Receivers and Dongles, All First-Party Guitars, FAQ, Common Issues, Migration.
- Chart specification: `chart-spec.enchor.us` (song folders, `.sng`, `song.ini` reading rules, scan-chart).
- Chorus Encore API docs: `docs.enchor.us` ("Chorus Encore API"), `enchor.us/guidelines`, `enchor.us/privacy`.
- RhythmVerse: `rhythmverse.co/faq`, `rhythmverse.co/copyright_policy`, `rhythmverse.co/about`.
- Harmonix support: "How do I connect a guitar controller to my PC" (Xbox One Stratocaster/Jaguar, firmware update).
- Microsoft / Xbox Support: "Set up the XBOX Wireless Adapter for Windows", "Troubleshoot the XBOX Wireless Adapter for Windows"; Microsoft Q&A (xboxgip.sys, "XBOX ACC").
- Other: `fullcombo.net/about`, `customsongscentral.com`, `rhythmidol.com/charts`, `github.com/Cr4zySh4rk/clone-hero-companion`, `github.com/coolcarp/clonehero-score-exporter`, `github.com/Geomitron/scan-chart` npm metadata, `github.com/velopack/velopack`, `github.com/adamhathcock/sharpcompress`, `github.com/AvaloniaUI/avalonia`, `github.com/YARC-Official/YARG`, `github.com/YARC-Official/YARC-Launcher`.
- Local PC: PowerShell `Get-PnpDevice` filter, installed-program registry entries, `Documents\Clone Hero\settings.ini`, file listings (read-only).
