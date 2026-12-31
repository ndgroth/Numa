# Numa Decision Systems engineering requirements

For the Nika edition, also apply the [Nika project instructions](../NumaData/Books/Book00Nika/AuthorGuidance.md) in the [book project](../NumaData/Books/Book00Nika/index.md).

These rules apply to the reader, story engine, provider integrations, data packages, database tooling and authoring tools.

Nika is an example. Implement new behavior and fixes in shared code for arbitrary books, characters and situations. Keep authored prose, names, chapter references, portraits and story-specific decisions in edition data. Verify shared behavior with an unrelated book or independent fixture as well as Nika.

Use the latest authored *Nika* edition as the primary playtest for reader and Book Studio changes. Exercise its opening, alternate viewpoints, and later consequences as applicable. Use other books for additional coverage of different genres, lengths and casts. Keep book-specific content in the edition and test selection in development configuration.

## Numa branding

- Use the white Numa symbol and wordmark directly on the dark translucent navigation bar. Keep the original navy and red logo on light surfaces.

## Trailer and reading intro music

Every score must make the reader want to enter the story and change what happens. Write two original, recognizable themes for each book.

- **The story’s theme** carries the atmosphere and character of the original work, including its danger, romance, tragedy or humour. Let the listener feel what is at stake.
- **The reader’s theme** carries hope, courage, determination, curiosity and the possibility of a different future. Give it a new melody and sound for every book. Introduce it as a fragile idea that the story can almost overwhelm. Let it return with greater strength, gather instruments and eventually lead the full ensemble.

Give the reader’s theme its strongest statement at a moment when a choice could matter. Even in horror or tragedy, let the audience hear what winning, saving someone or finding freedom might feel like. Preserve uncertainty about the outcome. A luminous line rising over dark harmony can convey transcendence while the threat remains.

Build the score in distinct movements. Hook the listener in the opening seconds and change the **perceived pace** often. Even over a steady pulse, vary instrumentation, note density, harmony, phrasing, register and articulation. Let a broad melody soar over racing figures, break the pulse for a breath, then bring it back transformed. Earn the majestic passages through the intimacy, restraint, tension and surprise that precede them.

Use a hybrid palette specific to the book. Combine orchestral writing with distinctive acoustic instruments, electronic rhythms, synth bass, processed textures or wordless choral colours as the story warrants. Use runs, trills, swells, rhythmic breaks and silence to mark discoveries, reversals and decisions. Leave room for the music to lead between spoken lines and for key dialogue and sounds to land in the clear.

Record both themes, their development and the timed changes of pace in the book’s score brief. Listen through the music alone and the complete narrated trailer. Check that the reader’s theme emerges clearly, the emotional peak feels earned and the words remain intelligible. On promotion, verify the reader mix, music masters, captioned preview, source recordings, cue sheet and media hashes together.

## Shared design system

Apply the [unified UX brief](docs/unified-ux-prompt.md) to all user-facing work in the reader, Book Studio and supporting tools. Include startup and recovery screens, generated reports, overlays and media controls inside Shadow DOM. For a scoped change, follow the relevant design and verification rules within that scope. Run the full migration only when requested.

- Use a literary serif for prose, a clear sans serif for controls, tabular figures for measurements, paper tones, navy ink and restrained red accents. Establish hierarchy through type, alignment and spacing. Use shared density variants for reading, compact editing, touch and TV.
- Before adding a control, check the [component guide](docs/design-system.md), existing components and the Development gallery at `/_design`. Reuse or extend the shared implementation. Keep one source for semantic CSS variables, icons, control styles and interaction states across Blazor and Razor Pages. Prefer native HTML behavior. Keep page CSS focused on layout and fix recurring defects at the shared component.
- Do not add MudBlazor dependencies, `--mud-*` variables, Bootstrap or another visual framework. Keep specialist libraries where useful. Style their controls through the Numa design system.
- Keep one light appearance outside books. Inside a book, use the existing time, weather and interior lighting for prose, controls, menus and dialogs. Preserve artwork colors, reading position, audio continuity and story state. Keep reconnect messages legible over light, dark and illustrated backgrounds.
- Center modal dialogs, contain and restore focus, and keep actions reachable. Anchor menus and tooltips within the viewport. Escape and outside clicks follow Cancel on the topmost dismissible layer only. Protect unsaved edits and prevent clicks from activating content underneath.
- Maintain a development-only gallery using production components and synthetic data. Include new variants and interaction states in the same change. Check the affected flows in the running application with keyboard, touch, narrow layouts and 200% zoom. Target WCAG 2.2 AA, respect reduced motion and forced colors, and verify reader contrast in daylight, darkness and transitions. Test shared changes in both hosts.

## UX migration across sessions

- Follow the five phases in the brief. Maintain [the coverage checklist](docs/ux-migration.md) as the single record of coverage. Read it before resuming and update it after each batch. Record each surface, entry point, shared components, status, verification evidence, remaining exceptions and next step. Add newly discovered tools and pages as work proceeds.
- Keep both hosts usable between batches. Keep the shared foundations in `src/Numa.Web/wwwroot/numa.css`. Check for reintroduced dependencies with `python tests/browser/design_system.py`. Verify startup, reconnect, popovers and lighting. Check development and published output for missing assets and residual runtime dependencies.
- Compare the bookshelf, daylight passage, midnight Settings dialog and dense Studio editor against their baselines. Distinguish live inspection from fixture coverage. Keep unverified surfaces open on the checklist and reconcile it with routes and tools before declaring the migration complete.

