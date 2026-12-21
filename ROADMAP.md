# ROADMAP.md — Priorities and Phases

Tags: **[CONFIRMED]** · **[REPORTED]** · **[ASSUMPTION]** · **[EXPERIMENTAL]** · **[PROPOSED]**.

This roadmap separates what is proven from what must be tested first. Each phase ends with exit criteria. A phase does not start until the previous exit criteria are met or explicitly waived.

**Implementation status (2026-12-21):** CI builds the solution and runs core, Windows-platform and 1080p/1440p UI section tests, and the Windows candidate workflow packs, installs, upgrades and uninstalls a Velopack candidate plus the coordinated Inno Setup bootstrapper (last confirmed baseline `e9fc7ba` [CONFIRMED; GitHub Actions]). In a Linux workspace the Core tests pass (181) and live checks fixed the Chorus Encore client (numeric `chartId`, object issue lists) and real `.sng` validation (absolute index offsets); a real chart was downloaded, installed, de-duplicated and listed by the library scan [CONFIRMED; local run 2026-12-21]. Commit `9cbeecc` passed both CI workflows, including the Windows installer candidate artifact `backstage-windows-candidate` [CONFIRMED; GitHub Actions runs 50761243626 and 50761243823]. The remaining Phase 1–3 exit criteria are physical: Clone Hero discovery/adapter readout on the target PC, one control-by-control Jaguar test in Backstage and Clone Hero, live audio capture, real MIDI reconnect, and an installed candidate run. Owner reports (2026-12-21) the Jaguar works physically in Clone Hero, the Nektar LX25+ dual-bank mappings work (Inst = original mixer controls, Mixer = individual FX controls) and the Backstage–Pocket Remix local Ghost Performer connection is verified [REPORTED]; one-click Performance Session startup/shutdown (orchestrator in Core, Start/Stop on Home and Performance Session, auto-saved startup preferences, second-monitor placement option, Pocket Remix path persistence fix) is built, locally tested (209 Core tests) and passed both CI workflows on `ca48ae2` (runs 50806864645 and 50806864712; candidate 0.1.2 artifact with portable zip), awaiting physical qualification [EXPERIMENTAL; CI CONFIRMED]. Phase 2 Discover/Library exists as a draft UI (search, filters, paging, one-click `.sng` install, library scan, duplicate detection by MD5); playlists, favourites, health report and link-outs from issues #11–#16 are not built yet. Phase 4–5 items (issues #21–#25) are not started. No GitHub Release is published.

---

## 1. Prioritised feature list

### P0 — Needed for the first usable build

| # | Feature | Phase | Why it is P0 |
| --- | --- | --- | --- |
| 1 | Find Clone Hero, read its version and data folders | 1 | Everything else depends on it. |
| 2 | Safe download service (HTTPS, SHA-256 record, atomic install) | 1 | Base of all installs. |
| 3 | Chorus Encore search with filters | 2 | Main value: find free songs. |
| 4 | One-click install of `.sng` into `Songs` | 1–2 | "Select and install" must be one click. |
| 5 | Local library index and offline browsing | 2 | Local-first promise. |
| 6 | Download queue with retry and clear errors | 2 | Multi-select installs must be reliable. |
| 7 | Guitar connection wizard (adapter, sync guidance, version gate) | 1–3 | Core mission: connect the guitar. |
| 8 | One-click launch | 1 | End of the flow. |
| 9 | Backstage updater from GitHub Releases | 1 | In-place updates requirement. |
| 10 | Backup of `settings.ini` before any write | 3 | Safe configuration changes. |

### P1 — Should have for a useful release

| # | Feature | Phase |
| --- | --- | --- |
| 11 | Clone Hero install/update helper (official source only) | 3 |
| 12 | Input viewer guide + diagnostics prototype | 3 |
| 13 | Calibration helper | 3 |
| 14 | Local health checks and duplicate detection | 2 |
| 15 | Favourites, playlists, wishlist | 4 |
| 16 | Library backup and restore | 4 |
| 17 | New-chart feed from followed charters | 2 |
| 18 | RhythmVerse link-out and other curated sources | 2 |
| 19 | Play statistics (if the data source is confirmed) | 4 |

### P2 — Could have

