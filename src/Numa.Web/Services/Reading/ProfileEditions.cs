using System.Runtime.CompilerServices;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Web.Services;

// Analyse only editions actually opened. A catalog refresh replaces
// the validated book, so a new edition cannot inherit another one's evidence.
internal sealed partial class ProfileEditions(IEditionEditorialFiles files, IProfileAuthorStore? authors = null,
    IProfileEstimateStore? estimates = null, LlamaProfileReader? local = null) : IProfileEditionSource
{
    private readonly ConditionalWeakTable<BookEdition, Analysis> editions = new();
    private readonly ConditionalWeakTable<BookEdition, BookEdition> readingBooks = new();

    internal sealed record Editor(PublishedBook Edition, long AuthorRevision, bool CanEstimate, ProfileCast Cast, string? ContactWarning = null)
    {
        internal IReadOnlyList<ApprovedTrait> Discoveries { get; init; } = [];
    }

    private Analysis For(PublishedBook book) => editions.GetValue(book.Book, _ => new(authors as LinkedProfileAuthors));

    // Both views use the same approved baseline. Only the local editor can
    // request new manuscript assessments. Turn-level observations are private.
    public async Task<PublishedBook> ForReadingAsync(PublishedBook edition, CancellationToken token)
    {
        var editor = await OpenAsync(edition, token, forReading: true);
        return editor.Edition;
    }

    internal async Task<Editor> OpenAsync(PublishedBook edition, CancellationToken token, bool forReading = false)
    {
        var source = For(edition);
        var book = await source.LoadAsync(edition, files, token);
        bool available = edition.UploadStatus == null;
        var settings = available && authors != null
            ? await authors.LoadAuthorProfilesAsync(book, token) : new ProfileAuthorSettings(-1, []);
        bool analyse = available && estimates != null && local?.Enabled == true && (authors == null || settings.Revision >= 0);
        if (available && estimates != null)
            book = await source.ApprovedAsync(book, estimates, local?.Version ?? LlamaProfileReader.DefaultVersion, token);
        if (settings.Discoveries.Count != 0)
            book = book with { Book = discovered.GetValue(book.Book, static _ => new()).Attach(book.Book, source.Cast, settings) };
        // Keep private names, excerpts and editorial notes out of the
        // reader's view. Only the editor needs them to audit a score.
        if (forReading)
            book = book with { Book = readingBooks.GetValue(book.Book, static b =>
                b.WithProfileCast(new Dictionary<string, string>()).WithProfileBaseline(
                    b.ProfileBaseline.SelectMany(g => g).Select(p => p with { Evidence = null }).ToArray())) };
        if (settings.Points.Count != 0)
            book = book with { Book = book.Book.WithAuthorProfiles(forReading
                ? settings.Points.Select(p => p with { Evidence = null }).ToArray() : settings.Points) };
        return new(book, settings.Revision, analyse, source.Cast, source.ContactWarning)
            { Discoveries = forReading ? [] : settings.Discoveries };
    }

    private readonly ConditionalWeakTable<BookEdition, DiscoveryView> discovered = new();

    // Entries are overlays tied to one published edition. A new approved
    // estimate replaces the cache key. Manual edits remain a higher layer.
    private sealed class DiscoveryView
    {
        private long revision = -1;
        private object? document;
        private BookEdition? result;
        private readonly object gate = new();

        internal BookEdition Attach(BookEdition book, ProfileCast cast, ProfileAuthorSettings settings)
        {
            lock (gate)
            {
                if (result != null && revision == settings.Revision &&
                    (revision >= 0 || ReferenceEquals(document, settings.Discoveries))) return result;
                var proposed = new List<ProfilePoint>();
                foreach (var trait in settings.Discoveries)
                foreach (var site in trait.Occurrences)
                {
                    if (book.FindScene(site.SceneId) is not { } scene) continue;
                    bool local = site.Situational || scene.ViewpointId != FullBookCompiler.BaselineId;
                    var quote = scene.Passage.Substring(site.Start, site.Length);
                    proposed.Add(new(site.ActorId, site.TargetId, trait.Key, scene.Chapter, site.Minute, site.Value, true,
                        "Approved discovery · " + quote, local ? scene.Id : null, scene.Chapter)
                        { SceneOnly = site.Situational });
                }

                // Preserve both the original evidence and its priority. Merging
                // with a known trait may fill gaps but cannot replace a score.
                var additions = cast.Project(proposed).Where(p =>
                    !book.ProfileBaseline[(p.ActorId, p.TargetId, p.CatalogTrait)].Any(q =>
                        q.Chapter == p.Chapter || q.Chapter < p.Chapter && q.ThroughChapter >= p.Chapter))
                    .DistinctBy(p => (p.ActorId, p.TargetId, p.Trait, p.Chapter, p.Minute, p.SceneId)).ToArray();
                var projected = additions.Length == 0 ? book :
                    book.WithProfileBaseline(book.ProfileBaseline.SelectMany(g => g).Concat(additions).ToArray());
                revision = settings.Revision;
                document = settings.Discoveries;
                return result = projected;
            }
        }
    }

    private sealed class Analysis(LinkedProfileAuthors? linked)
    {
        private readonly SemaphoreSlim gate = new(1, 1);
        private PublishedBook? result;
        private PublishedBook? approved;
        internal string? ContactWarning { get; private set; }
        internal ProfileCast Cast { get; private set; } = ProfileCast.Empty;
        private IReadOnlyList<ProfileEstimateBatch>? loaded;
        private Dictionary<(string, string?, int), ProfileEstimateBatch>? cache;

        internal ProfileEstimateBatch? Find(string actor, string? target, int chapter) =>
            cache?.GetValueOrDefault((actor, target, chapter));

        internal async Task<PublishedBook> ApprovedAsync(PublishedBook source, IProfileEstimateStore store,
            string version, CancellationToken token)
        {
            await gate.WaitAsync(token);
            try
            {
                if (cache == null || store is LinkedProfileAuthors linked && linked.IsLinked(source))
                {
                    var records = await store.LoadEstimatesAsync(source, version, token);
                    if (cache == null || !ReferenceEquals(loaded, records))
                    {
                        loaded = records;
                        cache = records.ToDictionary(b => (b.ActorId, b.TargetId, b.Chapter));
                        approved = null;
                    }
                }
                if (cache.Count == 0) return source;
                if (approved != null) return approved;
                var additions = Cast.Project(cache.Values.SelectMany(b => b.Points));
                return approved = source with
                {
                    Book = source.Book.WithProfileBaseline(source.Book.ProfileBaseline.SelectMany(g => g)
                        .Concat(additions).ToArray())
                        .WithBehaviorPatterns(ProfileConduct.Citations(source.Book, additions, token))
                };
            }
            finally { gate.Release(); }
        }

        internal async Task IncludeAsync(ProfileEstimateBatch batch, CancellationToken token)
        {
            await gate.WaitAsync(token);
            try
            {
                cache![(batch.ActorId, batch.TargetId, batch.Chapter)] = batch;
                approved = null;
            }
            finally { gate.Release(); }
        }

        internal async Task<PublishedBook> LoadAsync(PublishedBook edition, IEditionEditorialFiles files,
            CancellationToken token)
        {
            await gate.WaitAsync(token);
            try
            {
                if (result is not null) return result;
                var book = edition.Book;
                async Task<byte[]?> Evidence(string name)
                {
                    if (edition.UploadStatus != null) return null;
                    if (linked?.IsLinked(edition) == true)
                        return await linked.ReadEvidenceAsync(edition, name, token);
                    return await files.EditorialFileAsync(book.Id, book.Edition, "authoring/" + name, token);
                }
                var identities = await Evidence("numa-cast-identities.json");
                var analysis = await ProfileAnalysis.LoadAsync(book,
                    (name, ct) => files.EditorialFileAsync(book.Id, book.Edition, name, ct), token,
                    edition.Metadata.CharacterProfiles, identityEvidence: identities);
                Cast = analysis.Cast;
                var existing = analysis.Points.ToLookup(p => (p.ActorId, p.TargetId, p.Trait));
                var observations = InstallationProfiles.Analyse(book, Cast, token)
                    .Concat(ProfileConduct.Analyse(book, Cast, token));
                var additions = Cast.Project(observations).Where(p =>
                    !existing[(p.ActorId, p.TargetId, p.Trait)].Any(a => a.Chapter == p.Chapter ||
                        a.Chapter < p.Chapter && a.ThroughChapter >= p.Chapter));
                var points = analysis.Points.Concat(additions).ToArray();
                try
                {
                    if (await Evidence(EncounterCoverage.FileName) is { Length: > 0 } data)
                        book = book.WithReviewedContacts(EncounterCoverage.Read(edition, data, token));
                    if (await Evidence(EncounterLimits.FileName) is { Length: > 0 } limits)
                    {
                        var current = edition with { Book = book };
                        book = book.WithContactLimits(EncounterLimits.Read(current, limits, token));
                    }
                }
                catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException)
                {
                    // Fail closed as a unit if either register is out of date.
                    ContactWarning = "Additional encounters are inactive. " + (ex is InvalidDataException
                        ? ex.Message : "Check the format of the contact registers.");
                    book = edition.Book;
                }
                try
                {
                    if (await Evidence(ContinuationRegister.FileName) is { Length: > 0 } continuations)
                        book = ContinuationRegister.Apply(edition with { Book = book }, continuations, token);
                }
                catch (InvalidDataException)
                {
                    // A stale supplement cannot alter the published route or disable valid contacts.
                }
                try
                {
                    if (await Evidence(ConductEvidence.FileName) is { Length: > 0 } excerpts)
                        book = book.WithVisibleActions(ConductEvidence.Read(edition with { Book = book }, excerpts, token));
                }
                catch (InvalidDataException)
                {
                    // Outdated sight citations give nobody knowledge of a decision.
                }
                token.ThrowIfCancellationRequested();
                return result = edition with
                {
                    Book = book.WithProfileCast(Cast.People.ToDictionary(p => p.Id, p => p.Name))
                        .WithProfileIdentities(Cast.ChapterIdentities)
                        .WithProfileBaseline(points)
                        .WithBehaviorPatterns(ProfileConduct.Patterns(book, Cast, token))
                        .WithBehaviorPatterns(ProfileConduct.Citations(book, points, token))
                };
            }
            finally { gate.Release(); }
        }
    }
}
