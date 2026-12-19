# FEASIBILITY.md — What Is Easy, Hard, Risky or Unknown

Tags: **[CONFIRMED]** · **[REPORTED]** · **[ASSUMPTION]** · **[EXPERIMENTAL]** · **[PROPOSED]**.

---

## 1. Summary verdict

| Area | Feasibility | Main reason |
| --- | --- | --- |
| Detect adapter and driver state | **High** | Windows Plug and Play exposes the adapter (`VID_045E&PID_02FE`) to a normal read [CONFIRMED on this PC]. |
| Guitar connection wizard (guidance) | **High** | Steps are documented by Harmonix, RB4InstrumentMapper and the Clone Hero Wiki [CONFIRMED]. |
| Guitar input diagnostics (live frets, strum, whammy, tilt) | **Medium** | Needs an input source: RB4InstrumentMapper (MIT) + virtual controller, or a later native reader. Works with Clone Hero v1.0 and v1.1 but untested beside v1.1 [EXPERIMENTAL]. |
| Input latency measurement | **Low (true latency) / Medium (software jitter)** | True end-to-end latency needs hardware. Software can show jitter and guide Clone Hero's calibration [CONFIRMED limitation]. |
| Clone Hero detection and version check | **High** | Registry, known paths, file version [CONFIRMED paths]. |
| Clone Hero install and update (official only) | **High** | Stable GitHub release asset, fixed file name, published SHA-1. No SHA-256 from the publisher yet [CONFIRMED]. |
| Seamless Clone Hero update "in place" | **Medium** | The publisher does not publish patches. Backstage can download the full zip (~906 MB) and extract over a portable install, or guide the user to the official launcher. Editing a Typical install in Program Files needs admin rights [ASSUMPTION]. |
| Chorus Encore search | **High** | Documented API v1, no key, clear limits [CONFIRMED]. |
| Chorus Encore download and install | **High** | Direct `.sng` URLs; `.sng` is read by Clone Hero directly [CONFIRMED]. |
| RhythmVerse integration | **Low (automatic) / High (link-out)** | No public API docs; the site says an API is "coming soon" [CONFIRMED]. |
| Other community sources | **Medium** | Many are web pages, Google Drive folders or large `.rar` packs; no stable API [CONFIRMED from examples]. |
| Song previews (remote) | **Unknown** | Website has previews; no documented third-party method [CONFIRMED not documented]. |
| Filters (artist, genre, decade, difficulty, instrument, etc.) | **High** | All fields exist in Chorus Encore API [CONFIRMED]. |
| Local library index and offline browsing | **High** | `song.ini` and folder rules are documented; simple to parse [CONFIRMED]. |
| Duplicate detection | **High** | Chart MD5/chartHash from Chorus Encore; local file hashes or names as fallback [CONFIRMED fields]. |
| Broken chart detection (basic) | **High** | Missing files and bad `song.ini` are easy checks [PROPOSED]. |
| Deep chart validation / repair | **Medium** | Needs a full chart parser. `scan-chart` is MIT on npm but TypeScript; Onyx is GPL-3.0; the chart spec is public [CONFIRMED]. |
| One-click launch | **High** | Start `clonehero.exe` as a process [PROPOSED]. |
| Rescan without user clicks | **Unknown** | No documented command-line rescan found [ASSUMPTION Q7]. |
| Performance statistics | **Medium (if `scorestats.json` exists) / Low (otherwise)** | `scoredata.bin` is undocumented. Clone Hero Companion says `scorestats.json` is written per play [REPORTED, unverified]. |
| Practice recommendations | **High (once stats exist)** | Simple local rules; no AI or cloud needed [PROPOSED]. |
| Backups and recovery | **High** | Plain files and zip archives [PROPOSED]. |
| In-place app updates | **High** | Velopack (MIT) supports GitHub Releases, delta packages and background updates [CONFIRMED]. |
| Safe downloads and extraction | **High** | Standard techniques: SHA-256, HTTPS, path checks, size limits [PROPOSED]. |
| No telemetry, local-first | **High** | Only network calls are GitHub API/releases, Chorus Encore API/files, and user-opened links [PROPOSED]. |
| Licensing compliance | **Medium** | Manageable with GPL-3.0 for Backstage and strict no-bundling rules. Clone Hero is closed source with a restrictive EULA [CONFIRMED]. |

