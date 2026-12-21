# Physical qualification checklist

Every item below is **PENDING** until it is performed on the real Windows 11 machine
(Ryzen 9 5950X, RTX 3060 Ti 8 GB, 32 GB RAM). A passing CI run, simulated test or unit
test never converts an item to PASSED. Record date, Backstage commit and Pocket Remix
commit with each result. ISO dates; one result row per test.

Statuses: PENDING / PASSED / FAILED / N-A (with reason).

**Owner-reported hardware and integration results (latest mission message, 2026-12-21; not yet re-observed by this workspace):**

- Workstation: Windows 11. Rock Band 4 Xbox One Fender Jaguar (VID_0E6F&PID_0170, firmware v6.02) was recovered earlier and **physically tested successfully in Clone Hero**. Do not flash the guitar again. Xbox Wireless Adapter VID_045E&PID_02FE; Windows shows the Jaguar as a child of the adapter; the guitar light is solid; the adapter also connected a regular Xbox controller; firmware recovery completed its native write.
- Nektar Impact LX25+ **working dual-bank MIDI mappings**: the Inst button selects the original mixer controls; the Mixer button selects the individual FX controls. Soft Takeover is optional; immediate response works when it is disabled.
- **Backstage and Pocket Remix Studio have an established, verified local Ghost Performer connection.**
- Verified application paths: Clone Hero `C:\Games\CloneHero-v1.1.0.6169\Clone Hero.exe` (older install `C:\Program Files\Clone Hero\`); latest working Pocket Remix Studio `C:\workspace\PocketRemixStudio-Responsive\PocketRemixStudio.exe`.
- A read-only check of Backstage's config previously showed the older `PocketRemixStudio-Backstage-1` path. The new resolver migrates it to the Responsive path when present, saves it and does not silently revert; confirming the saved `config.json` value is row 17.10.

Rows marked PASSED (owner-reported) come only from owner messages; they still need a recorded Backstage or Clone Hero observation before the agent can call them confirmed. Backstage-side rows and all one-click Performance Session rows (section 17) stay PENDING.

## 1. Rock Band 4 Fender Jaguar guitar

| # | Test | Pass criteria | Status |
| --- | --- | --- | --- |
| 1.1 | Guitar powers on with fresh batteries | Xbox button light turns on | PASSED (owner-reported, 2026-12-21; light solid after pairing) |
| 1.2 | Pairs with the Xbox Wireless Adapter (adapter button first, then guitar sync) | Adapter and guitar lights go solid | PASSED (owner-reported, 2026-12-21: wirelessly paired; Windows shows Jaguar as child of VID_045E&PID_02FE) |
| 1.3 | Windows lists an `Xbox compatible game controller` after pairing | Device appears in Windows Settings | PENDING |
| 1.4 | Clone Hero v1.1+ reads the Jaguar natively | Frets/strums register in Clone Hero input view without RB4InstrumentMapper | PASSED (owner-reported, 2026-12-21: Jaguar recovered and physically tested successfully in Clone Hero) |
| 1.5 | Firmware update need determined by the pairing/input test | Only updated if pairing fails; official tool used; decision recorded | N-A for further updates: owner reports firmware v6.02 and a completed native firmware recovery write (2026-12-21); do not flash again. Backstage pairing gate still to be observed. |
| 1.6 | Whammy, tilt and pickup switch travel and centre | Analog values behave in Clone Hero/`joy.cpl` | PENDING |

## 2. Xbox Wireless Adapter for Windows

| # | Test | Pass criteria | Status |
| --- | --- | --- | --- |
| 2.1 | Adapter detected by Backstage Diagnose and Repair | Controller Center reports Adapter OK with driver problem code 0 | PENDING |
| 2.2 | Adapter survives a reboot and re-pairs | Guitar reconnects without re-pairing | PENDING |
| 2.3 | Adapter never shows `XBOX ACC` | Light solid; if not, Xbox Accessories reset performed and re-tested | PENDING |

## 3. Nektar Impact LX25+ keyboard

| # | Test | Pass criteria | Status |
| --- | --- | --- | --- |
| 3.1 | USB enumeration | Windows MIDI lists the LX25+ in Backstage after Refresh MIDI devices | PENDING |
| 3.2 | Live MIDI test: keys | Note On/Off events route through the MIDI engine | PENDING |
| 3.3 | Live MIDI test: knobs/pads | CC events route; velocity threshold respected | PENDING |
| 3.4 | Pitch bend and modulation | Pitch bend events route; modulation CC maps | PENDING |
| 3.5 | MIDI Learn | A pressed key assigns the selected action and persists in `midi-profile.json` | PASSED (owner-reported, 2026-12-21: working dual-bank MIDI mappings; Inst selects original mixer controls, Mixer selects individual FX controls; Soft Takeover optional) |
| 3.6 | Stuck-note cleanup | Holding a key and pulling the USB cable releases the note in Backstage | PENDING |
| 3.7 | Measured latency | Key press to UI event measured (software estimate labelled as such, not end-to-end audio latency) | PENDING |

## 4. Clone Hero

| # | Test | Pass criteria | Status |
| --- | --- | --- | --- |
| 4.1 | Backstage launches Clone Hero | Game starts; no Clone Hero program file modified | PENDING |
| 4.2 | Installed song appears and plays | Song list refreshes; chart loads | PENDING |
| 4.3 | Jaguar input in gameplay | Frets/strums/whammy work in an actual song | PASSED (owner-reported, 2026-12-21: physically tested successfully in Clone Hero) |

## 5. Pocket Remix Studio

| # | Test | Pass criteria | Status |
| --- | --- | --- | --- |
| 5.1 | Desktop app found by Backstage | Pocket Remix section shows the exe path | PASSED (owner-reported, 2026-12-21: verified working path `C:\workspace\PocketRemixStudio-Responsive\PocketRemixStudio.exe`; saved-path persistence fix to confirm in 17.10) |
| 5.2 | Launch action | Backstage starts Pocket Remix; status reported | PENDING |
| 5.3 | Automatic session discovery | Pocket Remix connects without manual address/token copy | PASSED (owner-reported, 2026-12-21: verified local Ghost Performer connection between Backstage and Pocket Remix Studio) |
| 5.4 | Authentication | Requests succeed with the per-run token; wrong/missing token is rejected visibly | PASSED (owner-reported local connection verified; rejection of a wrong token is unit-tested only) |
| 5.5 | Sequencer/mixer/sampler usable while connected | No functional regression in Pocket Remix's own screens | PENDING |

## 6. Simultaneous Backstage + Ghost Performer + Pocket Remix

| # | Test | Pass criteria | Status |
| --- | --- | --- | --- |
| 6.1 | All three running together | No crash; event stream flows | PASSED (owner-reported, 2026-12-21: verified local Ghost Performer connection between Backstage and Pocket Remix Studio; one-click start of all three is row 17.1) |
| 6.2 | Host restart | New token published; Pocket Remix reconnects after its restart | PENDING |
| 6.3 | Client restart | Pocket Remix rediscovers the session | PENDING |
| 6.4 | Route policy holds | One playback owner per output; duplicate playback flagged, not silent | PENDING |

## 7–10. Input behaviour

| # | Test | Pass criteria | Status |
| --- | --- | --- | --- |
| 7.1 | Duplicate input detection (guitar + MIDI same control) | Duplicates flagged in the Controller Center | PENDING |
| 8.1 | Disconnect/reconnect (guitar) | Reconnects; profile restored; no stuck notes | PENDING |
| 8.2 | Disconnect/reconnect (LX25+) | Same, on MIDI | PENDING |
| 9.1 | Simultaneous guitar and MIDI input | No unintended duplicate inputs | PENDING |
| 10.1 | Audio routing and duplicate-playback protection | Backstage/Pocket Remix playback ownership behaves as the route plan says | PENDING |

## 11–13. Display

The app now has nine sections: Home, Discover, My Library, Controller Center,
Performance Session, Ghost Performer, Pocket Remix Studio, Settings and Update Centre.
Walk through every one at each setting; the rows below are PENDING until then.

| # | Test | Pass criteria | Status |
| --- | --- | --- | --- |
| 11.1 | 1080p UI, all nine sections | Every section readable; no clipped or overlapping controls; all buttons reachable by keyboard (Tab order) and announced correctly by Narrator | PENDING |
| 12.1 | 1440p UI, all nine sections | Same | PENDING |
| 13.1 | Windows scaling 100 %/125 %/150 %, all nine sections | Same, including dialogs and file pickers; no truncated status columns | PENDING |

## 14–16. Installation

| # | Test | Pass criteria | Status |
| --- | --- | --- | --- |
| 14.1 | Clean install from the workflow artifact | `BackstageStudio-Setup-*.exe` installs Backstage, SHA-256 matches `SHA256SUMS.txt`, the installer log exists at `%LOCALAPPDATA%\Backstage\logs\installer.log` | PENDING |
| 14.2 | Installer failure leaves machine recoverable | Declining or cancelling the optional Pocket Remix task, or interrupting the install, leaves no broken app or shortcut; the log names the step | PENDING |
| 14.3 | Optional Pocket Remix Studio install | Ticking the task downloads the official installer, its SHA-256 matches the release checksum, and Pocket Remix gets its own Apps & features entry and uninstaller | PENDING |
| 15.1 | Upgrade in place preserves data | Performance sessions, controller/MIDI profiles, config and library survive 0.1.0 → candidate, through the coordinated installer as well as Velopack | PENDING |
| 15.2 | Rollback | Velopack rollback restores the previous version with data intact | PENDING |
| 16.1 | Uninstall/reinstall preserves intended user data | The coordinated uninstaller removes Backstage and its shortcut but `%LOCALAPPDATA%\Backstage` survives; songs untouched; Pocket Remix is removed through its own uninstaller | PENDING |

## 17. One-click Performance Session (candidate 0.1.2)

These rows cover the new Start/Stop Performance Session flow, startup preferences, path persistence and safe shutdown. All are PENDING until run on the target PC. Automated Windows checks passed on `ca48ae2` (GitHub Actions runs 50806864645 and 50806864712: Core, Platform and UI 1080p/1440p section tests; 0.1.2 installer and portable candidate), but that is not a substitute for these physical rows. A connected-app step only proves a local authenticated connection; it never proves synchronized playback or stem manipulation.

| # | Test | Pass criteria | Status |
| --- | --- | --- | --- |
| 17.1 | Normal one-click startup | Start Performance Session with both apps stopped: steps show OK, Ghost Performer runs, session record validates, Pocket Remix Studio opens and connects, Clone Hero opens, song can be selected | PENDING |
| 17.2 | Applications already running | Second Start click or apps opened first: no duplicate windows and no error; already-running steps say so | PENDING |
| 17.3 | Missing controller or application | Missing Clone Hero stops with a clear error; missing adapter/MIDI/Pocket Remix shows a warning and still starts the rest | PENDING |
| 17.4 | Ghost API startup failure | Failure is shown as FAILED, no apps are launched, status explains why | PENDING |
| 17.5 | Pocket Remix connection failure | Connection step shows WARNING after the wait; Clone Hero still starts; message does not claim synchronized playback | PENDING |
| 17.6 | Repeated startup clicks | Buttons disable while busy; only one startup runs; no duplicate launches | PENDING |
| 17.7 | Safe shutdown | Stop closes only session-owned apps via graceful close; an open unsaved-work/close prompt stays open and is reported; Ghost Performer stops; unrelated apps stay open | PENDING |
| 17.8 | Configuration persistence across restarts | Startup preferences survive a Backstage restart and the last successful setup is the default | PENDING |
| 17.9 | Existing MIDI mapping preservation | LX25+ dual-bank mappings still work in Clone Hero after a session start and stop (Inst = original mixer controls, Mixer = individual FX controls) | PENDING |
| 17.10 | Saved Pocket Remix path stays on the Responsive build | `%LOCALAPPDATA%\Backstage\config.json` stores `C:\workspace\PocketRemixStudio-Responsive\PocketRemixStudio.exe` before and after a restart; the older `PocketRemixStudio-Backstage-1` path is not selected again | PENDING |
| 17.11 | Optional second-monitor / window placement | With two monitors the selected app moves to the second monitor and/or maximizes; with one monitor it stays on the main screen and the step says so | PENDING |
| 17.12 | Single Backstage instance | Starting Backstage a second time shows the already-running message and opens no second window | PENDING |
| 17.13 | Optional read-only audio capture in the session | With the preference on, capture starts and shows levels/onsets; Stop closes it; no audio endpoint changes | PENDING |

## Simulated-only evidence (already recorded)

- Virtual hardware lab, controller rules, ghost/v1 host, session store, MIDI engine and
  benchmark results: see `CHANGELOG.md` and the CI runs listed there. These are software
  results and are never substitutes for the rows above.


## 18. Clone Hero original-stem performance bridge (candidate after 0.1.2, 2026-12-21)

Run these rows on the target PC after installing a Backstage candidate and a Pocket Remix Studio
2.8.0 candidate in isolated folders. All rows are PENDING. They do not change the working
`PocketRemixStudio-Responsive` install or the checkpoint.

| # | Test | Pass criteria | Status |
| --- | --- | --- | --- |
| 18.1 | Preserve baseline | `C:\workspace\Backstage-Working-Checkpoint-20261221-073730` files, SHA256SUMS and working installs are unchanged; `settings\Nektar-LX25-Final.json` still has 35 mappings | PENDING |
| 18.2 | Clone Hero song export setup | In Clone Hero Settings > General, Export Current Song is on; Backstage detects the exported `currentsong.txt` (or the manual path override works) | PENDING |
| 18.3 | Automatic detection with extracted chart folder | Start session, select a chart with separate stems: Backstage shows the same title/artist and lists the real stems; Pocket Remix loads the same channels | PENDING |
| 18.4 | `.sng` chart | Select a `.sng`-only chart: chart resolves and all present stems load without modifying the `.sng` | PENDING |
| 18.5 | Combined-only chart | A chart with one mixed audio file shows one Master mix channel; no invented instrument channels appear | PENDING |
| 18.6 | Missing/unsupported audio and multiple versions | Chart with missing audio fails with a clear error; two versions of one song appear as separate candidates and can be prepared manually | PENDING |
| 18.7 | Song change and unload | Change songs in Clone Hero (or prepare another candidate): the previous channels unload and only the new chart's channels remain | PENDING |
| 18.8 | Dynamic mixer controls | Volume, mute, solo, level meter and per-channel FX work on the actual channels; demo/AI four-stem songs still work unchanged | PENDING |
| 18.9 | Routing mode Normal Clone Hero | Pocket Remix loads but stays paused and muted; Play/Sync start show the routing note; only Clone Hero is heard | PENDING |
| 18.10 | Routing mode Live Remix Performance | Set Clone Hero song and instrument music volumes to 0 in Clone Hero's own settings; choose Live mode; Sync start plays Pocket Remix stems while Clone Hero gameplay continues; no duplicate music | PENDING |
| 18.11 | Manual timing controls | Latency compensation persists after restart; Sync start, Pause Pocket Remix and -50/-10/+10/+50 ms nudges change Pocket Remix playback; UI never says Synchronized | PENDING |
| 18.12 | Monitoring mode | Switching to Monitoring pauses and mutes Pocket Remix; Backstage shows status only | PENDING |
| 18.13 | Connection loss recovery | Close/restart Backstage during playback: Pocket Remix pauses, shows connection lost, and recovers after Backstage returns; no stale audio | PENDING |
| 18.14 | Nektar LX25+ Clone Hero profile | Select LX25+ Clone Hero in Pocket Remix; knobs 1–8 change guitar/rhythm/bass/drums/vocals/keys/backing/other channels when present; master fader, pads, transport, keyboard zone and wheels still work; original profiles and INST/MIXER banks still work | PENDING |
| 18.15 | Soft Takeover optional | With Soft Takeover off, knob response is immediate; turning it on still works without jumps | PENDING |
| 18.16 | Jaguar gameplay preserved | Playing Clone Hero with the Jaguar works as before in Normal and Live modes; no Clone Hero files, driver settings or audio endpoints changed | PENDING |
| 18.17 | Offline operation | After initial setup, Backstage and Pocket Remix work with the network disconnected | PENDING |
| 18.18 | Safe Stop and restart | Stop Performance Session closes session-owned apps gracefully as before; no song audio is left playing; restarting returns to the last saved routing and latency settings | PENDING |
