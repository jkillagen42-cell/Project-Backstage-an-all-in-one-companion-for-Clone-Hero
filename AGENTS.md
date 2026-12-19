# AGENTS.md — Rules for AI Agents and Contributors

Read this file before you change anything in this repository.

## 1. Current state

- Phase 1 implementation is underway against the six user-requested milestones; the first-song flow is still in progress.
- .NET 8, WPF, SQLite and Velopack drafts exist under `src/` with tests under `tests/` [EXPERIMENTAL]. The solution builds and the core and Windows-platform tests pass in CI on Windows, and the core tests pass in CI on Ubuntu, for commit `92649a6` [CONFIRMED; GitHub Actions].
- Physical Jaguar, Xbox Wireless Adapter and MIDI-controller checks remain unverified; never imply hardware compatibility without a test result.
- The product remains Windows 11 first, free, local-first and open source (GPL-3.0-or-later).
- The previous Phase 0-only gate is superseded by the user's explicit request to continue implementation. Follow the six milestones in order and keep unsupported behavior clearly unverified.

## 2. Hard rules

1. **Never invent facts.** Every factual claim must be marked with a status tag: `[CONFIRMED]`, `[REPORTED]`, `[ASSUMPTION]`, `[EXPERIMENTAL]` or `[PROPOSED]`. Include a source or a test result.
2. **Do not claim working integrations or compatibility that was not tested.** If it was not run, say so.
3. **Never bundle or distribute Clone Hero, songs, charts, audio or game files.** Clone Hero is closed source with a restrictive EULA. Download only from official sources or the user's chosen chart source.
4. **Never modify Clone Hero program files.** Do not patch, unpack or reverse engineer `clonehero.exe` or its data. Backstage writes only to its own folders, the user's song folder, and `settings.ini` (with backup, game closed).
5. **Respect third-party services.**
   - Chorus Encore API: no keys; stay well below 50 requests per 30 s; one search in flight; honour `Retry-After` and `X-Search-Backoff-Ms`; never resend on 504; use `"source": "api"`.
   - RhythmVerse: no documented public API. Use link-out; do not scrape.
   - Never add a network call to an endpoint that is not listed in `ARCHITECTURE.md` §7 without updating that table and explaining why.
6. **No telemetry, no analytics, no accounts, no paid APIs, no ads.**
7. **Security first.** Follow `SECURITY.md`: HTTPS only, SHA-256 for every download, no invented hashes, safe archive extraction, size limits, backups before writes, no admin rights in the normal flow.
8. **No piracy.** Reject sources that rip charts or audio from commercial games, stream rippers, and torrents.
9. **Licences.** New dependencies must be open source and GPL-3.0-compatible. Record them in `SECURITY.md` §8.2 in the same change.
10. **Stay in scope.** Build only what the issue asks. Do not add extra pages, services or features.

## 3. Repository layout

```text
README.md          project overview and first-song setup path
RESEARCH.md        verified findings, sources, open questions
BRAINSTORMING.md   ideas, priorities, UX
FEASIBILITY.md     feasibility, risks, experiments
ARCHITECTURE.md    proposed design
ROADMAP.md         priorities and phases
SECURITY.md        security, privacy, licensing
CHANGELOG.md       change log
AGENTS.md          this file
LICENSE            GPL-3.0
```

Application code is drafted under `src/`; core and Windows-platform tests are under `tests/`. CI configuration is in `.github/workflows/ci.yml` and has run on `main` [CONFIRMED; GitHub Actions job results].

## 4. How to make a change

1. Read `RESEARCH.md` and the document that covers your area.
2. Check whether your fact is confirmed, reported, assumed or new.
3. Make the smallest edit that completes the task.
4. Update every affected document: for example, a new confirmed API fact goes in `RESEARCH.md` (and removes the matching open question), a design change goes in `ARCHITECTURE.md`, a plan change goes in `ROADMAP.md`.
5. Add an entry under `[Unreleased]` in `CHANGELOG.md`.
6. Verify: re-read the changed text; keep the status tags consistent and the sources accurate. If the change introduced code, run the project's checks.
7. Do not commit, push, or open issues unless the task asks for it. Do not create forks or new repositories.

## 5. Writing style

- Simple English. Short sentences. Active voice.
- Keep the user's tags (`[CONFIRMED]`, `[ASSUMPTION]`, etc.) on new claims.
- Use tables for comparisons and checklists for procedures.
- Prefer concrete values (paths, versions, dates, limits) over vague words.
- Dates in ISO form (YYYY-MM-DD).
- Command names and file paths in backticks.

## 6. Known constraints of this workspace

- Use the maintainer-selected existing origin and branch; do not create another repository or change visibility.
- This workspace has no local shell/build runner. Do not claim source was built or tested unless CI or another execution result proves it.
- Commit, push, publish issues or releases only when the maintainer authorizes them. Publish a release only after its build and verification checks pass.
- Physical hardware checks are pending. Do not change devices, pair hardware or install software without the user's request.

## 7. Open questions to check before coding

See `RESEARCH.md` §6 (Q1–Q11) and `FEASIBILITY.md` §9. The highest-value ones for Phase 1:
- Q3: adapter status when plugged in.
- Q4: Clone Hero v1.1 native guitar mapping on the target Jaguar and adapter.
- Q5: official zip extraction to a user folder and portable run.
- Q6: `scorestats.json` existence and format.
- Q7: song rescan options.
- Q8: Chorus Encore year/decade filter behaviour.
