# Numa UX migration

## Progress · 29 December 2026

- [x] Inventory and baseline. Matched reader routes, query views, overlays, Studio editors, reports and standalone tools to the entries below.
- [x] Foundations. Removed MudBlazor, its providers, assets, reset and palette references. Both applications use the same [numa.css](../src/Numa.Web/wwwroot/numa.css).
- [x] Components. Added a permanent [development gallery and component guide](design-system.md), including keyboard, density, lighting, feedback and editing examples.
- [x] Migration. Applied the system across both hosts and offline outputs. Rechecked the four reference screens and refined the shared controls, reading measure, focus handling and Studio forms.
- [x] Verification in the available environment. Completed builds, local publish checks, independent live flows and the automated checks below. Keep the listed live exceptions open.

## Evidence

### Continuous browsing music · 31 December 2026

- [x] **Dedicated desktop window → profiles, sign-in, Home, Library, Together and Shop.** A persistent audio element continues through native account navigation. The shared Music button and teaser speaker work independently. Edge recorded one playback start across the splash and profile transitions. A disposable reader exercised registration, switching profiles, the bookshelf and audible teaser playback. The account was removed after testing.
- [x] **Reader → previews and reading.** Chromium recorded no pauses, seeks or buffering events as the active banner changed between Nika, Treasure Island and Dracula. The Nika content notice left the track running. The Treasure Island opening and reading silenced it and returning to Library resumed it. The independent browser fixture covers control replacement, native document changes, trailer fades, teaser sound, mute and retry.
- [ ] **Device follow-up.** Verify physical TV audio mixing. Opening a new document outside the dedicated desktop window still uses saved position.

### Music at startup · 31 December 2026

- [x] **Desktop launch → splash, profile picker, sign-in, reader.** The player starts in the document head, with a Music action beside the startup controls. The navigation bar takes over the same player. A full document change restores the position in this tab. Opening a reading directly keeps the theme off.
- [x] **Live and fixture checks.** Edge played a bundled local track before the first startup poll, resumed after the profile reload and sign-in navigation, and retained mute. Chromium checked Home, Library, Shop, details, teaser priority and repeat. The independent `browsing_music.py` fixture checks startup handoff and autoplay restrictions. `--launch-checks` checks the cold HTML and pre-session audio range requests, including rejection of other origins. The startup, profile layout and dependency checks passed.
- [ ] **Device follow-up.** Verify playback on physical TV browsers that require a gesture for each new document.

### Browsing music · 31 December 2026

- [x] **Reader → Home, Library, Shop, Together shelf, My uploads and Settings.** The optional Music button uses the navigation rail and shared reader icon. Its silent example is in Development → `/_design` → Navigation and selection. The layout retains one player across browsing routes and excludes readings and shared sessions. The rail adapts to text zoom and the cover rows stay within the phone viewport.
- [x] **Live desktop Chromium.** The installed track looped across Home, Library and Shop, softened on Nika details and yielded to teaser sound. Checked the Nika confirmation screen, Treasure Island intro, viewpoint picker, novel, interactive passage, return to Library and a direct reading URL. A guest session verified remembered mute, keyboard and touch, 320–1920 px widths, 200% root text, reduced motion and forced colours. The local home reader passed its readiness check after the update.
- [x] **Independent checks.** `browsing_music.py` covers the silent fixture, gesture recovery, preview priority, intro and reading silence, looping, visibility, mute, retry and disconnect. `teaser_video.mjs`, `teaser_rotation.py`, `reading_intro.py`, `spotlight_order.py`, `design_system.py`, the warnings-as-errors build and `--launch-checks` passed. The host checks include optional file availability, range playback and invalidation on replacement.
- [ ] **Device follow-up.** Verify perceived loudness and the repeat point on a physical TV and a phone with hardware-controlled volume.

### Layered ambience · 31 December 2026

- [x] **Reader → ordinary and Cinematic playback, Studio → Preview.** Updated the shared sound player and mixer without introducing controls. The Chromium `living_soundscape.py` check covers two real long ambient recordings and a synthetic 180-second buffer, signature continuity, approved variants, fallback, timed rests and cancellations. The ordinary pace, direction, page audio, transport, reading sound and dependency fixtures passed. The signal checks and the three-book plan audit are independent of device loudness.
- [ ] **Listening follow-up.** Verify quiet textures and room transitions on physical TV speakers and headphones. Watch for device-specific clipping or pauses during long transitions.

### Reading sound · 31 December 2026

- [x] **Reader → ordinary and Cinematic playback, Book Studio → Preview.** Kept the shared controls and volume levels. The page clock follows estimated pace in ordinary reading and the spoken word in Cinema. Long backgrounds crossfade or alternate takes. A location can shape the ambience after its evidence becomes available. The map and audio use the same disclosure boundary.
- [x] **Playback and data checks.** Offline Chromium checks in `reading_pace.py`, `reading_sound.py`, `audio_direction.py`, `page_audio.py` and `audio_transport.py` covered the Studio segment, resume position, page cancellation, background variation, speech priority and spatial transitions. The design dependency check passed. The isolated audio, sound continuity and sound data groups passed. A separate playback-plan review used the three actual PostgreSQL editions and their 15,488 test windows. The Studio preview script and the home reader responded after deployment.
- [ ] **Listening follow-up.** Compare perceived levels on physical TV speakers and headphones. The automated checks cover signal and timing, with no physical listening measurements.

### Story geography · 31 December 2026

- [x] **Reader → Map, Read Together → Map, Development → /_design → Story map.** Reused the map dialog, place picker, tooltips and journey controls. Added location hierarchy, coordinate precision, reference paths and separate markers for present and previously witnessed characters. The gallery uses synthetic places without street-tile requests. The isolated `--reader-discovery` check passed citation clipping, same-scene replies, viewpoint isolation, earlier sightings, shared-page disclosure, hierarchy search and rendered estimates without travel controls. The offline Chromium map fixture passed keyboard and touch inspection, 320, 390 and 1280 px layouts and 200% root text. The design dependency check passed.
- [x] **Published editions and gallery.** The database-backed `--map-audit` used in-memory readings of Nika, Dracula and Treasure Island. It checked the positions for all 189 complete-book chapters, the available viewpoint openings and all nine return walks, including reload and stale requests. The running development gallery used synthetic geography at 1280 px in daylight, 390 px at midnight and 320 px with 200% root text. The reader and Studio responded after deployment.
- [ ] **Live display follow-up.** Check live street tiles and both lighting modes on a physical shared TV. The automated map fixtures use offline tiles.

### Local model routing · 30 December 2026

