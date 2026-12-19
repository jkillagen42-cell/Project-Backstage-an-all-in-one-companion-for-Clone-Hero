# Changelog

All notable changes to this repository are listed here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).
Versioning follows [Semantic Versioning](https://semver.org/) once application code exists.

## [Unreleased]

### Added (Phase 1 checkpoint, 2026-12-19)
- `SESSION_STATE.md`: pause checkpoint with progress, paths, verified findings and resume steps.

### Phase 1 work completed before pause (outside the repository)
- Backed up Clone Hero v1.0.0.4080 and its data to `%LOCALAPPDATA%\Backstage\backups\clonehero\2026-12-19-pre-v1.1\`.
- Downloaded official Clone Hero v1.1.0.6169 Windows zip (SHA-1 verified), extracted to `C:\Games\CloneHero-v1.1.0.6169\` (portable mode), and verified it launches.
- Copied existing `settings.ini`, `Songs` and `Custom` into the new portable `PlayerData` folder.
- No application code was written yet.

## [0.0.1] — 2026-12-19 — Phase 0: Research and planning

### Added
- `README.md`: project overview, current-PC audit summary, recommended setup path, document index, product rules.
- `RESEARCH.md`: verified findings on hardware, drivers, Clone Hero (v1.1.0.6169), data locations, song format, Chorus Encore API v1, RhythmVerse, other song sources, existing apps, open questions and sources.
- `BRAINSTORMING.md`: existing software comparison, feature brainstorm (including extra ideas), prioritised feature list and UX concept.
- `FEASIBILITY.md`: feasibility ratings, hardware and data-source risks, effort estimate, ordered Phase 1 experiments.
- `ARCHITECTURE.md`: proposed .NET 8 + WPF architecture, components, storage layout, data flows, external interfaces, update design, decisions to confirm.
- `ROADMAP.md`: P0–P3 feature priorities, Phase 0–5 plan with exit criteria, milestone mapping.
- `SECURITY.md`: download and archive safety rules, local data safety, privacy, licensing review, release checklist.
- `AGENTS.md`: rules for AI agents and contributors.
- `LICENSE`: GNU General Public License v3.0.
- `.gitignore`.

### Findings recorded
- The PC has Clone Hero v1.0.0.4080-final installed (`C:\Program Files\Clone Hero\`), an empty `Documents\Clone Hero\Songs` folder, ViGEmBus 1.22.0 and vJoy installed.
- Windows has an adapter record `USB\VID_045E&PID_02FE\425264` (status `Unknown` at check time).
- Clone Hero v1.1 supports Xbox One Rock Band 4 instruments natively (no RB4InstrumentMapper needed).
- Chorus Encore API v1 is public, keyless and rate-limited (50 requests per 30 s, 2 concurrent searches).
- RhythmVerse has no public API documentation yet; use link-out first.

### Repository
- Pushed to `jkillagen42-cell/Project-Backstage-an-all-in-one-companion-for-Clone-Hero` on branch `main`.
- Created milestones: M0 — Phase 0: Research and planning (#1, closed), M1 — Foundation (#2), M2 — Discover and Library (#3), M3 — Guitar and Setup (#4), M4 — Stats and Polish (#5).
- Created issues #1–#25 for the proposed features and phases (attached to M1–M4). Issue #26 (Phase 0 documents) is closed.
- Earlier push attempts failed with HTTP 403 because the repository was empty and the connected account showed read-only permissions. The first real push of the initial commit succeeded.

### Not done in this phase
- No application code was written (Phase 0 scope).
- No hardware tests were run (the adapter was not active and the guitar was not connected).

### Notes
- Facts, assumptions and experimental ideas are tagged throughout the documents.
- No hardware tests were run (the adapter was not active and the guitar was not connected).