**Bottom line:** the core product (find Clone Hero, search and install free charts, organise the library, launch the game) is clearly feasible with current public interfaces. The guitar wizard is feasible. Live guitar diagnostics and performance statistics depend on two unverified technical questions (Q2/Q4/Q6/Q10 in `RESEARCH.md`). They should be proven with small experiments before committing to them in a release [PROPOSED].

---

## 2. Hardware feasibility in detail

### 2.1 The guitar setup on this PC

| Step | Status | Evidence |
| --- | --- | --- |
| Adapter is known to Windows | CONFIRMED | PnP record `USB\VID_045E&PID_02FE\425264` exists. |
| Adapter currently active | NOT TRUE at check time | Status `Unknown`. Likely unplugged. Re-check in Phase 1. |
| Driver OK | UNKNOWN | Check when the adapter is plugged in: status should be `OK`. |
| Guitar pairs with adapter | UNTESTED | Needs physical access to the guitar. |
| Guitar works in Clone Hero v1.1 | EXPECTED, UNTESTED | Official release post lists Mad Catz RB4 Stratocaster and RB4 Jaguar as natively supported. |
| Guitar works in Clone Hero v1.0 | LIKELY with RB4InstrumentMapper | Old path needs RB4InstrumentMapper + ViGEmBus/vJoy. Both drivers are already on this PC; mapper is not installed. |

**Risk:** the guitar is used. Unknown faults may exist (worn strum, sticking frets, battery corrosion). Phase 1 should run a manual test with Clone Hero v1.1's controller mapper before Backstage promises diagnostics.

**No extra hardware is needed** for the recommended path: the user already has the guitar and the adapter. RB4InstrumentMapper and Clone Hero are software only [CONFIRMED].

### 2.2 Diagnostics architecture choices

| Option | Needs | Pros | Cons | Recommendation |
| --- | --- | --- | --- | --- |
| A. Guide to Clone Hero v1.1 input viewer | Clone Hero v1.1 | Zero extra software, official, accurate | Not inside Backstage; no auto pass/fail | Ship first (v0.2) |
| B. RB4InstrumentMapper CLI + virtual pad | Mapper (MIT), ViGEmBus or vJoy, admin install once | Live state inside Backstage; works for v1.0 and v1.1 | Conflict with v1.1 native input is untested; one more process; kernel driver already present here | Prototype in Phase 3 |
| C. RB4InstrumentMapper.Core as library | .NET Framework 4.7.2, ViGEmBus/vJoy | No child process | Framework dependency; release cadence depends on upstream | Fallback if B is awkward |
| D. Own packet decoder | Reverse-engineered protocol docs | Full control | High effort and risk; duplicates a maintained MIT tool | Not planned |

**Latency:** software in option B sees USB report timing, not the full chain. Backstage can measure report interval and jitter, and time from strum edge to state change. It must describe this honestly as "input timing check", not "total latency" [PROPOSED].

---

## 3. Clone Hero management feasibility

### 3.1 Install and update

- The official Windows build is a single zip of about 906 MB with a fixed asset name per release, hosted on GitHub Releases [CONFIRMED].
- The official website also publishes SHA-1 for the zip, but not SHA-256 [CONFIRMED]. Backstage will verify SHA-1 when published and store its own SHA-256 fingerprint; it will not display a "SHA-256 verified" claim for the game if no official SHA-256 exists [PROPOSED].
- **Update options** [PROPOSED]:
  1. **Official launcher route:** let the official launcher manage game installs (it supports multiple versions and updates). Backstage detects the installed game and links to it. Lowest risk.
  2. **Backstage-managed portable install:** download the new official zip, verify, extract to a new versioned folder, and switch the "current" pointer after a successful launch check. Keeps the old version until the user removes it. No in-place overwrite of a running game. Uses extra disk space (about 1 GB per kept version).
  3. **Typical install:** updating `C:\Program Files\Clone Hero` needs administrator rights. Backstage should avoid this and let the official installer or launcher handle it [ASSUMPTION: needs elevation; not tested].
