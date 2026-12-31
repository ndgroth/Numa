# Scene sound, listening controls and Studio recordings

Open the speaker control in the reader or Studio preview to mute individual channels. In **Book Studio → Project → Sound files**, listen to saved recordings and review the effect of replacing or removing them before saving.

## Batch 1 · Sound across turns and pages

1. Keep the last known state of a window, door or exterior door across intervening actions in the same place. Opening a window can bring the rain closer again.
2. Track independent background sources together. Stopping a motor leaves a ticking clock audible.
3. Carry this acoustic state onto a partial page. The director looks back within a window of 48 saved moments, ending at a change of scene, location, detour or listener. Older prose stays out of sound provider requests.
4. Start an ongoing background at page entry even if a later sentence mentions it again. New sounds keep their word cues.
5. Apply the current weather to conflicting cues. A dry storm can have thunder alone. When the storm eases to rain, its rolling thunder ends. Fog suppresses birdsong.

Rain heard from a hall passes through the mixer's glass and distance filters. The browser check measures the same recording at the same volume setting indoors and outdoors.

### Weather in a manuscript

The reader and Studio preview use the current viewpoint's outlook for the day of its visit. The next day's forecast stays silent until that day arrives on the story clock. An explicit change by the reader takes priority. Restoring the book's environment returns to the outlook for the current day.

Wind and rain can play together. Light rain uses a softer recording level. A thunderstorm can produce rolling thunder without rain. Lightning by itself adds no sound. Snow, mist, fog, sleet and hail have no dedicated recordings in the bundled library.

When a passage specifies when a sound starts, the mixer waits for its evidence. In Cinematic mode the onset follows the narrated words. Rain, wind and rolling thunder can continue across pages and decisions within a scene. A second timed roll can play while the previous roll fades. Single claps play once. A stop in the text ends that source even if the opening outlook still describes a wet or windy day. Distant rain seen across the water or rain described as inaudible stays quiet.