| # | Feature | Phase |
| --- | --- | --- |
| 20 | Practice recommendations and "almost FC" lists | 4 |
| 21 | Warm-up generator, session planner, setlist builder | 4 |
| 22 | Difficulty progression | 4 |
| 23 | Multiple player profiles | 4 |
| 24 | Similar songs and "What should I play tonight?" | 4 |
| 25 | Folder watcher and smart organisation | 2–4 |
| 26 | Session summary | 4 |
| 27 | Portable export/import of Backstage data | 4 |

### P3 — Later or experimental

| # | Feature | Phase |
| --- | --- | --- |
| 28 | Remote song previews (only with permission or a documented API) | 5+ |
| 29 | Big Picture (couch) mode | 5+ |
| 30 | Automated chart repair | 5+ |
| 31 | Clone Hero setlist export (after format verification) | 5+ |
| 32 | Optional background download service in the tray | 5+ |
| 33 | Community pack (zip/7z/rar) support with safe extraction | 5+ |

---

## 2. Phases

### Phase 0 — Research, brainstorming, feasibility (DONE for documentation)

Deliverables:
- `README.md`, `RESEARCH.md`, `BRAINSTORMING.md`, `FEASIBILITY.md`, `ARCHITECTURE.md`, `ROADMAP.md`, `SECURITY.md`, `CHANGELOG.md`, `AGENTS.md`, `LICENSE`.
- GitHub issues for features and milestones (if the account has permission; see `CHANGELOG.md` note).

Exit criteria:
- Facts and assumptions are clearly separated.
- Hardware, Clone Hero and song sources are documented with sources.
- A recommended setup path for the target controller and game exists.
- No application code is written in this phase.

