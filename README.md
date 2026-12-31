# Numa interactive reader

The [foundation library](../NumaData/Books/index.html) contains the numbered authoring projects. See the [folder guide](../NumaData/Books/README.md) and [collection register](../NumaData/Books/collection.json). In Book Studio choose the individual book folder with its own `index.json`. The optional `Publication` subfolder contains the current compiled reader package. Edit the [sole Nika manuscript](../NumaData/Books/Book00Nika/manuscript.md) in the [Nika project](../NumaData/Books/Book00Nika/index.md).

Run `dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --foundation-library` to validate all registered projects through the Studio folder importer without publication or generation.

Start with [reading experiences, private theories and listening positions](docs/reader-reflections.md).
The [living book guide](docs/living-reading.md) covers the decision engine, reader diagnostics and administrator checks.
For publishing and rehearsal, see the [manuscript atlas](docs/manuscript-atlas.md),
[character agency and shared reading](docs/character-agency-and-shared-reading.md) and [linked volumes](docs/linked-volumes.md).

For development, open [Numa.slnx](Numa.slnx) and start **Apps → Numa.Web**. The [solution guide](docs/solution-layout.md) maps features to projects, source folders and checks.

## Start reading

On the local PC and paired TV, **Who’s reading?** appears before the black loading screen. Choose **Add profile** to create your profile with a username or email and a password of 12 to 128 characters. Use **Sign in** once on the other device for the same library, uploads and progress. Select your tile on later visits. **Profile → Switch profile** returns to the picker. **Manage profiles** forgets a login on this device without deleting the account.

The local launchers enable `Numa:DeviceProfiles`. The browser stores up to five protected profile grants for 90 days. Anyone using that browser can open a remembered profile. Administrator accounts require credentials and are excluded from the saved list. **Sign out** removes the current saved profile. The original guest reading on this device transfers when you create a new account. Signing into an existing account keeps the two histories separate.

Choose **Forgot password?** under **Sign in** to request a one-time code. If email is configured, check your account inbox. The local PC and paired TV can also use a username when no mail host is configured. In that case, open the file named on screen in the PC’s private `local/credentials` folder. Enter the code within 15 minutes and choose a new password. You can request a fresh code after one minute. After five incorrect guesses, request a new code. A successful reset keeps your library and readings and requires a fresh sign-in on each device.

**Home** features the most recent active solo or shared reading. Rows below offer other books in progress, unread titles, shared stories and favourites. **Library** opens the full shelf. The cover resumes a reading when one is available. Use **New reading** for a separate path. **Together** finds books to share and **Search** finds books and saved readings. Choose **Profile** for your account. **Settings** opens over the current screen, including while reading. Close it with the close button, Escape or a click outside.

On opening a book, select **Live the story** to make choices or **Read the novel** to follow the chapters. **Choose another perspective** reveals the cast, search and chapter comparison when the book provides other viewpoints.

### Browsing music

The reader requests the optional browsing soundtrack at the start of the first page. The dedicated full-screen desktop launch gives it a chance to play before database checks. Other browsers may require a click or keypress. Use **Play music** or **Mute music** on the startup and profile screens and **Music** on the navigation bar. Mute is remembered on this device.

The dedicated full-screen desktop reader keeps one audio player through startup, profile selection and sign-in. In a regular browser, reloading the document resumes the track from its last position in this tab. Home, Library, Shop, Together and My uploads share a player. Switching screens or turning on teaser sound leaves the music running. Use the speaker on the banner for teaser sound and **Music** for the soundtrack.

The music softens slightly on book details. An audible trailer or atmosphere opened from Details fades the theme out while its clock continues. A book intro or reading stops the browsing theme. Returning to the shelves fades it back in.

To supply the track, place a loop-ready MP3 of up to 32 MiB at `brand/browsing-music.mp3` in the external Numa data folder before building. The local reader embeds the file in its assembly. Rebuild to change the embedded track. A reader built without it can use the same path at runtime. Without either source the Music button is absent. Keep the recording and any builds containing it out of public repositories and distributions unless cleared for that use.

Prepare the repeat point in the audio file. After trimming silence, overlap the final ten seconds with the first ten seconds using equal-power fades. Begin the file immediately after that opening segment so the blend leads directly into the next repeat. The browser loops one stream without starting a second decoder.

### Book previews

**Home** and selected Shop books crossfade between banner photos every ten seconds when artwork is available. Opening a title or selecting its cover plays its numbered teasers from lowest to highest. After the last available number, playback returns to the first. Selecting the cover again restarts the sequence. In the general Shop banner each book finishes its sequence before the next book starts. Cast, cover and saved-reading slides are fallbacks for titles without a teaser sequence. Each caption and video stays with its original photo. Swipe the banner to change previews. Rotation resumes after each swipe unless reduced motion is enabled. **Continue reading** opens the same saved path throughout. Genre shelves group unread books, and **See all** opens the matching library filter.

**Shop** opens at the existing `/catalogue` address. Choose **Details** for the synopsis, a sample and any trailer or atmosphere the publisher has included. Select another cover to change the featured book. The trailer and atmosphere controls wait for you to press play.

In **Book Studio → Presentation**, open the draft edition’s `catalog.json`, edit the copy and download the updated file for review. The editor works locally and never publishes. Version 1 of the optional `presentation` object accepts a sample of up to 4,000 characters and up to six slides, each with `text` of up to 240 characters and an optional `image` filename from the edition. Set `banner`, `trailer` or `atmosphere` to true to include `assets/preview.jpg`, `assets/preview.mp4` or `assets/preview.mp3` respectively. Each file is limited to 16 MiB. Include only approved promotional material.

A slide with a `chapter` number or `viewpoint` character ID appears only on Home for a matching solo reading. Both restrictions apply when both are set. Its image must also be visible in the reading’s opening segment for that turn. All other slides, the sample and the three optional media files are public on a listed book. Validate and publish the reviewed edition through the usual publication workflow.

### Matching video clips

Open **Book Studio → Presentation → Prepare teaser videos** on the local Studio host. It lists edition teaser v1 and v2 and Shop v3 packages in direct subdirectories of `NumaData/shop-previews`. The current teaser stays local for comparison. Fill the 20 numbered slots with separate purpose-made JPEG or PNG photographs (8 MiB each, 32 MiB combined). Bulk selection uses numeric filename order. Describe each role, add optional private image prompts and save a version. The review shows the exact video prompt. Revisions, private images, prompt text files and job receipts live under `NumaData/local/teaser-videos`. Treat that directory as private.

Paid generation is off by default. Only after reviewing the photos, start Studio with `Numa__Studio__TeaserVideos__Enabled=true` and the existing server-side OpenRouter key. Confirm one saved version to submit its 20 images, role descriptions and motion direction for a 29-second landscape clip with sound. Private image prompts, the teaser JPEG and book text stay local. Estimates are in USD. Studio checks the published rate and balance before submitting. If the submission result is uncertain, check account activity before creating another version. Status checks never resubmit a job.

Use **Check status and retrieve completed clip** to fetch the result before the provider's download expires. FFmpeg (`NUMA_FFMPEG_PATH` or `ffmpeg` on PATH) prepares a browser MP4 with AAC sound. Review it in Studio and approve a ZIP containing the clip and updated public manifest. Apply the ZIP to the corresponding local package before preparing the next update for that package, so its manifest includes prior approvals. If the package has changed, prepare a fresh update. Use the existing teaser or Shop importer to publish the reviewed package. Approval alone never changes the live library.

The offline check `dotnet run --project tests/Numa.Checks -- --teaser-videos` uses an in-memory OpenRouter stub and a disposable workspace.

The banner prefers a matching public MP4 over its still. The background uses only book covers. With browsing music installed, banners start silent and the speaker turns on sound for that banner. Without a browsing track, TV mode requests sound for each new teaser and the speaker mutes just the current clip. Other layouts then remember the speaker setting. If the browser blocks audible autoplay, select the speaker once to enable the rotation. The banner overlaps long clips by 1.8 seconds and crossfades their sound with the picture. Swiping uses a shorter fade. Short clips still observe the photo interval. A single clip loops. Stalled playback cannot hold the rotation indefinitely. The banner requests only its current clip and preloads the next clip when available. On scene changes it holds its outgoing media until the next photo decodes and any matching clip starts playing. If playback fails or takes over eight seconds to start, the player fades to the decoded photo. A playing clip holds its last frame during buffering. Reduced motion uses stills. The separate trailer and atmosphere controls remain opt-in.

For edition teaser versions 1–3 and Shop package version 3, keep the JPEG and put scene-N.mp4 beside scene-N.jpg, where N is the frame’s image number. Set the optional videoSha256 on that frame to the 64 hexadecimal digits from Get-FileHash, then reimport through the same command. Removing the field and reimporting removes that clip. Undeclared clips stay private.

For a new edition with slides in catalog.json, choose a matching video in Book Studio’s Presentation editor. Set the public slide’s video field to a filename from teaser-1.mp4 through teaser-6.mp4 and place that file in assets. A clip needs a still image and cannot be attached to a restricted slide. For all three formats, use browser-compatible MP4 video up to 16 MiB per clip.

### Importing teasers from a book project

In the root `index.json`, set `registers.teasers` to a project-relative file such as `teasers/index.json`. Book Studio reads this register on folder and ZIP imports. It can contain private production notes. The `shop` array approves the individual public scenes. The optional `intro` object approves additional public tracks for **Start reading**.

```json
{
  "schema": "station.teaser-index",
  "version": 1,
  "pathBase": "project-root",
  "bookId": "station",
  "films": [{ "number": 7, "shopVideo": "teasers/Departure.mp4" }],
  "intro": {
    "voiceover": "Voiceover/Narration.mp3", "voiceoverSha256": "<MP3 SHA-256>",
    "score": "TeaserScore/Music.mp3", "scoreSha256": "<MP3 SHA-256>",
    "subtitles": "Voiceover/Subtitles.vtt", "subtitlesSha256": "<WebVTT SHA-256>"
  },
  "shop": [
    { "image": 7, "text": "The last train.", "poster": "teasers/Departure.jpg",
      "sha256": "<poster SHA-256>", "videoSha256": "<approved MP4 SHA-256>" },
    { "image": 2, "text": "Morning at the station.", "poster": "teasers/Arrival.jpg",
      "sha256": "<poster SHA-256>" }
  ]
}
```

Use the same book ID as the project. Replace each placeholder with 64 hexadecimal digits from `Get-FileHash`. List one to eight distinct scenes numbered 1–8. The package preserves the list as supplied and the reader plays it in numerical order. Each needs a public caption of up to 240 characters and a JPEG poster up to 4 MiB. A video hash selects the matching film by number. Its `shopVideo` must be a browser MP4 up to 16 MiB. Omitting the video hash keeps that scene photo-only. Private prompts, master videos and source renders stay in the authoring project.

Each intro track uses a path and hash pair. Omit unused pairs. Time the tracks from the first film, allowing for each crossfade (1.6 seconds for normal-length films). The reader plays the music and narration continuously, with one volume and mute preference. Captions remain visible when muted. Use UTF-8 WebVTT with ordered, non-overlapping plain text cues and timestamps in `HH:MM:SS.mmm`. Give each spoken line in the original footage an ID starting with `dialogue-` to bring up the film audio and keep its last words audible over a dissolve. Narration cues need no ID. The subtitle file can contain up to 1,024 cues and 128 KiB.

Studio packages the selected files as `teasers/scene-N.jpg`, optional `scene-N.mp4` and `teasers/sequence.json`. Portable version 1 carries book ID and public frames. Version 2 also supports `intro` with the approved hashes for `voiceover.mp3`, `score.mp3` and `subtitles.vtt` beside the manifest. The bound edition manifest uses version 3 when intro tracks are present. The publication review covers captions, order and media hashes. Both single and bulk publication validate the files and commit them to PostgreSQL with the edition. An unchanged edition keeps its reading digest. A package without a sequence leaves a separately attached sequence on that same edition intact.

To update only the current listed book’s previews, run the reader maintenance command `--import-project-teasers <project-folder>`. It uses the project register and the currently published book ID without compiling or publishing a replacement edition. The reader loads the public manifest from PostgreSQL and streams the selected files with byte-range support.

### Public teasers for a published edition

Use the reader maintenance command --import-edition-teaser with an external folder containing teaser.json and scene-1.jpg through scene-8.jpg. The version 1 manifest records bookId, edition, digest and eight frames. Playback uses the image numbers in ascending order, regardless of the order of the entries in the file. Each frame has a unique image number from 1 through 8, text of up to 240 characters and the JPEG sha256. Keep private prompts and source notes separate. Every image and caption in this sequence is public and can appear outside a reading.

Version 2 accepts one to eight distinct scenes with the same fields. The importer checks the current listed edition and each declared media hash before committing. The files belong to the edition and expire with it. Attaching artwork keeps the reading digest, ownership, price and cover unchanged.

### Locked Shop previews

For a forthcoming title, use the reader maintenance command `--import-shop-previews <external-folder>`. Its `shop.json` contains a version number and a `books` array of up to 64 [preview records](src/Numa.Application/Catalog/ShopPreview.cs). Each ID names a subfolder. Version 1 accepts two captions with `cover.jpg`, `scene-1.jpg` and `scene-2.jpg`. Version 2 adds `scene-3.jpg` and replaces the captions with an ordered `teaser` array of three to eight frames. Each frame has a short `text` (up to 240 characters) and an `image` number (0 for the cover or 1 to 3 for the corresponding scene). Include every landscape at least once. Playback skips the cover and uses the first entry for each numbered scene. Version 3 keeps the cover in the shelves and requires exactly eight frames using each scene number 1 through 8 once. Supply the original photos as `scene-1.jpg` through `scene-8.jpg` without any text overlays. JPEGs are limited to 4 MiB each. Prompts and source notes stay in the external folder. PostgreSQL stores the sequence and artwork together with the listing.

