# AGENTS.md — Rules for AI Agents and Contributors

Read this file before you change anything in this repository.

## 1. Current state

- **Phase 0 is the current phase: research and planning only.**
- The repository holds documents. There is no application code, build system or test suite yet.
- The project is Windows 11 first, free, local-first and open source (GPL-3.0-or-later).
- Do not start Phase 1 code until the stack decision (D1 in `ARCHITECTURE.md`) and the Phase 1 experiments in `FEASIBILITY.md` §9 are confirmed by the maintainer.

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
README.md          overview and short path for the current PC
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

Future code (Phase 1+) is planned under `src/` and `tests/` as described in `ARCHITECTURE.md` §3.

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

- Git remote: `origin` → `https://github.com/jkillagen42-cell/Project-Backstage-an-all-in-one-companion-for-Clone-Hero.git` (branch `main`).
- On 2026-12-19 the connected `gh` account (`CharlesFinnley`) pushed `main` and created 5 milestones and 26 issues. Before that, dry-run pushes to the empty repository returned HTTP 403. Check access and branch state before promising a push.
- Terminal on this PC is Git Bash on Windows. Use POSIX commands and forward-slash paths.
- Read-only hardware checks: PowerShell `Get-PnpDevice` filter for `Xbox|Wireless Adapter|Rock Band|ViGEm|vJoy`. Do not change devices, pair hardware, or install software without the user's request.

## 7. Open questions to check before coding

See `RESEARCH.md` §6 (Q1–Q11) and `FEASIBILITY.md` §9. The highest-value ones for Phase 1:
- Q3: adapter status when plugged in.
- Q4: Clone Hero v1.1 native guitar mapping on this PC.
- Q5: official zip extraction to a user folder and portable run.
- Q6: `scorestats.json` existence and format.
- Q7: song rescan options.
- Q8: Chorus Encore year/decade filter behaviour.
