# Numa Decision Systems engineering requirements

For the Gold Rush edition, also apply the [Gold Rush project instructions](<../../Prv/Gold Rush/AGENTS.md>).

These rules apply to the reader, story engine, provider integrations, data packages, database tooling and authoring tools.

Gold Rush is an example. Implement new behavior and fixes in shared code for arbitrary books, characters and situations. Keep authored prose, names, chapter references, portraits and story-specific decisions in edition data. Verify shared behavior with an unrelated book or independent fixture as well as Gold Rush.

Use the latest authored *Gold Rush* edition as the primary playtest for reader and Book Studio changes. Exercise its opening, alternate viewpoints, and later consequences as applicable. Use other books, including *War and Peace*, for additional coverage of different genres, lengths and casts. Keep book-specific content in the edition and test selection in development configuration.

## Numa branding

- Use the white Numa symbol and wordmark directly on the dark translucent navigation bar. Keep the original navy and red logo on light surfaces.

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

- For Gold Rush, the linked project folder is the sole authoring authority. Keep only the publication built from that master and its matching active deployment files. Do not keep a second version as an archive, unpublished candidate, staging copy, Studio fork or whole-book test fixture. Test against the current publication or independent fixtures. Preserve the editable source project, its production materials and other titles.

- When publishing a new version of a book, retain only the new published edition. Delete all earlier personal and shared readings for that title, including progress, choices, journals, notes, bookmarks and shared sessions. Delete all data exclusive to superseded editions, including database rows, editorial snapshots, old packages, caches, archives and unreferenced media. Apply this across every publication path. Preserve the editable master, other books, independent authoring work, shared library assets and anything referenced by the new edition.
- Validate the replacement before deleting old data. Commit the database replacement and cleanup atomically, then verify the live edition and remove obsolete local copies. A failed publication must leave the previous edition playable. Check that no old readings or edition-specific data remain and report anything that could not be removed.
- Reuse the standard Debug or Release output for routine builds. For isolated verification use `pwsh -File scripts/Test-Isolated.ps1` (or `-BuildOnly`). It owns and clears `local/isolated-checks/artifacts`. Avoid per-task configurations, custom output trees inside projects and one-off build directories under `local`. Keep reports and fixtures outside disposable build output.
- If reader DLLs are locked, use the isolated checks without asking for a reader restart just to build or test. `scripts/Start-Local.ps1 -Status` distinguishes a recorded PID from a verified process. Closing the last local reader tab stops the reader after a 30-second reconnect window. Leave PostgreSQL running when stopping only the reader.
- Keep `bin` and `obj` excluded from SDK input globs even when redirecting build output. Never clean `local` wholesale. Preserve databases, credentials, drafts, uploads, voices, artwork and active work. Verify archived or duplicate assets by content before removing working copies.
- Use PostgreSQL for reading persistence. The local launcher owns its cluster and its port. Use the dedicated Numa database, role and schema in every environment. Treat Red Rock and other applications’ instances, roles, schemas, volumes and data as outside this project.
- Keep manuscripts, book packages, artwork, authoring workspaces, and book test data outside the application tree. Published editions and their referenced media load from PostgreSQL. Local development uses the sibling `NumaData` folder unless `Numa__Data__Path` selects another external location.
- Treat the Gold Rush manuscript and approved visual references as read-only sources during publication. Record source references and label interpretations or proposals. When the author requests a manuscript edit, verify the source hash and apply the accepted change directly to the single master in the Gold Rush folder.
- Use server-side secrets. Keep credentials, databases, generated candidates and local process metadata out of the source tree’s tracked files. Package public art and reader data explicitly. Respect the appearance and material locks in the parent project before preparing any new depiction.