The Shop’s **Also featured** shelf presents forthcoming books. Selecting a cover starts its teaser in the banner, beginning with the lowest numbered scene. Selecting the same book again restarts its teaser. The current filters and shelves remain available. Run `python tests/browser/shop_previews.py http://127.0.0.1:5088 <external-folder>` to verify the imported frames.

The browsing background rotates through shuffled public book covers independently of the banner. Each cover pans and zooms at 34% brightness for 16 to 25 seconds. Both covers keep moving through the 2.5 to 4 second crossfade. The lower-right title links to the corresponding Shop listing. Hover over the title or focus it with the keyboard to hold the current cover. Reduced motion keeps the background still and disables automatic rotation. Solo reading, active group reading and the shared screen keep their own lighting.

Imports update the supplied preview IDs atomically. Use a distinct ID for each preview. An optional `libraryId` substitutes the preview for that title in Shop while leaving the playable edition and its readings in Library. A published edition with the preview's own ID takes precedence. The optional priceCents field stores a positive list price in euro cents. **Start reading** opens the purchase dialog. Forthcoming titles can show a price, but only a published edition can accept payment or grant access.

### TV and directional navigation

For a TV on your home Wi-Fi, open [Numa-TV.cmd](scripts/Numa-TV.cmd) on the Windows PC. It starts a separate [home reader](docs/home-reader.md) and displays its private HTTPS address and one-time code. Open the address in the TV browser, enter the code and bookmark `/tv`. The PC must stay awake. The usual laptop launcher remains on loopback.

Open **Settings → TV mode** or choose **TV mode** from the book menu. The setting stays on this device. On a large screen it enlarges the type and controls and fits each reading screen to the available space. Use the directional buttons to move focus, **OK** or **Enter** to activate, and **Back** or **Escape** to close a panel or leave the reading.

While reading, press left or right to turn pages, up to reach the book menu and down to see the actions. On a shared page, the arrows move between local screens first. At a shared decision or synchronised turn, press down to focus the control and OK to confirm. **My journal** reopens earlier shared pages without rewinding the group. Turning a local screen never votes for anyone.

### A shared display and private phones

Choose **Together**, pick a book and create an invitation. Each person opens the same hosted reader on their phone with access to the book and joins in a different role. On the TV, sign into one participant’s account and choose **Together → Shared screen** alongside the reading. The lobby and the cast menu also link to this view. A loopback link works only on the same computer. Use a shared HTTPS host for separate devices.

The display follows the least advanced reader. It shows the passage the group has in common. Where the characters see different scenes, it displays the cover and scene title while each person reads and acts on their phone. Choices, chat, individual highlights and saved pages stay off the display. **Listen** reads the visible text when a matching local browser voice is available. Leave the screen to return to the signed-in library.

The [television browser check](tests/browser/television.py) uses a disposable loopback library containing Nika and Tom Sawyer. It tests navigation and separate display access, including an unjoined viewer.

[Finding and managing saved passages](docs/saved-passages.md) covers earlier bookmarks, journal navigation, whole-word search and private saved pages in shared readings.

[Recovering from interruptions](docs/reading-recovery.md) covers shared message retries, solo saves, upload progress across hosts and catalogue recovery.

[Scene sound, listening controls and Studio recordings](docs/sound-continuity.md) covers weather across turns, independent channel controls and auditioning chapter recordings.

[Offline playtest review](docs/offline-playtest-review.md) covers virtual-reader navigation, paired checkpoints, saved trace verification and Studio filters.

[Communication in the reader and Book Studio](docs/nonverbal-communication.md) covers attributed gestures, audible signals, language direction, and participation review.

[Replaying Studio comparison evidence](docs/comparison-replay.md) covers offline verification in Book Studio and the author CLI.

[Decision evidence in the reader and Book Studio](docs/decision-evidence.md) covers linked choices, saved-path comparisons, reproducible Studio comparisons and playtest history.

[Emotional continuity and comparing moments](docs/character-continuity.md) covers reunions, repairing trust, conflicting loyalties in a group and comparing two records from one person's history.

[Recruiting allies, keeping confidences and following shared dialogue](docs/character-alliances.md) covers changing loyalties, evidence of a breach, retrying a contested opportunity and finding recurring speakers.

[Teamwork, reputation and relationship history](docs/character-strategy.md) explains how promises end, how characters weigh repeated claims and assisted work, and how to revisit a person's words and decisions.

[How characters follow up on messages, questions and promises](docs/character-follow-up.md) covers delayed replies, returning to a conversation, challenging a claim and finding the next speaker in a passage.

[How characters follow up and remember](docs/character-agency.md) covers independent inquiries, relationship changes, delayed recollections and bilingual questions about earlier conversations.

[Finding and testing decisions in Book Studio](docs/studio-routes.md) covers viewpoint selection, gaps in character routes, comparisons at specific scenes and filtering the playtest history.

[Checking belongings, previewing waits and comparing journeys](docs/reader-planning.md) covers bilingual inventory questions, item locations, upcoming deadlines and direct routes on the map.

[Following people, promises and discoveries](docs/reader-continuity.md) covers deadline questions in English and French, calendar filters, earlier encounters and follow-up links in the recap.

[Giving instructions and following correspondence](docs/reader-interactions.md) covers English and French clock requests, choosing an option by position, finding someone to address and checking reply deadlines.

[Finding books, journeys and shared conversations](docs/reader-discovery.md) covers catalogue filters, journey previews, the sources behind discoveries and searching a shared reading.

[Reviewing a draft in Book Studio](docs/studio-review.md) explains how to search a manuscript, check cast relationships, review scene roles and download a playtest log.

[Choosing actions and managing story time](docs/decision-tools.md) covers timing filters, English and French wait requests, personal orders and the links between decisions and consequences.

[Listening and reading preferences](docs/reading-comfort.md) explains how to adjust the sound mix, navigate spoken sentences, change typography and find chapter visits in the journal.

[Revisiting a reading](docs/reader-history.md) covers private annotations, dialogue search, visited places and illustration history, with one offline check for all four batches.

[Asking for the right action](docs/request-clarity.md) covers French requests, inventory transfers, precise commands and numbered replies to the choices on screen.

[Trying another choice](docs/decision-review.md) explains how to browse available actions, confirm typed requests, revisit decisions and compare saved paths.

[Finding evidence and rereading passages](docs/reader-recall.md) covers the four batches for checking accounts, following correspondence, searching a reading and reopening discoveries. It includes example questions and offline verification commands.

**Current work** · [Character decisions and consequences](docs/character-decisions.md) describes the next 20 improvements, how to compare two readings in Studio and what the tests show. The [first assessment](docs/reader-assessment.md) covers the preceding four batches.

**Development plan** · [Milestones 211–240](docs/next-development-plan.md) cover character motivations, lasting consequences and independent action. The plan includes the offline `--story-baseline` check, playable examples and acceptance tests for all seven priorities.

[Character responses and consequences](docs/character-responses.md) explains how to review identities, approve a witnessed response, unlock a later opportunity and compare both readings in Book Studio.

[Independent actions and story time](docs/autonomous-world.md) covers heard requests, competing duties, discovery on return, interrupted waits and bilingual request capture.