Status notes:
- Documentation is complete and pushed to `main` on 2026-12-19.
- Milestones M0–M4 (#1–#5) exist. Issues #1–#25 cover the proposed features and phases; issue #26 (Phase 0 documents) and milestone M0 are closed. See `CHANGELOG.md`.

---

### Phase 1 — Walking skeleton (v0.1)

Goal: prove the riskiest plumbing with a small, real, usable app.

Scope:
- Confirm D1 stack choice with a throwaway prototype (if not already clear).
- Create solution: App, Core, Platform, Cli, Tests.
- `GameLocator`: registry + paths, version read, data folders, `settings.ini` read.
- Home screen with the checklist (static steps, real status for Clone Hero and adapter).
- `DeviceWatcher`: adapter presence and status (`VID_045E&PID_02FE`).
- Safe download primitive + SHA-256 recording.
- Chorus Encore client: one general search request from the CLI, respecting rate limits.
- Install one `.sng` into `Songs` atomically.
- Launch Clone Hero.
- Velopack packaging + update check against GitHub Releases (test channel can be local first).
- Run the experiments in `FEASIBILITY.md` §9 (items 1–7).

Exit criteria:
- App starts, finds Clone Hero v1.1, shows adapter status, launches the game.
- CLI can search Chorus Encore once and install one `.sng`; the song appears in Clone Hero after Scan Songs.
- An update from a test GitHub release installs in place and restarts.
- Experiments Q2–Q8 have recorded answers in `RESEARCH.md`.

Risks: WPF setup time; Velopack release pipeline on an empty GitHub repo (needs push access); Chorus Encore API contract details.

---

### Phase 2 — Discover and library (v0.2–v0.3)

Goal: the daily-use core: find songs, install them, browse offline, keep the library healthy.

Scope:
- Discover screen: one search box, filters, result cards, sorting, paging.
- Advanced search mapping; decade filter; hide-with-issues; instrument and difficulty chips.
- No-video install option; size hints.
- Download manager screen: queue, progress, retry, cancel, history.
- Local library index (SQLite): folders and `.sng` files; incremental rescans; folder watcher.
- Library screen: search, filters, sort, album art, offline.
- Health report: missing files, bad `song.ini`, empty folders, multi-song folders.
- Duplicate detection and "keep one" flow.
- Favourites, playlists, wishlist (local).
- Rescan reminder after installs; clone hero launch/reminder flow.
- RhythmVerse and community link-outs; charter following and new-chart feed.
- Clone Hero path settings and custom song folder option.

Exit criteria:
- A new user can search for an artist, filter by guitar + expert + decade, multi-select 10 charts, install them all, and see them in Clone Hero after Scan Songs.
- Library of 5,000 songs opens and filters in under 1 second on the target PC [ASSUMPTION for the target; measure].
- Health report finds a deliberately broken test folder and a duplicate pair.
- Offline mode: disconnect network, browse and open library, no errors.

Risks: `.sng` metadata reader; Chorus Encore rate limits during heavy paging; data quality of genre/year.

---

### Phase 3 — Guitar and Clone Hero setup (v0.4)

Goal: the "first mile" experience.

Scope:
- Guitar screen: wizard with live status, model picker (Stratocaster/Jaguar) if unknown.
- Sync guide with model-specific steps; Windows "Everything else" fallback; Jaguar firmware notice.
- Version gate: if Clone Hero < v1.1, offer official update route.
- Clone Hero install helper: official zip (verify SHA-1, extract to user folder) and official launcher option.
- Clone Hero update check and guided update (no file patching).
- Input viewer guide (always available).
- Diagnostics prototype (RB4InstrumentMapper CLI + XInput) behind an "Experimental" label; tests for frets, both strums, whammy, tilt, buttons.
- Calibration helper: read offsets, suggested values from a tap test, backup, write when game is closed.
- Settings backups screen (list and restore).

Exit criteria:
- On the user's PC, a fresh user can follow the wizard from adapter plug-in to a successful strum test without reading external guides.
- Diagnostics show all five frets, both strums, whammy and tilt correctly (if the prototype passes its test; otherwise ship guide-only and record why).
- A calibration change is written safely and restored from backup on demand.

Risks: Q2 (guitar paired detection), Q4 (native mapping), Q10 (mapper beside Clone Hero v1.1). The guide-only path always remains.

---

### Phase 4 — Stats, practice and profiles (v0.5–v0.9)

Goal: reasons to come back after the first song.

Scope (only features whose data source is confirmed):
- Stats ingestion from `scorestats.json` (if confirmed) or optional import.
- Stats screen: plays, hours, accuracy, FCs, streaks, per instrument/difficulty, most played, best, needs practice.
- Practice recommendations ("almost FC", "not played in a while", "at your level").
- Warm-up generator, session planner, setlist builder.
- Difficulty progression (optional, gentle).
- Multiple local player profiles.
- Similar songs, "What should I play tonight?".
- Session summary after a play session.
- Goal tracker (optional).
- Backup and restore for library and Backstage data.
- Smart organisation rules with preview.

Exit criteria:
- Stats appear from real play sessions without manual entry.
- Recommendations are explained in one sentence each and can be turned off.
- A full backup restores onto a clean install with the same library list, playlists and stats.

Risks: statistics data source unverified; scope creep. If stats cannot be read reliably, this phase ships playlists, backups and organisation only.

---

### Phase 5 — v1.0 polish

Goal: release quality.

Scope:
- Accessibility pass: keyboard navigation, contrast, large text, screen-reader names.
- Dark/light themes; empty/error state review.
- Installer polish; code signing decision (cost vs SmartScreen warning).
- Performance pass: idle memory, startup time, library scan speed.
- Crash-free local logs; diagnostic bundle export.
- Documentation for users (install guide, FAQ, privacy statement).
- Optional P3 items only if P0–P2 are solid.

Exit criteria:
- One-click install, updates from GitHub Releases, no open P0/P1 bugs.
- Fresh-install-to-first-song walkthrough recorded by a new user without help.
- Privacy statement and licence notices complete.

---

## 3. Milestone mapping for GitHub

If repository write access is available, create these milestones and attach the issues:

| Milestone | Issues | Phase |
| --- | --- | --- |
| M0 — Phase 0: Research | (this phase; docs) | 0 |
| M1 — Foundation | Clone Hero finder; adapter detection; safe download; Chorus Encore client; `.sng` install; launch; app updates | 1 |
| M2 — Discover and Library | Discover UI; filters; download manager; library index; offline; health; duplicates; playlists; link-out sources | 2 |
| M3 — Guitar and Setup | Guitar wizard; diagnostics; calibration; Clone Hero install/update helper; backups | 3 |
| M4 — Stats and Polish | Stats; recommendations; profiles; session tools; backups; v1.0 polish | 4–5 |

---

## 4. Definition of done for every issue

- Behaviour matches the issue and the docs.
- Facts vs assumptions updated in `RESEARCH.md` when new evidence appears.
- `CHANGELOG.md` has an entry under `[Unreleased]`.
- Security rules in `SECURITY.md` are respected (downloads, extraction, backups, no telemetry).
- User-facing text is plain and short.