- [x] **Reader → character timelines and trait discovery, Book Studio → speaker review and treatments.** Reused the existing panels, source labels and confirmation controls. Current estimates identify local inference and previously approved estimates retain their provenance. Verified the design dependency check, profile fixtures, speaker attribution and structured replies against the managed local router. Embedding and model-manager checks run separately. No additional settings screen was introduced.

### Agent health and recovery · 30 December 2026

- [x] **AI activity → Agent health** uses the activity disclosures and metric lists for live status, heartbeat, latency, dependencies and recovery. Developer diagnostics add predictions and host measurements. **Developer inspection → Inspect reading → Recovery history** shows bounded restart events and durable message metadata. Both panels hide during blind review. The Development gallery supplies active, recovered, empty and delayed examples.
- [x] **Verification.** The `--expansion-display` browser fixture exercised keyboard, touch, narrow layouts, 200% text and blind-review suppression. `--living-book` exercised loss of an acknowledgement, late responses, independent failures and private traces. `--review-failover` exercised PostgreSQL recovery and withdrawal on a disposable database. A separate disposable gateway was terminated and automatically recovered. The live Home host was checked via its loopback health probe and supervisor heartbeat without simulating a crash there.

### ML observatory · 30 December 2026

- [x] **Training and prediction diagnostics.** The ML observatory uses the existing task picker, disclosures and metric lists for worker health, maturity, feature importance, experiment lineage, personal errors, changing preferences, timing forecasts, provider estimates and device measurements. The character observatory adds a forecast for the selected relationship. Both are hidden during blind review. The Development gallery and `--expansion-display` passed keyboard, narrow touch, 200% text, empty data, relationship switching and blind review. These measurements are synthetic. The running Home reader passed its readiness probe and recorded a real resource-pressure observation. Future reader outcomes, GPU throughput and billing effects remain unmeasured.
- [x] **Home shelf and Adaptive preferences.** Unread suggestions reuse HomeShelf and the existing cover controls. The preference picker describes cross-book recommendations. `--reader-discovery` and `--predictions` covered bounded ranking, Resume, account separation and deletion. The browser fixture covered changing and reloading the preference. A live personalised shelf still requires enough eligible choices.

- [x] **Adaptive prediction weights.** The task picker now shows the shared, other-reading and current-reading percentages, evidence counts and short reading ID in the existing metrics group. The Settings preference description explains transfer across books. The Development gallery covers a three-way estimate, a reading-only task and tasks without personal evidence. The `--expansion-display` browser fixture verified keyboard and narrow touch inspection, 200% text, unavailable data and blind-review suppression. The percentages in the gallery are synthetic. Database restart and deletion are tested separately.

- [x] **AI activity → Developer inspection → Inspect reading → ML observatory.** Reuses the production disclosure, selector, job metrics, status text and trend styles. The Development gallery supplies active, shadow, drift, rollback, cold-start and unavailable examples. The inspector protects private readings and hides model evidence during blind evaluation.
- [x] **Verification.** The in-memory reader and production gallery passed the `--expansion-display` browser fixture for operator permissions, narrow touch, keyboard, 200% text, unavailable resources and accessible trend labels. The database fixture exercised migration, retention and shadow promotion separately. The gallery uses synthetic measurements. Live hardware throughput and live reader quality remain unmeasured.

### AI activity forecasts · 30 December 2026

- [x] **Read → More tools → AI activity → Preparation forecast.** Kept the shared disclosure and timing fields. The executor can now estimate remaining time from a trained duration model. Expected pressure can lower the draft count. There are no new settings or controls.
- [x] **Verification.** `--predictions` covered first-page, Adaptive and authored decisions, queue estimates and resource limits. The in-memory Kestrel and browser fixture in `--expansion-display` passed AI activity, cancellation, foreground protection and pending choices. `python tests/browser/design_system.py` checked shared dependencies. The PostgreSQL fixture tested training and restart with numeric fixtures. Real-world wait improvements on trained reader data remain unmeasured.

### Mobile reading bar · 30 December 2026

- [x] **Read → page navigation, portrait and calendar.** On mobile the existing arrows flank the character, story clock and available weather in one sticky bar. The chapter heading shows the page count. The pager still announces page changes. The right arrow turns a page or confirms a selected action. Progress notices sit above the controls.
- [x] **Verification.** In Edge mobile emulation at 320 × 680 and 390 × 844, checked Max’s portrait, time and both weather icons through scrolling, Previous and Next, calendar and profile dismissal, action confirmation and Karla’s viewpoint without a forecast. At 390 × 844 the Nika opening took 30 screens with the single 72-pixel bar, down from 34 with separate bars. Desktop retained its pager. Independent checks covered 44-pixel arrow targets, touch, keyboard, 200% text, landscape, the 760/761-pixel breakpoint, chapter continuation, progress notices and local pagination. Physical phone testing remains open.

### Portrait and clock · 30 December 2026

- [x] **Read → viewpoint portrait.** Removed the location disclosure from ViewpointProfile. The name, day, time and available weather remain. Edge showed Max’s clock and weather at 1366 × 855 and 390 × 844. Checked scroll position, keyboard and touch opening of the profile, the Map menu entry and Karla’s clock without a forecast. The independent portrait fixture also passed at 200% root text. The reading context checks verified the calendar and change indicator.

### Text-only action rows · 30 December 2026

- [x] **Read → select or type → Next.** The shared DecisionButton shows the action text and highlights the selected row. Numeric shortcuts and accessible descriptions remain available. The optional time comparison and contact controls sit outside the sequence of choices and the custom field.
- [x] **Spacing.** In Edge on Nika 3.6.8, the single-line actions and custom field each measured 56 CSS pixels high with matching left insets and no intervening gap at 1366 × 855, 390 × 844 and 683 × 427. Checked Max and Karla, touch, number keys, switching to a draft and advancing with Next. The independent reader checks row alignment and selection before delayed submissions. Both hosts passed the shared gallery checks. Physical TV and phone checks remain open.

### Inline actions and reading transitions · 30 December 2026

- [x] **Profile and opening.** A disposable local profile in Edge opened Nika 3.6.8 from Home. The playing video and cover both moved during age confirmation. The prompt closed before the first film faded in over the same spotlight. Skip opened the viewpoint picker. A reload required confirmation without replaying the films. The independent profile fixture measured unchanged avatar bounds with the bottom-left progress indicator, including keyboard, touch and 200% root text.
- [x] **Reading and page turns.** In Edge, Max’s opening displayed two eligible actions on the second screen at 1366 × 855. Checked consecutive shortcuts, selection, switching between a row and an unsent draft, clearing the field, Next, reload and a typed action as Karla. Checked the portrait and pager through vertical scrolling at 1366 × 855, 390 × 844 and 683 × 427. A DOM observer confirmed the room stayed mounted and the browsing backdrop stayed hidden across the chapter 78 to 79 decision. The independent Kestrel test held a chapter load open to verify the outgoing page and lighting. The action list combines the saved suggestions with the other public actions available at that point. A highlight marks the selection. The last field uses “Write your own action” as its placeholder and reselects an existing draft on click. Eligibility still follows the passage.
- [x] **Input and recovery.** The independent reader exercised keyboard selection and touch re-selection of a draft, disabled empty input, clarification and delayed progress on Next. Page fixtures checked word ranges and numbering. Offline checks covered lighting, contrast, reduced motion, narrow layouts, TV focus and the portrait at 200% text. Both development hosts passed the shared gallery and asset checks, including touch and keyboard selection, Escape on the journal confirmation, focus restoration and reconnect. Physical TV remotes and mobile browser fullscreen controls still need device checks.

