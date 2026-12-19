# Project Backstage

An all-in-one companion for Clone Hero. Backstage aims to make five things easy:

1. Connect a guitar controller.
2. Install or locate Clone Hero.
3. Find free songs and charts.
4. Install and organise them.
5. Launch Clone Hero and play.

**Status: Phase 0 (research and planning) is the current phase.**
This repository holds research documents only. There is no application code yet.

---

## Recommended path for the current PC (short version)

Findings from a read-only check of the PC on 2026-12-19:

| Item | Found |
| --- | --- |
| OS | Windows 11 Pro, build 10.0.26300 |
| Xbox Wireless Adapter | Device record `USB\VID_045E&PID_02FE\425264`, class Net. Status `Unknown` at check time (adapter was not active or was unplugged). |
| Clone Hero | Installed: v1.0.0.4080-final at `C:\Program Files\Clone Hero\` (release from November 2022). |
| Clone Hero data | `Documents\Clone Hero` exists. `Songs` folder is empty. `settings.ini` has audio and video offsets at 0. |
| Score and cache data | `%USERPROFILE%\AppData\LocalLow\srylain Inc_\Clone Hero` exists (`songcache.bin`, logs, icons). |
| Driver / helper software | ViGEm Bus Driver 1.22.0, vJoy Driver and vJoy Device are installed. |
| RB4InstrumentMapper | No install found in the checked locations. |
| Clone Hero Launcher | Not found in the installed programs list. |

**The main finding:** Clone Hero v1.1 (official release, May 2026) supports Xbox One Rock Band 4 instruments natively. The official v1.1 release post lists the Mad Catz RB4 Stratocaster, RB4 Jaguar and PDP Riffmaster. It says RB4InstrumentMapper is no longer required. This PC has v1.0, which does not have this support.

**Suggested steps for the user (not run in Phase 0):**

1. Update Clone Hero to **v1.1.0.6169** (2026-12-10) from the official site or official launcher. See `RESEARCH.md` for links and hashes.
2. Plug in the Xbox Wireless Adapter for Windows. Check that Windows shows it with no error in Device Manager.
3. Pair the guitar with the adapter: press the adapter button, turn on the guitar, hold the guitar sync button until the Xbox light flashes quickly. If the guitar does not pair, use the Windows "Add Bluetooth or other device" > "Everything else" method. A Jaguar guitar may need a firmware update first.
4. Start Clone Hero v1.1, press Start on the guitar, pick a profile with the Green fret.
5. Install charts into the `Songs` folder and use **Scan Songs** in Clone Hero (Settings > General).

These steps are based on official sources. They were not tested on this PC in Phase 0, because the adapter was not active and the guitar was not seen.

---

## Documents

| File | What it covers |
| --- | --- |
| [RESEARCH.md](RESEARCH.md) | Verified facts: this PC, hardware, Clone Hero, song sources, existing apps. |
| [BRAINSTORMING.md](BRAINSTORMING.md) | Existing software review, feature ideas, differentiators, UX concept. |
| [FEASIBILITY.md](FEASIBILITY.md) | What is easy, hard, risky or unknown. Open questions. |
| [ARCHITECTURE.md](ARCHITECTURE.md) | Proposed architecture, data flows, storage, update design. |
| [ROADMAP.md](ROADMAP.md) | Prioritised feature list and phased plan with exit criteria. |
| [SECURITY.md](SECURITY.md) | Security rules, download checks, privacy, licensing table. |
| [CHANGELOG.md](CHANGELOG.md) | Changes to this repository. |
| [AGENTS.md](AGENTS.md) | Rules for AI agents and contributors. |
| [LICENSE](LICENSE) | GNU GPL v3.0. |

Every document marks each statement as one of:

- **[CONFIRMED]** — checked in an official or primary source (or observed on the PC).
- **[REPORTED]** — stated by a credible third party, not checked in a primary source.
- **[ASSUMPTION]** — a reasoned guess. Must be tested.
- **[EXPERIMENTAL]** — a possible idea that is not known to work.
- **[PROPOSED]** — a design choice for Backstage that is not built yet.

---

## Product rules

- Free. No paid APIs, no subscriptions, no accounts required.
- Local-first. The library, settings and stats stay on the PC.
- No telemetry. Backstage does not collect or send usage data.
- Open-source dependencies only, with licences recorded in `SECURITY.md`.
- Windows 11 first.
- One-click install. Routine updates happen in place from GitHub Releases.
- Downloads are verified with SHA-256. Archives are extracted safely.
- Backstage does not bundle Clone Hero, and does not distribute songs or charts.
- Backstage never modifies Clone Hero's program files. It works with separate data folders only.
- Backstage is not affiliated with Clone Hero, Harmonix, Epic Games, PDP, Mad Catz or any chart source.

---

## Licence

GNU General Public License v3.0 or later (`GPL-3.0-or-later`). See [LICENSE](LICENSE).
This keeps Backstage compatible with reuse of GPL-licensed community tools.
