using System.Runtime.CompilerServices;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Web.Services;

// Analyse only editions actually opened. A catalog refresh replaces
// the validated book, so a new edition cannot inherit another one's evidence.
internal sealed partial class ProfileEditions(IEditionEditorialFiles files, IProfileAuthorStore? authors = null,
    IProfileEstimateStore? estimates = null, OllamaProfileReader? local = null) : IProfileEditionSource
{
    private readonly ConditionalWeakTable<BookEdition, Analysis> editions = new();
    private readonly ConditionalWeakTable<BookEdition, BookEdition> readingBooks = new();
    private readonly SemaphoreSlim capacity = new(1, 1);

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
            book = await source.ApprovedAsync(book, estimates, local?.Version ?? OllamaProfileReader.DefaultVersion, token);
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

    internal async Task SaveAuthorAsync(PublishedBook edition, long revision, ProfilePoint edit, bool remove,
        CancellationToken token)
    {
        if (revision < 0 || edition.UploadStatus != null || authors == null)
            throw new InvalidOperationException("The author baseline is unavailable for this edition.");
        var book = await For(edition).LoadAsync(edition, files, token);
        var settings = await authors.LoadAuthorProfilesAsync(book, token);
        if (settings.Revision != revision)
            throw new InvalidOperationException("The author baseline changed. Reopen this profile.");
        var updated = CharacterProfileService.Adjust(settings.Points, ProfileTimeline.BindToSource(book.Book, edit), remove, ProfilePointValidator.AuthorLimit);
        if (!updated.SequenceEqual(settings.Points))
            await authors.SaveAuthorProfilesAsync(book, revision, updated, token);
    }

    internal async Task<string> EstimateAsync(PublishedBook edition, string actor, string? target, int chapter,
        CancellationToken token)
    {
        if (edition.UploadStatus != null || local?.Enabled != true || estimates == null)
            return "Local analysis is unavailable for this edition.";
        var source = For(edition);
        // Serialise inference, not reading loads or edits. Recheck the cache
        // after waiting so two open profiles do not start the same work.
        await capacity.WaitAsync(token);
        try
        {
            var editor = await OpenAsync(edition, token);
            if (!editor.CanEstimate) return "Local analysis is unavailable for this edition.";
            var book = editor.Edition;
            if (source.Cast.People.Any(p => p.Kind == "installation" &&
                source.Cast.IdFor(actor, chapter) == p.Id))
                return "This profile uses measured operations and attributed dialogue.";
            var batch = source.Find(source.Cast.IdFor(actor, chapter),
                target == null ? null : source.Cast.IdFor(target, chapter), chapter) ?? source.Find(actor, target, chapter);
            var review = "";
            if (batch == null)
            {
                var missing = OllamaProfileReader.Candidates(target)
                    .Where(key => !Established(book.Book, actor, target, chapter, key))
                    .ToArray();
                if (missing.Length == 0) return "All traits eligible for local analysis already have evidence here.";
                var result = await local.ReviewAsync(book.Book, actor, target, chapter, missing, token, source.Cast);
                if (result == null) return "Ollama could not complete this analysis. Existing values are unchanged.";
                var proposed = result.Batch;
                if (result.Withheld.Count > 0)
                    review = " Held for review · " + string.Join(", ", result.Withheld.Take(4).Select(c =>
                        $"{ProfileCharacteristic.Find(c.Trait)?.Label ?? c.Trait} ({c.Reason}, {c.Confidence}% confidence)")) + ".";
                // Empty or absent passages do not use up the edition's finite cache.
                if (proposed.Points.Count == 0) return "No additional supported estimates for this chapter." + review;
                batch = await estimates.StoreEstimatesAsync(book, local.Version, proposed, token);
                await source.IncludeAsync(batch, token);
            }
            if (batch.Points.Count == 0) return $"Chapter {chapter} reviewed. No additional supported estimates.";
            return $"Chapter {chapter} · {batch.Points.Count} {(batch.Points.Count == 1 ? "estimate" : "estimates")} in the shared baseline." +
                review + ContinuityNote(book.Book, source.Cast, batch);
        }
        finally { capacity.Release(); }
    }

    private static bool Established(BookEdition book, string actor, string? target, int chapter, string trait)
    {
        var key = (actor, target, trait);
        var baseline = book.ProfileBaseline[key];
        if (baseline.Any(p => p.Chapter == chapter || p.Chapter < chapter && p.ThroughChapter >= chapter)) return true;
        var manual = book.ProfileAuthors[key];
        if (manual.Any(p => p.Chapter == chapter)) return true;
        var prior = manual.LastOrDefault(p => p.Chapter < chapter && p.Duration != ProfileDuration.ChapterOnly);
        return prior != null && (prior.Duration == ProfileDuration.FromHere ||
            !baseline.Any(p => p.Chapter > prior.Chapter && p.Chapter < chapter));
    }

    // Editorial diagnostics only. A neighbouring score never reaches the
    // model, changes an estimate or becomes knowledge in an earlier chapter.
    private static string ContinuityNote(BookEdition book, ProfileCast cast, ProfileEstimateBatch batch)
    {
        var checks = new List<string>();
        foreach (var point in batch.Points)
        {
            if (point.SceneId != null || ProfileCharacteristic.Find(point.Trait) is not { } trait ||
                trait.Layer == ProfileLayer.Emotion) continue;
            var key = (point.ActorId, point.TargetId, point.Trait);
            foreach (int chapter in new[] { point.Chapter - 1, point.Chapter + 1 })
            {
                if (cast.IdFor(point.ActorId, chapter) != cast.IdFor(point.ActorId, point.Chapter) ||
                    point.TargetId is { } target && cast.IdFor(target, chapter) != cast.IdFor(target, point.Chapter)) continue;
                var neighbor = book.ProfileAuthors[key].LastOrDefault(p => p.Chapter == chapter) ??
                    book.ProfileBaseline[key].LastOrDefault(p => p.Chapter == chapter && p.SceneId == null);
                if (neighbor == null || Math.Abs(neighbor.Value - point.Value) < 35) continue;
                checks.Add($"{trait.Label} (Ch. {chapter})");
                break;
            }
            if (checks.Count == 3) break;
        }
        return checks.Count == 0 ? "" : " Review differences of at least 35 points against " +
            string.Join(", ", checks) + ".";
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