## Architecture and C#

- Use .NET 11, nullable reference types and idiomatic modern C#. Prefer records for value-oriented data and immutable or read-only collections at service boundaries. Use async I/O and cancellation for request-bound operations. Keep dependencies explicit, scoped correctly and disposed by their owner.
- Keep the story engine independent of Blazor, PostgreSQL and AI providers. Put deterministic state transitions and action eligibility in Core. Keep interface rendering, persistence, provider access and authoring operations at their respective boundaries. Choose established patterns that solve a demonstrated problem and keep their implementation proportionate.
- Implement each invariant in one place. Reuse shared validation, parsing, action resolution, disclosure, asset handling and database checks across entry points. Package formats must be versioned. Maintain compatible save and package readers or provide an explicit, tested migration.
- Think about costs as books, histories and the reader base grow. Validate editions when published or loaded. Reuse validated indexes and compiled rules. Bound state-space exploration, provider requests, response sizes and rendering work. Measure expensive paths before introducing concurrency or caching. Use targeted database reads and atomic writes and avoid repeatedly processing an entire reading where a bounded projection will do.
- Keep the code reviewable by naming domain concepts directly, limiting public surface area and extracting functions with a single responsibility. Add focused regressions for behavior that can silently diverge. Build with warnings treated as errors and verify changes through their normal entry points.

## Story and provider boundaries

- Treat scene and action IDs as opaque references. Derive interactions from the edition’s facts, cited relationships, rules and current reading. Keep recognition of older compiler labels or ID conventions confined to compatibility code. A new book must be able to introduce its own nouns, methods and answer phrases without a change to the shared engine.
- For changes to interpretation or choice ranking, run `--book-context` and `--current-edition`. Exercise unfamiliar vocabulary, conflicting meanings in independent books, unavailable options, a skipped decision and a reload. Distinguish authored route coverage from decisions available during play.
- Generate suggested actions from the current eligible pool. Eligibility derives from the viewpoint character’s knowledge, inventory, location, visits, chronology and situation. Validate both suggested and custom actions through the same engine before committing a turn.
- Present at most four suggestions. Keep a useful way forward where available. Screen pagination is a reader interaction and leaves the story state untouched. Save resolved outcomes, prose and suggested actions with the edition and reading so rereads are reproducible.
- Limit the provider’s input to the current passage and state the viewpoint can observe. Keep private continuity notes and unpublished book material server-side. Validate provider output against its contract and preserve an authored fallback.

## Storage and authoring

- All Nika master files live alongside the other books in `NumaData/Books/Book00Nika`. This folder is the sole authoring authority for the manuscript, cast, artwork, world details, teasers, scores, voiceovers and production materials. Follow its [project register](../NumaData/Books/Book00Nika/index.json) for file locations. Treat references to the former `Prv/Nika` folder as historical. Never write new work there or restore files from it over the master.
- Keep only the publication built from that master and its matching active deployment files. Do not keep a second version as an archive, unpublished candidate, staging copy, Studio fork or whole-book test fixture. Test against the current publication or independent fixtures. Preserve the editable source project, its production materials and other titles.

- When publishing a new version of a book, retain only the new published edition. Delete all earlier personal and shared readings for that title, including progress, choices, journals, notes, bookmarks and shared sessions. Delete all data exclusive to superseded editions, including database rows, editorial snapshots, old packages, caches, archives and unreferenced media. Apply this across every publication path. Preserve the editable master, other books, independent authoring work, shared library assets and anything referenced by the new edition.
- Validate the replacement before deleting old data. Commit the database replacement and cleanup atomically, then verify the live edition and remove obsolete local copies. A failed publication must leave the previous edition playable. Check that no old readings or edition-specific data remain and report anything that could not be removed.
- Reuse the standard Debug or Release output for routine builds. For isolated verification use `pwsh -File scripts/Test-Isolated.ps1` (or `-BuildOnly`). It owns and clears `local/isolated-checks/artifacts`. Avoid per-task configurations, custom output trees inside projects and one-off build directories under `local`. Keep reports and fixtures outside disposable build output.
- If reader DLLs are locked, use the isolated checks without asking for a reader restart just to build or test. `scripts/Start-Local.ps1 -Status` distinguishes a recorded PID from a verified process. Closing the last local reader tab stops the reader after a 30-second reconnect window. Leave PostgreSQL running when stopping only the reader.
- Keep `bin` and `obj` excluded from SDK input globs even when redirecting build output. Never clean `local` wholesale. Preserve databases, credentials, drafts, uploads, voices, artwork and active work. Verify archived or duplicate assets by content before removing working copies.
- Use PostgreSQL for reading persistence. The local launcher owns its cluster and its port. Use the dedicated Numa database, role and schema in every environment. Treat Red Rock and other applications’ instances, roles, schemas, volumes and data as outside this project.
- Keep manuscripts, book packages, artwork, authoring workspaces, and book test data outside the application tree. Published editions and their referenced media load from PostgreSQL. Local development uses the sibling `NumaData` folder unless `Numa__Data__Path` selects another external location.
- Treat the Nika manuscript and approved visual references as read-only sources during publication. Record source references and label interpretations or proposals. When the author requests a manuscript edit, verify the source hash and apply the accepted change directly to [Book00Nika/manuscript.md](../NumaData/Books/Book00Nika/manuscript.md).
- Use server-side secrets. Keep credentials, databases, generated candidates and local process metadata out of the source tree’s tracked files. Package public art and reader data explicitly. Respect the appearance and material locks in the parent project before preparing any new depiction.