The [story engine development plan](docs/story-engine-development-plan.md) tracks milestones and acceptance tests. Format 23 adds [uncertainty, confidentiality, competing goals and work in progress](docs/story-format.md#decisions-under-uncertainty-in-format-23) and [review of alternative histories](docs/reanalysis.md#reviewing-alternative-histories-in-format-23). Format 22 adds [reasoning across chapters, persuasion, clarification and persistent work](docs/story-format.md#reasoning-across-chapters-in-format-22) and [automatic chapter review](docs/reanalysis.md#automatic-chapter-review-in-format-22). Format 21 connects [calculations, evidence, corrections and future actions](docs/story-format.md#connected-reasoning-in-format-21) with [offline checks across systems](docs/reanalysis.md#checking-connected-decisions-in-format-21). Format 20 adds [inspections, resumable work, accountability and deductions](docs/story-format.md#practical-reasoning-in-format-20) and [consequence tests](docs/reanalysis.md#checking-consequences-in-format-20). Format 19 adds [conversational reasoning, investigations, route advice and conditional waits](docs/story-format.md#conversational-reasoning-and-conditional-waits-in-format-19). Format 18 adds [answers, dated evidence, independent investigations and cooperative work](docs/story-format.md#answers-initiatives-carriers-and-shared-work-in-format-18). Authors can [search for contradictions and replay a failing route](docs/reanalysis.md#finding-contradictions). Related work covers [semantic connections](docs/semantic-world.md), [goal planning and playtests](docs/decision-planning.md), [negotiation and community change](docs/society.md), and [narrative threads and chronology](docs/narrative-depth.md). Earlier improvements include [manuscript reanalysis](docs/reanalysis.md), [reader objectives and branch comparisons](docs/agency-evaluation.md), [evolving world rules](docs/evolving-world.md) and [incremental saves](docs/incremental-saves.md). See [edition upgrades](docs/edition-upgrades.md), [English and French actions](docs/extended-intents.md), [long reading checks](docs/long-run-evaluation.md), [storage measurements](docs/storage-benchmark.md) and [live trials and anonymous ratings](docs/reader-benchmarks.md).

Numa lets a reader direct a story and return to the consequences of their choices. The author supplies the main path, the people and places around it, and which details can change what happens later. Each reading records what its characters have learned, how they feel about each other and what they carry. The reader can follow a different character, explore a clue or spend a turn on an everyday action.

Numa uses C#, .NET 11, Blazor, MudBlazor, and PostgreSQL. The local catalogue starts empty. The development editions, including the [current Nika publication](../NumaData/Books/Book00Nika/numa.md#nika-editions), are stored in the separate `NumaData` folder and can be imported explicitly.

In the viewpoint picker, open a name or portrait to read the character’s introduction. Choose a character from the profile or the chapter chart. Authors can add a public `characterProfiles` dictionary to `catalog.json`, keyed by cast ID. Each entry has a short `role` (up to 110 characters) and a spoiler-free `description` (up to 1,200 characters). Earlier editions use their public cast descriptions.

### Story intelligence

After a complete import, open **Story intelligence** on the manuscript page. Inspect the evidence, compare how different readers played, and use **Improve analysis** to review selected weak encounters at an estimated cost. See [measurements, reader feedback and blind evaluation](docs/story-intelligence.md), [character decisions](docs/character-intelligence.md), [scheduled services and connected walks](docs/living-world.md#routines-and-travel-in-format-29) and [alternative histories](docs/alternative-histories.md).

In **Alternative histories**, open an objective to [compare both paths](docs/compare-histories.md). Inspect the cited evidence, try different decisions and check which later encounters survive. This private replay leaves the saved preview untouched. The dashboard also distinguishes [partially recovered analysis](docs/analysis-reliability.md) from unverified requests.

Long histories can now carry a choice across later sections, change what the reader notices and unlock a follow-up. The [section plan](docs/reconstruction-evidence.md) records both supported encounters and gaps. Review the [extra authoring costs and server limit](docs/alternative-histories.md#cost-and-recovery) before a complete build.

### Revising a Studio project

Use **Import for review** and open [Review relationships](docs/import-quality.md#private-relationship-review) to inspect private cast motives, trait ratings and cited chapters before building. Studio flags ambiguous names and differences between the Markdown profile and the structured register.

Select the current Studio project in the import form. Supply a revised PDF, DOCX or Markdown manuscript, a structured book project, a cast ZIP, or a world ZIP. A cast ZIP updates the profiles it contains, matched by character name. Use a structured book project to replace the full cast register. A world ZIP uses the existing world-index format, with `index.json` at the archive root and paths to the linked registers and documents. When the register includes a manuscript checksum, it must match the imported source.

A successful revision replaces the active Studio project and proposes the next edition number. Its change review lists edited, added and removed sections, cast and world changes, and sections marked for reanalysis. Studio keeps validated checkpoints for unchanged inputs and rechecks linked sections when their dependencies change. Choose **Build revised edition** to prepare and playtest the complete book.

Personal uploads and complete Book Studio builds read the full manuscript for character actions, changing relationships, world rules and consequences. The [literary review](docs/import-quality.md#literary-review) compares earlier clues with later evidence, checks proposed interactions independently and follows selected decisions through a save and reload. Open **Book Review → AI analysis** to search the evidence. **Import for review** keeps the manuscript local until you start generation.

Open **Connections to earlier passages** at the end of a passage to see how an earlier detail has changed. [Automatic literary memory](docs/semantic-world.md#automatic-literary-memory) uses only passages reached on this route. Prepared comparisons work offline. For additional comparisons with Live AI, enable **Review earlier details automatically** in **Fully dynamic** mode.

For [a book that adapts to your choices](docs/living-reading.md), choose **Fully dynamic** and a writing model. **Keep later passages consistent** maintains private edits across chapters. **AI literary director** can bring back a detail from your own history. **Character journal** adds first-person reflections to **Journal → Reflections**. Each option can be enabled separately.

In Book Studio, open an editable manuscript and select **Narrative intelligence** to [protect material, link routes and approve an epilogue](docs/living-reading.md#author-permissions-and-endings). The development inspection includes a blind comparison lab. Run [the narrative and load trials](docs/living-reading.md#verification) from the command line without creating database readings.

Open **Journal → My intentions** to keep a private objective across scenes. In the development inspection, explore the [decision timeline, working edition and character knowledge](docs/living-reading.md#observatory). The [model lab](docs/living-reading.md#blind-evaluation) compares explicitly selected local routes with short and long bilingual examples. Use `--reader-rehearsal` for the offline reader and paired-history checks.

Open **Ctrl+Shift+A → Inspect reading → Integration health** on a local developer session for the edition, author, reader and worker checks. [Operating the reading service](docs/reading-service.md) covers the optional Numa.Worker and Numa.Inference executables, recovery, monitoring, validation and the release assessment.

While signed in and reading, press **Ctrl+Shift+A** or choose **Menu → More tools → AI activity** to [monitor model requests](docs/living-reading.md#monitor-the-ai-executor), review reported usage and cancel optional work.

Use **Settings → This reading → Reading preferences** to choose a focus or enable Adaptive suggestions for this viewpoint. This works independently of Live AI. The [living reading guide](docs/living-reading.md) covers causal memory, character initiative, chapter dependencies, literary review, the private developer inspection and optional worker deployment.

Some connections also explain [why a character acted differently](docs/semantic-world.md#why-a-character-acted-differently). The reader highlights the supporting words in both passages and distinguishes a later explanation from a possible interpretation. An inferred motive includes an alternative reading.

Studio compares earlier observations with the current text, reuses unchanged passages and checks citations at their new locations. The **Cast** section shows new, reassessed, retained and unmatched characters. Open **Edit profile** to review the role and introduction or adopt a suggested revision. The picker receives only public text. Private motivations, citations and character development stay in the editorial draft. Coverage is computed from playable scenes.

**Publishing or importing a newer edition permanently removes older editions of that title and their solo and shared readings, including notes, bookmarks, journals and invitations.** PostgreSQL applies the replacement in one transaction per title, keeping shared media still in use, purchases and account access. Reimporting the identical current edition preserves its readings. An older package cannot replace a newer edition. Importing a manuscript into Studio for review leaves the shelf unchanged until publication.

Selecting a published book as an import seed supplies its public cast. Hand-authored branches and shared stories still require editorial review when preparing a new build.

## Read together

Choose **Read together** for a compatible book. Pick a character and pace. **Search and compare characters** and **Review invitation** are optional. Choose **Create invitation** and share the private link with a friend. In chapter readings such as Nika 3.4.3, the host starts once a friend joins. Each person’s lines are highlighted. Interactive stories such as Tom Sawyer 1.4.2 offer private choices that resolve together.

**At your pace** lets each person turn pages independently. **In sync** waits for everyone on page turns. At a decision, the readers with choices can change their answers until those roles are ready. Each journal holds the reader’s own passages and choices. Character dialogue is limited to who can hear it, and friends’ chat stays separate. On a group invitation, each reader claims an open role.

The host can start with open roles. The cast shows which roles are taken, and an invitation can be used to claim an open role during the reading. New readers join the current scene. Until a role is claimed, its first authored choice takes effect by default. An author can supply a different `unclaimedChoice` index in a version 2 view. Automatic choices resolve the story without appearing in the journal as reader submissions.

In the picker, choose your character first. Numa puts characters with more compatible partners first and offers the shared stories available from that role. The baseline chart uses chapter participation from the original manuscript when the edition supplies it. Older editions show solo coverage with that label. Coverage never determines which pairs are playable.

Book Studio proposes short two- and three-reader stories from cited encounters in full manuscripts. Open **Review → Read together** to read each perspective, choice and outcome, then include the stories you approve. Once published, a shared story works with generation disabled.

The invitation uses the current reader origin. On localhost, test with a separate browser profile. For invitations between devices, both readers need access to the same hosted reader over HTTPS.

To author paired routes, put version 1 story objects in `pairedStories` in `catalog.json`. The older `readTogether` object uses the same story format. In each section, supply equally many logical pages for each role and up to four choices per role. Each row of `next` represents the first role’s choice and each column represents the second’s. Values are zero-based forward section indices. Give an ending one page per role, empty choices and an empty matrix. Set `together` to false for scenes out of earshot. Supply `baselineCastChapters` as a map from character IDs to sorted, distinct chapter numbers for their participation in the baseline manuscript. Publish a new edition when changing the routes or that coverage.

Version 2 in `pairedStories` supports up to 12 roles. Give each section a view per role and an empty `next` array. Use `rules` in order of precedence with zero-based `to` section indices and optional `choices` conditions containing a `seat` and `choice`. A rule can check `requires` and `forbids` or change `add` and `remove` flags declared in the story’s `groupFacts`. The last rule is unconditional. A view with empty choices observes that decision. Sections where nobody has a choice use a Continue step, and endings omit rules. Use `conversations` to list disjoint groups of zero-based seats that can hear one another. Each seat needs a consequential choice somewhere in the story.

Studio checks version 2 stories from the opening, carrying forward only the fact states actual choices can produce. It checks that sections and non-default rules are reachable and that each role can change a scene or the outcome of a later choice. A change to a flag that never affects play is insufficient.

## Run locally

Published books, media, and saved readings load from PostgreSQL. During development, authoring workspaces and optional test data live in the sibling `NumaData` directory. Set `Numa__Data__Path` to use another external directory. The offline checks can also use `NUMA_TEST_BOOKS` and `NUMA_TEST_FIXTURES` to select their inputs.

Start a [Nika playtest](http://127.0.0.1:5094/manuscripts/nika/play) from the top of Book Studio. The development setting `Numa:Studio:PlaytestBook` selects the latest published edition of the configured title from the local catalogue. The preview uses its existing choices, artwork and disclosure rules. Its session is separate from the readings on your bookshelf. For a memory check, try the gardener’s gate lesson, switch viewpoints, then return to Max.

From the Numa folder on Windows, with .NET 11 and PostgreSQL 18 installed, use the built-in Windows PowerShell launcher.

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\Start-Local.ps1 -Background
```

Add `-RestartReader` to rebuild and restart an already running background reader after code changes. The execution policy applies only to this PowerShell process. If you have PowerShell 7, you can also use `pwsh -File .\scripts\Start-Local.ps1 -Background`.

The launcher and both Visual Studio reader profiles stop the local reader **30 seconds after the last tab disconnects**. Visual Studio's Output window shows when the last tab disconnects and the countdown starts. A refresh, a reconnect, or another open tab keeps the reader running. The dedicated PostgreSQL cluster stays available for Book Studio and future launches. If you close all tabs and return after the reader exits, start it again. The launcher can wait for you to open the first tab. Its own health checks do not start the countdown.

The background reader runs as `dotnet.exe` without a console window. Use `powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\Start-Local.ps1 -Status` to see its PID and assembly. A restricted session may only see the last recorded PID and journal activity. The launcher builds before replacing a running reader and loads a private runtime copy under `local/reader-runtime` so the build outputs remain writable. To stop only the launcher reader immediately, use `powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\Stop-Local.ps1 -ReaderOnly`.

In Visual Studio, open `Numa.slnx` and run the `Numa.Web` startup project. The solution and projects target x64. On a local Windows development launch, the reader starts the dedicated Numa database if necessary. Visual Studio may retain an earlier startup-project choice. Select `Numa.Web` in the run dropdown if it still shows another project.

With **Numa.Web** selected, **F5** opens [Numa Home](https://localhost:54179/) in a full-screen Edge window as soon as the web server listens. Numa keeps the Edge profile in `%LOCALAPPDATA%\Numa\Reader` so it remembers your sign-in separately from other browser windows. Sign in once with your existing account. If Edge is unavailable or you set `Numa__StartFullscreen` to `false`, Numa uses the default Windows browser. Use **Shift+F5** to stop debugging immediately.

During local startup the splash reports database and account checks. Once the profile picker is available, the reader waits for sign-in before loading editions, settings and saved readings. Creating an account also loads the catalogue to grant starter books. Switching tabs within the reader keeps the background in place. If the host restarts, an open tab returns to its saved URL or offers a reload button when you have unsaved input.

Both Visual Studio profiles write local diagnostics to `local/visual-studio-reader/reader.jsonl`. The `accounts-ready` event marks the end of the initial checks and `host-ready` marks the point when the catalogue and settings are loaded. The public `/_numa/startup` endpoint reports these phases through `accountsReady` and `ready` along with the current step, failure flag and host identifier.

To open the browser yourself, choose **Numa.Web (manual browser)** beside the Run button. The x64 solution build uses the SDK's platform-specific reader output so the background launcher can keep its own reader running. Use the same browser profile and hostname to resume a reading.

Open [the local bookshelf](http://127.0.0.1:5088). The launcher provisions `numa_reader_dev`, the `numa_reader_app` role and the `numa_reader` schema in its own cluster in `local/postgres`. It selects a free loopback port on first setup and records it for reuse. This workstation uses **15432**. The launcher verifies ownership before using or stopping its processes. To stop the local reader and its cluster, run `powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\Stop-Local.ps1`. The [PostgreSQL guide](docs/postgres.md) covers the optional dedicated container and server connection settings. Red Rock has a separate instance and its own data.

Your signed browser profile or account owns the readings. **Your readings** lists the separate paths through a book. Use the heart to keep a favourite.

On **Choose a character**, search by name or alias and select a route. When the edition links a character's excerpt to the original narration, the reader starts at the paragraph that first mentions them in their opening playable section. The character keeps their own actions and knowledge. Pages turn without making a decision. A chapter link may jump to the next chapter where the selected character appears. Choose **Read the novel** for uninterrupted chapter order. Separately written character scenes retain their own introductions.

The character list uses the available page width. Story text and portraits scale with the window, and **Reading text size** adjusts the type from that starting size.

In a book, **Menu** opens your character, saved pages, reading tools and device controls. **More tools** includes the gallery, notes and available AI options. Select **Aa** to adjust the reading appearance.

### Jump to a chapter for debugging

In the [local development reader](http://127.0.0.1:5088/bookshelf), open a solo reading or its character selection screen. Press **Ctrl+Shift+J** to open **Jump to chapter**. This shortcut is the only way to open the tool. It requires local developer access over a loopback connection to a Development host. If your browser reserves the shortcut for its own developer tools, use a browser that passes it to the page.

Select a chapter and viewpoint, then choose **Start debug reading**. For example, try chapter 78 as Max in *Nika*. Numa uses the edition of the open reading and starts from an authored opening. It follows normal chapter links where possible and chooses eligible actions when a decision is required. This gives you one reproducible route. Open **Journal → Timeline** to inspect the choices. To preserve your own earlier decisions, use **Chapter checkpoints** on the original reading instead.

Replay uses authored prose without calling an AI provider. The search is limited to 512 turns and 1,024 attempts. If it cannot reach the requested scene, no reading is created. A successful playtest appears under **Your readings** as **Debug reading** and stays out of normal **Resume** suggestions. **Return to original** keeps the playtest. To remove it, press **Ctrl+Shift+J** and choose **Discard debug reading → Discard and return**, or delete it on the bookshelf.

### Inspect character profiles

Solo readings use the current profile by default. It can affect the wording of new prose, how a listener responds and which available actions appear first. Completed decisions and witnessed exchanges can change later responses in that reading. The author baseline and other readings stay independent.

In the local development reader, open **Menu → More tools → Character profile** or press **Ctrl+Shift+P** in a solo reading. Use the menu if the browser reserves the shortcut. The full profile includes spoilers and private editorial estimates. It requires the same local developer access as the chapter jumper.

Choose **Reasoning** to review the scores that influenced a delivered reply, see which events are still affecting this reading, or expand a suggestion to inspect its current weighting. Saved reactions retain their original factors when you edit a score later.

Choose **Personal** to inspect the character's own characteristics. Choose **Relationships** and a person under **Toward** to inspect a directed attitude. Select a trait to compare the baseline with this reading. **Zoom into chapter** shows changes by story minute. **Evidence and edits** links values to their sources. Validated local model estimates are automatically saved to the shared baseline and marked with **≈**.

You can set any value from 0 to 100, including a previously unrated trait. **This reading** is private. Choose **Author baseline** and **Save author point** to set a shared value for the edition. Mark **Sudden change** for a change that starts at that exact minute. Later gradual points can describe recovery. See [Character profiles and time](docs/character-profiles.md) for examples, storage and the limits of automatic interpretation.

### Ambient lighting

Numa uses one standard light appearance. In a book, **Story atmosphere** follows the current passage, the story clock, interior light and weather. Steel-blue dawn gives way to soft morning light and a neutral midday page. Evening warmth fades through dark blue and navy to black after midnight.

Open **Aa → Ambient lighting** to adjust the intensity or choose an instant, six-second or ten-second transition. **Story time** follows only the hour. **Fixed** keeps the standard light page. Text and controls adapt to the background while illustrations retain their original colours. These [reading preferences](docs/reading-comfort.md#ambient-lighting) stay in your browser. Lighting uses no AI credits.

### Choose how Numa writes this reading

Sign in, open a book and choose a viewpoint. Open **Settings → This reading → Live AI options**, or use the existing **AI** shortcut. Choose a mode under **This reading**.

| Mode | What happens when you act |
| --- | --- |
| **Authored** | Numa uses the edition and local rules. You can still review and send a single paid prompt. |
| **Hybrid** | Original requests can trigger live interpretation, dialogue and side scenes. Matching a prepared choice keeps its wording. |
| **Fully dynamic** | Includes Hybrid and requests new prose for eligible actions, whether you click or type them. In Free mode it can propose and independently check an unfamiliar item method’s local consequence within the existing spending limits. The story engine validates the result. The manuscript, fixed dialogue and protected consequences keep their wording. |

**Discover extra actions automatically** is an optional setting under **AI → Fully dynamic**. It starts off. With **Free** narrative freedom, the first move into a new scene in the same viewpoint can request one extra action or a more specific conversation starter and a separate review. Both may use credits within your limits, even when the suggestion is declined. Choosing a suggested question can also use credits to write and check a reply. Numa checks access, equipment and the people present again before acting. Opening a book, looking at a menu and returning to a visited scene do not request discovery.

Choose a **Writing model** in Hybrid or Fully dynamic. **Default** keeps the server’s existing routing. Choosing **Local** in Fully dynamic reveals **Prepare choices while I read**. This lets Numa draft and check the currently offered actions on the device. It saves only the choice you confirm. Typed requests still take priority. See [local setup and background work](docs/local-models.md#prepare-choices-while-reading).

For a **Hosted** model, set the per-turn and whole-reading limits and press **Enable Hybrid** or **Enable Fully dynamic** to allow automatic spending. Numa never prepares unchosen alternatives with a hosted model. **Review earlier details in the background** is a separate opt-in for connections between an actual arrival and the character’s earlier experiences. It shares the saved turn’s budget. Changing the model clears this permission. Open the active mode button to check spending, change limits or **Switch to Authored**. Choices survive reopening. New readings and forks start in Authored.

With **Fully dynamic** and a specific writing model, two other settings are available. **Keep later passages consistent** checks the passage reached on this route against earlier decisions. It can correct a contradiction or add a missing consequence before the new passage appears. **Update character profiles while I read** reviews evidence from a delivered exchange or an observed action after the turn is saved. Both settings start off and share the turn and reading limits for hosted models. See [how later passages use earlier decisions](docs/local-models.md#keep-later-passages-consistent).

Under **Explore → Wait and plan → Narrative freedom**, **Faithful** blocks automatic writing. **Guided** allows side scenes and **Free** also allows independent branches. See [how writing is reviewed](docs/writing-quality.md).

Open **Aa** to choose Classic, Interactive, Cinematic, Immersive, Investigation or Accessibility. Adjust typeface, size, spacing, margins, layout and transitions, then save up to 20 named combinations in this browser. **Two pages** returns to a single page when the window is too narrow. **Cinematic** changes the layout. Start playback separately. The navigation can fade as you read. Moving the pointer, tapping or pressing a key brings it back.

Drag the divider beside an illustration or use its arrow keys to resize the column. Double-click to reset. Select the picture to enlarge it, then use the wheel to zoom and drag to pan. **Illustration gallery** shows published scenes and character appearances already displayed in this browser for this reading. Gallery history starts with the first viewing after this feature is installed.

In a solo reading, switch between the following views without taking a turn.

- **Read** shows the chapter and your page within the passage. Use **Previous**, **Next** or the left and right arrow keys to turn pages. **Focus** gives the story more room and keeps playback accessible. Use **Show choices** to act or Esc to restore the full view. Text messages, emails and letters appear in indented italics in the passage and journal.
- The portrait and name below the chapter picture show who you are following. Select them to see that character’s progress, knowledge, possessions, relationships and plans. The progress bar counts chapters visited from that viewpoint. An edition can use different portraits as the story progresses. Initials stand in where no portrait is available. The complete manuscript has no single viewpoint.
- Select the time or location below the portrait to open the calendar or map. The weather symbols show current conditions and, after a slash, the following story day. Screen readers announce both conditions. Only weather established by the book or a player change is shown. A dash in the first position means only tomorrow is known. **What changed** appears beside the portrait when a decision changes something the character can observe. **Previously…** reviews recent decisions and unfinished plans. Use **Aa** to hide the clock or change indicator.
- The clock and lighting follow the book's starting time, clock readings and elapsed time in the prose. Between cues the reader estimates the pace from dialogue and breaks in the narration. In undated scenes it shows elapsed time until the prose establishes the hour. Turning back restores the earlier time and light. Page turns leave saved story minutes, choices and deadlines unchanged.
- Swipe or tap the edge of the text to turn pages. Select a linked person, object or location to see relevant details and available actions. Opening the panel costs no turn. A decision requires a separate selection.
- At the end of a passage, choose **Next chapter** to enter the following chapter or **Next** to continue within the chapter. If an action leads into another chapter, read its outcome before turning the page. If your viewpoint skips chapters, the button names the destination. **Reread** returns to the start of a passage with no direct route forward. When a decision is required, choose an action below the text.
- The right arrow also follows an ordinary continuation. Use the button to skip chapters, continue without saving a memory, rejoin the complete book or finish a reading. Continuing in **Fully dynamic** mode also requires a click because it can spend credits.
- Use the **Character** selector in **Menu** to change to a character available in this section. The buttons beside it let you continue or rejoin the complete book when those routes are available.
- **Remember this page** saves the visible text or selection to your private bookmarks. **Recall saved passages** opens them without making a decision. In Read Together, the pin saves the current page for you, and the character dropdown lists only unclaimed roles on your shared route. Withdraw a ready signal before switching.
- Choose **What can I do?** to see available choices and **Write your own action**. Select a portrait to address someone, then choose a language or signal where available. Your draft stays separate for each person and communication method. During a conversation, use **Do something else** to take an action. **Stay silent** takes a story turn. **End conversation** closes the exchange without taking one.
- Press **1–4** to select a visible numbered choice outside a text field. Minutes beside a choice estimate story time where known. **Aa** lets you hide durations or turn off confirmation for marked branches and endings. Reloading the tab recovers unsent text for the same turn when browser storage is available. Spending consent never carries over.
- **Explore** opens a directory of known people, correspondence, belongings, the calendar, discoveries and a schematic of visited places. Choose **Wait and plan** in a playable character scene to wait, manage intentions or change narrative freedom. The map shows recorded journeys from this viewpoint. Its positions and door symbols do not establish the physical dimensions of rooms. Correspondence is grouped into sets of twelve visits. The reader labels memories from other viewpoints separately.
- **Journal** lists the newest decisions first. Expand an entry to reread it, or use **Bookmarks** to find a saved passage. **Start a new path** creates a separate reading at that point and keeps the original. **Paths** shows up to 160 saved readings of this edition. Choose one to compare the two paths at the split, then step through their consequences.
- Use **Menu → More tools → Reconsider last decision** to open a separate reading one turn earlier. **Chapter checkpoints** in the journal take you to chapter arrivals. Name a reading under **Paths** to recognise it on the bookshelf.
- Select words in the passage to highlight them or attach a note. **Personal notes** also supports paragraph bookmarks, theories, notes about people, places and objects, and a search of previously read prose. Notes are private to that reading and stay separate from the character’s knowledge.

Choices reflect the character’s knowledge, possessions, previous visits and situation. Photographing the letter, for example, makes new actions possible at the shelves. The custom prompt uses the same eligibility rules as the suggestions.

The full-screen Visual Studio window stays full screen through profile selection, sign-in and reading. Press **F11** to leave browser full screen. When you open a browser yourself, Numa also requests full screen. If the browser requires a click, use the full-screen button on the splash, profile picker or login page, or open **Settings** in the reader. Press **Esc** to leave full screen requested by the page.

See [offline English and French requests](docs/offline-phrasing.md) and [inspecting visible details](docs/offline-observations.md). After a discovery or change in conditions, **Follow-up actions** beside the choices reveals [available responses](docs/consequence-actions.md) that did not fit in the saved menu.

Readers can leave a carried object on a visible surface, come back for it or find it from another viewpoint. For example, try “put the book on the hall table” and later “look at the hall table.” An edition can give two people distinct possessions, a negotiated exchange or a reason to decline a request. Each reading keeps its own item locations, loans and memories.

### Characters and communication

Open **Cast** in Book Studio and expand a profile. **Character details** lists source-backed descriptions in story order. This can include a species, ethnicity, age, self-description or a category unique to the book. Follow **View source** to check the wording. **Communication** shows evidence for spoken languages, comprehension, language barriers and signals. A character's identity does not determine those abilities.

Select **Speak to** and use **How to communicate** to choose a language both participants understand. If there is no shared language, only **Signal to** is available. You can describe a gesture or sound separately. Language selection represents the language used in the story. Numa keeps your words without automatically translating them.

With **Free** narrative freedom, Numa can also [suggest a conversation](docs/society.md#discovered-conversations) or a known signal without using credits. When the main menu is full, check **Follow-up actions** or the relevant person. You can sometimes listen to two other characters discuss something all three of you know. What you hear depends on their relationship, current concerns and willingness to speak.

An incompatible spoken request creates no turn, reaction or memory. A character who understands a question can answer with a signal if they cannot give an intelligible spoken reply. A witness can hear an exchange without learning the words. Learning the language later does not change those memories.

The editorial record can include details beyond a particular reading. Only descriptions actually disclosed in a playable character's narration enter that viewpoint's memories. Existing editions keep their original dialogue assumptions until reprocessed with communication evidence.

### Acting from a different viewpoint

Use **Follow character** where the book offers a change of viewpoint. A role can belong to any agent in the manuscript. Studio uses source evidence for what each character can do at that moment, including their senses, reach, skills, equipment and limitations. A story may establish abilities that would be unusual elsewhere.

Studio can offer a viewpoint from one cited encounter. An action, a firsthand observation or direct participation in an exchange can establish an entry point. The opening and section pickers use the resulting routes. Chapter coverage describes how much is available to play.

Enter an action in the first person or use the corresponding choice. An object can be usable where it lies even if this character cannot carry it. Consuming it removes it from the shared scene for the rest of that reading. Replaying a saved choice keeps the original outcome.

Prepared actions and object uses work offline. For a new request in a scene with capability evidence, the reasoning model checks the whole intention against the current actor, actual objects and circumstances. A request can match an eligible action or lead to a reviewed, temporary interaction. Unsupported actions leave the reading unchanged. A lasting change needs an engine action.

Studio can trace any development supported by the manuscript, such as a tool becoming common or a changing custom. A story may have zero, one or several threads. In Studio, expand **Story threads** to see the source stages. Where there is a playable connection between stages, an observation at an earlier stage can unlock a later response for that viewpoint.

During import, Studio looks for circumstances that can affect later decisions and uses the manuscript’s own names, units and stages. Open a scene under **Editorial review** to see its **Tracked situations**, source quotations and linked decisions. **Current situation** in the reader’s Inventory and Studio preview shows what the active viewpoint has learned. A change in one reading can alter the available choices and the wording of a later passage. The [story format](docs/story-format.md) describes the evidence, timing and visibility rules.

Identified dialogue shows the speaker’s portrait and name beside the spoken line. A known speaker with no portrait uses an initial. Uncertain voices stay in the narrative. Studio checks speaker assignments against the local cast and source text during import. The reading journal uses the same scene-specific portraits as the reading itself.

On the complete-text route, options appear below the text at a marked passage. **Keep reading** continues with the original wording. Studio can prepare these stops at a paragraph boundary or a phrase before a decision. An optional physical change in a character scene can affect later openings and actions. The world change belongs to that reading, and a later observer can discover it without knowing who caused it. Authors can inspect each prepared pair and its source passages under **World changes**.

### Read aloud

Numa defaults to sound effects. In **Reading appearance** or **Listening options**, use **Background audio** to add music or switch to music only. The setting is remembered on this device and also applies in Cinematic mode.

**Voice control** is optional on localhost with the English recognizer installed. Select **Device**, enable the microphone in **Listening options**, then say “Choose two” or “Action check the door” at a decision. Listen to the read-back and say “Confirm” or “Cancel”. The [voice control guide](docs/cinematic-reading.md#voice-control) covers privacy, playback commands and branch warnings.

For continuous local listening, choose **Device** and enable **Prepare locally** in **Listening options**. This prepares the next clip within the authorized passage and allows short interruptions between characters. **Previous sentence** replays a line. **Read choices aloud** announces available choices using a local voice and waits for your decision. **Background playback** lets supported devices keep playing when the tab is hidden. Operating systems can still suspend a locked device.

In the reader or Studio preview, use the headphones in the top bar for **Read aloud**, the clapperboard for **Cinematic** and the sliders for **Listening options**. On a narrow screen, **Menu** opens the remaining site controls. **Pause**, **Resume** and **Stop** control the performance. The reader follows the visible pages up to the next decision and leaves the choice to you. Reading aloud works independently of the background sound control.

**Device** starts with a calm, gender-neutral blend for narration. Dialogue uses a consistent voice for each identified speaker. Studio looks for evidence of vocal range, age, speaking style and regional pronunciation during import. Review **Suggested reading voice** on a cast profile and follow **View source** to its evidence. Earlier editions use their public character descriptions and stable voice assignments. Unattributed words and speech tags use the narrator.

To install local neural voices on another workstation, run `pwsh -File scripts/Install-ReadingVoices.ps1` once from Numa. It checks the [Kokoro model and voices](https://huggingface.co/onnx-community/Kokoro-82M-v1.0-ONNX) against pinned hashes and saves them in `../NumaData/local/reading-voices`. Local synthesis needs no API key. English has US and British voices. The pack also supports French, Spanish, Italian, Brazilian Portuguese, Hindi and Japanese. A missing regional voice falls back to an installed voice or the base language. The browser uses only local speech services for Device playback.

When enabled, **OpenRouter** appears in the voice source menu. Choosing it sends the spoken text in short chunks with performance directions and uses API credits. Cloud speech waits for actual playback. **Prepare locally** allows one local voice chunk ahead. The choice lasts for the browser tab session. The server keeps the key and selects voices from the current model’s catalogue. If that model is unavailable the player tries local voices. Both server speech routes are limited to local connections.

For the current Nika publication, choose **Device** and **Cinematic**. Stereo is the default. **Listening options → Headphone spatial audio** enables binaural positioning. Music and room sounds recede under dialogue, including quieter voices.

The [offline speech guide](docs/prepared-speech.md) covers cast auditions, preparing a scene once, reviewing recordings and replacing an individual take. The [cinematic guide](docs/cinematic-reading.md) explains cue timing, acoustic transitions and the instrumental score.

### Change the environment

In the reader or Studio preview, select **Change environment** under **Prompt** and describe a change to the surroundings. Try “Thunder starts rolling and it begins to rain.” The change takes its own turn without moving the character, adding possessions or advancing the clock. It works even when the current viewpoint cannot speak.

The condition stays with that reading when you change scenes or viewpoints. Later passages can reflect its effect on visibility, surfaces and sound. A storm outside sounds more distant after you go indoors. Use **Reset environment** to return to the book’s baseline. A journal fork recovers the condition at the selected turn. The original book and complete source text remain intact.

Common weather, darkness and quiet directions work offline in English and French. An unfamiliar direction can use the configured prose and reasoning models to propose and check a bounded environmental change. Mixed requests that also change a character or an object are rejected. Offline prose changes are limited to specific physical descriptions and short contextual details.

### Sound while reading

Sound is enabled at 25% on a new browser. If the browser requires a click, tap or key press before playing audio, sound starts with that interaction. Select the speaker in the lower-right corner of a reading or Studio preview to toggle sound. Hover, focus or tap it to reach the volume slider and recording credits. The browser remembers the setting. The player pauses in the journal and inventory, when the tab is hidden, and when leaving the reading.

A scene can specify a baseline `ambience`, including `silence`. Book Studio and personal manuscript uploads analyze the playable text, review sound coverage by chapter and revisit uncertain excerpts. The importer saves evidence at the sound’s location in the text. When the scene calls for a sound beyond the bundled collection, the analysis can save a physical description and a generic recording search. An offline pass recognizes sounds on the page and in resolved actions.

Cinematic follows the spoken words. Native speech supplies word boundaries when available. For neural clips, the player estimates each onset from the audio, word lengths and punctuation. It can look up a licensed recording using a prepared cue’s generic search. Use `dotnet run --project src/Numa.Author -- review-sound <editionDirectory> <newEdition>` to review an existing title. It prepares a separate candidate, a chapter report under `authoring/sound-review.json` and an evidence register under `authoring/sound-cues.json`.

The mixer allows 24 layers per plan, 32 scheduled performance parts and 20 simultaneous sources, including fading recordings. A footstep scheduled for later reserves space only for its actual playback interval. Compatible backgrounds continue across turns. A storm can bring intermittent thunder while a door closing plays once. The mixer lowers backgrounds during prominent effects. The bundled audio works without an external audio account. See [recording sources and licenses](src/Numa.Application/SoundAssets/credits.html) and [staging simultaneous walkers](docs/sound-continuity.md#staging-simultaneous-walkers).

In Book Studio, expand **Sound files** when importing a PDF, or use **Sound files** on a manuscript project to add, replace or remove recordings. Use the cue as the filename, such as `rain.mp3` or `footsteps.wav`. Prefix the cue with a chapter number, such as `chapter-39-footsteps.mp3`, to override it only in that chapter. A file plays when the reader selects its cue. Upload up to 64 MP3 or WAV recordings, with a limit of 24 MiB per recording and 64 MiB total. Sound files travel with the playable edition. Updating the sound of a published Studio build prepares the next edition for review.

For a directory-authored book such as Nika, put the recordings in their own folder and create a sibling edition for review. The command keeps the source edition intact.

```powershell
dotnet run --project src/Numa.Author -- attach-sounds <edition-folder> <new-version> "C:\path\to\recordings"
```

From format 13 onward, `book.json` lists the recording filenames in `soundFiles`, and the recordings live in `assets`. Format 14 also stores passage-anchored descriptions and recording searches. The catalogue includes the referenced audio bytes in the edition digest.

### Generated sound effects

See [Local sound packs](docs/foley-packs.md) for UCS search, conversion history, rights and repeat imports.

Open [Foley](http://127.0.0.1:5094/Sounds) in Book Studio, or choose **Open sound library** from a manuscript's **Sound files** section. **Find layers** searches existing approved audio for a short scene description such as “hesitant heels on marble, soft rain on glass and distant thunder”. **Play together** previews up to four layers without changing a book or generating audio. Search individual prompts and editable keywords under **Saved recordings**. Use **Rank by meaning** for optional local semantic ranking.

Publishing a new edition with the same book ID automatically transfers [Foley placements](docs/sound-continuity.md#carrying-sound-forward) within the same Numa database. Numa keeps the recordings, timing and spatial movement. The [placement review](http://127.0.0.1:5094/FoleyReview) holds ambiguous or missing cues with their original recordings.

To create a new take, describe one sound, choose a duration and optionally choose a seamless loop. **Generate clip** requests one ElevenLabs v3 recording. Listen to the candidate before approving it. Submitting the same description, duration and loop setting again reuses the saved take. Change the description for another take.

**Approve** makes the take available for matching sound descriptions in other scenes and books. Numa ignores case, spacing and its own isolation instruction, and requires the same duration and loop setting. Existing saved performances and supplied recordings retain priority. Older clips without timing metadata can still be assigned manually. **Assign to book** attaches an approved clip to a cue for the whole manuscript or one chapter. Replacing an existing recording requires an explicit selection. Review and publish the resulting build separately.

**Refresh balance** reads the provider's included credits remaining. **Monthly limit** is a separate Numa control shared by Studio and the reader on the same database. Numa reserves an estimated 40 credits per requested second before each ElevenLabs attempt, including failures and retries. The counter resets on the first day of each UTC month. The provider's billing cycle, discounts and other usage can differ. The default is uncapped. Set zero to pause new requests, or leave the field blank to remove the cap. Listening to saved clips costs no generation credits.

The primary `SoundEffects` setting defaults to ElevenLabs Sound Effects v3. Chapter and edition recordings take precedence. Setting a model alone never enables generation.

The development reader and Book Studio share the same .NET User Secrets store. In Visual Studio, open **Manage User Secrets** for Numa.Web. Set `Numa:Ai:Tasks:SoundEffects:ApiKey` to the restricted ElevenLabs key and `Numa:Ai:Tasks:SoundEffects:Enabled` to `true`. Keep the OpenRouter key in `Numa:Ai:ApiKey`. Set a credit limit in ElevenLabs and allow **Sound Effects**. The subscription check also requires **User** access.

On Windows, `scripts\Connect-ElevenLabs.cmd` checks the saved key against the subscription endpoint without generating audio, then offers to restart the local reader. For an offline settings check, run `pwsh -File scripts/Test-ElevenLabs.ps1 -Offline`. Neither check changes credentials. Set `Numa__Ai__Tasks__SoundEffects__Enabled=false` to prevent paid effects, including during browser tests.

- ElevenLabs uses `ELEVENLABS_API_KEY` or `Numa:Ai:Tasks:SoundEffects:ApiKey`.
- In unmetered Studio, [Seed Audio 1.5](https://openrouter.ai/bytedance-seed/seed-audio-1-5/) uses the existing OpenRouter key. When configured as the alternate, it can supply the clip directly if ElevenLabs has no key. An explicit OpenRouter disablement is respected. The metered web reader does not automatically use OpenRouter for background audio.
- The effects service receives a short sound description and timing. For example, it can distinguish rain against glass from rain on a metal roof. A live clip can incur provider charges. See [audio routing and replay](docs/adaptive-routing.md#audio).

The sound director derives each layer from audible evidence in the visible passage or resolved action. Its playback profiles work across cues. A sustained bed can have a steady loop with a separate texture fading in and out. Intermittent sounds can vary in timing, pitch and level. A sharp brief event keeps its attack. A completed event plays once, while an ongoing scene can bring back small movements at irregular intervals. When enabled, the action-selection model can describe an audible sound beyond the bundled vocabulary and supply its physical detail to the sound-effects model.

An audible outdoor layer can keep playing as the reader moves under cover or into a room. A stated exterior door or window opening changes how much of that sound comes through. Room tone can fade in beneath the continuing outdoor sound. Roof rain and equipment heard through a panel get separate treatments when the passage establishes them. In Cinematic mode, the change follows the narrated words. A later reading screen carries forward the audible sources and barriers already established.

```powershell
pwsh -File scripts/Set-ModelTask.ps1 -Task SoundEffects -Model eleven_text_to_sound_v3
```

PostgreSQL stores the editable prompt in `numa_reader.generated_sound_prompts` and the rendered MP3, exact rendering prompt and model in `numa_reader.generated_sounds`. Edit the prompt in the first table. PostgreSQL advances the prompt revision, and the next eligible playback request renders it once and reuses the new MP3 thereafter. Earlier prompt revisions and clips remain available under their original recording IDs. If a render is unavailable, the reader uses its bundled clip.

```sql
SELECT encode(context_hash, 'hex') AS context, revision, prompt
FROM numa_reader.generated_sound_prompts;

UPDATE numa_reader.generated_sound_prompts
SET prompt = 'Four distinct stiletto heel taps on polished marble with a short indoor echo. Isolated Foley.'
WHERE context_hash = decode('<context from the query above>', 'hex');
```

When a passage establishes an unusual audible detail, the model can request a short physical sound such as “clock ticking.” Numa checks its quoted evidence locally. Authored cues can also supply a description without a search phrase. The reader derives generic search terms from approved vocabulary and looks for CC0 recordings on Freesound via Openverse and on Wikimedia Commons directly. Only the sound descriptors go to these services. The reader validates short MP3 previews, caches them locally and shows the creator, source and license in recording credits.

#### Recording selection and diagnostics

The reader gives an edition's own recordings priority. Local recordings cover common events such as knocks, typing, dishes, running water and traffic. Shoe recordings have separate mixes for hard stone, wooden floors and carpet. Contact counts and pace come from the audible words on the current page. Run `python scripts/recorded-sounds.py` with FFmpeg to rebuild the surface mixes and short rinse excerpts. Source credits and excerpt times are in the sound library.

If the first lookup fails, the reader tries the other source and related terms such as “switch click” for “switch clicking.” Each cue has a 12-second budget, up to five distinct phrases, six searches and four preview downloads. The first successful search supplies up to two recordings. Numa checks up to eight results per search against the original cue, media type, license, source and duration. A rate-limited service goes on cooldown independently. When semantic recall is configured, the local embedding model and PostgreSQL vector cache rank eligible public metadata. The reader can fall back to title, duration and stable ID ordering. Failed previews retain the local sound. If generation is configured, it remains available for unresolved cues. Missing effects with no suitable fallback stay silent.

Set `Numa__Sound__Discovery=false` to disable remote recording searches. To disable one source, set `Numa__Sound__Freesound=false` or `Numa__Sound__Wikimedia=false`. These settings are independent of AI and sound generation. The reader uses HTTPS on these exact hosts and does not follow redirects.

| Source | Search | MP3 preview | Credit link |
| --- | --- | --- | --- |
| Freesound via Openverse | `api.openverse.org` | `cdn.freesound.org` | `freesound.org` |
| Wikimedia Commons | `commons.wikimedia.org` | `upload.wikimedia.org` | `commons.wikimedia.org` |

After a Release build, run `dotnet tests/Numa.Checks/bin/Release/net11.0/Numa.Checks.dll --sound-sources` in the project directory for a live search and MP3 check. Append `--commons` to test Wikimedia Commons alone. This opt-in diagnostic uses public terms, has no paid provider calls and reports the HTTP status for each host. Run `--sound-ranking` separately with semantic recall enabled, the configured embedding model registered with the [local router](docs/model-manager.md) and a local development database with pgvector. This second check uses fixed sample metadata and a local audio file.

#### Continuous atmosphere

The reader and Studio use 20 settings and two neutral backgrounds. Each has two local mixes lasting 68 and 79 seconds. The garden selects daylight birds or evening insects according to story time. Generic rooms and ventilation use longer neutral mixes until the visible setting establishes a specific place. An edition's recording takes priority. Existing weather, timed contacts and deliberate quiet retain their own controls.

| Batch | Local mixes |
| --- | --- |
| 1 | Mansion, bedroom, library, reflective hallway, kitchen |
| 2 | Rain on glass, rain on a roof, storm gusts with rain, shoreline, garden |
| 3 | Hotel lobby, restaurant, examination room, clinical corridor, boutique |
| 4 | Moving car, residential street, elevator, city at night, enclosed technical space |

These are original arrangements of the credited CC0 recordings and Numa's synthesized sounds. Rebuild a group with `python scripts/atmospheres.py 1` or run without a number to rebuild all four. This requires NumPy and FFmpeg.

The browser starts long mixes at varied positions. It blends the tail of each recording into its beginning for gapless native playback. When a different take is ready, matched sine and cosine fades transfer the sound over up to 3.2 seconds. A slow or failed download leaves the existing loop running. Room changes in narrated passages use the spoken word position. Existing layers, including outdoor weather, keep playing across compatible page turns.

With discovery enabled the reader can also search for one long background per page using a fixed description. Only eligible CC0 MP3s of 60 to 180 seconds and at most 5,000,000 bytes qualify. The reader verifies both metadata and MPEG frame duration. Its local semantic ranker can compare eligible candidates. A single replaceable entry per setting holds the recording and credits in the external Numa data directory under `local/atmospheres`. Entries older than 30 days are ignored. Set `Numa__Sound__AtmosphereDiscovery=false` to keep long mixes local while allowing short sound lookups, or `Numa__Sound__PersistAtmospheres=false` to disable the disk cache.

Run `python tests/browser/atmosphere_loops.py` for decoded loop joins and `python tests/browser/reading_sound.py` for transitions, late audio, level continuity and controls. The .NET `--sound-continuity` check covers all four groups, audio eligibility, restart reuse and the selected Nika edition.

### Local inference

The reader, Book Studio and workers share one supervised llama.cpp router. The [Numa Model Manager](docs/model-manager.md) launches the verified Windows x64 bundle in `dependencies/llama.cpp`. Restore it with Git LFS before publishing. The router supports separate foreground, background classification and embedding workers. Each model lives in a separate folder under `../NumaData/local/Models`. Keep all parts of a split model together, including both Qwen 4 shards. Authored reading works without an inference server.

From the Numa directory, list the registered aliases, start the router and check its status.

```powershell
pwsh -File scripts/Numa-Models.ps1 List
pwsh -File scripts/Numa-Models.ps1 Start
pwsh -File scripts/Numa-Models.ps1 Status
```

The authenticated router listens on `127.0.0.1:18180`. It loads models on demand. The Development reader and Studio playtest can use `qwen35-9b` to suggest an eligible action when the parser cannot resolve a short request. This works with Live AI off. The reader confirms the suggestion before saving a turn. If local inference is unavailable, the normal reader fallback applies. Set `Numa:Ai:LocalInterpretation:Enabled` to override the Development default.

See [local models in the reader and Book Studio](docs/local-models.md) for the writing, review and embedding assignments, verification commands, opt-in ML.NET scorer and Book Studio’s source-linked speaker review.

The [background prediction service](docs/living-reading.md#background-predictions) estimates inference time, orders local draft preparation and ranks eligible memory evidence. The [ML.NET training guide](docs/prediction-training.md) covers automatic learning, model evaluation, PostgreSQL persistence and rollback.

### OpenRouter

Opening a book and selecting a viewpoint use local rules. PostgreSQL saves the menu and passage for each turn. Reopening a reading restores both without a generation request. [How choices are prepared and saved](docs/menu-generation.md)

To enable OpenRouter, set `Numa__Ai__Enabled=true` and supply `OPENROUTER_API_KEY` through your local secret manager or process environment before launching. The credit-based reader requires approval for a single prompt or an automatic mode for the current reading.

For local development, the reader, Book Studio and the art tool share the .NET user-secrets store outside the project. Store the API key as `Numa:Ai:ApiKey` and enable the reader with `Numa:Ai:Enabled`. A blank key keeps generation disabled. The reader and Book Studio load their model settings from `numa_reader.model_task_settings` at startup and refresh the snapshot on demand after 30 seconds. The image tool reads the same table when it starts.

The initial task settings are GPT-6.2 Sol with low effort for action selection, GPT-6.2 Astra with medium effort for custom-action reasoning, Claude Opus 4.6 with low effort for prose, GPT Image 2.6 Sunburst at high quality for images, Claude Opus 5.5 with high effort for literary voice analysis, and Gemini 2.5 Flash TTS for read-aloud audio. On upgrade, the app adds the speech row and preserves existing database choices.

`TextToSpeech` uses OpenRouter’s [speech API](https://openrouter.ai/docs/guides/overview/multimodal/tts). Set `Numa__Ai__Tasks__TextToSpeech__Enabled=true` or `false` to control it independently. Otherwise it follows `Numa__Ai__Enabled`. It uses the same server-side key and accepts speech models with named voices and WAV or MP3 audio. Voice choices, accents and support for delivery instructions vary by model.

Update the dedicated local database with the following command. It checks the current OpenRouter catalogue before updating the selected task. Text tasks accept `-ReasoningEffort` and the image task accepts `-ImageQuality`. Use `default` to clear the respective setting.

```powershell
pwsh -File scripts/Set-ModelTask.ps1 -Task Prose -Model anthropic/claude-opus-4.6 -ReasoningEffort low
pwsh -File scripts/Set-ModelTask.ps1 -Task VoiceAnalysis -Model anthropic/claude-opus-5.5 -ReasoningEffort high
pwsh -File scripts/Set-ModelTask.ps1 -Task TextToSpeech -Model google/gemini-2.5-flash-tts
```

### Alternate models for adult fiction

Use `pwsh -File scripts/Set-ModelTask.ps1 -List` to see primary and alternate settings together. Numa stores `adult_model`, `adult_reasoning_effort` and `adult_image_quality` alongside the primary fields in PostgreSQL. The settings cover interactive text, illustrations, read-aloud voices and sound effects. Fresh installations leave the alternate fields empty.

| Task | Alternate selected for the local reader | Reasoning effort or image quality |
| --- | --- | --- |
| Prose | [Cydonia 24B v4.1](https://openrouter.ai/thedrummer/cydonia-24b-v4.1) | Provider default |
| Reasoning | [Hermes 4 405B](https://openrouter.ai/nousresearch/hermes-4-405b) | Medium |
| Action selection | Hermes 4 405B | Low |
| Reader image | [Seedream 5.5](https://openrouter.ai/bytedance-seed/seedream-5-5) | Provider default |
| Text to speech | [Kokoro 82M](https://openrouter.ai/hexgrad/kokoro-82m?output_modalities=speech) | N/A |
| Sound effects | [Seed Audio 1.5](https://openrouter.ai/bytedance-seed/seed-audio-1-5/) | N/A |

```powershell
pwsh -File scripts/Set-ModelTask.ps1 -Task Prose -Adult -Model thedrummer/cydonia-24b-v4.1 -ReasoningEffort default
pwsh -File scripts/Set-ModelTask.ps1 -Task Reasoning -Adult -Model nousresearch/hermes-4-405b -ReasoningEffort medium
pwsh -File scripts/Set-ModelTask.ps1 -Task ActionSelection -Adult -Model nousresearch/hermes-4-405b -ReasoningEffort low
pwsh -File scripts/Set-ModelTask.ps1 -Task Image -Adult -Model bytedance-seed/seedream-5-5 -ImageQuality default
pwsh -File scripts/Set-ModelTask.ps1 -Task TextToSpeech -Adult -Model hexgrad/kokoro-82m
pwsh -File scripts/Set-ModelTask.ps1 -Task SoundEffects -Adult -Model bytedance-seed/seed-audio-1-5
```

To remove one alternate, use `pwsh -File scripts/Set-ModelTask.ps1 -Task Prose -Adult -Clear`. Changes refresh on the next settings lookup after the 30-second cache expires. Only builds with the new routing support can use the alternates. See [eligibility and costs](docs/adaptive-routing.md#adult-fiction).

### Reader illustrations

For a recognized model refusal, the reader can try [one alternate illustration](docs/adaptive-routing.md#reader-illustrations) with the same OpenRouter account, visible evidence and portrait reference. If no replacement succeeds, the reader keeps the last successfully loaded image for the same reading and viewpoint. A new picture replaces it only after the browser decodes the download. An ordinary scene can still use its edition artwork. A change of viewpoint, visibility or source disclosure clears the previous picture.

Approved images are supplied in the edition. For a setting that needs a picture, the art CLI can prepare a brief or request the database-configured OpenRouter image model. It reads the API key from shared user secrets or `OPENROUTER_API_KEY`. It connects to the dedicated local database, or uses `Numa__Database__ConnectionString` when configured. Candidates are saved under `../NumaData/local/art-candidates` for editorial review.

Use a published `book-id@edition` to read its illustration plan from PostgreSQL. Pass a directory when working on an unpublished package. The database retains generated candidates, and the CLI exports a copy for review.

```powershell
dotnet run --project src/Numa.Art -- brief <edition-folder> <scene-id>
dotnet run --project src/Numa.Art -- model <edition-folder>
dotnet run --project src/Numa.Art -- render <edition-folder> <scene-id>
```

## Numa feedback

The feedback icon in the reader header opens a form for an experience rating, general feedback, a complaint or a question. Numa saves submissions in PostgreSQL. It queues complaints and questions for email delivery and lets the reader provide an optional reply address.

Configure the mail relay with the server-only settings `Numa:FeedbackMail:Recipient`, `Host`, `Port`, `From`, and the relay’s `Username` and `Password` if it requires them. The port defaults to 587 with STARTTLS. Port 465 uses implicit TLS by default, which can also be selected with `Numa:FeedbackMail:ImplicitTls`. Keep the recipient and relay credentials in server secrets. Queued messages are retried when the relay is available.

Password recovery uses the same relay for reset codes and password change notices. Both go only to the account email address. Production requires a working relay for self-service recovery. Local file delivery requires Development or Home with a loopback development or test database and no configured mail host.

## Personal books and catalogue review

Open **Library** and choose **Book Studio** between **Start reading** and **Details** on a book you imported. The same workspace is available from **My uploads** and from your book’s card in **Shop** after catalogue approval. You only need to start **Numa.Web**. Buying or sharing a book does not grant access to its draft.

For a published catalogue title such as [Nika](http://127.0.0.1:5088/studio/manuscripts/nika/review), the same button opens **Book review** and **Play edition** for the author. Access requires an explicit account and book association in `numa_reader.catalogue_authors`. A catalogue edition without an imported draft keeps its original manuscript as the source for edits. The reader and Studio both load the published edition from PostgreSQL.

Edit the setting, characters and scenes, review the manuscript, then choose **Play draft** to try the changes. Studio saves to the private project on the server. Download the draft JSON to keep a separate copy. Saving or exporting a draft leaves the Library edition, saved readings and catalogue submission unchanged.

Launch **Numa.Web** and open **My uploads** in the top navigation or under **Profile**. Sign in if prompted. Choose **My PDF** to upload a manuscript or **Browse free books** to find English texts. Search by title, author or subject and select a row to check its source, book details and AI spending limit. **Import and publish** starts background preparation. The finished book appears on your private bookshelf. Interrupted work continues from saved checkpoints.

Project Gutenberg is the primary collection. Internet Archive supplements it with scans marked public domain or CC0. Numa uses normalized titles and author names to merge matching works and to prevent a second personal import from another source. Scan recognition and catalogue metadata can contain errors. Check the linked original and local rights before using or sharing a book. Browsing uses no AI credits.

The reader needs outbound HTTPS to `gutendex.com` for Gutenberg metadata, `gutenberg.pglaf.org` for selected texts, and `archive.org` and its file delivery hosts for Internet Archive. Only a selected book is downloaded. Numa rechecks its metadata and accepts UTF-8 text up to 16 MiB. If a collection is unavailable, the other collection can still return results.

Choose **Submit for catalogue review** to let another account with administrator access read the book. Administrators open [Review uploads](http://127.0.0.1:5088/administration) from the shield icon. A decline shows the author the reviewer’s feedback and allows resubmission. Approval lists the book and enables its catalogue link, email and device sharing. A link uses the reader’s current host. Loopback links open on the computer running the prototype.

The local operator can create a separate administrator with `dotnet run --project src/Numa.Web -- --create-administrator administrator@numa.example`. The command saves the email and generated password in `local/credentials/numa-administrator-sign-in.txt` and refuses to replace an existing credentials file or take over an existing email address.

### Marketplace payments

Readers can register and import for private play without billing or payout details. The **Private** badge appears on an unpublished book’s cover. Buyers enter their card details in Stripe Checkout. Authors can choose payout setup at registration or from **My uploads**. Once Stripe confirms payout readiness, an author can submit a EUR price for admin approval or leave it blank for a free listing. Stripe collects identity and payout details. Numa stores provider references and order status.

A sale of another user’s book allocates 70% to its author and 30% to Numa, rounded to cents. A sale of a Numa book allocates 100% to Numa. The server uses the recorded seller and grants access once Stripe confirms the payment. Existing approved uploads are free. Stripe destination charges deduct processor fees from the platform balance. The tax and refund policies are pending. [Stripe destination charges](https://docs.stripe.com/connect/destination-charges)

The Development reader enables test checkout when its server secrets contain `Numa:Stripe:SecretKey` for Stripe test mode. Set `Numa:Stripe:Enabled=false` to hide test payments. `Numa:Stripe:PublicBaseUrl` defaults to `http://127.0.0.1:5088`. Use the same origin when signing in and testing Stripe’s return flow. Set `Numa:Stripe:WebhookSecret` for signed events at `/payments/stripe-webhook`. A return to Numa also checks the buyer’s session directly with Stripe. See the [event list and rehearsal](docs/production-readiness.md#sales-rehearsal) and [Stripe Checkout fulfilment](https://docs.stripe.com/checkout/fulfillment).

Promotions default to off. A publisher can configure one reusable code per listed paid title through the server secret `Numa:Promotions:<book-id>`. A registered reader can redeem the code for that title. Removing it leaves earlier grants in place. Author uploads have no publisher promotion.

Seller onboarding requires Connect on the Stripe account for the selected environment. Production checkout is off by default. It requires the production Numa database, an HTTPS origin, a live Stripe key, a signing secret for the production webhook and `Numa:Stripe:Enabled=true`. [Set up a Connect platform](https://docs.stripe.com/connect/marketplace)

### Prepaid AI credits

The reader’s **AI credits** page shows the available balance and offers €5, €10, €25 and €50 packs when credit checkout is enabled. Book checkout and the 70/30 marketplace split remain separate from this balance. Journal replay, device voices and bundled sound are available without model charges. Cloud voices and automatic live sound direction are unavailable in the metered reader. Private manuscript jobs use the bundled cover.

In Authored, a separately confirmed live prompt can spend up to €1. Automatic modes have their own limits, initially €1 per turn and €5 per reading. You can set €0.01–€1 per turn and €0.01–€100 per reading. Both caps apply to automatic calls, including checks and repairs. Changing modes or limits leaves earlier spending on the same reading in the total. The panel includes pending reservations. If the remaining balance or either limit cannot cover the next reservation, Numa uses a local response when available. A rejected draft can still cost credits.

An upload has a user-approved total AI limit. The limit covers work across retries, including a retry after adding credits. The worker pauses when it cannot reserve a call, and a retry reuses completed checkpoints. The same PDF and artwork submitted again by the same account open the existing upload workflow. Revised manuscripts or artwork can be submitted as new uploads with their own limit.

Each text call reserves credits before dispatch. Settlement uses the provider’s `usage.cost`, records its generation ID, and releases the rest of the reservation. The credit price divides the loaded provider cost by 0.70 and rounds up to whole cents. `Numa:Credits:LoadedEuroPerUsd` defaults to 1.20 to allow for currency conversion and OpenRouter’s credit purchase fee. Review that rate against actual funding costs before enabling live packs. OpenRouter routing caps are $2/$10 per million input/output tokens for action selection, $8/$40 for reasoning and $5/$25 for prose and voice analysis.

Set `Numa:Credits:AllowTestPayments=true` to try packs with local Stripe test checkout. Test credits can run the configured provider, so use a stub endpoint or omit the paid key when testing checkout only. `Numa:Credits:AllowLivePayments=true` is a separate production opt-in. The credit webhook uses the same checkout events and also handles `charge.refunded` and `charge.dispute.created`. Refunds reverse the corresponding credit funding. A disputed balance is frozen for reconciliation. The future withdrawable marketplace wallet depends on a provider agreement and is outside this rollout.

## Playtest with virtual readers

The [local live test guide](docs/live-playtests.md) explains how to use a registered llama.cpp model as the reader, or as both reader and writer, with separate budgets and results. These commands are opt-in. Studio's automatic playtest remains offline. The [English and French comparison](docs/model-comparison.md) separates offline matching, model interpretation and prose review.

After an import, open **Import playtest** in the project and select **Review paths and comparisons**. Each path lists the starting scenario, commands and first failure if one occurred. The author can copy the PowerShell replay command from that path. The upload summary shows aggregate results only. Previously compiled projects keep their existing reports until rebuilt.

The automatic pass follows the principal route for up to 384 commands and uses up to 24 commands per targeted probe. Paired paths compare leaving an object alone with interacting with it, or keeping the original environment with introducing a storm. Each can continue for up to eight further shared choices. The report distinguishes reaching an ending, reaching a limit and skipping an unavailable opportunity. These runs use the offline reader and spend no AI credits.

For an existing edition, run the following from the Numa directory. Choose a new report filename on each run. These commands leave the published edition untouched.

```powershell
dotnet run --project src/Numa.Author -- playtest ../NumaData/Books/Book00Nika/Publication ../NumaData/local/playtests/edition.json
dotnet run --project src/Numa.Author -- replay ../NumaData/Books/Book00Nika/Publication adversary ../NumaData/local/playtests/edition.json
dotnet run --project src/Numa.Author -- sample ../NumaData/Books/Book00Nika/Publication 1000 ../NumaData/local/playtests/sample.json
dotnet run --project src/Numa.Author -- stress ../NumaData/Books/Book00Nika/Publication ../NumaData/local/playtests/stress.json
dotnet run --project src/Numa.Author -- replay ../NumaData/Books/Book00Nika/Publication source-stress ../NumaData/local/playtests/stress.json
```

The sample command runs 1 to 10,000 seeded readers for up to 24 commands each. It reports totals and retains up to 16 replayable examples, prioritising failures. Replay checks the edition content digest and the results of each command. A changed package requires a fresh test. The checks can flag recorded inconsistencies, missed events, invalid actions, disclosure, repetition and dead ends. A pass covers the paths actually exercised.

The automatic adversarial probe checks rejected commands and the next valid turn after reload. The explicit `stress` command explores up to four pairs of starting routes, with 384 commands on each control path and up to 768 on the altered path. It challenges access, timing, dialogue and custody while retaining the original fork.

## What a book can teach the engine

Studio can propose [world laws](docs/world-laws.md) and [social rules](docs/social-dynamics.md) with local citations. A character can learn a skill, lose access to a tool or change another person's plans. A new method can use a reviewed world rule even if the exact action was never written. The reader checks the proposed effect and saves the outcome. Some attempts can partly succeed.

See [discoveries and new chapters](docs/living-world.md) for movement and dialogue beyond the prepared route. [Adaptive media](docs/adaptive-media.md) covers delivery, spatial sound and the selection of approved artwork. Optional [model routing](docs/adaptive-routing.md) is configured on the server.

## New discoveries, instructions and corrections

The [reader guide](docs/reader-intentions.md) covers standing instructions, simultaneous goals, director events, calendars, narrative freedom and interruptions. Use **Study:** followed by something in the visible passage to investigate it. Use **Track:** in Free mode to propose a previously unknown mechanism from the passage. This last operation requires a live review. Open **Explore** to correct an eligible detail for this reading.

See [evolving concepts and constraints](docs/evolving-concepts.md) for physical limits and causal links, [character perspectives](docs/character-reality.md) for recognition and group behaviour, and [import quality](docs/import-quality.md) for the author checks.

## Make a plan or follow a new route

In **Write your own action**, separate up to six steps with “then”. Each step gets its own outcome. Choose **Next step** to attempt the next action, or do something else to leave the remaining steps behind. Reopening the reading or forking at that moment restores the pending step. A change of viewpoint clears the queue.

A reviewed side scene can introduce a person, place or object. Look for an action marked **(new branch)** before committing to a route that cannot return to the book. Its saved choices work offline. To follow the original route again, open the journal and fork before that decision.

An eligible ending in a linked edition offers **Continue in** followed by the title. This starts a separate reading and keeps the first volume intact. See [linked volumes](docs/linked-volumes.md) and [character development and plans](docs/character-development.md) for authoring.

## What this character can perceive and reach

Try **What do I notice?**, **Listen**, **What can I smell?** or **Use** followed by the name of a sense in the book. A scene can give different viewpoints different cues, hide details under particular conditions and prevent a witness from hearing or seeing an exchange. A visible object can still be out of reach.

Where the manuscript supports it, a storm can close a route or change the condition of an exposed item. Clearing the storm can reopen the route while the item stays wet. A suitable action can restore the item. Available journeys can show the original distance and travel time. Scheduled events continue while the character travels.

See the [scene world rules](docs/story-format.md#scene-world-rules-in-format-8) for the draft and published fields.

## Import a book in Book Studio

Open **Book Review** from a manuscript or the [Nika playtest card](http://127.0.0.1:5094/manuscripts/nika/review) to inspect validation, saved AI analysis, characters, events, items, story arcs, progression, tracked situations and environments. Search each section, narrow it by chapter or source section, and expand a record to follow its citations. The review uses the existing draft and playable package.

Open **Numa.BookStudio** as its own startup project in Visual Studio, or run `dotnet run --project src/Numa.BookStudio` from the Numa directory. Book Studio opens at [localhost:5094](http://127.0.0.1:5094/). It shares the reader's OpenRouter key and PostgreSQL model settings. Import, source review, editing and draft play run locally. Generation sends the selected source passages to OpenRouter and uses the reasoning and prose models. The Windows development launcher starts the Numa database when needed.

1. Choose **Basic import** for a PDF or DOCX up to 512 MiB. Word documents use chapter headings and paragraph citations. Windows OCR can recover scanned PDF pages using an installed recognition language. Choose **Advanced import** for a project ZIP or the absolute path to its local folder. **Import for review** lets you inspect the manuscript and project references. **Upload and generate playable book** starts background generation.
2. Specify featured characters if you like. A complete edition retains every source section in order and also builds routes for other people with identifiable actions or speech. The opening character picker supports names and aliases. From the complete-text route, you can step into a person’s perspective when they participate in a section and return to the book. **Adapt selected sections** is the shorter editorial workflow.
3. Studio samples the manuscript across its length to describe language, narrative distance, rhythm, diction, dialogue and imagery. It uses this profile alongside each local passage to write chapter choices, character encounters and optional two-turn explorations. Each exploration has prompt aliases and a follow-up that becomes available after its opening. The edition also includes the cover, portraits and scene illustrations. Completed requests are cached.
4. Review the manuscript voice, cast, scenes and source citations. **Play draft** opens the reading experience. Prepared choices and matching chat requests use the stored prose. For an unforeseen direction, the prose model receives the public voice profile and the local viewpoint’s passage and context. A signed-in administrator can choose **Approve and publish editorial edition** in this local editorial workspace. Use a new edition number for changes to a published story.
5. Use the speaker in the top bar of the reader or preview to turn sound on or off. The mixer fades each recording independently, leaves intervals of silence and lowers the background beneath an effect. It picks a random matching recording from the bundled library. For an unusual audible detail it can also look up a short CC0 recording through [Openverse](https://api.openverse.org/v1/) or [Wikimedia Commons](https://commons.wikimedia.org/), using generic sound descriptors. It considers the currently visible text, the location and resolved actions, including reader-created side scenes. Closing the reader or muting it stops playback. [Recording credits](http://127.0.0.1:5094/sound-library/credits.html)

A plausible custom request can open a local side scene. Its location, options and outcomes are saved with that reading. The reader can return to the main story at the same point. With suitable recent choices, the engine can also offer a follow-up that the reader may accept.

Basic manuscript generation can create an interactive map from cited settings and classify venues. It uses a local GeoNames city archive and marks the resulting points as approximate city centres. The Geography agent also prepares reviewed places, reference routes and return walks from a private project register. See the [edition map format and gazetteer setup](docs/story-format.md#geographic-maps-for-an-edition) and [map review procedure](docs/story-format.md#prepare-and-review-a-story-map).

### Advanced project import

Point Studio at the folder containing `index.json`. A ZIP up to 4 GiB can have the same structure at the archive root or inside one enclosing folder. The Nika authoring folder can be imported directly. Book Studio follows the index and reads the registered files, so an archive can omit working exports and unreferenced assets.

```json
{
  "schema": "numa.project-index",
  "version": 2,
  "pathBase": "project-root",
  "bookId": "my-book",
  "title": "My Book",
  "author": "Author Name",
  "source": { "path": "manuscript/book.md" },
  "registers": {
    "world": "world/index.json",
    "cast": "cast/index.json",
    "artwork": "artwork/index.json"
  },
  "soundFiles": ["audio/chapter-1-rain.mp3"]
}
```

Only `schema`, `version` and `source.path` are required. The source can be Markdown, PDF or DOCX. For Markdown, use chapter headings, a contents section headed **Contents**, and normal inline links for cast and other references. Add `source.sha256` to pin the manuscript revision. The index and its referenced registers use project-root paths, except the image paths in the inset placement register, which are relative to that register.

- The world index links chapter numbers to documents and structured world records. Book Studio checks declared source fingerprints and finds matching evidence for places, weather, local routines, physical limits and consequences. During generation, only the matching passage and the review topic go to the world and sound analysers. Maps, world notes, and editorial instructions stay in Studio.
- The cast index links group registers to profiles and mugshots. Studio checks names against the manuscript. A scene-dependent look only supplies a portrait in an explicitly listed, unambiguous chapter.
- The artwork index can supply a `cover`, chapter plates and an inset register. Insets require a unique text anchor on the intended chapter and viewpoint. An inset for an authored alternate can identify its exact `sceneIds`. A manuscript inset with a `sourceLine` follows its chapter and anchor across editions. After generation, the import playtest lists placements that need review. When approved artwork is supplied, Studio uses that artwork and the default cover if the project has no approved cover.
- `soundFiles` uses the same cue-based names and recording limits as the **Sound files** upload. Separate cast, artwork or sound uploads on the form can supply replacements.

**Imported project references** on the manuscript page lists the snapshotted documents and the counts of linked assets and passage matches. The snapshot is stored in the external Studio workspace.

**Cast ZIP** is optional in Book Studio and personal uploads. Give each character a folder with a UTF-8 `profile.md` starting with `# Character name`. The app imports the private dossier and looks for a motivation section. It stores JPEG and PNG references with the edition. With no portrait list, the first available `headshot.jpg`, `casting-headshot.jpg`, `mugshot.jpg`, `portrait.jpg`, `headshot.png` or `portrait.png` is the public portrait. Use `"portraits":[]` to keep all supplied images private. The ZIP limit is 128 MiB, with up to 512 profiles of 128 KiB each and 8 MiB per photo.

An optional root `cast.json` can specify public aliases, an approved introduction and inclusive chapter ranges. Use only public, unambiguous aliases. A full import checks names against the manuscript before combining routes. Use `viewpointNamesByChapter` to match a local role label to a portrait without revealing the character’s name in that role.

```json
{
  "version": 1,
  "characters": [{
    "profile": "mara/profile.md",
    "aliases": ["Mara"],
    "introduction": "Mara tends the west lock.",
    "viewpointNamesByChapter": { "The keeper": [2] },
    "portraits": [
      { "file": "mara/early.jpg", "toChapter": 4 },
      { "file": "mara/later.jpg", "fromChapter": 5 }
    ]
  }]
}
```

During manuscript generation, Studio prepares the physical setting and the characters’ knowledge before planning later consequences. Details carry a source quotation and are marked as stated in the manuscript, inferred, or invented for the setting. Prepared props can have an initial surface or owner. A handoff changes who holds the item in that reading. A witnessed interaction can give its recipient a private memory and change a later meeting. Quiet scenes can have no interpersonal change.

New imports review each viewpoint scene independently. Numa limits character evidence to the current moment, checks proposed details and their dependencies, and requests a separate rule analysis when the passage supports one. The reasoning model gets one targeted correction. A reduced plan must pass independent review. Import playtests report partial approvals and full fallbacks separately. Resuming a previous import reuses its saved decisions.

An operator can enable a second, more capable correction model with `Numa:Ai:Adaptive:WorldRepair` and `Numa:Ai:Adaptive:Enabled`. Both default to false. Set a positive per-request `TargetUsd` under `Numa:Ai:Adaptive` and configure `Reasoning:Deep` there with a distinct `Model`, `InputPerMillion`, `OutputPerMillion` and `ExpectedMs`. The app checks the estimated request cost and latency before dispatch. The cost limit applies to each escalation. An import can contain many scenes.

**Import playtest** in the project or personal upload shows how many routes reached an ending, which scenes have usable objects and storage, and which actions the engine exercised. It samples up to sixteen branches of each tested kind and checks later opportunities within twelve turns. Completed model requests are cached so generation can resume after an interruption.

The playtest also compares pairs of choices at up to 64 decisions, with up to four per route. It follows common actions for up to eight steps and records the first difference in scene, eligible actions or observable conditions. A pair that reaches the same ending can still have different prose.

Use **Resume import** on an interrupted Studio project to continue with the same manuscript and settings. Social review can keep a witnessed action and its later visible reaction when a proposed follow-up lacks evidence. During generation, a temporary OpenRouter credit reservation makes concurrent requests wait and retry. A billing refusal that requires an account change appears in the project status.

Book Studio prepares the complete-route chapter choices alongside the world pass. It also reviews independent social encounters and identifies speakers across multiple chapters in parallel. `Numa:Studio:ImportConcurrency` controls these worker limits from 1 to 8, with a default of 6. The world pass follows chapter order because later scenes reuse earlier object identities and viewpoint knowledge.

Book Studio keeps source manuscripts, project references, extracted paragraphs, model checkpoints, and unpublished drafts in the external data directory under `local/book-studio/<project-id>/`. Personal uploads use `local/personal-uploads` as their working directory and restore their source inputs from PostgreSQL when needed. The downloadable reader ZIP excludes editorial dossiers and source quotes.

Personal imports prepare scene sound, choices, a cover, cast portraits and scene illustrations before opening on the private bookshelf. The import counts image sheets against the same AI spending limit as manuscript analysis. It uses OpenRouter's fixed-price Seedream 4.5 endpoint for personal artwork. If the limit is reached, retry with more available credit or a higher limit to reuse the completed sheets and choices.

For artwork you already have, attach an **Approved artwork ZIP** in Book Studio or My uploads. Place the JPEG or PNG files at the root of the ZIP. Names such as `cover.jpg` and `chapter-01.jpg` place images on the cover and the complete-book route. For insets or character-specific plates, include an `artwork.json` manifest with the files. A manifest can reuse a file across placements and can include a `sha256` checksum for each file.

```json
{
  "version": 1,
  "pictures": [
    { "file": "cover.jpg" },
    { "file": "harbour.jpg", "chapter": 1 },
    {
      "file": "gate.jpg",
      "chapter": 1,
      "viewpoint": "Graham",
      "afterText": "The gate was still ajar.",
      "alt": "An open wooden gate above the harbour",
      "side": "right"
    }
  ]
}
```

Omit `viewpoint` to place an illustration on the complete-book route. Numa uses the compiled chapter, viewpoint and text to place each inset. **Import playtest** lists placements that need review. The uploaded ZIP supplies the artwork while the normal import still prepares viewpoints, choices, sound and world details.

A featured name affects the opening order. The searchable cast includes other source-backed viewpoints, with a scene count for each.

## Share continuity with the novel

Nika keeps its public world modules and private authoring references in the current package. World modules can supply observed details, additional scenes, facts and rules. They contribute to the edition digest. The author-only baseline index maps passages to their manuscript sources. The reader loads the published edition from PostgreSQL.

The [Nika project](../NumaData/Books/Book00Nika/index.md) is the single source for the manuscript, cast, artwork and teaser material. Use the current publication for playtests. Keep previous versions out of library, Studio, archive and fixture folders.

| File | Purpose |
| --- | --- |
| [book.json](../NumaData/Books/Book00Nika/Publication/book.json) | Playable passages, scenarios, facts and rules |
| [Master and chapters](../NumaData/Books/Book00Nika/WorldDetails/chapters.md) | Current chapter list and source links |
| [world.json](../NumaData/Books/Book00Nika/Publication/world.json) | Source-linked locations, objects, events, obligations and knowledge. Approved public detail can also supply actions such as examining the labels on the keys. |
| [references.json](../NumaData/Books/Book00Nika/Publication/references.json) | Private source, cast and artwork references |

When a reading suggests a useful detail, export that reading from its journal. Note the chapter, the source paragraph and what the idea changes, such as a sightline, a prop’s whereabouts or what Max could have learned. Compare it with the world guide. A confirmed detail can be used in a chapter brief. A proposal remains an idea until you review it and mark it `accepted` in a copy of the changes file.

```powershell
dotnet run --project src/Numa.Author -- brief ../NumaData/Books/Book00Nika/Publication 3 --author
```

Apply accepted Nika edits to the [single master manuscript](../NumaData/Books/Book00Nika/manuscript.md) in place, following the [project instructions](../NumaData/Books/Book00Nika/AuthorGuidance.md).

## Build another book

The [shared story format](docs/story-format.md) describes the versioned inputs and reading state used across genres and styles.

Copy the [starter edition](templates/README.md) to a new book and edition directory. Use stable IDs, add your cover and narrative rules, and publish the validated directory into the existing Numa database:

```powershell
dotnet run --project src/Numa.Web -- --publish-book "C:\path\to\book\1.0.0"
```

The reader and featured Book Studio playtest load published editions, world modules, metadata, and referenced images and recordings from PostgreSQL. To import the external development library into a local database, run `dotnet run --project src/Numa.Web -- --import-books ../NumaData/books` explicitly. Bulk import selects the highest numeric edition for each title. The reader picks up published editions within 15 seconds.

After publication, development hosts verify the current package in `NumaData/Books/<registered-folder>/Publication` and remove files that match the previous deployment’s stored checksums. Unrelated files stay in place. The publisher reports conflicting local edits and creates no historical package archive. To recover a missing local package from PostgreSQL, run `dotnet run --project src/Numa.Web -- --refresh-package <book-id>`. This does not publish manuscript changes. Existing local changes to the current package must be reconciled separately.

Publishing stores the edition's editorial reports separately from its reader assets. To snapshot an existing manuscript and cast index for Book Studio, run `dotnet run --project src/Numa.Web -- --store-editorial ../NumaData/Books/Book00Nika/Publication '../NumaData/Books/Book00Nika'` from Numa. That explicit command reads the source once and keeps its SHA-256 reference for review. New personal uploads save the original PDF or catalogue text and the extracted input in the database on acceptance and restore missing inputs before preparing a book. Book Studio uses a working directory for draft editing and intermediate generation checkpoints.

The image generator checks PostgreSQL before calling OpenRouter. A matching request within an edition or Studio project reuses the saved image, including across server restarts. The key covers the model, quality, aspect ratio, exact prompt and ordered reference images. Matching requests in flight share one stored result. Studio also imports an exact matching legacy render cache entry when first used. Images attached to published scenes stay in their edition so readers on that route receive the same illustration.

The Web reader also prepares an illustration in the background when a saved action has a substantial visible result. In Development it follows `Numa:Ai:Enabled` and uses the configured Image task and OpenRouter key. Set `Numa:Ai:Tasks:Image:ReaderEnabled` to override it explicitly. Outside Development, enable it explicitly to use the server's image allowance. The reader keeps the current picture while the new image prepares. An exact replay by that reader in the same edition reuses the saved render even after the image model changes. The sound mixer starts with the edition and bundled recordings, then adds a scene-specific layer when available. Completed generated recordings and their mix are retained in PostgreSQL.

World entries have a PostgreSQL full-text index of their names and public descriptions. For an unsupported custom action, search is restricted to entries the current viewpoint can already observe in the scene. The action must still resolve to an eligible story action. Generated recollections and dialogue use the viewpoint's eligible memories, with pgvector available in the dedicated PostgreSQL database for semantic ranking. [Story memory vectors](docs/postgres.md#story-memory-vectors)

- `src/Numa.Core` defines the package, state transitions, eligibility and disclosure.
- `src/Numa.Application` coordinates the reader, catalogue, saved-reading contracts and story generation.
- `src/Numa.Infrastructure` provides the PostgreSQL reading store.
- `src/Numa.Providers.OpenRouter` handles OpenRouter requests and responses.
- `src/Numa.Web` hosts the bookshelf, reader UI and application configuration.
- `src/Numa.Author` validates packages and prepares novel revision briefs and drafts.
- `src/Numa.Art` prepares setting briefs and illustration candidates.
- `tests/Numa.Checks` exercises the real edition, mocked providers and stored-reading behavior.

```powershell
dotnet build Numa.slnx -warnaserror
dotnet run --project tests/Numa.Checks
dotnet run --project src/Numa.Author -- validate ../NumaData/Books/Book00Nika/Publication
```

Run `dotnet run --project tests/Numa.Checks -- --book-context` to check how manuscript evidence becomes playable choices. The fixed boat and ticket in `OpportunityChecks` are a clock and inventory test. The same check discovers eligible actions in the current editions and applies temporary restrictions in memory. Other cases import unfamiliar objects and places and compare independent readings after a choice, a skipped opportunity and a reload.

Studio’s offline English parser uses short, cited passages to suggest places, observations, possessions and explicit item uses. A mention alone gives the reader no item. When the evidence is ambiguous, leave the relationship for review in Studio. The reader evaluates the edition’s actions against the current viewpoint, world and saved decisions on every turn.

A manuscript can suggest a method without naming one. For example, “Arlen rested the violet flux-loom on its brass runners.” can suggest a balance check. Numa uses the acting character, the support and the object's current position. It grants no right to take the object. If a direct observation is available, the check can record it in the character’s memory. A new interpretation must pass review. Book Studio can also propose additional methods in its existing world preparation step. Each needs its own approval from the review pass and an exact local citation.

An author can introduce an unfamiliar method with a direct sentence such as “Jori can phase-tune the fog crystal on the bloom pad.” Studio can offer the phrase as a command while the actor has access. Studio compiles a clear, directly stated result into an offline rule. For example, “Jori can phase-tune the fog crystal on the bloom pad, making the fog crystal resonant, then gliss the fog crystal, making the fog crystal opaline.” The second method becomes available once this crystal is resonant. The verb names and effects belong to this passage.

If the book supports a method but leaves its effect open, a format 28 edition can request [a reviewed consequence](docs/story-format.md#consequences-for-unfamiliar-methods-in-format-28). Use **Free** narrative freedom with **Fully dynamic** or one approved Live AI prompt. An accepted transition persists in this reading and can lead to follow-up choices. Without approval or sufficient evidence, the prepared attempt remains available. Supply explicit edition rules for transfers of property, changes to balances, new permissions and other consequential gates. The reader can answer “What opportunity do I have?” from a visible passage and an eligible action even in a basic import. For questions with alternatives, keep synonyms in each answer’s own `phrases` list.

For a quiet decision, the reader can connect a visible knowledge fact and a one-use event to a later recollection in the same viewpoint. The exact text must be cited in the opening passage. The reader checks the actual alternatives, requirements and effects again at each step. Choosing a different path leaves the recollection unearned. A short final scene may offer to remember the visible passage without changing the route or acquiring other story facts. Studio’s authored choice counts remain separate from these live suggestions.

Run `dotnet run --project tests/Numa.Checks -- --chapter-jump --all` to replay every listed chapter and viewpoint in the latest local edition of *Nika*. Omit `--all` for a smaller set. With the development reader running, `python tests/browser/chapter_jump.py` checks both shortcuts, journal history, a later decision, reload, shelf and discard in a fresh Chromium profile.

### Isolated builds

Reuse Debug and Release for normal development. To verify the solution without replacing a running reader's binaries, run `pwsh -File scripts/Test-Isolated.ps1`. Use `-BuildOnly` to skip the checks, or call `./scripts/Test-Isolated.ps1 -CheckArguments @('--reading-context')` in PowerShell for a focused run.

The script uses an exclusive lock, rejects nested build output and clears its own `local/isolated-checks/artifacts` tree on exit and before the next run. Keep anything you want to retain outside that directory. Other directories in `local` can contain irreplaceable data. Avoid creating a configuration or output directory for each task.

Run `& ./scripts/Test-Release.ps1` before deploying reader changes or publishing an edition that requires a new reader build. [Release compatibility and rollback](docs/release-gate.md)

When NuGet is unreachable, use `-Offline` to restore from the existing package cache and skip the online vulnerability audit for that run. Use the default online build for release verification.

Before accepting public traffic or selling books, follow the [production readiness checklist](docs/production-readiness.md). It covers host configuration, replicas, capacity tests, payments and recovery. Once a reading reaches sixteen turns, the PostgreSQL store appends journal records and keeps a separate active snapshot. Upgrade reader instances sharing a database together before serving new writes. See [storage compatibility and measured costs](docs/incremental-saves.md) and [mandatory engineering rules](AGENTS.md).
