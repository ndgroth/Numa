# Cinematic reading

The reader and Studio preview offer **Cinematic** alongside **Read aloud**. Starting it combines the selected voice, scene sounds, original instrumental music, the current illustration and speaker highlighting. **Pause** and **Resume** control speech and the accompanying audio together. **Stop** returns to the previous sound and music choices.

Visible screens turn automatically during playback. A source intervention, decision or end of passage stops progression and waits for the reader. Turning a page manually or submitting a decision cancels the performance. With voice control enabled the reader can confirm the next step aloud.

## Voice control

Select **Device** and open **Listening options → Voice control**. Allow microphone access when the browser asks. The listening indicator includes a **Mic off** button. English recognition uses the [locally installed model](prepared-speech.md#listen-back-with-local-speech-recognition) in the reader or Studio running on localhost. A short phrase of up to eight seconds goes to the local Numa process for recognition. The microphone endpoint keeps neither audio nor transcripts. Hiding the tab, leaving the reading, switching voice sources or reaching the sleep timer releases the microphone.

| Say | Result |
| --- | --- |
| “Read aloud” or “Cinematic” | Start a performance |
| “Pause” or “Resume” | Control playback |
| “Repeat that” or “Previous sentence” | Replay the current or preceding sentence |
| “Go back” or “Next page” | Move a screen within the authorized passage |
| “Read choices” | Hear the current options |
| “Choose two” or “Option two” | Hear the second option for confirmation |
| “Action check the door” | Hear a proposed custom action in an empty action field |
| “Confirm” or “Cancel” | Accept or dismiss the current proposal |
| “Stop listening” | End the performance and release the microphone |

Wait for the read-back to end. Only a separate confirmation within 18 seconds can submit the same action on the same screen. A changed option, uncertain command or cancellation clears the proposal. Branch and ending warnings may request a second confirmation. Paid prompts require manual review. Studio releases the microphone when it navigates to another document.

## Dialogue and movement

The narrator stays centered. Recorded character voices can reflect from the room and move closer or farther away. A preceding, audible description can establish a telephone, a voice through glass, an obstruction or which side of the listener a person occupies. A visible house-system label can establish a loudspeaker. Placement follows the words already read, with a neutral fallback where the position is unknown. Speech remains audible with scene effects muted. Browser-native voices play through the operating system.

The local library includes two takes each for an intake of breath, a swallow, a sigh, clothing movement, a chair shifting and footsteps stopping. These cues need a physical event in the passage. The scene director filters recollections, dialogue, hypothetical actions and common figurative phrases.

The optional `take` on a directed speech span selects an alternate performance by the same actor. Use 1 for restrained, 2 for brisk, 3 for tentative and 4 for deliberate. The actor and words remain stable when replaying the same reading. A scene's `narratedQuotes` lists UTF-16 starts for written, imagined or unidentified quotations that should remain with the narrator. The private evidence register checks their hashes along with the actor assignments.

## Listening options

- Choose **Playback speed** from 0.75× to 1.5×. A change during narration takes effect on the next clip. **Sleep timer** stops playback after 5, 15, 30, 45 or 60 minutes.
- Enable **Highlight the current sentence** to follow the voice on screen. Audio without exact word timings uses estimates. A saved position belongs to this reading and passage in this browser. Press **Read aloud** or **Cinematic** to continue at the saved sentence, or turn off **Resume at the saved sentence** before starting. Manual page turns take precedence over a saved position.
- For a larger illustration, open **Aa** in the reader and select **Cinematic** under **Layout**. This changes the layout independently of playback.

- **Previous sentence** returns to the preceding sentence during playback, even across a screen break in the same passage. The reader remembers the current sentence locally. Clear **Resume at the saved sentence** to start from the displayed page. A different passage or revision has its own listening position.
- **Playback speed** ranges from 0.75× to 1.5×. The next voice clip uses the new speed. The player stretches local recordings to preserve pitch while the instrumental score and ambient sounds keep their natural timing.
- **Read choices aloud** speaks the available labels in a device voice when you reach a decision. It does this even when the story uses a cloud voice. The player waits for your selection.
- **Background playback** keeps listening active on tab changes for this tab session. On supporting devices you can pause, resume, stop or replay from media controls. A browser or operating system may still suspend a locked device. Without this option, hiding the page stops the performance.
- **Headphone spatial audio** enables binaural rendering of positioned recordings. The browser remembers this setting. Switch it off for conventional stereo. Unpositioned recordings retain their original image.
- **Background audio** selects sound effects, music, or both. The choice applies immediately and stays on this device for later readings and cinematic playback. Adjust the score with **Music volume**. The speaker button can still mute scene sounds.
- **Prepare locally** starts off. It allows one additional device voice clip of up to 170 UTF-16 units, including the first clip on the next screen of the current authorized segment. The player verifies the text and voice again after the page changes. It may also prepare one local sound plan, one bundled recording up to 2 MiB and an already-loaded portrait. Browsers requesting reduced data skip this preparation.
- The **OpenRouter** voice option remains a separate choice. Only a chunk ready to play can use this paid service. Neither local preparation nor cinematic sound selection starts a paid request. Normal scene sound playback retains its configured provider policy.

The instrumental score uses a [bank of 13 locally generated samples](../scripts/chamber-samples.py) and can fall back to Web Audio synthesis. The book and theme determine the recurring tune. The chapter and previous visible choice vary the accompaniment. A disclosed speaker can introduce a short musical response. The score leaves several beats of silence between phrases and comes to rest during a long wait. New harmonies fade in over the previous phrase.

Room changes, doors and windows follow events in the visible text. The next screen inherits the most recent acoustic setting within the authorized passage. During Cinematic playback a room change, alarm or silence takes effect when the voice reaches the corresponding words. Quoted and remembered locations do not move the listener.

The player measures the quiet edges of each recording. It retains breaths, internal pauses and quiet consonants, then adjusts the space between clips for the speaker, punctuation and delivery. A tired reply gets a longer pause than a curt answer. The same voice carries a little of its previous intensity, fatigue and confidence into the next exchange. With **Prepare locally** on, a prepared interrupting voice can overlap the end of another actor's line. Late, native and paid requests play in sequence.

The mixer measures the active parts of each clip, preserves headroom for peaks and lowers music and ambience for speech. It gives the softest deliveries more room, then brings the background back gradually. Halls have longer reflections than furnished rooms. An audible outdoor sound can lose high frequencies through glass. Spatial directions and changes to doors or windows affect existing sources within the viewpoint's hearing.

The local library includes the refrigerator motor, ice falling into a bin and water in pipes. These short recordings follow evidence of an audible event. Simply mentioning a kitchen leaves them quiet. [Household sound synthesis](../scripts/household-sounds.py) reproduces the four MP3 files.

In Cinematic, the player prepares a short effect on the current page before its cue. Browser speech uses native word events where possible. If a browser supplies none, cues finish releasing at the end of the current excerpt. Neural recordings have no word timestamps. Playback estimates onsets within each short clip using its measured speech interval, nearby gaps, pronunciation, punctuation and playback rate. Suspending the audio clock also suspends cue progress.

## Casting and reviewing a book

The [offline production command](prepared-speech.md) shares the reader's speech planner. A prepared take matches the exact spoken text, performance and renderer. Local playback can still synthesize an unprepared passage or a new turn.

In a format 5 or later character's `readingVoice`, an optional `casting` number from 1 to 65535 selects a repeatable voice in that book. `register` runs from 0 to 100 and controls the balance of low and high voices. Supply `changes` in increasing chapter order to change register while retaining the actor. A journal entry uses its own chapter. For example, an author could write the following direction.

```json
{"readingVoice":{"locale":"en-US","age":"adult","range":"neutral","casting":31,"register":40,"delivery":"measured","changes":[{"chapter":8,"register":55}]}}
```

In `book.json`, an optional `pronunciations` object accepts up to 512 case-sensitive single words with short letter or hyphen respellings. For example, `{"Keane":"Keen"}` changes the spoken copy only. The reader sends the speech provider just the resulting excerpt and its current performance profile. Directed dialogue can use `embarrassed`, `angry`, `exhausted` or `authoritative` in addition to the [standard deliveries](adaptive-media.md).

On disk, a private `authoring/sound-cues.json` with `verifyEvidence` enabled binds each cue to a verbatim excerpt and each dialogue span to a SHA-256 hash of its UTF-8 text. Positions count UTF-16 units. Validation checks both record sets before publication. Review any unmatched or changed line. For Gold Rush see the [edition guide](../../NumaData/books/gold-rush/2.5.6/AUTHORING.md).

Existing editions use visible prose, acknowledged story arcs and current conditions. A format 12 scene can specify a recurring musical theme inside [its media directions](adaptive-media.md). For example, two distant scenes can both carry the same theme while their moods differ.

```json
{ "music": { "theme": "return", "mood": "wistful", "tension": 0.35 } }
```

The allowed moods are `still`, `warm`, `wistful`, `uneasy` and `urgent`. Tension ranges from 0 to 1. Theme IDs use up to 64 ASCII letters, digits, underscores or hyphens. The browser receives numeric tune and colour choices, mood and tension. A prepared mood cannot reveal the end of a section before a source decision.

## Continuity for newly illustrated builds

Studio applies visible character details, local placements and named possessions to illustrations for that scene. It leaves out identifiable figures in scenes with uncertain identities or unavailable sight. On long books the same establishing view can serve multiple passages until a declared change to the place or visible props. Character-specific panels remain tied to their own chapter and cast.

For precise changes, an editor can add a version 2 `appearance.json` beside the project's `source.json` and `media-cache` folder. This is separate from the public package format. Version 1 appearance registers remain supported. An excerpt of a version 2 register follows. Replace the hash placeholders with actual SHA-256 values.

```json
{
  "version": 2,
  "sha256": "<source hash>",
  "direction": "Watercolours on rough paper.",
  "cover": "A clock hanging above the landing.",
  "characters": [],
  "stages": [],
  "states": [
    {
      "kind": "identity", "subject": "keeper", "fromChapter": 1, "toChapter": 8,
      "brief": "Keep the approved proportions throughout.",
      "reference": "keeper.jpg", "referenceSha256": "<approved JPEG hash>",
      "evidence": [{ "paragraphId": "p1", "quote": "The keeper stood at the door." }]
    },
    {
      "kind": "wardrobe", "subject": "keeper", "fromChapter": 3, "toChapter": 5,
      "brief": "The coat is green.",
      "evidence": [{ "paragraphId": "p27", "quote": "the green coat" }]
    }
  ]
}
```

Use the stable cast ID for `identity`, `appearance` and `wardrobe`. Use the item ID for `prop`, and the place ID or the exact location when no ID exists for `place`. The identity spans the character's appearances. Date physical and wardrobe changes separately. Each range needs a matching subject and exact manuscript evidence available by the first chapter of that range. Ranges for the same subject and kind cannot overlap.

An optional approved identity JPEG belongs in the project's `approved-art` folder. The same approved bytes guide both the portrait and later scene panels. Studio checks the JPEG and hash before processing and verifies the bytes again before use. Otherwise it uses the newly prepared portrait as the identity reference for later panels. It separates conflicting looks and splits contact sheets before a fifth reference would be lost. This may require additional sheets in a new illustrated build. Pass the media directory to `StudioIllustrator.Plan` to include the register in the estimate.

The private `authoring/illustrations.json` records each cell, source states, portrait fingerprints, output SHA-256 and whether an editor's replacement was used. A changed visual brief, citation or reference changes the approval key. An approved replacement belongs at `media-cache/approved/<sheetKey>-<cell>.jpg` with its matching `.jpg.sha256` file. A reviewer still needs to inspect likeness and continuity. The software verifies source references and bytes and cannot judge the painted result. A game-state-dependent alternative for an individual reading uses the separate [reviewed image rules](adaptive-media.md).

## Offline verification

The [C# fixture](../tests/Numa.Checks/Media/Presentation/CinematicReadingChecks.cs) uses blank cached sheets and blocks network access. The browser tests exercise real Web Audio and scripted speech on both reading surfaces.

```powershell
python tests/browser/cinematic_reading.py
python tests/browser/audio_direction.py
dotnet run --project tests/Numa.Checks -- --audio
python tests/browser/reading_sound.py
python tests/browser/read_aloud.py
node tests/browser/reading_voices.mjs
node --test tests/browser/speech_performance.mjs
python tests/browser/listening_options.py
python tests/browser/audio_transport.py
python tests/browser/voice_commands.py
node --test tests/browser/actor_positions.mjs
```

With the local Studio preview and Gold Rush available, `python tests/browser/cinematic_local.py` opens a fresh preview and verifies a real device recording, timed cues, pause, resume, headphone playback and stop. It blocks cloud speech, online recording searches and paid enrichment.

Run `python tests/browser/voice_commands_local.py` for the microphone path. The fixture supplies locally synthesized English commands through a virtual audio stream, uses the installed recognizer and checks that cancellation preserves the page and confirmation turns it once. It never requests microphone hardware.
