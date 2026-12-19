# BRAINSTORMING.md — Product Ideas and UX

Tags: **[CONFIRMED]** · **[REPORTED]** · **[ASSUMPTION]** · **[EXPERIMENTAL]** · **[PROPOSED]**.

---

## 1. What already exists, and what is missing

Existing tools cover song search and downloads well. The table in `RESEARCH.md` §5 lists Bridge, Chart Manager, Clone Hero Companion, Clone Sidekick, CHmon, the official Clone Hero Launcher, RB4InstrumentMapper and YARG.

What no single free Windows app does today [PROPOSED conclusion from the comparison]:

- Set up the guitar and adapter with a guided wizard.
- Check the Clone Hero version and update it from one place.
- Test the guitar inputs and help with calibration.
- Read play statistics and suggest practice.
- Combine all of this with song discovery in one beginner-friendly app.

**Backstage's place:** the "first mile" companion. It owns the path from a used guitar in a box to a first song played, then stays useful as the library and practice assistant. It should reuse Chorus Encore, Clone Hero's own installer/launcher, RB4InstrumentMapper and `scan-chart` instead of rebuilding them [PROPOSED].

---

## 2. Design principles

1. **One clear next step.** At any time the main screen shows the one thing to do next.
2. **No dead ends.** Every error explains what happened and offers a fix or a link.
3. **Nothing hidden.** Show what will be downloaded, from where, how big it is, and where it will go.
4. **The user's files stay clean.** Backups before writes. No edits to Clone Hero program files.
5. **Works offline.** Library browsing, diagnostics and launching never need the internet.
6. **No accounts, no telemetry, no paid services.**
7. **Beginner words.** Say "guitar", "song", "Songs folder". Explain terms like "chart" or "offset" the first time.
8. **Couch-friendly.** The whole app works with a keyboard, and where possible with a gamepad or guitar.

---

## 3. Feature brainstorm

### 3.1 Setup and hardware

| Idea | What it does | Value | Effort / risk | Tag |
| --- | --- | --- | --- | --- |
| **Connection wizard** | Live checklist: adapter → driver → guitar paired → Clone Hero version → ready. Each failed step gets one plain instruction plus a "Try again" button. | Very high | Medium | PROPOSED |
| **Adapter detector** | Reads PnP records for `VID_045E&PID_02FE`; shows plugged in, driver OK, or driver problem. | High | Low | PROPOSED |
| **Guitar sync helper** | Step-by-step sync instructions with model-specific pictures (Stratocaster vs Jaguar buttons). Offers the Windows "Everything else" method when normal sync fails. | High | Low | PROPOSED |
| **Jaguar firmware check** | If the user selects Jaguar, shows the firmware update notice and link before troubleshooting. | Medium | Low | PROPOSED |
| **Clone Hero finder** | Finds Clone Hero in the registry, Program Files, `Documents\Clone Hero`, portable folders, and Steam library folders. Reads its version. | High | Low | PROPOSED |
| **Interactive diagnostics** | Live view of Green/Red/Yellow/Blue/Orange, both strums, whammy, tilt, Start, Select. Press-and-hold tests, strum rhythm test, whammy sweep test, tilt test. Pass/fail checklist. | High | High | EXPERIMENTAL (needs input source) |
| **Input viewer shortcut** | Opens a short guide to Clone Hero's own input viewer for v1.1 users. Zero extra software. | High | Low | PROPOSED |
| **Calibration helper** | Shows current audio/video offsets. Runs a tap test to suggest offsets, writes them after a backup, or links to Clone Hero's calibration menu. | Medium | Medium | PROPOSED |
| **Wireless health tips** | Short tips for dropouts: USB port, distance, batteries. | Low | Low | PROPOSED |

### 3.2 Clone Hero setup

| Idea | What it does | Value | Effort / risk | Tag |
| --- | --- | --- | --- | --- |
| **One-click Clone Hero install** | Downloads the official Windows zip, checks the published hash, extracts to a chosen user folder (never Program Files), and adds a shortcut. | High | Medium | PROPOSED |
| **Use official launcher option** | If the user prefers, downloads and runs the official Clone Hero Launcher installer and records it as the managed game. | Medium | Low | PROPOSED |
| **Update check** | Reads the latest official release from GitHub. Shows "Update available: v1.1.0.6169" with a link and a guided update. Never patches files. | Medium | Medium | PROPOSED |
| **Version gate** | If the game is older than v1.1, warns that native guitar support is missing and offers the update path first. | High | Low | PROPOSED |
| **Settings snapshot** | Saves a dated copy of `settings.ini` before any change; one-click restore. | Medium | Low | PROPOSED |
| **Launch options** | Launch Clone Hero, optionally with a profile shortcut; remember last used version. | Medium | Low | PROPOSED |

### 3.3 Song discovery

