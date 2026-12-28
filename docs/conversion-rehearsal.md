# Conversion and publication checks

## What the December 17 trial showed

The *Nika* trial verified 477 placements for 469 distinct images on three separate runs. A second novel produced nine playable routes and two additional endings before any manual editing. Readers can still finish the original novel or take either character's usual route.

The source was the ten chapters of Robert Louis Stevenson's *The Strange Case of Dr. Jekyll and Mr. Hyde* from [Project Gutenberg, ebook 43](https://www.gutenberg.org/ebooks/43). The trial used Markdown headings and omitted the archive wrapper and contents list. No prepared profiles, approved artwork or provider calls were supplied. The trial manuscript had SHA-256 `CF87B5A3C1AE0063B845C9285C3B62F507844CA0C19F5CD59554B474F0903D2C`.

| Measure | Automatic conversion | Separate wording trial |
|---|---:|---:|
| Source chapters preserved | 10/10 | 10/10 |
| Completed routes | 9 | 9 |
| Scenes visited on the principal routes | 35 | 35 |
| Later responses played after reload and absent on the bypass | 2 | 2 |
| Distinct alternate endings reached and reloaded | 2 | 2 |
| Priority findings from the automatic scan | 0 | 0 |
| Edited decision and response pairs | 0 | 2 |

Two of eleven paired checks ended differently. The other nine found no difference in the ending. Each pair compares choices from the same starting point. Multiple checks can come from one route.

| Viewpoint | Earlier choice | Opportunity in chapter 6 | New ending |
|---|---|---|---|
| Poole | Admit Mr. Utterson in chapter 2 and promise only to ask | Reconsider the refusal of visitors and let him through | In *The exception*, Poole surrenders the key after the interview. Utterson holds the door for him on his way out. |
| Jekyll | Withhold his grounds for certainty in chapter 5 | Review what his letter reveals and enclose a signed account | In *The second sheet*, three people arrive with marked copies. Jekyll invites them in to hear the rest. |

These are proposed fictional continuations, separate from Stevenson's prose. The converter recognizes two patterns in attributed English dialogue and requires a later passage from the same speaker. The trial establishes that these two patterns work here. Other books and other kinds of decisions need separate evaluation.

The [playtest](../src/Numa.BookProcessing/Playtesting/EditionPlaytest.cs) follows the same onward action on both paths, excludes reader controls, reloads the changed reading and plays the response. It checks that skipping the earlier decision blocks the new ending. It then verifies two distinct final scenes with different closing text for the same viewpoint. The test looks up to 16 steps ahead, with up to four comparisons per opening and 64 per edition. Once a new ending is reached, it follows the original route for up to 64 further turns. A missing difference within those limits is inconclusive.

The unedited run reached the first chapter in 1.38 seconds on this computer. The repeat matched the draft, book and world hashes. The scan raised five possible missing people, 26 setting findings and 62 possible missing rules. These require judgment. No images were supplied for placement. There were no provider suggestions to reject.

The wording trial changed Poole's welcome in chapter 2 and Jekyll's refusal to give his reasons in chapter 5, plus their linked responses in chapter 6. Both pairs were retained after re-import. This amounts to 0.2 deliberately edited pairs per chapter in a test copy. It does not estimate the number of changes a human editor would request. The trial did not change the source manuscript or any published edition.

## Repeating the checks

Run these commands from the solution directory after building Debug. Set `$source`, `$title` and `$authorName` to an external manuscript and its bibliographic details.

```powershell
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
$author = 'src/Numa.Author/bin/Debug/net11.0/Numa.Author.dll'
dotnet $checks --editorial-review
dotnet $checks --import-rehearsal
dotnet $author rehearse $source $title $authorName
```

The [rehearsal](../src/Numa.BookProcessing/Import/ConversionRehearsal.cs) imports the manuscript twice in separate temporary folders. It checks every chapter against the normalized imported text, including paragraph breaks. It prints aggregate JSON and removes its temporary editions. It disables OCR. A mismatched repeat or an invalid package fails the command.

The [project trial](../tests/Numa.Checks/BookProcessing/Import/ImportRehearsalChecks.cs) uses the independent 13-chapter *The Pier* project in `NumaData/tests/Numa.Checks/Fixtures/dock-study`. Set `NUMA_TEST_FIXTURES` to change the external fixture root. It reopens a temporary Studio workspace after a cancelled batch and uses deterministic offline responses for the chapter cache. These responses stay separate from the playable source routes. It compares all three builds and checks the approved cover, cast profiles, section reuse and playable opening. Use `--current-edition` to inspect the existing published *Nika* edition.