### Start reading soundtrack and subtitles · 30 December 2026

The home card for the current Nika 3.6.8 publication opened the age gate, eight films and the viewpoint picker in a temporary Edge profile. The 3:40.8 run played one narration and one continuous score across seven dissolves. All 64 WebVTT cues appeared in order, including dialogue near dissolves. Checked the bottom-centered captions at 1280 × 760 and 390 × 844. Both audio elements were removed at the picker. Selecting the original viewpoint opened the first passage. The individual films and the edition digest stayed unchanged.

The independent Chromium fixture in `tests/browser/reading_intro.py` covers touch Skip at 200% text, Escape, reduced motion, missing media, autoplay denial and recovery, volume changes, visibility, dialogue and subtitle-only sequences. The gallery exposes subtitle-only playback under **Preview book intro**. The project import checks cover folder, ZIP and PostgreSQL attachment and withdrawal. Physical TV and mobile autoplay remain open for device testing.

### Sound placement review · 30 December 2026

- [x] The offline project browser has a searchable Sound tab when the book provides a sound register. It reuses the chapter disclosures, search field and links. The 34-chapter listening guide passed keyboard, touch, narrow-width and enlarged-text checks. All 70 distinct recording links opened the corresponding shared recording and started playback through Studio.
- [x] Browser fixtures exercised authored changes during narration and ordinary reading, including carryover, fades into silence and restarts. No new reader control was required.
- [ ] Check the compiled Treasure Island preview on the next live import. The existing Studio project predates the illustrated manuscript.

### Centered passage illustrations · 30 December 2026

- [x] Reader passage, Book Studio project import and preview, and the development gallery support a centered inset on its own row. Left and right insets retain their wrapping. A shared illustration can have a different position in an alternate viewpoint.
- [x] The isolated build passed with warnings treated as errors. Import, media estimates and all 13 foundation projects passed. The offline Chromium reader checks covered a centered inset within a passage, the automatic closing image, a spread, a narrow screen, page turns and image zoom. An additional browser fixture used the actual paragraphs and photographs from the four centered Treasure Island placements at desktop and phone widths and with enlarged text. No lines of prose crossed the image rows.
- [ ] Check the refreshed development gallery and Studio preview on the next live launch. The running Studio host was left untouched.

### Agent routing and new imports · 29 December 2026

| Surface and entry | Components and status | Verification and remaining checks |
|---|---|---|
| Reader → Ctrl+Shift+A → Inspect reading → Integration health → Agent directory | Native disclosure, role and direction selectors, bounded list, request and notification outcomes | `--expansion-display` checks the real inspector in the development gallery with keyboard, touch, empty data, narrow width and enlarged text. `--integration-audit` checks route attribution and sender boundaries. Only local developers can inspect this directory. |
| Studio → Manuscript → Import playtest → Opening choices and media | Native disclosures and aggregate report shared with the upload view | `--policy-display` opened a compiled project and verified eligibility and inventory at 200% in Chromium. `--import-readiness` checks a new manuscript, stale upload rejection, compilation, review and reader replay without a live provider. |
| Uploads → Import playtest → Opening choices and media | Shared report and native disclosure, including absence in older reports | `--character-decisions` checks version compatibility, aggregate fields and eligibility. `--expansion-display` checks the production upload panel, narrow layout, touch, keyboard and empty report in the development gallery. The hosted upload queue and paid generation remain unverified. |

### Media planning · 29 December 2026

| Surface and entry | Components and status | Verification and remaining checks |
|---|---|---|
| Reader → Ctrl+Shift+A → Sound mix and pictures | Native activity disclosure, metric groups, layer and placement lists. The existing page and audio controls retain playback authority. | `--expansion-display` verified local estimates from the rendered page, synthetic playback and empty states, keyboard, touch and enlarged layouts. `--media-estimates` exercised current Nika and independent in-memory fixtures. `--audio` compared timed placements against the published cues. Human listening and visual approval remain separate. |

### Reading experiences and editorial review · 29 December 2026

| Surface and entry | Components and status | Verification and remaining checks |
|---|---|---|
| Reader → Choose a viewpoint → Find your way into the book | Opening cards, native disclosure, role depth and existing Focus, narration and generation controls | Gallery exercise of six options, unavailable states, keyboard, touch and 200% text. Current-edition opening, role alternatives, filtering and reload checks. Verify actual device playback and TV remote handoff. |
| Reader → Personal notes → Theory, Settings → reading position, journal and chapter feedback | Existing note and evidence forms, position and consent controls, saved recap, ratings and withdrawal | Reader service and Chromium fixture with two independent contexts, stale position conflict, private evidence and withdrawal. Test a real cross-device account and independent human response separately. |
| Reader → Ctrl+Shift+A → Reader wait and reuse, Inspect reading → Blind voice and prose review, Character observatory, Working edition | Existing activity dialog, disclosures, metric groups, speaker and source selection, rating controls | Synthetic browser states and inspection permissions. Browser timing checks include page turns, custom request buckets and immediate or delayed cancellation. Live model outcomes and perceptual scores remain unmeasured. |
| Reader → Discoveries → From earlier volumes | Notebook heading and list of inherited results | Core fixture for a forward legacy, missing permission, earlier volume, audience and masked participant. No live published sequence with generation rules tested. |
| Together → Reading with a friend | Permission controls, role selection, objective, independent reading and mutual retrospective | Gallery and shared application checks on synthetic routes. Open for two authenticated profiles with PostgreSQL presence and reconnect timing. |
| Studio → Narrative intelligence → Explore consequences | Existing form, filters, route depth, evidence and paired replay | Disposable published fixture and Studio checks for stale review, side-by-side paths, approval, keyboard, touch and enlarged layouts. Confirm Nika proposals with the author before publication. |
| Profile → Service operations | Navigation link, aggregate report and release disclosure | Gallery at narrow width, in-memory account denial and session revocation, read-only SQL inventory and billing checks. Authenticated live route verification, production load and failover remain open. |

### Service integration · 29 December 2026

