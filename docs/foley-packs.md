# Local sound packs

In Book Studio, open **Foley → Local packs**. Search by description, filename, category or UCS identifier. For example, try WATRWave, FEETHmn or rain without thunder. Filter for long recordings, marked loops, detected excerpts or classifications to check. A suggested category is an inference from the source library or description. A supplied category comes from iXML or the filename. The offline UCS 8.2.1 table includes the canonical category, subcategory and CatID.

**Conversion history by archive** shows the last conversion time, source count, excerpt count and storage sizes. The status above it reports database sync separately. The local view and audio previews work without a PostgreSQL connection. Open Foley from a manuscript to assign a clip to a cue for the whole draft or a chapter. Review the full source alongside a detected excerpt before assigning it. Publication is a separate action.

## Build or repair the cache

Run these commands from the repository root with Python 3.11 or newer, NumPy and FFmpeg on PATH.

~~~powershell
python scripts/Import-Foley.py
python scripts/Import-Foley.py --reindex
~~~

The first command verifies registered archives and individual audio files in the external Numa data root. It converts missing or damaged sources and updates the index. The second command refreshes metadata only. Use it after changes to the classifier. Restart Studio after updating the catalogue. The defaults include the two original CC0 releases, the five parts of the 2026 Sonniss GDC bundle and the source collections in `local/sound-sources`. Extracted copies, low quality duplicates and unfinished review previews are outside those registrations. See [Register a Foley ZIP](foley-registration.md) to add your own packs, apply tags, extend UCS hints and add manuscript triggers to a published installation.

Original ZIPs are read-only. The ignored local/foley-cache directory stores 48 kHz, 192 kb/s stereo playback copies, the catalogue and one conversion record per archive SHA-256. Each record links the ZIP member name, CRC, source size, conversion time, audio profile, segment boundaries and output SHA-256. A repeat run verifies each MP3 before reusing it. Interrupted runs resume at the last checkpoint. The catalogue changes only after every release is indexed. Do not commit the cache, ZIPs or licensed recordings.

A full recording lasts up to 15 minutes. A draft can contain 64 recordings, up to 24 MiB each and 64 MiB overall. Timed foreground performance cues and generated requests retain their shorter limits. Longer clips work as background audio. The reader crossfades ambience at the loop point. Playback copies do not preserve multichannel spatial layouts. Use the original archives for production masters.

## PostgreSQL and reuse

On startup, Studio synchronizes the installed packs with the local Numa development database. To sync without starting the web server, run the following command against the running local cluster.

~~~powershell
dotnet run --project src/Numa.BookStudio --no-launch-profile -- --sync-foley-packs
~~~

Studio reads metadata from `numa_reader.local_foley_recordings` and loads a verified MP3 on demand. A shared entry points at the existing CC0 recording. A local-only entry stores its audio privately. The transaction covers both groups. Repeat runs preserve approvals and manually edited tags and skip unchanged audio. The catalogue can reopen from PostgreSQL without a disk cache. If the database is unavailable at startup, Studio can use the disk cache.

Automatic editorial builds can use approved CC0 recordings across titles. Source, timing, material and loop rules control matching. Detected excerpts need review before automatic reuse. To audition candidates for an unassigned chapter cue, open a prepared manuscript in Studio, choose **Foley**, select **Local packs** and choose **Matches for this draft**. Check the chapter and cue before assigning. A chapter assignment affects every occurrence of that cue in that chapter.

Sonniss, the CC BY horse recordings and privately registered packs stay out of shared playback and semantic search. Studio can preview and assign them locally after editorial confirmation. Check **Source recording** for credit information. Keep standalone assets private and consult the [GDC licence](https://sonniss.com/gdc-bundle-license/) before distributing a production.

## Search by meaning

With semantic recall enabled, Studio uses a [registered local embedding model](model-manager.md) and PostgreSQL with pgvector. Sync indexes only the keywords and titles of verified shared CC0 recordings. No MP3s enter the embedding model. Identical descriptions share one vector. The seven-day cache is keyed by model, dimensions and description hash. A repeat sync fills missing or expired entries in batches.

Choose **By meaning (CC0)** under **Show** in Local packs and enter a description such as "turning the pages of a novel". The search returns the nearest descriptions within the selected library and UCS category, up to 30. Exclusions such as "without thunder" still filter candidates. **All clips** searches titles, tags, filenames and UCS fields across every local pack. **Rank by meaning** in Shared recordings reranks a shortlist of keyword matches.

### Automatic placement

In the local development library, set `Numa:Ai:SemanticRecall:Enabled` to `true` to let editorial preparation use local embeddings for unfilled cues. Each pass checks the current inventory, groups identical requests and looks up at most 256 distinct non-vocal descriptions. The query contains the sound description. The embedding model does not need the manuscript, character biographies or audio files for this step. Published performances play without the model server or the pack index.

Candidates must pass the approval, source, action, material, setting, duration and loop checks. A cosine similarity of at least 0.5 can decide between compatible recordings close to the best metadata score. Similar takes can rotate. Missing or stale vectors and an unavailable model leave the ordinary metadata matcher in control. Run preparation again after syncing a library to find new matches for open cues. Previously assigned and pending performances are preserved.
