# Project Backstage

An all-in-one companion for Clone Hero. Backstage aims to make five things easy:

1. Connect a guitar controller.
2. Install or locate Clone Hero.
3. Find free songs and charts.
4. Install and organise them.
5. Launch Clone Hero and play.

**Status: Phase 1 implementation is in progress.** The .NET solution builds and its core and Windows-platform tests pass in CI on Windows, and the core tests pass on Ubuntu, for commit `235a29f` [CONFIRMED; GitHub Actions run]. Draft application code and tests remain experimental until the first-song flow is verified end to end. Physical Jaguar, adapter and MIDI hardware verification is still pending.

---

## First-song setup

For an Xbox One Rock Band 4 Jaguar, use the Xbox Wireless Adapter for Windows; Jaguar firmware may need updating before pairing. Clone Hero v1.1 and newer supports Xbox One instruments natively, so RB4InstrumentMapper is not normally needed.

1. Install or update Clone Hero from its official site or launcher.
2. Pair the Jaguar with the adapter. If normal sync fails, use Windows **Add Bluetooth or other device** > **Everything else**.
3. In Clone Hero, press Start and choose a profile with the Green fret.
4. Find a chart from an authorised source, install it to a Songs folder, then use **Scan Songs** in Clone Hero.

These steps are based on official sources. Physical pairing and gameplay have not been verified in this project.

---

## Documents
| File | What it covers |
| --- | --- |
| [RESEARCH.md](RESEARCH.md) | Verified facts and open questions about hardware, Clone Hero, song sources and existing apps. |
| [BRAINSTORMING.md](BRAINSTORMING.md) | Existing software review, feature ideas, differentiators, UX concept. |
| [FEASIBILITY.md](FEASIBILITY.md) | What is easy, hard, risky or unknown. Open questions. |
| [ARCHITECTURE.md](ARCHITECTURE.md) | Proposed architecture, data flows, storage, update design. |
| [GHOST_PERFORMER.md](GHOST_PERFORMER.md) | Selected Ghost Performer architecture: local API, playback sync, MIDI routing, audio routing and virtual tests. |
| [ROADMAP.md](ROADMAP.md) | Prioritised feature list and phased plan with exit criteria. |
| [SECURITY.md](SECURITY.md) | Security rules, download checks, privacy, licensing table. |
| [PHYSICAL_QUALIFICATION.md](PHYSICAL_QUALIFICATION.md) | The physical-hardware test checklist: every row is PENDING until run on the target PC. |
| [CHANGELOG.md](CHANGELOG.md) | Changes to this repository. |
| [installer/](installer/) | The coordinated Windows bootstrapper: Backstage Studio plus the optional, separately licensed Pocket Remix Studio with a SHA-256 check. |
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