- **"In-place update" for Backstage itself** is solved by Velopack delta updates from GitHub Releases [CONFIRMED, Velopack docs]. For Clone Hero, "in-place" is not offered by the publisher; Backstage must not claim otherwise.

### 3.2 Song rescan

- Clone Hero needs "Scan Songs" after library changes [CONFIRMED, wiki]. v1.1 scans up to 2x faster [CONFIRMED].
- No documented command-line option or file watcher was found [ASSUMPTION]. Phase 1 test Q7: check `clonehero.exe --help`, command-line switches, and whether the game rescans changed folders on start.

### 3.3 Data safety

- `settings.ini` may be read at start and written at exit. Backstage must never write while Clone Hero runs [ASSUMPTION: game overwrites changes at exit].
- `scoredata.bin` and `songcache.bin` are game-owned. Backstage reads copies only, never writes them [PROPOSED].

---

## 4. Song discovery feasibility

### 4.1 Chorus Encore

- Search, filters, paging and downloads are documented and free of keys [CONFIRMED].
- Rate limits are tight but workable for one user: 50 requests per 30 seconds, 2 concurrent searches. Backstage will use a single queue at about 1 request per second and honour 429/503 backoff headers [PROPOSED].
- `.sng` downloads go straight into the `Songs` folder; Clone Hero reads `.sng` unchanged [CONFIRMED]. This is the simplest and safest install path: no extraction, no path traversal risk, one file per song.
- Limits: the service is run by a small team and limits can change [CONFIRMED]. Backstage must degrade gracefully and cache metadata.
- Old chart folders are sometimes large (video backgrounds). The `_novideo.sng` alternate URL exists when `hasVideoBackground` is true [CONFIRMED].

### 4.2 RhythmVerse

- The site indexes about 98,430 Clone Hero files (search result on 2026-12-19) [REPORTED]. It mainly links to external hosts.
- Its FAQ and About page say an API is planned ("coming soon"); no public API documentation was found [CONFIRMED].
- Automatic integration without a documented interface would be scraping and is unreliable [PROPOSED: do not scrape]. Start with a "Search on RhythmVerse" link that opens the site in the browser. Revisit when a public API exists.
- Chart Manager claims RhythmVerse support [REPORTED, its README]. How it accesses the site is not documented in the README. Do not copy an undocumented method.

### 4.3 Other sources

- Official Clone Hero charts come through the official launcher [CONFIRMED]. Backstage can link to the launcher; it should not mirror those files.
- Fullcombo (642 original songs) and Custom Songs Central setlists are web pages with manual downloads [CONFIRMED]. Support later as curated links, not as automated scraping.
- Large community packs (hundreds of songs, `.rar`, several GB) need safe extraction of `.rar` archives. SharpCompress (MIT) supports many formats [REPORTED for RAR completeness; test]. Alternatively offer 7-Zip as an optional external tool [PROPOSED]. Not needed for the first release.

### 4.4 Previews

- No third-party preview API is documented. Backstage should link to the Chorus Encore chart page for previews and play local audio for installed songs [PROPOSED].

---

## 5. Statistics feasibility

- Official leaderboards exist in-game and on the web, with no documented public API [CONFIRMED, searched].
- Local `scoredata.bin` is binary and undocumented; a GPL-3.0 Python exporter exists [REPORTED].
- `scorestats.json` is reported by Clone Hero Companion as written after each song [REPORTED]. If confirmed on v1.1.0.6169, Backstage can build statistics by reading new files as they appear (with file timestamps) and keeping its own play history [PROPOSED].
- Fallback: session logs and manual entry are too weak for good stats. If neither file works, stats stay a "future/experimental" feature and the app remains valuable without it [PROPOSED].

---

## 6. Technology feasibility (summary; details in ARCHITECTURE.md)