For a flash followed by thunder, anchor the clap or roll to the later words where the listener hears it. Use a single `thunder` for a sharp strike or `thunderroll` for intermittent rumbles. An authored `design.mode` of `once` keeps a distant roll or brief shower from repeating. See [weather sound breaks](story-format.md#weather-in-a-scene) to cut off ongoing weather when the narration moves elsewhere.

## Batch 2 · Playback and replay

6. Preserve weather cues during optional sound enrichment. A proposed stop needs evidence that the specific source stopped.
7. Remove the stopped sound, its extra layers and any references in the older two-channel playback format.
8. Keep repeated merges of the same generated sound from adding another copy. Local direction uses its own timing and can reuse a saved recording.
9. Play newly discovered library previews alongside generated audio. Only durable recordings and their playback settings enter the saved plan.
10. Propagate page cancellation to the sound plan lookup and optional enrichment work.

## Batch 3 · Listening controls

11. Read the current volume as a percentage in the speaker panel. Keyboard users can focus the speaker and press **Arrow Up** to reach the slider.
12. Toggle **Ambience** to mute and restore the last nonzero background level.
13. Toggle **Action effects** separately. Both channel levels survive a reload.
14. Choose **Reset levels** to restore scene volume to 25%, ambience and effects to 100%, and music to 35%. The audio mode, master mute, headphone setting and speech priority are preserved.
15. Keep muted effects from lowering the audible background during a busy passage.

## Batch 4 · Studio recording review

16. See the saved file count and storage usage against the limits of 64 files and 64 MiB per manuscript. Individual files can use up to 8 MiB.
17. Identify each recording’s sound type and scope. For example, `rain.wav` applies throughout the edition and `chapter-3-rain.mp3` applies to chapter 3.
18. See which edition recording a chapter override replaces.
19. Play and seek within saved audio. The preview link is tied to the current recording revision.
20. Review additions, replacements, removals and projected usage before saving. The preview sends the file names and sizes. Saving uploads and checks the actual recordings.

## Carrying sound forward

The shared [Numa.Foley project](../src/Numa.Foley/Numa.Foley.csproj) owns the catalogue, search vocabulary, layer suggestions, performance format and placement matching. The project references Core. Provider adapters, scene disclosure, PostgreSQL and playback stay in their respective hosts and services.

### Choosing recordings during playback

`src/Numa.Application/SoundAssets` contains the compatibility library, player scripts, attribution and music. Its MP3s are only one source of audio. The private library keeps the original prompt, keywords, recording and duration in PostgreSQL. Listen through Book Studio to hear the current direction.

A title can opt into a stricter selection with `local/foley/playback/<book-id>.json` in the external Numa data folder. The version 1 file has a `bookId`, a `recorded` array of permitted bundled filename stems and `replacements` mapping stems to arrays of approved recording IDs. A stem omits the final number and extension. Restart the host after editing the manifest. Each running host loads the approved inventory on first use.

Only approved loop recordings can replace continuous backgrounds. A recorded action plays as one phrase. Unlisted bundled effects stay silent. The same rule covers fallback files, secondary layers and changes of room. A prepared performance remains a single unit, so losing a download cannot leave an isolated step from the wrong actor. Reading a curated title does not trigger paid generation of new sound effects. Its music controls remain independent.

The optional `roomToneDb` setting accepts a value from −24 to 0 dB. It lowers continuous room and ventilation layers after the scene’s own level adjustments. The default is 0 dB. Rain, dialogue, individual actions and the listener’s channel controls keep their own levels. This setting belongs to the title and survives edition changes.

### Matching a reaction to the cast

The local voice comes from the same anonymous profile, chapter register and voice blend as spoken dialogue. A missing profile can inherit a numbered cast assignment through an unambiguous full name. The processor uses a neutral local reference, estimates its pitch, and uses an OpenVoice V2 conversion to guide spectral adjustments to the original recording. This is an acoustic approximation. Preserving the original breath and transients is particularly important for gasps and laughter.

Install the local reading voices, run `pwsh -File scripts/Install-FoleyVoices.ps1`, and make FFmpeg with the Rubber Band filter available to the host. Missing dependencies leave the original take available. During editorial preparation only an unambiguous individual can receive automatic casting. Generic library search cannot substitute a performance belonging to another cast member.

Use `--cast-foley <book-id> <request-file> <new-result-file> local` for selected takes. A version 1 request contains `bookId`, `digest` and up to 128 `requests` with `characterId`, `chapter` and `recordingId`. It produces reusable recordings and a private list of opaque voice keys, base recordings and results. The separate `elevenlabs` mode allows up to eight approved synthetic ElevenLabs sources per explicit trial. Only those audio samples and the target provider ID enter conversion. No master manuscript or character names are required.

The private optional map at `local/foley/<book-id>.json` contains `version` 1, `bookId` and `assignments` with a `voiceId` and a list of `characterIds`. Book Studio can offer ElevenLabs dialogue when the server key has access. Selecting it sends mapped dialogue to the provider and consumes credits. Narration, choices and unmapped voices remain local. The switch leaves previously staged Foley intact.

### Automatic scene preparation

Book Studio prepares a private sound sheet when it compiles an editorial edition. Its preview and publication use the same recordings. Changing an uploaded sound keeps the other placements. Local builds use the library alone. Personal uploads and raw manuscript extraction skip this preparation.

Catalogue imports and direct publications prepare each selected title after its publication transaction. Carried placements, pending review and uploaded recordings take precedence. The scanner uses authored cues, visible movements, setting, speaker and weather evidence. It leaves quiet passages alone. A flash needs separate audible thunder. A garment needs movement. Ordinary page turns and unspecified room backgrounds can keep their local sounds.

Numa searches up to 4,096 approved recordings by prompt and keywords, respecting material, gesture, duration, looping, performer count and mood. An incomplete inventory disables new purchases. The most frequent eligible gaps are grouped by sound description and format. The server sends only a fixed sound description and recording settings to ElevenLabs. The import pass excludes character names, narrative text and private editorial notes.

For footsteps, heel taps and door knocks, the reader and Studio use the words attached to each action. In “Slow footsteps rang on the boards, then her heel tapped twice quickly on marble,” the first sound is a slow walk on wood. The second uses one marble tap played twice. The original word cue stays in place. If a page ends before the material or count appears, the reader uses the details visible on that page.

For two to four counted heel taps or door knocks, Studio looks for a recording of one contact and schedules each hit separately. The default gap between starts is 640 ms, with 360 ms for a quick sequence and 900 ms for a slow one. A walk requests three, four or six seconds according to pace. An explicit short design, such as a brief shower, keeps its own duration and playback mode even when another sound starts at the same words.

The sound effects budget and provider settings apply. `Numa:Ai:Tasks:SoundEffects:MaximumNewPerImport` defaults to 8 new takes per edition pass and accepts 0 through 32. Zero disables paid import preparation. If the provider declines a request or becomes unavailable, preparation keeps its successful matches and stops requesting audio. Valid automatically generated recordings are tagged **Auto-added** and available for reuse. Separate Studio auditions still require approval.

For a published title, use these arguments with the web host.

* `--prepare-foley <book-id> --preview [new-file]` reports matches and eligible gaps without spending or changing placements. The optional file contains the proposed sheet including existing direction.
* `--prepare-foley <book-id> --library-only` attaches available matches only.
* `--prepare-foley <book-id>` also fills eligible gaps subject to the budget and limit.
* `--append-sound-sheet <path>` adds editorial placements to open slots after checking the exact edition, digest and recording approvals. Use this for supplemental direction.
* `--apply-sound-sheet <path> --expect <reviewed-sheet>` replaces a complete sheet only when the reviewed placements still exactly match the published ones.
* `--apply-reader-media <path>` installs a complete version 1 editorial guide for one published book ID, edition and digest. Keep the guide and any new hash-named portrait files together outside the app. A successful update leaves the story, saves and recording assignments intact. The catalogue checks each portrait, illustration, omitted source cue and map stop before committing the change.

The guide’s `plates` entries use a scene ID, a previously published file and a UTF-16 start and length in that scene. For an interrupted chapter, the reader must have reached the reviewed words before the picture can appear. A separate viewpoint can use an approved main picture or inset from the same chapter when its own opening is unchanged and has no dedicated picture. Review the guide again against the next edition. Its text offsets and omitted source cues are specific to the reviewed edition.

Repeated page turns and ringing use two to four timed sounds when the visible words describe an ongoing action. Single turns, nearby distinct cues, answered calls and complete recorded performances keep their own timing.

For a normal import or publication, keep the same book ID and database. Publication checks the last edition under the same title lock used to retire old readings. Numa moves each registered event or records it for review before the old edition is deleted. This entire change commits together. An identical reimport keeps the existing assignments. Personal uploads use their own publication flow.

* Matching uses scene identity, viewpoint, cue, sound design and the exact passage words. A changed chapter number alone does not break the link. An exact passage can also identify a renamed scene if unique for that viewpoint.
* Insertions before an event change its UTF-16 position. If the words of an additional sound repeat, their neighbouring context must identify one occurrence in both editions.
* When the cue disappeared, changed or became ambiguous, the original recording IDs, tracks and timing stay in **Review sound placements** with the short source excerpt. An editor can reattach the performance or dismiss the placement. Dismissal leaves the library recordings intact. Pending reviews follow subsequent publications.
* The active edition and original sheet have separate digests. There is no need to reapply a previous sheet. An explicit sheet import replaces the active edition's placements. Whole-book and chapter recording files still travel with their edition package and take precedence.

**Find layers** uses a bounded search of approved recordings. It can suggest separate performances for clauses such as “slow heels on marble and brisk heels on wood”. Search uses a PostgreSQL GIN full-text index over prompt text and keywords. The original prompt remains intact when tags change. Exclusions such as “no thunder” are distinguished from requested sounds. If local semantic recall is configured, Numa can rerank a shortlist of up to 16 descriptions using the shared local embedding model and PostgreSQL vector cache. Keyword ranking remains available offline. Similarity suggestions are for auditioning and cannot move an approved placement or spend generation credits.

## Sound placements in an editable book

The project index can point `registers.sounds` at `Sounds/index.json`. This author-only register uses schema `numa.sound-placements`, version 1 and `pathBase` of `project-root`. Supply the project’s `bookId`, the current manuscript’s `source.path` and `source.sha256`, and an `events` array. The optional `markdownView` links to the listening guide. Audio stays in the shared catalogue.

Each event gives a chapter number, a unique `afterText` phrase from that chapter’s visible prose and a `parts` array using the recording and mix fields below. Each part requires a `mode` in the project register.

- `once` plays the effect when the reader reaches the end of the phrase. Parts can share an onset with different track numbers or start at different times on one track.
- `loop` starts a single atmosphere or replaces the prior one. Use track 0 at time zero. The same atmosphere can carry onto later pages of that chapter.
- `stop` releases the current atmosphere. Supply its recording ID, track 0 and time zero. The resulting silence can continue across a page break. Independent effects and active weather remain available.

The folder and ZIP importers verify the source fingerprint and anchors and snapshot the register privately. A complete-source Studio build binds the selected original chapters against their exact text, checks shared recording approval and loop compatibility, and writes an edition-specific performance sheet. This takes the place of automatic Foley preparation for that build. Legacy projects without the register keep automatic preparation. A changed or ambiguous anchor needs editorial review. The register never creates a reading or publishes a title.

In ordinary reading the mixer starts at the page or resume word and follows the reader’s estimated pace. It uses 200 words per minute until the reader has a local estimate. A page turn cancels outstanding onsets. In Cinematic mode a change follows the narrated word. The mixer checks the current passage again before playing a cue. A skipped passage, unheard scene or altered phrase cannot trigger its original recording.

## Choosing and learning from recordings

The reader and Studio keep an index of up to 4,096 approved shared recordings. They refresh the index in the background every three minutes. The mixer checks a visible gesture against the surface, shoes, listener position and type of action. A specific playable cue supersedes an overlapping generic one. A compatible saved performance takes priority. The reader can bypass an incompatible generic take without changing the saved sheet. The original timing and cast of explicitly staged performances, chapter files and curated playback lists remain under editorial control.

The reader uses the global ML.NET training queue for `FoleyPreference`. It compares up to eight compatible clips using numerical features for library rank, duration, description, surface, gesture, volume, pace and earlier uses. Repeated clips receive a penalty even before a model qualifies. A first pass uses up to 192 eligible decisions from published editorial sheets. An approved choice or a later correction can supply feedback. Automatic suggestions cannot label themselves. The training queue contains no prose, prompts, location names, clip identifiers or reading identifiers. The normal evaluation, shadow comparison, model storage and rollback rules apply. A candidate must qualify before its scores can influence a selection.

## Location and viewpoint

Only a location supported by the words already reached can influence the background. The sound director receives a broad place category and precision. It respects changes of room, explicit silence and weather. A position on the map never establishes a person's presence or starts the sound of an action.

For a loop that may carry into a linked viewpoint, listen to the entire take before adding one comma-separated keyword such as `public-bed:ship`. Supported classes are `ship`, `waterfront`, `outdoor`, `garden`, `interior`, `clinic`, `inn` and `library`. Use a tag only if this recording can safely play anywhere in that class without disclosing a person, private activity or future event. Two conflicting tags disable carryover. A matching location, audible permission and an uninterrupted loop are required. The player never replays a prior action to fill a gap. Long backgrounds crossfade across compatible takes or vary the entry point within a single recording.

Verify matching and continuity with `--sound-data`, `--audio` and `--sound-continuity`. Use `python tests/browser/reading_pace.py` to check estimated timing, interrupted play, narration and loop transitions.

## Layered soundscapes

A place can support one continuous base recording, two independent textures and up to three intermittent details. The reader reserves space for the story's own cues first. A visible gesture can use a matching object recording. Being in a kitchen alone cannot trigger a dropped cup. An opaque place signature gives the location a repeatable first take and tonal balance across pages. Daypart, confirmed weather, nearby known places and open or closed barriers change the mix. A neighbouring sound waits for both the location and the opening to become known. Estimates of distance set relative gain only.

An authored rest takes priority. A location change, sound stop, held breath or explicit silence suppresses optional layers. The mix retains explicitly authored action cues and independent weather where required. Reviewed continuations identify a single approved source recording. The editor's original plays first, then a compatible alternate may take over. Its next switch and stop still occur at the authored words. The browser caps decoding and excludes large continuous buffers from its short-effect cache.

### Production

The private production folder is `local/foley/Soundscapes` under the external data root. Its listening guide links the MP3s and per-title audits. The source recipe records the origin and SHA-256 of every input, the gain and stereo position of each layer and the release duration. Keep source media and continuation files private. A release only needs the `Library` folder for installation. The reader serves approved recordings from PostgreSQL.

1. To render a new reviewed recipe use `python scripts/Compose-Soundscapes.py <project> <scratch-cache> <new-output-folder> --workers 2` with FFmpeg and NumPy installed. The tool verifies each source, varies the timing and level of continuous tracks, blends the loop boundary and decodes each compressed master for signal checks. Listen for intelligible voices, anachronisms and intrusive transients before approval.
2. With the web host in maintenance mode, pass `--install-soundscapes <folder>/index.json` for an approved release. The installer validates metadata, file bounds, MP3 headers and hashes, and commits the pack atomically. Reinstalling the same files leaves existing entries intact. An approval withdrawal or conflicting metadata causes a rollback.
3. Use `--sound-gaps <book-id> <new-report-file>` for a local review of a published edition. This command requests no new recordings and makes no placement changes. Studio saves `sound-review-import.json` at import and a private report for the build and publication. The gap review fits two centroids from reviewed and unassigned requests within the edition. With little evidence, it uses coverage rules. An unassigned request is not a negative review.

Each approved mix has a `soundscape:v1` tag and exactly one setting, layer and time. Weather, trigger and material restrict eligibility. A `continues` tag links a loop to a previously approved recording ID. It never grants access to the earlier recording. Keep these tags out of generic automatic Foley matching. Test the browser with `python tests/browser/living_soundscape.py`.

## Staging simultaneous walkers

A version 1 sound sheet assigns approved Studio recordings to individual moments of one published edition. This leaves chapter and edition recordings in control where the author has supplied them. Store the sheet outside the source tree. Apply it with `dotnet run --project src/Numa.Web -- --apply-sound-sheet <path>`. The complete set replaces that edition’s previous sound assignments in one transaction. The command keeps readings and the story package unchanged. A new edition needs a new check against its text and digest.

The sheet carries `version`, `bookId`, `edition`, `digest` and an `events` array. Each event supplies `sceneId`, `key` and `parts`. Use the source cue and its UTF-16 offset, such as `heels:2156`. For an additional audible action or ambience, specify the exact length as a third field, such as `heels:2543:55`. The reader verifies the source span and waits for the end of the phrase. It skips an event when the text changed or the listener cannot hear it.

| Part field | Meaning |
|---|---|
| `recordingId` | Lowercase 64-character ID of an approved recording in the same Numa sound library |
| `track`, `atMs` | Walker 0, 1 or 2 and offset in milliseconds from the common onset, up to 120,000 |
| `gain`, `rate` | Relative level from 0.1 to 1 and playback speed from 0.7 to 1.3 |
| `pan`, `toPan` | Start and finish relative to the listener from −0.85 on the left to 0.85 on the right |
| `distance`, `toDistance` | Start and finish in metres, from 0.3 to 20 |
| `material` | `neutral`, `marble`, `stone`, `tile`, `concrete`, `wood`, `gravel` or `carpet` |

Use longer recordings for natural walks, with shorter contacts for turns, catches or exact counts. Within one event, up to eight parts can share the audio clock. A later clip on one track ends its preceding clip. The other tracks keep playing. A background uses one recording at time zero with its original loop or intermittent behaviour. Staged movements on the same page follow text order in ordinary reading. Cinematic mode follows narration. A missing recording leaves the original sound available. The browser bounds concurrent downloads and decoding to four.

The exact prompt, model and audio stay together in PostgreSQL. Moving the sheet alone to a different database does not transfer its recordings.

## Verification

```powershell
dotnet build Numa.slnx --no-restore -warnaserror -m:1
dotnet run --project tests/Numa.Checks --no-build -- --sound-continuity
dotnet run --project tests/Numa.Checks --no-build -- --audio
dotnet run --project tests/Numa.Checks --no-build -- --studio-review
dotnet run --project tests/Numa.Checks --no-build -- --current-edition
dotnet run --project tests/Numa.Checks --no-build -- --reader-history
python tests/browser/audio_direction.py
python tests/browser/reading_sound.py
python tests/browser/gold_rush_footsteps.py ../NumaData/books/gold-rush/3.6.0
dotnet run --project tests/Numa.Checks -- --check-sound-sheet ../NumaData/books/gold-rush/3.6.0 ../NumaData/local/gold-audio/3.6.0/performance-v1.json
dotnet run --project tests/Numa.Checks -- --foley-matching ../NumaData/books/gold-rush/3.6.0 ../NumaData/local/gold-audio/3.6.0/performance-v1.json ../NumaData/local/archives/gold-rush/published-package/3.5.2
python tests/browser/listening_options.py
python tests/browser/cinematic_reading.py
```

For publication verification use an empty disposable loopback `numa_reader_test` database with the Numa role and schema. Run `Numa.Checks --foley-publication <port> <edition-folder> <sheet-path>`, then `python tests/browser/foley_review.py <Studio.dll> <port> <edition-folder>` on that same test database. These checks use the real placement IDs with bundled test audio. They never require a provider key.

The sound continuity check exercises 240 weather and movement turns on three independent branches. The current *Nika* check covers the opening, other viewpoints and delayed consequences. The audio checks also cover the library fan and rain on the roof.
