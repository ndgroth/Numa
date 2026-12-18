# Prepare and review local speech

The **Device** voice source in the reader and Studio checks for a prepared recording before starting local speech synthesis. The authoring command uses the published package files, the reader’s own dialogue assignments and pronunciation rules, and the installed Kokoro voices. It runs offline and leaves PostgreSQL and the live reader untouched. Choosing **OpenRouter** in the reader still requests cloud speech.

## Prepare a scene

Run from the Numa solution directory with .NET 11 and Node.js 24 installed. The [voice installer](../scripts/Install-ReadingVoices.ps1) sets up the local model once. The command accepts an absolute edition path or one relative to the solution.

```powershell
$edition = '../NumaData/books/gold-rush/2.5.6'
dotnet run --project src/Numa.Web -- --prepare-speech $edition --scene arrival --list
dotnet run --project src/Numa.Web --no-build -- --prepare-speech $edition --scene arrival --limit 8
dotnet run --project src/Numa.Web --no-build -- --prepare-speech $edition --chapter 45
```

A scene filter selects one opening. A chapter filter includes its different viewpoints. Omit both to prepare the fixed openings throughout the edition. Start with a short batch to measure speed and storage on this machine. Press Ctrl+C to stop between or during takes. Running the command again skips completed takes. The limit counts new recordings, or entries shown when listing.

The command processes the same speech chunks as the reader. A paragraph containing a quotation followed by a speech tag can use both the actor’s voice and the narrator’s. Page breaks, changed conditions, branches and improvised lines can produce different chunks. The reader synthesizes those on demand. A missing or unreadable file also falls back to local synthesis and then to an available browser voice.

## Prepare a long book

The chapter runner uses the existing local voice library. Each worker handles one chapter at a time and skips completed takes. Run it from the Numa root after building the reader.

```powershell
python scripts/produce-speech.py ../NumaData/books/gold-rush/2.5.6 --plan
python scripts/produce-speech.py ../NumaData/books/gold-rush/2.5.6 --workers 2 --listen-back
```

The runner accepts one to four workers. It runs at below-normal priority on Windows. The same command resumes interrupted work. The Gold Rush progress page is `../NumaData/local/speech-production/gold-rush-2.5.6/progress.html`. Its folder also holds per-chapter logs and a JSON summary. Creating a file named `pause` in that folder lets active chapters finish before the runner exits. Remove that marker before resuming. Leave the edition files in place during a run.

The runner refreshes the private listening queue roughly every 30 minutes and when the batch finishes. It leaves reviewed recordings in place. A fixed take that occurs in several routes counts once. Dynamic turns, smaller page fragments and revised performance directions may still require synthesis at playback.

With `--listen-back`, an additional local worker transcribes each completed chapter, checks it against the spoken text and prepares one retry for likely errors. The progress page links to each completed chapter review. The final listening report combines the retained transcripts and candidate recordings. Run the recognizer installer below before using this option.

## Review names and pronunciations

For a local review of cast names and the remaining glossary entries, use the commands below. The separate build output lets the installed reader keep playing during review.

```powershell
dotnet build src/Numa.Web/Numa.Web.csproj -warnaserror -p:OutputPath=bin/VoiceFinal/
dotnet src/Numa.Web/bin/VoiceFinal/Numa.Web.dll --prepare-speech $edition --names
```

The narrator reads the names using the same dictionary as the reader. Open the reported HTML sheet to mark approvals or request retakes and export your decisions. A changed pronunciation gives the affected lines new recording keys. Unchanged lines still reuse their recordings. Confirm medical and place names by listening before approving.

## Audition a voice

```powershell
dotnet run --project src/Numa.Web --no-build -- --prepare-speech $edition --samples
dotnet run --project src/Numa.Web --no-build -- --prepare-speech $edition --samples --role protagonist --chapter 45
```

Use `--role source-narrator` for narration alone. The chapter selects the applicable voice register. Supply `--sample-text` with a quoted sentence of up to 120 characters to check pronunciation in the book’s language. The output shows each role and a playable WAV path. Listen before approving a casting choice. The command does not assign editorial approval.