| Surface and entry | Components and status | Verification and remaining checks |
|---|---|---|
| Reader → Ctrl+Shift+A → Inspect reading → Integration health | Native disclosure, capability filters, dependency list, bounded pages, alerts, receipt handoffs, edition counts and credit reconciliation. | `--expansion-display` passed the actual developer component with synthetic empty, typical and long states, ordinary-account and blind-vote exclusions, touch, keyboard, 200% text and forced colors. `--integration-audit` checks the same gate definitions against the current edition. Verify alert delivery and production service measurements at deployment. |
| Reader → AI activity → Chapter readiness | Existing chapter panel, separate coverage and revision indicators. | Browser checks for partial, complete and unavailable states. Scheduling regressions exercise deferred, resumed, capped and invalidated plans. Live PostgreSQL failover needs an existing disposable test database. |
| Reader → Live AI options and private intentions | Existing generation picker, default price disclosure, intention status and journal links. | Checked production default, one-shot and explicit local routing, bilingual negative evidence, stored progress, reload and fork boundaries. Existing saves preserve their annotations. |
| Studio → Narrative intelligence → Manuscript coverage and Suggested connections | Shared draft form, source excerpts, checkboxes and validation. | `--policy-display` and `--studio-conversations` use a disposable compiled draft. Checked stale evidence, approval, validation failure and rebuild. The current Nika audit is read-only. No proposed link was published. |

### Narrative observatory and personal reading · 29 December 2026

| Surface and entry | Components and status | Evidence and remaining checks |
|---|---|---|
| Reader → Ctrl+Shift+A | Existing dialog, five inference priority levels, turn timing, live agent routes and job timeline. | Passed `--expansion-display` with the signed-in in-memory reader and synthetic gallery, including promotion-related feedback, role filters, cancellation, keyboard and touch. Check cross-host cancellation on an enabled test deployment. |
| AI activity → Inspect reading | Native disclosures, relationship and rhythm charts, knowledge matrix, decision tracing, projects, working edition, host residency and economic measurements. | Gallery checks cover sample data, empty states, restricted visibility, 200% text and forced colors. Grouped styles keep the Studio cue columns separate from the knowledge matrix. Confirm cost forecasts with paid usage only when explicitly authorized. |
| Inspection → AI evaluation lab | Task and language filters, rating details and timed writing comparison. | Tested anonymous voting and imported measurements through the production component. Local comparison runs used independent English and French prompts. Human literary preference remains unscored. |
| Reader → Journal → My intentions | Existing journal navigation, private editor, status and confirmation buttons. | Added, edited, suspended, resumed and completed an intention without changing the displayed turn. Checked unsaved input across tabs and fork isolation. Combined callback links are covered by receipt checks. A live book containing a multi-decision callback still needs visual review. |
| Book Studio → Narrative intelligence → Conditional endings and correspondence | Shared editor, conditions, reference lookup and approval controls. Reading completion uses the existing afterword disclosure. | `--policy-display` and `--studio-conversations` exercised draft changes, field errors and review. Gallery checked opening an approved answer. Existing published books remain unchanged. |

### Narrative intelligence · 29 December 2026

| Surface and entry | Shared controls and status | Verification and remaining scope |
|---|---|---|
| Reader → AI activity → local developer inspection | Existing disclosure panels, metrics, lists, form fields and shared buttons. Added blind scoring, omissions, divergence, emotional development, plans, long-form findings and draft reuse. | Passed the production components in the in-memory reader and Development gallery with `--expansion-display`. Covered ordinary account exclusion, keyboard and touch, narrow layout, 200% text, forced colors and reduced motion. Recheck with live saved edits after deployment. |
| Reader → final page → After the last page | Native disclosure and existing journal navigation. Only available on the complete ending. | Passed an in-memory reader decision, journal link and revision check. The gallery covers approved epilogue, unavailable and empty content. The published Nika edition has no new epilogue text. |
| Together → reached passage and My journal | Shared passage typography, native disclosure and existing saved-page toggle. | Shared history gallery passed keyboard, touch and enlarged text with sample observations. `--reading-evolution` exercised private v3 projections, stale votes, clock integrity, role replacement and replay. A simultaneous two-browser v3 playtest remains open for an authored v3 route. |
| Studio → editable manuscript → Narrative intelligence | Shared project form, unsaved-change guard, native checkboxes, text areas and ID search. | `--studio-conversations` exercised Razor GET, antiforgery, POST, invalid references, stale revision and draft rebuild. `--policy-display` passed Chromium keyboard, touch, 375-pixel layout, 200% text, forced colors, validation recovery, save and reference lookup on a disposable draft. Verify personal-upload hosting separately. |

**Visual review.** The accompanying local file `Numa-UX-Comparison.html` compares the bookshelf, daylight text, Settings at midnight and the Presentation editor. Each pair uses Chromium at 1366 × 860 and 100% with matching content. The original shelf was captured before the rotating illustration appeared. Midnight uses the reader’s reversed colours and black light layers on the same passage. The automated ambient-light tests separately exercise the lighting engine, weather, transitions and rendered foreground contrast of at least 4.5 to 1 for the sampled text colours. Screenshots remain outside source control.

**Build and migration.** The .NET 11 solution and Web build succeeded with warnings as errors. Isolated offline checks passed with `pwsh -File scripts/Test-Isolated.ps1 -Offline -CheckArguments --launch-checks`. Both local publish outputs had the shared stylesheet and no MudBlazor package or asset. [design_system.py](../tests/browser/design_system.py) scans application source, checks both served stylesheets, inspects browser requests, tests the gallery and Presentation import/export, and disconnects a local test tab during Settings. Published Web in Staging returned 404 for the gallery, including a case variant, trailing slash and query string. Published Studio ran in Development.

**Initial live checks.** Used a disposable Numa database with independent titles because the sandbox could not inspect the normal launcher’s listener or reach its database. Exercised profile and account recovery, shelf operations, reading and notes, both Tom Sawyer sharing modes, a shared TV display, Studio import and editing, 13 review tabs, playtesting and local audio. A closed WebSocket with the browser offline showed recovery above Settings. Restoring connectivity returned focus inside Settings. Checked layouts from 375 to 2560 CSS pixels, keyboard and touch, reduced motion, forced colours, 200% root text and a 683 × 430 viewport at 2× scale to approximate 200% browser zoom. This is sampled accessibility coverage.

**Application and fixture checks.** Ran 14 Numa.Checks groups covering launch, current edition, book context, Studio review and conversations, journal, reader interactions, planning, continuity and discovery, participation, relationships, character continuity and audio. Nika 3.6.8 passed opening, alternate viewpoint, 101-scene route, callback, replay, reload, shared setup and sibling-reading isolation checks against the current publication. Browser fixtures covered lighting, map, prose and pagination, players, voice, shared controls, splash, TV and offline reports. The audio suite skipped an optional retired-edition snapshot.

