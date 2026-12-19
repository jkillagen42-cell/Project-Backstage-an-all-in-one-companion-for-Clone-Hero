# Changelog

All notable changes to this repository are listed here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).
Versioning follows [Semantic Versioning](https://semver.org/) once application code exists.

## [Unreleased]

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

### Not done in this phase
- No application code was written (Phase 0 scope).
- Git push to `jkillagen42-cell/Project-Backstage-an-all-in-one-companion-for-Clone-Hero` failed with HTTP 403: the connected account `CharlesFinnley` has read-only access (`push: false`). The commit exists in the local repository and needs a collaborator invite or a push from an account with write access.
- GitHub Issues and milestones: see the Phase 0 completion report for what the connected account could and could not create.

### Notes
- Facts, assumptions and experimental ideas are tagged throughout the documents.
- No hardware tests were run (the adapter was not active and the guitar was not connected).