### Review the cast offline

Open the HTML file printed by the command in a browser. For the full Chapter 1 cast it is `../NumaData/local/reading-voices/gold-rush-2.5.6-chapter-1.html`. Use the player beside each name and choose **Approved** or **Retake**. Ready voices begin **Unreviewed**. Pending voices have no decision until their recordings are ready. Playing one voice pauses the previous one.

The sheet uses local WAVs via relative paths. Keep the adjacent `performances` folder with it. When available, browser storage remembers decisions by book, role and the SHA-256 of the audio. Use **Download review JSON** for a durable copy with the exact recording hashes. A review does not modify the book or its voice settings.

After replacing takes, close open sheets and refresh the full review with the following command. It reads existing recordings without synthesizing missing ones. A changed recording starts unreviewed. A filtered role, a custom phrase or a partial run writes a separate sheet and leaves the full list intact.

```powershell
dotnet run --project src/Numa.Web --no-build -- --prepare-speech $edition --samples --list --chapter 1
```

The offline Playwright check runs with `python tests/browser/audition_sheet.py`. Add a generated sheet path to verify its audio files and hashes as well.

## Audit a prepared edition

The full unfiltered production command automatically checks the recorded takes. To review a production in progress or to repeat the checks after replacing audio, run the audit independently. These commands do not synthesize takes or change existing audio.

```powershell
dotnet run --project src/Numa.Web --no-build -- --prepare-speech $edition --audit
dotnet run --project src/Numa.Web --no-build -- --prepare-speech $edition --audit --chapter 45
```

Open `../NumaData/local/reading-voices/gold-rush-2.5.6-speech-audit.html` to listen. The adjacent JSON file contains the same measurements, recording digests and route references. Both are private editorial files and contain spoken book text. A chapter, scene or limit filter writes a separate report. Rerunning the audit updates the snapshot for that selection.

**Needs listening** shows recordings with a technical warning or a pronunciation to check. Filter by issue or chapter and search by words, voice, scene or key. Each recording appears once, with all the places that use it. The counts distinguish these unique recordings from occurrences in the text. A missing recording may still be in the rendering queue. A malformed or unreadable WAV is listed separately.

- **Silence and clipping.** The meter checks 10 ms frames and rejects isolated clicks when estimating the start and end of speech. It flags a lead-in over 600 ms, a tail over 1.1 seconds and an internal gap over 900 ms. Quiet and hesitant performances have wider margins, as do internal pauses around an ellipsis. Several consecutive full-scale samples raise a clipping warning. Isolated peaks are identified separately.
- **Level and timing.** The meter measures active RMS in dBFS before playback effects. It compares recordings with the same voice, register, language and delivery when at least eight suitable takes are available. The comparison uses medians and allows more variation for diverse material. A difference greater than 6 dB or a large change in predicted phonemes per active second can indicate an outlier.
- **Pronunciation.** The audit uses the local English phonemizer to check the model’s planned input, including names with respellings. It samples cast names, unfamiliar proper nouns and different predicted pronunciations for review. It checks unsupported symbols against the installed model vocabulary when available. The report lists unused dictionary entries in the selected material. Other languages still receive acoustic checks and name sampling. The audit cannot verify the words that were actually spoken. Listen before deciding to change a pronunciation or record another take.

New local renders with peaks at or above 96% of full scale receive a single gain adjustment to leave 1 dB of headroom before PCM conversion. Quieter material keeps its original level. Existing recordings and imported replacements remain unchanged.

Choose **Checked** or **Retake**, then **Download decisions** to save an editorial record. Decisions refer to exact recording hashes. They do not modify audio or approve a publication. The offline browser check accepts the generated HTML path.

```powershell
python tests/browser/speech_audit.py ../NumaData/local/reading-voices/gold-rush-2.5.6-speech-audit.html
```

## Listen back with local speech recognition