| Stack option | Fit | Notes |
| --- | --- | --- |
| **C# .NET 8 + WPF (Windows)** | Best overall | Lightweight, native Windows device APIs, Velopack is .NET-first, RB4InstrumentMapper is .NET (MIT), single solution for app + core + CLI. Windows-only is acceptable because the target is Windows 11. |
| Tauri 2 (Rust + web UI) | Good alternative | Small memory use; easy reuse of npm `scan-chart`; Rust device APIs take more work. YARC Launcher uses Tauri [CONFIRMED]. |
| Electron + React | Good reuse, heaviest | Chart Manager and Bridge use it; easiest reuse of `scan-chart`/`parse-sng`/Onyx; idle memory is higher, which conflicts with "lightweight background". |

All three can reuse Chorus Encore, Velopack-style updates or equivalents, and safe archive libraries. The stack choice is **not final** in Phase 0; it is the first decision of Phase 1 after a small prototype [PROPOSED].

---

## 7. Effort estimate (one developer, part-time)

These are rough guesses, not promises [ASSUMPTION]:

| Phase | Scope | Estimate |
| --- | --- | --- |
| Phase 1 | Skeleton, Clone Hero finder, settings read/backup, safe download + `.sng` install, update centre | 2–3 weeks |
| Phase 2 | Discover UI, Chorus Encore search and filters, download manager, library index, offline browse, health and duplicates | 4–6 weeks |
| Phase 3 | Guitar wizard, input viewer guide, diagnostics prototype, calibration helper, Clone Hero install/update helper | 3–5 weeks |
| Phase 4 | Stats (if data source works), practice suggestions, playlists, profiles, backups | 3–5 weeks |
| Phase 5 | Polish, accessibility, installer, v1.0 release, docs | 2–3 weeks |

---

## 8. Key risks and mitigations

| Risk | Impact | Mitigation |
| --- | --- | --- |
| Chorus Encore API changes or goes down | Discovery stops working | Versioned API; cache; offline library; link-out fallback; clear errors. |
| Clone Hero native RB4 support behaves differently on this PC | Guitar wizard gives wrong guidance | Test on the real PC in Phase 1/3 before promising auto-detection; keep the RB4InstrumentMapper path as fallback. |
| Performance data not readable | Stats features drop | Verify `scorestats.json` first; keep stats optional; do not ship a memory reader. |
| Pirated or paid charts leak into the experience | Legal and reputational harm | Only official/adult-reviewed sources; no extraction from commercial games; no YouTube rippers; respect RhythmVerse GCC policy. |
| Malicious archive in community packs | Code execution or disk fill | Safe extraction rules in SECURITY.md; prefer `.sng`; size and file-count limits. |
| Unsigned builds trigger SmartScreen | Users hesitate | Document it; publish SHA-256; consider a code-signing certificate later (cost). |
| Clone Hero EULA breach by Backstage | Takedown risk | Never bundle, patch, or reverse engineer; official downloads only. |
| Scope creep (becoming a full store or game) | Never ships | P0 list first; one milestone at a time; YARG stays out of scope for v1. |

---

## 9. Experiments to run first (Phase 1, in order)

1. Plug in the adapter; confirm PnP status `OK`; list devices before and after guitar sync (Q2, Q3).
2. Update to Clone Hero v1.1.0.6169 officially; pair the guitar; open the controller mapper; test every control and note the default bindings (Q4).
3. Download `CloneHero-Win-x64.zip` from the official release; verify SHA-1; extract to `C:\Games\Clone Hero`; test portable mode (Q5).
4. Send one Chorus Encore `/search` and one `/search/advanced` request with `source: "api"`; verify filters and response shape (Q8).
5. Install one `.sng` from Chorus Encore into the `Songs` folder; run Scan Songs; play the song (validates the core install flow).
6. Play one song; look for `scorestats.json` and inspect it (Q6).
7. Check `clonehero.exe` command-line help for rescan or launch options (Q7).
8. Optional: run RB4InstrumentMapper CLI beside Clone Hero v1.1 (Q10).
