# Physical qualification — 2026-12-24

[EXPERIMENTAL] Windows qualification of Project Backstage 0.1.3 candidate with the
Pocket Remix Studio 2.8.0 reconnect candidate. No stable release was published. Existing
installs, checkpoint, songs, profiles, backups and Nektar mappings were not modified.

## Candidate and launcher

- Launcher: `C:\Users\ilike\Desktop\Backstage.lnk` ->
  `C:\workspace\Candidates\Final-20261222\Backstage-0.1.3\Backstage.App.exe`.
- Pocket Remix executable saved in `%LOCALAPPDATA%\Backstage\config.json`:
  `C:\workspace\Candidates\Qualified-20261224\PocketRemixStudio-2.8.0-reconnect\Pocket Remix Studio.exe`.
- Backstage branch `freebuff/6858ca9ba666716b4e18b315` at `9f94779` (PR #27).
- Pocket Remix branch `feature/performance-bridge-2.8.0` at `d7e7d15`.
- Local report and checksums:
  `C:\workspace\Candidates\Qualified-20261224\QUALIFICATION-20261224.md` and
  `SHA256SUMS.txt`.
- Evidence: `C:\workspace\Qualification-20261224\evidence\`.

## Startup, reconnect and shutdown [CONFIRMED]

- **Clean startup:** after fully closing Backstage, setting the new Pocket Remix path in
  `config.json` and launching the desktop shortcut, **Start Performance Session**
  launched the new `Pocket Remix Studio.exe` and Clone Hero v1.1.0.6169. Backstage
  reported "All steps passed" and Ghost showed one authenticated event-stream client.
  The config kept the new path.
- **Reconnect:** stopping and restarting a session while Pocket Remix stayed open made
  Pocket Remix rediscover the new loopback URL and token and reconnect without reload;
  the Backstage session check passed with no warning. The fixed candidate includes
  `createGhostReconnectController` in `js/ghost-client.js` and 3 tests in
  `tests/node/ghost-reconnect.test.mjs`; the full Pocket Remix Node suite passed 56/56.
- **Graceful shutdown:** **Stop Performance Session** closed session-owned Clone Hero and
  Pocket Remix gracefully and removed the per-run token and session record. No stale
  processes remained.
- **Config caveat:** editing `config.json` while Backstage is running does not persist
  because the running instance rewrites the file from memory on Stop. Edit it while
  Backstage is closed, or use Browse in the app. This caused the previous Pocket Remix
  path to be launched during an earlier test.

## Playback and audio measurements [CONFIRMED]

Measured with the Backstage CLI `audio-capture --json`: WASAPI shared-mode loopback of
the default playback device (system mix, read-only, `simulated: false`, `live: true`),
master held at 12%.

### Folder chart — Backstage Qualify (`ec5c7348e17b-bd5b5152`, 7 channels)

Channels: vocals, guitar, rhythm, bass, drums, keys, song. Mode: Live Remix
Performance, sync status `ManualSynchronization`.

- Baseline (all stems 82%, master 12%): peak `0.1039`, RMS `0.01546`, 400 blocks /
  176400 frames (4 s).
- Guitar solo at 82%: peak `0.0430`, RMS `0.00612`; at 20%: peak `0.01049`, RMS
  `0.00149`; at 0%: peak/RMS `0`. All stems muted: peak/RMS `0`.
- Per-stem mute/solo matrix: all seven channels resolved correctly. Muting set the
  channel gain to `~0.0001` or `0`; soloing set the soloed channel to `0.82` and all
  others to `<= 0.0004`.
- FX on mix: low-pass 100% RMS `0.01635`/peak `0.1009`; bass boost 100% RMS `0.02332`/
  peak `0.1167` vs baseline `0.01546`/`0.1039`; reverb 100% left a decaying tail after
  pause (`[0.0137, 0.014, 0.0037, 0.0016]`) vs dry `[0, 0, 0, 0]`.
- Pause: position stayed at `1.077` for 1.5 s, then Play resumed playback.
- Manual Sync start: playback started in Live Remix Performance and a 600-block capture
  measured peak `0.1042`, RMS `0.01487`.
- Latency and ±50/±10 ms nudges: displayed value, localStorage and reported
  `latencyOffsetMs` matched and reset to 0.
- Normal Clone Hero guard: Play and Sync start were blocked with the routing message;
  `trackBusGain` was 0 and a separate 3 s capture measured peak/RMS `0`. Returning to
  Live restored `trackBusGain: 1`.

### Other sources

- **Backstage Pack** (`.sng`, `b1879e79aa35-ebac2ed2`, 3 channels guitar/bass/drums):
  peak `0.1083`, RMS `0.01490`; muting guitar set gain 0 and RMS `0.01438`. The `.sng`
  SHA256 remained `553b88e6a85893fa183d5f2744378d253fbdf9f852a4febf525ec0da79827f8d`.
- **Backstage Mixdown** (folder, `df4c92116d0e-5bfb1aaa`, one Master mix channel):
  peak `0.0978`, RMS `0.01166`; no instrument channels appeared.
- Results were reproduced on the new reconnect build.

## Nektar LX25+ [CONFIRMED / EXPERIMENTAL]

- Detected: `USB\VID_2467&PID_2016&MI_00`, MIDI endpoint `Impact LX25+`; backend `web`,
  profile `lx25-studio`, 34 saved overrides, keyboard zone 60–84, soft takeover false.
- Real hardware event observed: CC 17 ch16 -> `fxBankKnob4` -> `fx.distortion`
  (`simulated: false`).
- Mapped-control probe through Pocket Remix's own `midi.simulateControl` path: pads 1–4
  toggled mutes, pads 5–8 resolved and loop pads started playback, 16 knobs mapped to
  stem volumes/FX, faders CC46 and CC20 moved master, transport CC102–107 mapped and
  Rewind/Forward/Stop/Play/loop worked, keyboard zone rejected note 59 and accepted
  note 60, and pitch bend routed to the sampler.
- No mappings or settings were edited; `Nektar-LX25-Final.json` was not modified.

## Remaining physical checklist (owner)

1. With the session running and a song selected in Clone Hero (song/instrument music
   volume at 0 in Clone Hero if Pocket Remix alone should play), choose **Live Remix
   Performance**, click **Sync start**, and listen on the output device to confirm audio
   is audible at a safe level.
2. Move the physical Nektar LX25+ controls in both banks: Inst-bank knob/pad/fader,
   Inst <-> Mixer bank switch, Mixer-bank FX knob/fader, transport Play/Stop/loop,
   keyboard zone notes 60–84 and pitch/mod wheels.
3. Pair/wake the Jaguar guitar, confirm Clone Hero detects it, and play briefly with
   Pocket Remix stems and the Nektar connected together.

## Real limitations

- Automatic synchronization is not available: Clone Hero exposes metadata but not
  playback position/transport. Manual synchronization and latency nudges remain the
  supported option; drift is not measured.
- WASAPI loopback records the default output device's system mix, not one process, and
  is not a human listening test.
- Nektar controls other than the single observed CC event were verified via the app's
  MIDI simulator path, not by moving every physical control.
- The Jaguar guitar was not present as a USB device (`VID_0E6F` absent) during this
  pass, so physical guitar pairing/gameplay and simultaneous guitar + Nektar use remain
  untested here.
- During the Pocket Remix playback probes, chart selection used the authenticated Ghost
  API and DOM controls; real `currentsong.txt` auto-detection was verified separately.