| Idea | What it does | Value | Effort / risk | Tag |
| --- | --- | --- | --- | --- |
| **Unified song discovery** | One search box across Chorus Encore (live) and other sources (official/community setlists, RhythmVerse link-out). Results grouped by source. | Very high | Medium | PROPOSED |
| **Rich filters** | Artist, title, album, charter, genre, decade, difficulty, instrument, song length, note density, features (lyrics, video, solos, tap notes), issues. | High | Medium | PROPOSED |
| **Decade and mood filters** | Decade from the year field; simple mood/energy groups from genre and NPS (chill, steady, intense). | Medium | Low | PROPOSED |
| **Chart quality badge** | Show charter rating (if known), intensity, average/max NPS, issue count, video size warning. | High | Low | PROPOSED |
| **Source link-out** | For sources without an API (RhythmVerse, charter sites), open the exact search or page in the browser instead of scraping. | Medium | Low | PROPOSED |
| **Song previews** | Preview local songs in-app. For remote songs, link to Chorus Encore's chart page preview. | Medium | Medium | EXPERIMENTAL for remote previews |
| **Install from link or file** | Paste a Chorus Encore chart link, or drag in a `.zip`, `.7z` or `.sng` file. | Medium | Medium | PROPOSED |
| **Charter following** | Follow favourite charters locally; show "new charts from charters you follow". | Medium | Medium | PROPOSED |
| **New since last visit** | A simple feed of new charts that match the user's saved searches or follows. | Medium | Medium | PROPOSED |

### 3.4 Downloads and installation

| Idea | What it does | Value | Effort / risk | Tag |
| --- | --- | --- | --- | --- |
| **One-click install** | One button downloads, verifies, extracts and places the song in the `Songs` folder (or a Backstage song folder). | Very high | Medium | PROPOSED |
| **Smaller install option** | If a chart has a video background, offer the "no video" version to save space and download time. | High | Low | PROPOSED |
| **Download manager** | Queue, pause/resume, retry, cancel, per-item status, speed, remaining size, automatic retry with backoff. | High | Medium | PROPOSED |
| **Safe installs** | `.sng` file validation; safe archive extraction (no path escapes, size limits); final folder name `Artist - Title` with collisions handled. | High | Medium | PROPOSED |
| **Install destination choice** | Default `Documents\Clone Hero\Songs`, or a custom Backstage library folder added to Clone Hero's song paths. | Medium | Low | PROPOSED |
| **Rescan reminder** | After installs, detects that the library changed and offers "Launch Clone Hero and scan songs" with a short how-to. | High | Low | PROPOSED (command-line rescan is Q7) |
| **Storage dashboard** | Shows library size, biggest charts, videos, duplicates, free space. | Medium | Low | PROPOSED |

### 3.5 Library organisation

| Idea | What it does | Value | Effort / risk | Tag |
| --- | --- | --- | --- | --- |
| **Local library index** | Scans `Songs`, reads `song.ini` and file names, stores metadata in a local SQLite database. Fast search with thousands of songs. | Very high | Medium | PROPOSED |
| **Offline browsing** | Browse, filter and search the installed library with no internet. | High | Low | PROPOSED |
| **Duplicate detection** | Finds same chart hash/MD5, or same song by different charters; shows them side by side; lets the user keep one. | High | Medium | PROPOSED |
| **Broken chart detection** | Flags folders with a missing chart, audio or `song.ini`, unreadable `song.ini`, empty folders, or more than one song in a folder. | High | Medium | PROPOSED |
| **Repair helpers** | Fix `song.ini` missing keys from the `.chart` header, rename files to expected names, move stray files into a proper folder, with preview and backup. | Medium | High | PROPOSED |
| **Smart organisation** | Optional rules: group folders by genre, decade, difficulty or charter; rename folders with a template. Always preview first. | Medium | Medium | PROPOSED |
| **Playlists and favourites** | Local playlists and favourites, plus export to Clone Hero setlists (`.txt`? see Q-list) once the format is verified. | Medium | Medium | PROPOSED |
| **Wishlist** | Want to play but not installed yet; one-click install later. | Low | Low | PROPOSED |
| **Backup and restore** | Zip backup of library index, playlists, settings copies and a song list; optional full song backup; restore with checks. | High | Medium | PROPOSED |

### 3.6 Play and improve