## Follow-up verification — 28 December 2026

- [x] **Administrator access, sharing and publication.** On disposable PostgreSQL, the same administrator initially reached the reader queue and received 403 from Studio. Both hosts now honour the configured ticket directory and application name. Studio checks the current account version and administrator role before publication. A guest and a revoked session received 403. A separate author submitted *Station at Dawn*, read a rejection, resubmitted and saw the approved catalogue listing. A fresh browser opened the share link. No message was sent.
- [x] **Studio approval and replacement.** Compared and published *Chime* 1.0.0 from its project. Changed the synthetic manuscript after review and confirmed that the prepared-package page rejected 1.0.1, preserving 1.0.0 and its reading. Restored the reviewed source, published 1.0.1 and used Refresh and verify. Checked the manuscript, current deployment and removal of the earlier edition, reading and exclusive files. This title had no shared sessions or Foley placements. No personal publication was replaced.
- [x] **Populated Studio editors.** Used independent *Chime* and *The Recording* projects. Filtered a relationship, selected another eligible response, previewed a saved treatment against the original and took three decisions through a verified alternative ending, then undid and restarted it. Checked widths of 375 and 1366 CSS pixels and 683 pixels with 200% root text. The synthetic identities, profile and treatment exercised the real pages. They were supplied by test data.
- [x] **Browser TV and remote navigation.** Loaded the active Nika 3.6.8 package directly, read-only, into a loopback test host with disposable PostgreSQL sessions. No second book package or database publication was made. Checked solo page turns and stable story turns at 720p, 1080p and 1440p, menu and action focus, two independent participants, shared-screen visibility, outsider denial, personal bookmarks, reload, role switching and local TV pagination. The browser tests now exercise the individual and group age notices. Repeated shared-screen checks with *Tom Sawyer* on the independent host.
- [x] **Free book browser.** The external Gutendex search returned HTTP 503. With sample HTTP responses, the running reader displayed Project Gutenberg and Internet Archive results, source links, the scan warning and the private publication and credit terms. Opened each preview by touch, checked the import action at 375 pixels and 683 pixels with 200% root text, returned focus with Escape and paged forward and back.
- [x] **Local writing and narration.** With GPU acceleration, the default Studio drafting model took 140 seconds to load and the 65-second request expired. Local Studio writing and review now allow four minutes per request, including model loading. Interactive reader and hosted request limits are unchanged. Verified a delayed 70-second response and separate review using a simulated endpoint. On an isolated CPU instance of Ollama the three default models returned structured prose, a review response and a draft in 21, 24 and 10 seconds respectively. On an isolated Ollama instance using CUDA on the RTX 4070 Laptop GPU, the same three Studio routes returned structured responses in 100, 100 and 90 seconds. Gemma used 41 of 49 layers on the GPU, Qwen 34 of 34 and Astrea 33 of 33. The check used one loaded model at a time and reserved 768 MiB for other GPU work during this run. Local narration produced 24 kHz audio. No settings were saved or provider credits spent.
- [x] **Build and regression checks.** The isolated solution and final Debug build both passed with warnings treated as errors. Reran launch, current edition, Studio review, local model routing, provider accounting, literary treatments, generation, import rehearsal and editorial review. The independent 13-chapter import used sample section responses, verified the artwork placement, reused six chapters on resume and reopened two after a profile change. Both running hosts passed the shared design checks. Rechecked ambient lighting at 390, 1366 and 2560 pixels.

## Reader navigation and feedback · 28 December 2026

- [x] **Home and Library.** Checked the translucent navy bar, white mark, navy teaser fade and the single Library search field. Top destinations use keyboard-accessible route buttons to avoid the browser address preview. Shop remains in the bar.
- [x] **Single-tab navigation.** Reader destinations, account links and reading transitions replace the current location. Links to book sources and sharing sites open in the current tab. In Chromium, Ctrl, Meta, Shift and middle-click left the tab unchanged on Shop, the Profile menu and Resume. Checked cancellation of the link menu and drag action. Library, Uploads, Nika opening, leaving and resuming kept one Numa entry. Browser Back reached the preceding blank page and Forward returned to the latest destination. Browser toolbar commands, native form submissions and visits outside the reader can still have their own history. Rechecked map controls, story navigation, saved profiles, sign-in, sign-out, keyboard and touch input. The WebKit long-press rule still needs a physical iOS check.
- [x] **Panels and reading entry.** Checked the original Profile and Settings placement (superseded by centred dialogs below), two-column Reading appearance and its stacked phone layout, Escape, touch dismissal and return to the search field. Checked the age and character dialogs on the dark shell with the active Nika edition, entering the lit reading, Settings, menu, map and return to the same passage. Repeated the browser TV checks with Nika and Tom Sawyer.
- [x] **Action feedback.** Delayed responses on a loopback reader showed a spinner on the activated sign-in, search, topic, clear, retry and paging controls. Sample catalogue results covered both directions and recovery after HTTP 503. Checked native validation, reduced motion and duplicate submission handling. The page changes only when new results arrive.
- [x] **Disconnect and connectivity.** Launch checks covered cancellation before and during account validation and propagation of unrelated cancellation. Catalogue checks covered partial results, DNS errors, task cancellation and a bounded retry for transient gateway errors. The isolated reader reproduced the DNS failure. Windows returned 11001 for the external catalogues, AI providers and an unrelated host.
- [x] **Build and assets.** Debug build with warnings as errors, launch, current edition, book context, Studio review, model routing and provider accounting passed. Both running hosts passed shared controls, focus, layout, touch and reconnect checks. Both local publish outputs matched the source hashes for numa.css and button-progress.js and had no MudBlazor runtime dependency. The published reader also matched navigation.js and navigation.css.

## Reading toolbar and shortcut dialogs

- [x] **Toolbar.** The top 48 CSS pixels reveal the masthead. A live Edge check moved to 30 px after five seconds of inactivity and verified the pager stayed visible. The offline checks cover touch, keyboard and fullscreen preference. The browser controls its own address bar.
- [x] **Jump to chapter and Character profile.** Opened both developer shortcuts on Nika and Tom Sawyer. Fixed duplicate registration of the recap dialog when character selection gives way to the story. Confirmed immediate passage transitions after selection. Checked dismissal, chapter and character fields, day and night colour schemes, 375-pixel width and a 683 × 430 viewport with 200% root text. The 1536 × 1080 screenshots use the same opening, the normal 12:30 cue and a 00:30 lighting preview in the browser. The disposable reader had no editable author baseline. No playtest data was written to the author project.

## Character profile chart · 29 December 2026

