# Project Backstage

An all-in-one companion for Clone Hero. Backstage aims to make five things easy:

1. Connect a guitar controller.
2. Install or locate Clone Hero.
3. Find free songs and charts.
4. Install and organise them.
5. Launch Clone Hero and play.

**Status: implementation in progress; physical verification pending.** The .NET solution builds and its core, Windows-platform and UI section tests pass in CI on Windows, and the core tests pass on Ubuntu; the Windows installation candidate workflow builds, installs, upgrades and uninstalls the candidate on a runner. Baseline CI passed on `e9fc7ba` [CONFIRMED; GitHub Actions]. On 2026-12-21 live checks from a Linux workspace fixed two real defects: the Chorus Encore client now reads the live API shape (numeric `chartId`, object issue lists) and the `.sng` reader accepts real files (absolute index offsets); a real chart was downloaded, validated, installed and found by the library scan [CONFIRMED; local run, 181 core tests passed]. Both CI workflows passed on commit `9cbeecc` [CONFIRMED; GitHub Actions runs 50761243626 and 50761243823], including the Windows installer candidate and its artifact `backstage-windows-candidate`. Windows WPF clicks, the installer on the owner's PC and all physical hardware remain unverified.

**Clone Hero performance bridge (source complete, candidate pending):** Backstage now scans Clone Hero charts (folders and `.sng`), prepares one song's original stems read-only in its own cache, and serves them on authenticated loopback `ghost/v1` endpoints to Pocket Remix Studio, which adds a dynamic original-stem mixer, manual sync/nudge controls, routing guards and a fifth Nektar profile **LX25+ Clone Hero**. Clone Hero exposes song metadata only (no playback clock), so synchronization is honestly manual; Backstage cannot mute Clone Hero. See [PERFORMANCE_BRIDGE.md](PERFORMANCE_BRIDGE.md). Automated checks passed in the Linux workspace (Core 220 tests; Pocket Remix Node 46 tests). Windows candidates and all physical rows are still pending.

**One-click Performance Session (candidate 0.1.2):** Home and Performance Session now have **Start Performance Session** and **Stop Performance Session**. Start checks stored paths, adapter and MIDI inputs, starts Ghost Performer, publishes and validates the loopback session record, launches Pocket Remix Studio, checks its local connection where supported, launches Clone Hero and optionally starts read-only audio capture; Stop closes only session-owned apps gracefully. Startup preferences save automatically. Both CI workflows passed on commit `ca48ae2` [CONFIRMED; GitHub Actions runs 50806864645 and 50806864712]; the artifact `backstage-windows-candidate` (id 17439288697) holds `candidate/BackstageStudio-Setup-0.1.2.exe` and `portable/Backstage-0.1.2-portable-win-x64.zip`. Physical tests on the target PC are still pending; see `SESSION_STATE.md` for the exact test state.

**Owner-reported hardware status (updated 2026-12-21):** the Rock Band 4 Fender Jaguar (VID_0E6F&PID_0170, firmware v6.02) is paired wirelessly with the Xbox Wireless Adapter (VID_045E&PID_02FE), was recovered earlier (do not flash again) and was physically tested successfully in Clone Hero. The Nektar Impact LX25+ has working dual-bank mappings (Inst selects the original mixer controls; Mixer selects the individual FX controls; Soft Takeover is optional). Backstage and Pocket Remix Studio have a verified local Ghost Performer connection. Verified paths: Clone Hero `C:\Games\CloneHero-v1.1.0.6169\Clone Hero.exe`; Pocket Remix Studio `C:\workspace\PocketRemixStudio-Responsive\PocketRemixStudio.exe` [REPORTED, owner message]. Clone Hero v1.1 supports it natively; RB4InstrumentMapper is not needed for normal play. Do not flash the firmware again. Backstage-side tests of each control are still pending in `PHYSICAL_QUALIFICATION.md`.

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
| [PERFORMANCE_BRIDGE.md](PERFORMANCE_BRIDGE.md) | Clone Hero original-stem performance bridge: local protocol, song import, dynamic mixer, manual sync, routing modes, setup, rollback and build steps. |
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