| Idea | What it does | Value | Effort / risk | Tag |
| --- | --- | --- | --- | --- |
| **Performance statistics** | Local play history: plays, time, accuracy, FCs, streaks, per instrument and difficulty, most played, best, needs practice. | High | High (data source unclear) | EXPERIMENTAL |
| **Practice recommendations** | "Songs you almost FC'd", "Songs you have not played in a while", "Songs at your level". Rule-based, explainable, local. | High | Medium | PROPOSED |
| **Difficulty progression** | A simple path: start at lower intensity, unlock the next band when the user scores well. Always optional. | Medium | Medium | PROPOSED |
| **Warm-up generator** | Builds a 5–10 minute warm-up from easy, favourite or recently added songs. | Medium | Low | PROPOSED |
| **Session planner** | "Play 30 minutes": warm-up, two comfortable songs, one stretch song, cooldown. | Medium | Low | PROPOSED |
| **Setlist builder** | Build a setlist from the local library by genre, decade, charter, intensity and length. | Medium | Low | PROPOSED |
| **Goal tracker** | "FC five songs this month", personal challenges, no pressure. | Low | Medium | PROPOSED |
| **Multiple player profiles** | Local profiles (name, avatar colour, stats, playlists, favourites). Optional pass-the-guitar switching. | Medium | Medium | PROPOSED |
| **Similar songs** | "Because you played X": match by genre, decade, intensity and charter. | Medium | Medium | PROPOSED |
| **Session summary** | After playing, a short "what changed" summary: new bests, records, time played. | Medium | Medium | PROPOSED |

### 3.7 App behaviour

| Idea | What it does | Value | Effort / risk | Tag |
| --- | --- | --- | --- | --- |
| **Update centre** | Built-in updates for Backstage from GitHub Releases, in place, with release notes and a stable/beta channel choice. | High | Medium | PROPOSED |
| **System tray mode** | Lives in the tray, low memory, shows adapter/guitar status, quick actions (launch Clone Hero, open Songs folder). | Medium | Low | PROPOSED |
| **Background download service** | Optional: downloads continue when the window is closed to the tray. Lightweight. | Medium | Medium | PROPOSED |
| **Startup check** | Optional on Windows start: checks for Backstage updates and Clone Hero updates. Off by default. | Low | Low | PROPOSED |
| **Diagnostic bundle** | One button to export a local, redacted report (versions, device IDs masked, recent errors) for bug reports. Nothing is sent automatically. | Medium | Low | PROPOSED |
| **Import/export settings** | Move Backstage settings and lists to another PC. | Low | Low | PROPOSED |

### 3.8 Extra ideas not in the original list

1. **"First song in 10 minutes" mode** — a single linear guide for a brand-new setup: plug adapter, sync, pick a free official/community song, install, launch. Ends with "You are ready" [PROPOSED].
2. **Chart "diet" install** — offer the no-video `.sng` by default on slow connections, and show the size saving before download [PROPOSED].
3. **Folder watcher** — detects songs added by other tools (like Bridge or Chart Manager) and refreshes the library automatically [PROPOSED].
4. **Shared library with other tools** — Backstage works on the same `Songs` folder as Bridge/Chart Manager; no lock-in, no second library format [PROPOSED].
5. **Charter credit card** — every song shows the charter name and a link to their page; optional "support the charter" link only if the charter provides one [PROPOSED].
6. **Takedown hygiene** — if a chart fails to download because it was removed, mark it as "no longer available" and never retry in a loop [PROPOSED].
7. **No-guesswork hashes** — every download gets a SHA-256 record in the local database; the library health check can re-verify files later [PROPOSED].
8. **"What should I play tonight?"** — one button, picks three songs from the library from different moods [PROPOSED].
9. **Big Picture mode** — a simplified full-screen library view with large text and controller navigation (later phase) [PROPOSED].
10. **Guitar model guide** — a small picture-based guide for the user's chosen model (Stratocaster/Jaguar): sync button, fret layout, tilt position, battery door [PROPOSED].
11. **Practice mode jump list** — export a list of songs marked "needs practice" so the user can find them in Clone Hero [PROPOSED].
12. **Clone Hero version notes** — a plain-language "what changed in v1.1" card shown before updating [PROPOSED].

---

## 4. Prioritised feature list

**P0 — Must have for the first usable release (v0.1–v0.3)**
1. Clone Hero finder and version gate.
2. Adapter detection and connection wizard steps.
3. Chorus Encore search (general + advanced filters).
4. One-click install with safe `.sng`/folder handling and SHA-256 record.
5. Local library index and offline browsing.
6. Download queue with retry.
7. One-click launch.
8. App update centre (GitHub Releases, in place).
9. Backup of `settings.ini` before any write.

**P1 — Should have (v0.4–v0.6)**
10. Local health checks and duplicates.
11. Guitar diagnostics (input stream permitting) and input viewer guide.
12. Calibration helper.
13. Favourites, playlists and wishlist.
14. Clone Hero install/update helper.
15. Library backup and restore.
16. Performance statistics (if `scorestats.json` is confirmed).
17. New-chart feed from followed charters.
18. RhythmVerse and other sources via link-out.