- [x] **Ctrl+Shift+P, Personal.** Opened Nika 3.6.8 from the active package with its cast files in an isolated reader. Max opened on Mobility with five manuscript observations and four dashed intervals. At chapter 20, both scores and the numeric edit were empty. Zoom kept the gap empty. A private chapter-only edit changed only the reading, expired by chapter 21 and could be removed. Checked the later score through chapter 102, Karla, Relationships and the separate markers for Attention, Energy and Fear.
- [x] **Rendering and input.** Verified chapter 31 at 75% in daylight and in a browser preview of the 00:30 cue. Tested keyboard, touch, 375-pixel width, 200% root text, reduced motion and forced colours. The development gallery covers an ordinary split curve and sparse observations. Profile checks cover explicit jumps, route and actor boundaries, edit windows and dense histories. Author editing was tested with an in-memory store. The isolated browser reader had no writable author baseline.
- [x] **Build and regression.** Both Debug hosts built with warnings as errors. Checked published CSS, the two hosts with the design-system browser test, character profiles, launch checks and current-edition routes. Inferred curves are display-only. The reader retains unknown scores between isolated observations.

## Global navigation and centred dialogs · 29 December 2026

- [x] **Shared controls.** Applied the same active underline, label weight and tint to horizontal navigation in the reader and Studio. Selected rows carry a leading rule. Options use an outlined state. The development gallery and `tests/browser/design_system.py` exercise focus and selection together, keyboard activation, disabled controls, touch and forced colours. The focus outline now leaves the selected book-menu tab visible.
- [x] **Dialogs.** Profile, Settings and Reading appearance share the viewport centre. Menus and tooltips remain attached to their controls. Measured both axes on desktop, at 320 and 375 pixels, in a half-size viewport with double pixel density and at 200% root text. Checked Escape, outside taps, Tab containment, focus return and reconnect. Verified the dialog roles for Profile and Reading appearance. Checked the Studio replacement dialog and nested character profiles in Tom Sawyer. Closing a profile left the picker centred and preserved the filter.
- [x] **Reading.** Used the active Nika 3.6.8 package in an isolated reader. Checked reading entry, the chapter and character shortcuts, chart navigation, Comparison, Review and book Settings. Verified daylight and a simulated 00:30 cue. Checked profile tabs across 320–1440 pixels. Exercised both shared-reading modes with Tom Sawyer and the journal navigation fixture. TV input used browser keyboard events.
- [x] **Bookshelf and character comparison.** Checked favourites, the age gate, picker sizing, checked rows, route overlap, separate progress, switching viewpoints and deleting disposable readings. The isolated reader used the current package’s local teaser posters for the home rotation check. Separate offline tests covered video rotation, the navy overlay, crossfades and missing media.
- [x] **Studio and delivery.** Checked the shared masthead, Presentation, Review, Relationships, Participation, Histories and Foley. Tested scene and cast editors for two independent projects at desktop, phone and enlarged text sizes. Built both hosts with warnings as errors, compared local publish assets with their source and checked the runtime manifests for removed dependencies. Launch, current-edition, profile and Studio review checks passed.

## Live checks still open

- [ ] Recheck the literary director and character journal controls on the full Development `/_design` route with [design_system.py](../tests/browser/design_system.py). The signed-in reader fixture exercised the production gallery components and saved journal navigation on an in-memory host. Check two signed-in readers reaching a prepared shared chapter with distinct viewpoints.
- [ ] Repeat Nika on the regular reader with a physical TV and its remote. The browser test used keyboard events and emulated viewport sizes. The regular reader on port 5088 was unavailable for this check.
- [ ] Check successful remote Gutenberg and Internet Archive searches and a hosted preparation and media request on a connected installation. The separate browser received HTTP 503 from Gutendex. On 29 December the workspace still could not resolve either catalogue hostname.

## Surface checklist

Items without live evidence remain open for live review. Project denotes the Studio manuscript route.