The optional listening pass uses the [quantized English Wav2Vec2 model](https://huggingface.co/Xenova/wav2vec2-base-960h) and [the model’s 16 kHz audio format](https://huggingface.co/facebook/wav2vec2-base-960h). The installer downloads a pinned model, verifies its SHA-256 and stores it under `../NumaData/local/reading-voices/recognition`. The reader and the batch use Numa’s existing ONNX runtime. The recognition step stays on this computer. It sends no speech or text to a service.

```powershell
pwsh -File scripts/Install-SpeechRecognition.ps1
dotnet run --project src/Numa.Web -- --prepare-speech $edition --listen-back --scene arrival --limit 8 --retry 1
dotnet run --project src/Numa.Web --no-build -- --prepare-speech $edition --listen-back --retry 1
```

The second listening command covers the full edition. It skips missing audio and lists unrecognized or unreadable recordings separately. A stopped job can resume by running the same command. Completed transcripts are private files indexed by the recording’s SHA-256 and recognizer version. They are reused across routes. A changed WAV gets a new transcript. Retry candidates are also reused. Run again when production completes to include recordings that were still pending.

Open `../NumaData/local/reading-voices/gold-rush-2.5.6-speech-audit-listen-back.html` for the whole edition. The adjacent JSON file contains the same results. The command accepts the usual chapter, scene and limit filters, each writing a separate report. The pass compares the exact words requested from speech synthesis, including respellings, with an independent transcription of the audio. Word alignment ignores case and punctuation. It retains differences that sound or look alike and flags possible omissions, repetitions, unexpected words and pronunciation changes. Letter confidence cannot establish that a line was spoken correctly. In particular, a name, number or contraction can be misheard. Use **All transcript differences** for the complete comparison.

Omit `--retry` for recognition only. Set it to 1, 2 or 3 for a bounded number of new readings of suspect clips. Candidates preserve the original cast, delivery and directed take. They vary pace and can try natural casing for long capitalized words. The command transcribes and measures each alternative before recommending one for review. It flags a closer result only when no acoustic warnings remain and substantial word differences decrease, or an otherwise matching take resolves likely clipping.

Under **With alternative recordings**, expand a candidate to hear it against its original. The relative path starts at `../NumaData/local/reading-voices`. The listening pass never replaces a playing recording. Newly imported takes are marked by audio digest and skipped for automatic retakes. Older recordings without import markers are also protected because every candidate goes in a separate `retakes` folder. Use the explicit replacement command below only for a reviewed choice. Keep the transcripts and retakes private alongside the audit report.

## Replace a take

Run the list command for the scene. Each row gives the status, chapter, scene, numbered block and chunk, speaker and full WAV path. The file name without `.wav` is the 64-character take key. A change to the spoken words, voice, delivery, register or renderer creates a new key. Repeated identical performances share a recording, including when two routes use the same material.

Use a 24 kHz mono 16-bit PCM WAV with a standard 44-byte header, no extra metadata and at most 60 seconds of sound. FFmpeg can prepare a reviewed recording. These commands replace a take or restore the synthesized version. Run the restore command only to discard that replacement.

```powershell
$key = [IO.Path]::GetFileNameWithoutExtension($listedWavePath)
ffmpeg -i local/reviewed.wav -ac 1 -ar 24000 -c:a pcm_s16le -bitexact -map_metadata -1 local/take.wav
dotnet run --project src/Numa.Web --no-build -- --prepare-speech $edition --scene arrival --replace $key local/take.wav
```

```powershell
dotnet run --project src/Numa.Web --no-build -- --prepare-speech $edition --scene arrival --refresh $key
```

Both commands verify that the key belongs to the selected material. They replace only the requested recording after the new file passes validation. A playing or already buffered chunk keeps its original audio until the next request.

## Storage

The 8 GiB library in `../NumaData/local/reading-voices/performances` contains audio named by SHA-256, with no sidecar transcript. Each minute of mono PCM uses about 2.75 MiB. Keep this directory private because the files contain spoken book passages. The ordinary reader can look up an exact request only. It never writes private reading text or newly generated dialogue to the library. You can copy reviewed takes to another Numa workstation under the same relative directory. A matching recording plays without the model installed.