To run independent checks against one isolated build, use `-CheckGroup` with a comma-separated list. The launcher runs each switch separately and reports all failing groups at the end. Use `-CheckArguments` for one command that needs additional arguments.

```powershell
pwsh -File scripts/Test-Isolated.ps1 -CheckGroup '--literary-specialists,--editorial-direction,--import-rehearsal'
```

### Where inset placement comes from

The Markdown master contains the words the reader sees. The [project importer](../src/Numa.BookProcessing/Import/BookProjectImporter.cs) follows the artwork index to `artwork/inset-placements.json`. The register's SHA-256 matches the master. All 256 main-story cues occur on their recorded lines and exactly once in their chapters. The line number identifies the paragraph for editorial review. Studio matches the exact `afterText` phrase in the imported chapter, allowing changes to whitespace and soft hyphens. Import the whole project to retain these instructions.

The 120 photos that originally failed belong exclusively to alternate viewpoints. They have a blank `sourceLine` and an explicit scene ID. Their paragraphs are in the project's illustrated reading export. [Studio](../src/Numa.BookProcessing/Workspace/ApprovedArtwork.Routes.cs) checks the passages against the newest local authoring package under `NumaData/books/<book-id>` (3.0.7 in this trial). Its manuscript hash must match. Studio restores 65 complete authored routes alongside 56 generated routes, giving 121 opening choices. A profile-only edit retains the illustrated references when the manuscript is unchanged.

Eight main-story images have an additional `alsoShow` instruction. Each names a second scene and a separate phrase. Studio stores the image once and checks each placement independently. An absent scene or ambiguous cue leaves that placement open for review.

| Nika trial | Seconds to playable source | Chapters prepared | Opening choices | Unresolved placements |
|---|---:|---:|---:|---:|
| Clean | 21.77 | 93 | 121 | 0 of 477 |
| Resumed after six cached chapters | 22.22 | 87 | 121 | 0 of 477 |
| One profile note revised | 16.11 | 6 | 121 | 0 of 477 |

All three runs matched on cast identities, citations, chapter results, routes, world data and artwork assignments. The [artwork checks](../tests/Numa.Checks/BookProcessing/Import/BookProjectImportChecks.cs) verified 93 chapter plates, 256 main-story placements and 128 alternate-viewpoint placements against the original files. The test followed the routes through the story engine, checked the description and side of each inset, and verified that the reader showed it once at the end of its cue. These temporary conversions leave the published catalogue and saved readings unchanged.

## Package checks

The [readiness check](../src/Numa.BookProcessing/Editions/PublicationReadiness.cs) opens one edition folder directly. It validates the catalogue and referenced media with the reader's loader, enters each opening, checks the suggested actions, and counts shared stories. A fingerprint pins the reading digest and effective catalogue metadata. Use the fingerprint from a previous check to detect subsequent changes.

```powershell
$result = dotnet $author readiness $editionDirectory | ConvertFrom-Json
if ($LASTEXITCODE) { throw 'The package failed its technical checks.' }
dotnet $author readiness $editionDirectory $result.Fingerprint --require-review
```

By default the exit status covers technical checks only. Strict mode also requires a playtest for the current book and world hashes, coverage of the openings, zero reported priority findings and zero reported failed artwork placements. Missing or stale evidence leaves the check open. This command never publishes. Live relationship review, editorial approval, reader testing and the [database release checks](release-gate.md) remain separate.

| Local package | Openings checked | Referenced images | Shared stories |
|---|---:|---:|---:|
| Nika 3.0.7 | 228 | 555 | 1 |
| War and Peace 1.3.1 | 122 | 192 | 0 |
| Tom Sawyer 1.4.2 | 19 | 51 | 1 |
| The Last Beacon 1.2.1 | 1 | 3 | 1 |

The four packages passed the technical checks. None supplied a current digest-bound playtest. The scale test used 1,190 scenes in *War and Peace*, including 28 cast records with aliases. The short regression used five scenes in *The Last Beacon*. These results apply to the local folders inspected, independently of the PostgreSQL catalogue.