| Surface | Entry | Shared parts | Migration and evidence |
| --- | --- | --- | --- |
| Splash | Startup | Progress and recovery | Startup script, launch checks and live navigation |
| Profiles | /profiles | Tiles, menus and ReadingStatus | Live profile picker, TV login, reuse and sign-out. Stable selection progress checked in the independent fixture. |
| Sign in and reset | /account/{action} | Account forms | Live registration, sign-in, delayed submit spinner, validation and local recovery |
| Pairing | Home reader | Code and status | Pairing and host checks · no physical TV |
| Home | / | Masthead and spotlight | Live · translucent bar, navy fade, phone and laptop |
| Bookshelf | /bookshelf | Shared tabs, rows and filters | Live · Library search, one Shop destination, phone and laptop |
| Saved readings | Your readings | Disclosure and delete confirmation | Live 0, 1, 2 readings · reload and cancel delete |
| Search | /bookshelf?view=search | Search field and results | Library field and retained direct address. Removed the duplicate tab. |
| Shop | /catalogue | Spotlight and details | Live · phone and laptop |
| Sharing | Book details or invitation | Share dialog and links | Live — approved upload, catalogue link, independent guest, Escape and focus return |
| Credits | /credits | Links and lists | Live · phone and laptop |
| Uploads | /uploads | File, limits and progress | Live guest, signed-in navigation, import and recovery checks |
| Free books | Uploads / Browse | Search and filters | Live failure and retry. Sample catalogue responses for both sources verified preview, source links, paging, focus return and reachable import controls. Remote success remains open. |
| Administration | /administration | Forms and tables | Live — administrator queue, non-admin denial, decline with feedback, resubmit and approve |
| Service operations | /administration/operations | Administration navigation, aggregate metrics, release evidence | Gallery and authorization fixtures · live authenticated inspection remains open |
| Account | Profile | Centred popover and forms | Live · keyboard and touch, resize, outside dismissal and focus return |
| Settings | /settings or Settings | Modal, fields and sliders | Live · centred, daylight and simulated midnight, Escape and focus return |
| Later passage continuity and profile reviews | Settings → This reading → Live AI options → Fully dynamic, selected model | ReadingModelPicker checkboxes and credit limits | In-memory browser and gallery · default off, consent reset, local and hosted text, persistence, keyboard, touch and narrow layouts. Chapter 40 fixture exercised with controlled responses and local Qwen4. Linked passage projection tested with current Nika. No paid calls made. |
| Literary director and character journal | Settings → This reading → Live AI options → Fully dynamic → select a model | ReadingModelPicker, labelled checkboxes and local or hosted cost guidance | Signed-in Kestrel fixture with [expansion_display.py](../tests/browser/expansion_display.py) passed. Checked initial opt-out, independent selection, consent reset after model and mode changes, and reload with synthetic local and hosted routes. The director explains pace, theme, subtext, occasional echoes and foreshadowing. Journal creation follows confirmed decisions. No paid provider used. |
| AI activity | Signed-in reading → Menu → More tools → AI activity, or Ctrl+Shift+A | AiActivity, reader-tool dialog, shared buttons and native dismissal | Signed-in Kestrel fixture passed real executor cancellation with a held local request and a protected foreground choice. The gallery covered queued, running, completed, failed, cancelled, empty and unavailable states. Verified keyboard, focus return, Escape, touch, 390 px, long labels, midnight, forced colours and 200% root text. The menu remains available in browsers that reserve the shortcut. |
| Agent communication | AI activity → Agent communication | AiActivity, native details and summary, job references and reply routes | Signed-in in-memory Kestrel and Playwright check passed a waiting consultation, linked executor job, reply and cancellation on a 390 px reader. The production gallery fixture covered two subscribers, parent and child requests, refused and failed exchanges, focus, touch, forced colours and 200% text. The separate full Development gallery route remains open for inspection. |
| Model performance and forecast | Ctrl+Shift+A → Model performance and cost, preparation forecast | AiActivity, native disclosure and tabular metrics | In-memory reader and production gallery fixture passed missing timings, measured queues, token rates, cost and draft outcomes. Forecast tests cover manual pace, battery, hidden tab, journal and map time. A live local-model run reported measured usage without hosted charges. |
| Private reading inspection | Local Development session → AI activity → Inspect reading | AiReadingInspection, native disclosure, developer connection capability | Signed-in Kestrel fixture confirmed ordinary accounts lack this control. The synthetic gallery exercised the authorized layout, storage and resource samples, chapters, threads, private outlooks, causes, edits and quality. Server tests rejected unauthorized, other-owner and stale snapshots. Live deployment metrics and a multi-host rollout remain unverified. |
| Reader preferences | Settings → This reading → Reading preferences | ReadingPreferencePicker and native select | In-memory signed-in reader passed opt-in on an authored reading, persistence, expanded control after save and independent AI settings. Gallery covered keyboard, touch, narrow layout, 200% text, unavailable and adaptive states. |
| Reading model and background work | Settings → This reading → Live AI options, AI shortcut, /_design | ReadingModelPicker, native select, checkboxes and credit limits | In-memory reader and gallery · keyboard, touch, 390 px, enlarged text, forced colours, midnight, off and unavailable states, reload and hosted consent reset. Mock provider verified no hosted speculation. Nika engine regressions and one live Qwen4 Nika preparation passed. No paid hosted call tested. |
| Appearance | Settings / Reading appearance or Aa | Centred popover, range and select | Live · two groups side by side or stacked on narrow screens, both palettes, precision entry and lighting fixtures |
| Reconnect | Interrupted connection | Scrim and retry | Live socket interruption, offline message, restored Settings and keyboard focus · simulated retry and failure states |
| Missing and errors | /missing | Status and recovery | Live missing route and Studio validation |
| Opening | /read/{id} | Notices and viewpoints | Live · Nika. Dark navigation through age confirmation and character selection. |
| New reading intro | Home, Library, eligible Shop and upload starts, Together host, /_design → Preview book intro | ReadingIntro, ReadingConfirmation, IntroTimeline, TeaserVideos, TeaserSound, WebVTT and native Skip button | Live Nika 3.6.8 in Edge played all eight films, both continuous tracks and 64 cues through to the picker. Verified touch Skip, keyboard focus, Escape, cancellation, reload, saved picker, Resume and reduced motion. Two Chromium profiles exercised the shared start. Gallery checked at 375 px with 200% text and forced colours. [Independent clips](../tests/browser/reading_intro.py) cover missing sources, autoplay recovery, visibility, muting and skipping mid-dissolve. Direct Shop and personal upload starts with films and physical TV and mobile autoplay still need device checks. |
| Reading | Read | Passage, portraits, figures and clock | Historical live check at 375–1920 px, Nika edition checks |
| Actions | Read → select or type → Next | ReaderDecisions, DecisionButton, custom input and pager | Live Nika and independent action, keyboard, touch and draft checks. See Inline actions and reading transitions. |
| Submitted choice progress | Reading → choice, Next page and Continue | DecisionButton, PageContinuation, ReadingStatus, reader paginator | Signed-in in-memory browser with a delayed local provider at 390 and 1366 px. Checked prepared, on-demand and switched choices, a spinner on Next after submission, cancellation of discarded work, disabled navigation and cleanup. Page fixtures cover short passages, rapid completion, local pagination and reduced motion. |
| Navigation | Masthead, links, chapter controls and Ctrl+Shift+J | Route buttons, pager and shortcuts | Live single-tab navigation, menu, resize with stable turn, pager and chapter dialog in day and night |
| Narration | Listen | Shadow toolbar and controls | Read aloud, listening options and voice fixtures |
| Audio | Sound | Shadow mixer and popover | Audio suite, Web Audio and TV gesture fixtures |
| Map | Reader and Read Together → Map | ReaderMapDialog, ReaderGeography, place picker, markers and tooltips | Offline map and discovery checks. See Story geography for live follow-up. |
| Places and gallery | Explore | Lists and lightbox | Illustration search and literary lightbox fixtures |
| Inventory | Possessions | Disclosure and lists | Possession and journey browser checks |
| People | People | Search and profiles | People and viewpoint checks |
| Profile details | Person and Ctrl+Shift+P | Charts, graphs and timelines | Live Nika, day and night, sparse and continuous gallery charts, profile and relationship checks. See Character profile chart above. |
| Conversations | Talk | Dialogue and fields | Conversation, contact and context checks |
| Mail | Messages | Forms and lists | Mail browser and privacy checks |
| Journal | Journal | Paths and comparisons | Interactive journal fixture, tree, search and bookmarks |
| Character reflections | Journal → Reflections → Revisit turn, or Development gallery | JournalReflections, journal metadata, timeline navigation and shared text links | Signed-in in-memory Kestrel reader passed with a saved reflection, opt-out, reload, keyboard opening, touch revisit, focus on the expanded turn, exact delivered text and return to the later reading position. The gallery also passed AI attribution, newest first, disabled and empty states, midnight, narrow layout, forced colours and 200% root text. Personal notes stay separate. |
| Notebook | Notes | Editor and bookmarks | Live personal notes panel and journal bookmark checks |
| Feedback | Review | Forms and dialogs | Live feedback dialog and cancellation |
| Together library | /bookshelf?view=together | Filters and invitations | Live · phone and laptop |
| Setup | /together/start/{book} | Cast and room | Live — Nika participant notices and role selection, Tom Sawyer separate and synchronized viewpoints |
| Shared reading | /together/{id} | Participants, chat, shared actions and history | Live — Nika shared pages, distinct roles, saved passages and reload, Tom Sawyer in both modes |
| Shared chapter preparation | /together/{id} → final page of a group section | SharedPassage, ChapterConditions and per-reader preparation | Initial `--living-book` group fixture passed. The server prepares paragraphs and ambient cues for possible next pages without sending prompts or making choices. Verify the extended synchronised chapter and stale-seat cases, then repeat with two live readers. |
| TV | /together/{id}/screen | Remote navigation and passage | Live browser — Nika solo and shared display, Tom Sawyer privacy, physical remote pending |
| Manuscripts | Studio / | Forms and workspace list | Live import plus validation failure |
| Project | /manuscripts/{id} | Sections and actions | Live synthetic project and long form |
| Source | Project / source | Prose and editing | Live source and Studio source navigation checks |
| Draft validation | Project /edit/{kind}/{index?} | Inline error, edit guard and save actions | Live setting, cast and scene · failed validation kept input, simulated successful redirect |
| Conversations | Project / conversations | Editor and tables | Live draft plus Studio conversation checks |
| Dialogue | Project / dialogue | Dialogue and recordings | Live draft and manuscript dialogue checks |
| Speakers | Project / speakers | Selection and voice trials | Live speaker editor · recording fixtures |
| Participation | Project / participation | Forms and comparisons | Live editor and participation checks |
| Histories | Project / histories | Paths, comparison and replay | Live — three choices to an alternative ending, undo and restart |
| Relationships | Project / relationships | Cast network and tables | Live — synthetic cast with bound identities, period, ratings and search |
| Response | Relationships / response | Conditions and rehearsal | Live — changed the selected response opportunity, preserved search filters |
| Treatments | Project / treatments/{index} | Comparison and source | Live — selected an approved treatment and compared it with the original passage |
| Review summary | Project /review?tab=overview | Validation, metrics and tabs | Live 13 tabs including benchmark, analysis and routes |
| Playtest | Project / play | Passage, choices and media | Live independent title and Studio playtest checks |
| Publish | Studio /PublishPackage | Upload and validation | Live — administrator project approval, package replacement, stale review rejection and refresh |
| Presentation | Studio /Presentation | Editor and preview | Live load, invalid input, discard, cancel and export |
| Teaser videos | Studio /TeaserVideos | Slots and progress | Live empty queue · no paid generation |
| Sounds | Studio /Sounds | Filters, numeric fields and player | Live filter, 1,367 recordings, playback, numeric step and rejection |
| Foley | Studio /FoleyReview | Review and audio | Live empty review and shared audio controls |
| Auditions | Generated audition sheet | Offline controls | Offline Chromium · playback, decisions and export |
| Speech audit | Generated audit | Offline tables and playback | Offline Chromium · synthetic WAV, review and export |
| Sound credits | Sound library credits | Standalone document | Live standalone page and shared stylesheet |
| Component gallery | Development only | Real controls and variants | Live layout, states, modal, keyboard, touch and forced colours. Non-development route 404 |
| Speech production | scripts/produce-speech.py | Progress and review links | Offline Chromium · synthetic progress and refresh state |
| Independent ratings | Pilot review and blind comparison | Choices, scale, progress and export | Offline bilingual, paired review and scoring checks |
| Map marker preview | images/map/preview.html | Scale selection and legend | Offline Chromium · 375 and 1280 px, scale selection |
| Weather preview | images/weather/preview.html | Grid and sample toggles | Offline Chromium · 375 and 1280 px, selection |
| Rating and favourites | Book details | Stars and toggle | Live star rating, selected state and reload on disposable account |
| Registration | /account/register | Account form and country selection | Live disposable registration |
| Password recovery | /account/forgot-password | Reset form and codes | Live reset, session revocation and new sign-in |
| Account details | Profile → Account details | Details dialog | Live dialog, account data and dismissal |
| PDF import | /uploads | File, limits and progress | Live signed-in form · no live PDF publication |
| Author payouts | My uploads | Notice, actions and status | Live entry and test payment checks · no external transaction |
| Upload review | /administration | Restricted queue and status | Live — separate author and reviewer accounts, resubmission and approved listing |
| Discovered credits | /sound-library/discovered/credits | Standalone report and links | Live document · both hosts share the report style |
| Reading confirmation | Your readings → Delete | Inline cancel and confirmation | Live cancel preserved the selected reading and its sibling |
| Artist and location previews | Explore, gallery and map | Lightbox and tooltip | Map and gallery browser fixtures |
| Playback options | Listen and sound levels | Panel, dropdown and sliders | Web Audio and listening fixtures including TV gesture |
| Fullscreen and focus | Book toolbar and Settings | Icon controls and shortcuts | Live top edge, delay, focus, touch, pinned controls, page turns and stable layout |
| Setting editor | Project /edit/setting | Fields and save bar | Live synthetic draft · server-side rejection retained 4,002 characters |
| Character editor | Project /edit/cast/{index} | Evidence and profile fields | Live synthetic draft · phone, tablet and laptop |
| Scene editor | Project /edit/scene/{index} | Choices, relationships and evidence | Live synthetic draft · 2,830 px form and sticky Save |
| Local recording packs | /Sounds?packs=true | Filters, catalogue and transport | Live search controls, 1,367 recordings, preview played |
| Presentation replacement | Presentation → Open another file | Discard confirmation and recovery | Live invalid import, cancellation, replacement and export |
| Review · Benchmark | Project /review?tab=benchmark | Review tabs, filters and results | Historical live check at 375, 768 and 1366 px |
| Review · AI analysis | Project /review?tab=analysis | Review tabs, filters and results | Historical live check at 375, 768 and 1366 px |
| Review · Characters | Project /review?tab=characters | Review tabs, filters and results | Historical live check at 375, 768 and 1366 px |
| Review · Themes and relationships | Project /review?tab=themes | Review tabs, filters and results | Historical live check at 375, 768 and 1366 px |
| Review · Events | Project /review?tab=events | Review tabs, filters and results | Historical live check at 375, 768 and 1366 px |
| Review · Character routes | Project /review?tab=routes | Review tabs, filters and results | Historical live check at 375, 768 and 1366 px |
| Review · Items | Project /review?tab=items | Review tabs, filters and results | Historical live check at 375, 768 and 1366 px |
| Review · Story arcs | Project /review?tab=arcs | Review tabs, filters and results | Historical live check at 375, 768 and 1366 px |
| Review · Progression | Project /review?tab=progression | Review tabs, filters and results | Historical live check at 375, 768 and 1366 px |
| Review · Tracked situations | Project /review?tab=situations | Review tabs, filters and results | Historical live check at 375, 768 and 1366 px |
| Review · Environments | Project /review?tab=environments | Review tabs, filters and results | Historical live check at 375, 768 and 1366 px |
| Review · Speaker review | Project /review?tab=speech | Review tabs, filters and results | Historical live check at 375, 768 and 1366 px |
