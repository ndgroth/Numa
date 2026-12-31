# Finding your way around Numa

Open [Numa.slnx](../Numa.slnx) in Visual Studio. Start **Apps → Numa.Web** for the reader, personal imports and Book Studio on your own imports and assigned catalogue titles. Start **Apps → Numa.BookStudio** separately for local administration, presentation, Foley and catalogue publishing.

Solution folders group projects by responsibility. The project directories remain directly under `src/` and `tests/` so existing launch profiles, scripts and project references use the same paths.

## Project map

| Solution folder | Project | Where to work |
| --- | --- | --- |
| Apps | [Numa.Web](../src/Numa.Web/) | Reader routes and controls in `Components`, HTTP endpoints and workers in `Services`, public assets in `wwwroot` |
| Apps | [Numa.Worker](../src/Numa.Worker/) | Standalone chapter preparation and authorized local review recovery with the same host code as the reader CLI |
| Apps | [Numa.Inference](../src/Numa.Inference/) | Optional authenticated loopback gateway coordinating one local writing route and its replicas |
| Apps | [Numa.BookStudio](../src/Numa.BookStudio/) | Standalone administration, project import, catalogue publishing and local tooling |
| Authoring | [Numa.BookStudio.UI](../src/Numa.BookStudio.UI/) | Shared manuscript Razor Pages, review code and editor assets for both hosts |
| Authoring | [Numa.BookProcessing](../src/Numa.BookProcessing/) | Import, analysis, cast, dialogue, world preparation, compilation, edition checks and playtesting |
| Authoring | [Numa.Author](../src/Numa.Author/) | Command-line validation, draft preparation and playtest commands |
| Authoring | [Numa.Art](../src/Numa.Art/) | Command-line artwork planning and candidate rendering |
| Engine | [Numa.Core](../src/Numa.Core/) | Deterministic story rules in `Actions`, `Characters`, `Dialogue`, `Engine`, `Evidence`, `Reading` and `World`. Package models and validation live in `Editions` |
| Engine | [Numa.Intelligence](../src/Numa.Intelligence/) | Reading work queues, provider contracts, literary direction, journal review and incremental chapter edits. Depends only on Core |
| Engine | [Numa.Application](../src/Numa.Application/) | Reader workflows, catalogue, generation, passages, notebook, lighting, artwork, sound direction and speech |
| Engine | [Numa.Foley](../src/Numa.Foley/) | Sound catalogue, library indexes, production and vocabulary data |
| Integrations | [Numa.Infrastructure](../src/Numa.Infrastructure/) | PostgreSQL storage by feature in `Postgres`, local configuration and memory retrieval |
| Integrations | [Numa.Learning](../src/Numa.Learning/) | ML.NET and AutoML training, held-out comparisons and coefficient export for [background predictions](prediction-training.md) |
| Integrations | [Numa.Providers.OpenRouter](../src/Numa.Providers.OpenRouter/) | Provider requests, routing and usage in `Client`, media providers in `Audio` and `Images` |
| Tests | [Numa.Checks](../tests/Numa.Checks/) | Checks by project or feature, media tests, performance checks and playtests |

## Common changes

| Task | Start here | Related checks |
| --- | --- | --- |
| Change which actions are available | [Core actions](../src/Numa.Core/Actions/), then [menu composition](../src/Numa.Application/Actions/) and [decision controls](../src/Numa.Web/Components/Pages/Decisions/) | [Rules](../tests/Numa.Checks/Core/Actions/) and [choices](../tests/Numa.Checks/Application/Choices/) |
| Change manuscript imports | [Upload controls](../src/Numa.Web/Components/Uploads/), [upload services](../src/Numa.Web/Services/Uploads/) and [shared importers](../src/Numa.BookProcessing/Import/) | [Import checks](../tests/Numa.Checks/BookProcessing/Import/) and [library checks](../tests/Numa.Checks/Web/Library/) |
| Change a saved reading | [Reading workflows](../src/Numa.Application/Reading/) and [reading storage](../src/Numa.Infrastructure/Postgres/Readings/) | [Persistence](../tests/Numa.Checks/Infrastructure/) and [journal](../tests/Numa.Checks/Application/Journal/) |
| Change sound playback | [Sound direction](../src/Numa.Application/Sound/Direction/), [sound catalogue](../src/Numa.Foley/Catalogue/) and [browser playback](../src/Numa.Application/SoundAssets/) | [Media checks](../tests/Numa.Checks/Media/) and [browser tests](../tests/browser/) |
| Change Studio previews | [Studio pages](../src/Numa.BookStudio/Pages/) and [playtesting](../src/Numa.BookProcessing/Playtesting/) | [Studio checks](../tests/Numa.Checks/BookStudio/) |

## Adding a file

- Add source to the feature folder in the project that compiles it. The SDK picks up new C# files automatically. Keep related partial classes together. The PostgreSQL store has feature subfolders for its larger groups of operations.
- Keep reader routes in `Components/Pages`. Place their supporting components and helpers in the matching feature folder. Keep scoped CSS beside its component. Follow the namespace used by neighbouring files, including the explicit Razor `@namespace` directives that preserve existing component names.
- Put shared imports and edition preparation in `Numa.BookProcessing`. Its existing types use the `Numa.BookStudio` namespace. Both hosts reference the Razor class library. [Manuscripts.props](../src/Numa.BookStudio.UI/Manuscripts.props) selects the shared pages and review code from the Studio source tree. [AuthorStudio](../src/Numa.Web/Services/Hosting/AuthorStudio.cs) limits reader routes to the signed-in importer’s own completed projects under `/studio/manuscripts/{id}`.
- Add the matching check under `tests/Numa.Checks` and register it in [Program.cs](../tests/Numa.Checks/Program.cs). Keep edition data and book fixtures in the external Numa data directory.

Run `pwsh -File scripts/Test-Isolated.ps1 -CheckArguments --launch-checks` for the build, assembly boundaries and startup checks. See [running locally](../README.md#run-locally) for the application launchers.