**P2 — Could have (v0.7–v1.0)**
19. Practice recommendations, warm-up generator, session planner.
20. Difficulty progression.
21. Multiple player profiles.
22. Similar songs and "What should I play tonight?".
23. Folder watcher and smart organisation.
24. Session summary and goal tracker.
25. Portable mode export/import.

**P3 — Later / experimental**
26. Remote song previews (only with permission or a documented API).
27. Big Picture mode.
28. Repair helpers (automated chart fixes).
29. Clone Hero setlist export (after the format is verified).
30. Optional download service in the tray.

---

## 5. User experience concept

### 5.1 Five-step home screen

The home screen is a vertical "backstage checklist". Each step shows a status dot (done / current / locked) and one action.

```text
+--------------------------------------------------------------+
|  Project Backstage                         [ Updates ] [ ? ] |
+--------------------------------------------------------------+
|  1  Guitar connection                                DONE    |
|     Xbox Wireless Adapter: OK · Guitar paired: Stratocaster  |
|                                                              |
|  2  Clone Hero                                       CURRENT |
|     Found v1.0.0.4080 (old). Update to v1.1.0.6169 for       |
|     built-in guitar support.          [ Update guide ]       |
|                                                              |
|  3  Songs                                             LOCKED |
|     Install songs after step 2.                              |
|                                                              |
|  4  Play                                              LOCKED |
|                                                              |
+--------------------------------------------------------------+
|  [ Library ]   [ Discover ]   [ Guitar ]   [ Stats ]         |
+--------------------------------------------------------------+
```

Step states:
- **Done** — green dot, short summary line.
- **Current** — accent colour, one primary button.
- **Locked** — grey, short reason. Never hides the tab; the user can still browse.

### 5.2 Guided flow the user described

1. **Open Project Backstage.** First run shows the checklist and asks where Clone Hero is (auto-detected if possible).
2. **Connect the wireless guitar.**
   - Adapter missing: "Plug the Xbox Wireless Adapter into a USB port." Live detect.
   - Adapter error: short driver fix steps, "Open Device Manager" button.
   - Guitar not paired: animated text steps (press adapter button, turn on guitar, hold sync). "Guitar still not showing?" link opens the Windows "Everything else" steps and the Jaguar firmware note.
   - Paired: shows the model if it can be read; otherwise asks the user to pick Stratocaster or Jaguar.
3. **Install or locate Clone Hero.**
   - Found v1.1 or later: done.
   - Found older than v1.1: "Update for built-in guitar support" with official link or one-click download.
   - Not found: "Install Clone Hero" (official zip) or "Use the official launcher".
4. **Search for songs.**
   - One search box. Tabs for "Chorus Encore", "Official & community", "My library".
   - Filter row: Instrument · Difficulty · Intensity · Genre · Decade · Length · Features · Hide issues.
   - Result card: album art, title, artist, year, genre, charter, instrument difficulty chips, intensity, issue badge, video badge, source.
5. **Select and install compatible songs.**
   - "Install" button, or multi-select "Install 12 songs".
   - Compatibility check: instrument, chart file, audio, size; compatible by default if guitar/expert exists.
   - Progress in the download manager. Each item: Queued → Downloading → Checking → Extracting → Installed / Failed (reason, Retry).
6. **Launch Clone Hero and play.**
   - Big **Play** button. If the library changed since last scan, a note: "In Clone Hero, open Settings > General > Scan Songs to see new songs."
   - Optional: after exit, show "Session summary" (when stats are available).

### 5.3 Screen list (first usable release)

| Screen | Purpose |
| --- | --- |
| Home checklist | The one next step. |
| Guitar | Wizard, live status, diagnostics, calibration. |
| Discover | Search and filters across sources; install queue. |
| Library | Local songs, filters, health, duplicates, playlists. |
| Downloads | Queue, progress, history, retries. |
| Stats | Play stats and practice suggestions (later). |
| Settings | Folders, Clone Hero path, sources, backups, updates, privacy. |
| First-run wizard | Same as home checklist, with a welcome and a choice of song folder. |

### 5.4 Error and empty states

- Empty library: "No songs yet. Find a free song on Discover." with one button.
- API busy (503): "Chorus Encore is busy. Retrying in 12 seconds." The user can keep browsing the local library.
- API down: "Chorus Encore cannot be reached. Check your connection, or browse your library offline."
- Download failed: shows HTTP/network reason, "Retry" and "Open chart page".
- Chart removed: "This chart is no longer listed on Chorus Encore." with no automatic retries.
- Clone Hero is running: writes are blocked with "Close Clone Hero to change settings."
- Unsupported Clone Hero version: still allows library browsing and launch; shows update guidance for guitar setup.

### 5.5 Look and feel

- Clean, calm layout. Large touch targets. One accent colour per state.
- Dark and light themes.
- Plain wording: "Songs folder", "Chart", "Calibration offset (milliseconds)".
- Keyboard support everywhere. A gamepad navigation mode later.
