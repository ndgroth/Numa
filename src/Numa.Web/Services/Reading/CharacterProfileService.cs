using Numa.Core;
using Numa.BookStudio;

namespace Numa.Web.Services;

internal sealed record ProfilePerson(string Id, string Name, string? Portrait);
internal sealed record ProfileSnapshot(int Revision, IReadOnlyList<ProfilePerson> People, IReadOnlyList<int> Chapters,
    string ActorId, string? TargetId, int Chapter, int Minute, IReadOnlyList<ProfileTrack> Tracks, string? Explanation,
    bool UseBaseline, IReadOnlyList<string> RatedTargets, long AuthorRevision,
    string? AnalysisNote = null, bool CanEstimate = false, ProfileRelationship? Relationship = null,
    ProfileDashboard? Dashboard = null);
public sealed record ProfileComparison(ProfileCharacteristic Trait, int? Actual, string? Source, bool UseBaseline,
    ProfilePerception? Impression);
public sealed record ProfileRelationship(string Actor, string Target, int Chapter, int Minute, int Turn,
    IReadOnlyList<ProfileComparison> Comparisons, ProfileEpisode? LastObserved,
    IReadOnlyList<ProfileObjective> Objectives, IReadOnlyList<ProfileEpisode> Memories)
{
    internal IReadOnlyList<ProfileComparison> Dynamics { get; init; } = [];
}
internal sealed record ProfileTrack(string Key, string Label, string Group, IReadOnlyList<ProfilePoint> Baseline,
    IReadOnlyList<ProfilePoint> Reading, IReadOnlyList<ProfilePoint> Edits, IReadOnlyList<ProfilePoint> AuthorPoints,
    string? Description = null)
{
    internal bool Directed { get; init; }
    internal static bool Derived(string? evidence) =>
        evidence?.StartsWith("Relationship estimate · ", StringComparison.Ordinal) == true;
    internal string Address => (Directed ? "directed:" : "personal:") + Key;
    internal IReadOnlyList<ProfilePoint> Manuscript { get; init; } = [];
    internal ProfileLayer Layer => Directed ? ProfileLayer.Relationship :
        ProfileCharacteristic.Find(Key)?.Layer ?? ProfileLayer.Personality;
}
public sealed record ProfileFocus(string Address, int Chapter, int Minute, string? TargetId = null);

internal sealed record ProfileChartSubject(string Actor, string? Target, string? TargetId,
    IReadOnlyList<ProfileTrack> Tracks, IReadOnlyList<ProfileTurningPoint> Events,
    IReadOnlyList<TraitObservation> Observations, Func<string, bool, ProfileBreakdown?> Breakdown);

internal sealed record GraphPerson(string Name, string[] Roles, string[] SearchTerms);
internal sealed record GraphLink(string Other, bool Outgoing, ProfileEdge[] Histories);
internal sealed record GraphView(int Chapter, string Focus, IReadOnlyDictionary<string, string> Owners,
    IReadOnlyDictionary<string, GraphPerson> People,
    Func<string, int, IReadOnlySet<string>?, IReadOnlyList<GraphLink>> Edges);

public sealed partial record ProfileDashboard(string Actor, string? Target, string? TargetId, int Turn, ProfilePsychology Psychology,
    BehaviorBaseline Behavior, IReadOnlyList<ProfileTurningPoint> Events, IReadOnlyList<TraitObservation> Observations,
    ProfileRelationship? Relationship, IReadOnlyDictionary<string, string> Names)
{
    internal IReadOnlyList<ProfileTrack> Tracks { get; init; } = [];
    internal Lazy<ProfileChartSubject>? Counterpart { get; init; }
    internal Func<int, int?> StoryMinute { get; init; } = _ => null;
    internal string ActorId { get; init; } = "";
    internal Func<string, bool, ProfileBreakdown?> Breakdown { get; init; } = null!;
    internal Func<bool, ProfileSocialContext> SocialContext { get; init; } = null!;
    internal Func<bool, IReadOnlyList<ProfileBelief>> Knowledge { get; init; } = null!;
    internal Func<bool, IReadOnlyList<ProfileTransmission>> Transmissions { get; init; } = null!;
    internal Func<IReadOnlyList<ProfileSensitivity>> Sensitivities { get; init; } = null!;
    internal Func<int, GraphView> Graph { get; init; } = null!;
    internal PublishedVoice? VoiceBasis { get; init; }
    internal CharacterVoiceProfile Voice { get; init; } = null!;
    internal IReadOnlyList<ProfileAssociation> Associations { get; init; } = [];
    internal IReadOnlyList<ProfileAdaptation> Adaptations { get; init; } = [];
    internal IReadOnlyList<ProfileExpectation> Expectations { get; init; } = [];
    internal IReadOnlyList<ProfileForecast> Forecasts { get; init; } = [];
    internal IReadOnlyList<ProfileConversationSubject> Subjects { get; init; } = [];
    internal IReadOnlyList<ProfileIntention> Intentions { get; init; } = [];
    internal Lazy<IReadOnlyList<ProfileOpportunity>> Opportunities { get; init; } = new(() => []);
    internal IReadOnlyList<ProfilePerspective> Perspectives { get; init; } = [];
    internal IReadOnlyList<ProfileContextPattern> ContextPatterns { get; init; } = [];
}

internal sealed partial class CharacterProfileService(ChapterJumpService access, IReadingStore store,
    BookCatalog catalog, ProfileEditions profiles)
{
    private const int EditLimit = 1024;
    // Reuse an already validated journal prefix when switching characters.
    // The store rechecks ownership, edition and revision on every request.
    private StoredRun? last;

    internal async Task<ProfileSnapshot> LoadAsync(Guid readingId, string? actorId, string? targetId,
        CancellationToken token, bool suggestTarget = false, bool dashboard = false)
    {
        var owner = await access.OwnerAsync(token);
        var row = await store.GetAsync(owner, readingId, last, token);
        var editor = await profiles.OpenAsync(catalog.For(row.Save), token);
        var edition = editor.Edition;
        last = row;
        var cast = Cast.For(edition, row.Save);
        var scene = edition.Scene(row.Save.State.SceneId);
        actorId ??= InitialActor(edition.Book, row.Save.State, scene, cast);
        if (suggestTarget && targetId == null)
        {
            var rated = edition.Book.ProfileBaseline.Concat(edition.Book.ProfileAuthors)
                .Where(t => t.Key.Actor == actorId && t.Key.Target != null && t.Key.Target != actorId &&
                    cast.Names.ContainsKey(t.Key.Target))
                .GroupBy(t => t.Key.Target)
                .OrderByDescending(g => g.Count(t => t.Any(p => Applies(p, scene.Chapter))))
                .ThenByDescending(g => g.Count()).ToArray();
            targetId = row.Save.State.ProfileEdits?.LastOrDefault(p => p.ActorId == actorId && p.TargetId != null)?.TargetId
                ?? rated.FirstOrDefault()?.Key ?? scene.People.FirstOrDefault(p => p.Id != actorId)?.Id
                ?? cast.Names.Keys.FirstOrDefault(id => id != actorId);
        }
        cast.Validate(actorId, targetId);
        return Snapshot(editor, row, cast, actorId, targetId, dashboard);
    }

    internal async Task<ProfileSnapshot> EstimateAsync(Guid readingId, string actorId, string? targetId,
        int chapter, CancellationToken token)
    {
        var owner = await access.OwnerAsync(token);
        var row = await store.GetAsync(owner, readingId, last, token);
        var edition = catalog.For(row.Save);
        var context = await profiles.OpenAsync(edition, token);
        var cast = Cast.For(context.Edition, row.Save);
        cast.Validate(actorId, targetId);
        if (!cast.Chapters.Contains(chapter)) throw new InvalidOperationException("Choose a chapter in this edition.");
        var note = await profiles.EstimateAsync(edition, actorId, targetId, chapter, token);
        return (await LoadAsync(readingId, actorId, targetId, token)) with { AnalysisNote = note };
    }

    internal async Task<ProfileSnapshot> SaveAuthorAsync(Guid readingId, long authorRevision,
        ProfilePoint edit, bool remove, CancellationToken token)
    {
        var owner = await access.OwnerAsync(token);
        var row = await store.GetAsync(owner, readingId, last, token);
        var book = catalog.For(row.Save);
        var context = await profiles.OpenAsync(book, token);
        var cast = Cast.For(context.Edition, row.Save);
        cast.Validate(edit.ActorId, edit.TargetId);
        if (!cast.Chapters.Contains(edit.Chapter)) throw new InvalidOperationException("Choose a chapter in this edition.");
        await profiles.SaveAuthorAsync(book, authorRevision, edit, remove, token);
        return await LoadAsync(readingId, edit.ActorId, edit.TargetId, token);
    }

    private static bool Applies(ProfilePoint p, int chapter) => p.Chapter <= chapter &&
        (p.ThroughChapter == null || p.ThroughChapter >= chapter);

    // At the viewpoint picker there is no protagonist yet. Prefer a profile
    // with evidence at this chapter, breaking ties in edition cast order.
    private static string InitialActor(BookEdition book, Reading state, Scene scene, Cast cast)
    {
        if (!PovChoices.IsPicker(book, scene) && cast.Names.ContainsKey(scene.ViewpointId)) return scene.ViewpointId;
        if (state.ProfileEdits?.LastOrDefault() is { } last && cast.Names.ContainsKey(last.ActorId)) return last.ActorId;
        var counts = book.ProfileBaseline.Where(t => t.Any(p => Applies(p, scene.Chapter)))
            .GroupBy(t => t.Key.Actor)
            .ToDictionary(g => g.Key, g => g.GroupBy(t => t.Key.Target).Max(target => target.Count()));
        return cast.Names.Keys.MaxBy(id => counts.GetValueOrDefault(id))!;
    }

    internal Task<ProfileSnapshot> SaveAsync(Guid readingId, int revision, ProfilePoint edit,
        bool remove, CancellationToken token) =>
        UpdateAsync(readingId, revision, edit.ActorId, edit.TargetId, (state, cast, book) =>
            WithEdit(state, cast, ProfileTimeline.BindToSource(book, edit), remove), token);

    internal Task<ProfileSnapshot> SetInfluenceAsync(Guid readingId, int revision, string actorId,
        string? targetId, bool enabled, CancellationToken token) =>
        UpdateAsync(readingId, revision, actorId, targetId, (state, _, _) =>
        {
            var scope = new ProfileInfluence(actorId, targetId, Disabled: true);
            var active = (state.ProfileInfluences ?? []).ToList();
            if (ProfileTimeline.UsesBaseline(state, actorId, targetId) == enabled) return state;
            active.RemoveAll(p => p.ActorId == actorId && p.TargetId == targetId);
            if (!enabled)
            {
                if (active.Count >= EditLimit)
                    throw new InvalidOperationException("This reading has reached the limit of profile settings.");
                active.Add(scope);
            }
            return state with { ProfileInfluences = active.Count > 0 ? active.ToArray() : null };
        }, token);

    private async Task<ProfileSnapshot> UpdateAsync(Guid readingId, int revision, string actorId,
        string? targetId, Func<Reading, Cast, BookEdition, Reading> change, CancellationToken token)
    {
        var owner = await access.OwnerAsync(token);
        var row = await store.GetAsync(owner, readingId, last, token);
        if (row.Revision != revision)
            throw new InvalidOperationException("This reading changed. Reopen the profile to see the latest values.");
        var editor = await profiles.OpenAsync(catalog.For(row.Save), token);
        var edition = editor.Edition;
        var cast = Cast.For(edition, row.Save);
        cast.Validate(actorId, targetId);
        var state = change(row.Save.State, cast, edition.Book);
        if (!ReferenceEquals(state, row.Save.State))
            row = await store.WriteAsync(owner, edition, row.Save with { State = state }, revision, token);
        last = row;
        return Snapshot(editor, row, cast, actorId, targetId);
    }

    private static Reading WithEdit(Reading state, Cast cast, ProfilePoint edit, bool remove)
    {
        if (!cast.Chapters.Contains(edit.Chapter)) throw new InvalidOperationException("Choose a chapter in this edition.");
        var previous = state.ProfileEdits ?? [];
        var edits = Adjust(previous, edit, remove, EditLimit, state.Revision);
        return previous.SequenceEqual(edits) ? state :
            state with { ProfileEdits = edits.Count == 0 ? null : edits };
    }

    internal static IReadOnlyList<ProfilePoint> Adjust(IReadOnlyList<ProfilePoint> previous, ProfilePoint edit,
        bool remove, int limit, int? editRevision = null)
    {
        if (edit.Minute is < 0 or >= ProfileTimeline.MinutesPerChapter ||
            edit.Value is < 0 or > 100 || !ProfileCharacteristic.ValidKey(edit.Trait) || !Enum.IsDefined(edit.Duration))
            throw new InvalidOperationException("Choose a chapter, a valid minute, a trait and a value from 0 to 100.");

        bool Matches(ProfilePoint p) => p.ActorId == edit.ActorId && p.TargetId == edit.TargetId &&
            p.CatalogTrait == edit.CatalogTrait && p.Chapter == edit.Chapter && p.Minute == edit.Minute;
        var edits = previous.Where(p => !Matches(p)).ToList();
        if (!remove)
        {
            var known = ProfileCharacteristic.Find(edit.Trait);
            if (known != null && (known.Directed != (edit.TargetId != null) || known.Key != edit.CatalogTrait) &&
                edits.Count == previous.Count)
                throw new InvalidOperationException(known.Directed ? "Choose Relationships for this trait." : "Choose Personal for this trait.");
            if (edits.Count >= limit)
                throw new InvalidOperationException($"This profile has reached the limit of {limit} adjustments.");
            // A typed score can never supply an observation, permission or citation.
            var storedKey = previous.LastOrDefault(Matches)?.Trait ?? edit.Trait;
            edits.Add(new(edit.ActorId, edit.TargetId, storedKey, edit.Chapter, edit.Minute, edit.Value, edit.Step,
                Duration: edit.Duration, EditRevision: editRevision));
        }
        return edits.ToArray();
    }

    private static ProfileTrack[] Tracks(BookEdition book, Reading state, string actor, string? target, bool installation,
        IReadOnlyList<ApprovedTrait> discoveries)
    {
        var edits = (state.ProfileEdits ?? []).Where(p => p.ActorId == actor && p.TargetId == target)
            .OrderBy(p => p.Chapter).ThenBy(p => p.Minute).ToLookup(p => p.CatalogTrait);
        var defaults = installation && target == null ? InstallationProfiles.Measures.ToArray() :
            ProfileCharacteristic.For(target).ToArray();
        var extra = book.ProfileBaseline.Concat(book.ProfileAuthors).Where(t => t.Key.Actor == actor && t.Key.Target == target)
            .Select(t => t.Key.Trait).Concat(edits.Select(t => t.Key))
            .Except(defaults.Select(t => t.Key), StringComparer.Ordinal)
            .Where(ProfileCharacteristic.ValidKey).Order(StringComparer.Ordinal)
            .Select(key => discoveries.FirstOrDefault(d => d.Key == key) is { } known
                ? new ProfileCharacteristic(key, known.Label, "Discovered", "Approved from repeated published evidence.", target != null)
                : ProfileCharacteristic.Custom(key));
        return defaults.Concat(extra).Select(t =>
        {
            var author = book.ProfileAuthors[(actor, target, t.Key)].ToArray();
            var manuscript = ProfileTimeline.Manuscript(book.ProfileBaseline[(actor, target, t.Key)]);
            return new ProfileTrack(t.Key, t.Label, t.Group, ProfileTimeline.AuthorBaseline(manuscript, author),
                ProfileTimeline.Resolve(book, state, actor, target, t.Key), edits[t.Key].ToArray(), author, t.Description)
                { Directed = target != null, Manuscript = manuscript };
        }).ToArray();
    }

    private static ProfileSnapshot Snapshot(ProfileEditions.Editor editor, StoredRun row, Cast cast,
        string actor, string? target, bool dashboard = false)
    {
        var edition = editor.Edition;
        var book = edition.Book;
        var state = row.Save.State;
        var chapter = edition.Scene(state.SceneId).Chapter;
        bool installation = editor.Cast.People.Any(p => p.Kind == "installation" &&
            p.Id == editor.Cast.IdFor(actor, chapter));
        var tracks = Tracks(book, state, actor, target, installation, editor.Discoveries);
        var targets = book.ProfileBaseline.Concat(book.ProfileAuthors).Where(t => t.Key.Actor == actor).Select(t => t.Key.Target ?? "")
            .Concat((state.ProfileEdits ?? []).Where(p => p.ActorId == actor).Select(p => p.TargetId ?? ""))
            .Distinct(StringComparer.Ordinal).ToArray();
        int minute = ProfileTimeline.Elapsed(book, state);
        bool baseline = ProfileTimeline.UsesBaseline(state, actor, target);
        // The target observes the speaker. Only the speaker's own goals and
        // memories use the forward direction. All are at the saved turn.
        ProfileRelationship? relationship = null;
        if (target != null)
        {
            var active = ProfileTimeline.Active(book, state, actor, target);
            bool personalBaseline = ProfileTimeline.UsesBaseline(state, actor, null);
            var comparisons = new List<ProfileComparison>();
            // Verified impressions arrive newest first. Keep the two standard
            // scores available even when this listener has no current estimate.
            var observed = ProfileTimeline.ObservedTraits(book, state, target, actor);
            foreach (var key in observed.Append("contempt").Append("dismissiveness").Distinct(StringComparer.Ordinal))
            {
                if (ProfileCharacteristic.Find(key) is not { } trait) continue;
                var impression = ProfileTimeline.Perception(book, state, target, actor, key);
                if (impression == null && key is not ("contempt" or "dismissiveness")) continue;
                int? actual = trait.Directed ? active.Directed(key) : active.Personal(key);
                comparisons.Add(new(trait, actual, Source(trait, actual), trait.Directed ? baseline : personalBaseline,
                    impression));
            }
            relationship = new(cast.People.First(p => p.Id == actor).Name, cast.People.First(p => p.Id == target).Name,
                chapter, minute, state.Revision, comparisons,
                ProfileTimeline.Episodes(book, state, target, actor).FirstOrDefault(),
                ProfileTimeline.Objectives(book, state, actor, target), ProfileTimeline.Episodes(book, state, actor, target))
            {
                Dynamics = ProfileCharacteristic.Defaults.Where(t => t.DynamicRelationship).Select(t =>
                {
                    var value = active.Directed(t.Key);
                    return new ProfileComparison(t, value, Source(t, value), baseline, null);
                }).ToArray()
            };
        }
        // Build the larger private projection only when a dashboard page
        // needs it, after checking access, ownership and both selected roles.
        ProfileDashboard? report = null;
        if (dashboard)
        {
            GraphView? graph = null;
            string actorName = cast.People.First(p => p.Id == actor).Name;
            report = new(actorName, relationship?.Target, target, state.Revision,
                ProfileTimeline.Psychology(book, state, actor, target),
                ProfileTimeline.BehaviorBaseline(book, state, actor, target),
                ProfileTimeline.TurningPoints(book, state, actor),
                target == null ? [] : ProfileTimeline.ObservationHistory(book, state, target, actor),
                relationship, cast.People.ToDictionary(p => p.Id, p => p.Name, StringComparer.Ordinal))
            {
                Tracks = target == null ? tracks : [.. Tracks(book, state, actor, null, installation, editor.Discoveries), .. tracks],
                // Resolve only the validated counterpart, only when both sides
                // are requested. Never infer the reciprocal value from this one.
                Counterpart = target == null || relationship == null ? null : new(() =>
                {
                    bool machine = editor.Cast.People.Any(p => p.Kind == "installation" &&
                        p.Id == editor.Cast.IdFor(target, chapter));
                    return new(relationship.Target, actorName, actor,
                        [.. Tracks(book, state, target, null, machine, editor.Discoveries),
                            .. Tracks(book, state, target, actor, machine, editor.Discoveries)],
                        ProfileTimeline.TurningPoints(book, state, target),
                        ProfileTimeline.ObservationHistory(book, state, actor, target),
                        (key, directed) => ProfileTimeline.Breakdown(book, state, target, directed ? actor : null, key));
                }),
                StoryMinute = revision => revision > 0 && revision <= state.Revision && revision <= state.Turns.Count &&
                    state.Turns[revision - 1].Revision == revision && state.Turns[revision - 1].Minute <= state.Minute
                        ? state.Turns[revision - 1].Minute : null,
                ActorId = actor,
                Breakdown = (key, directed) => ProfileTimeline.Breakdown(book, state, actor, directed ? target : null, key),
                SocialContext = pairOnly => ProfileTimeline.SocialContext(book, state, actor, pairOnly ? target : null),
                Knowledge = pairOnly => ProfileTimeline.Knowledge(book, state, actor, pairOnly ? target : null),
                Transmissions = pairOnly => ProfileTimeline.Transmissions(book, state, actor, pairOnly ? target : null),
                Sensitivities = () => ProfileTimeline.Sensitivities(book, state, actor),
                VoiceBasis = ProfileTimeline.VoiceBasis(book, state, actor),
                Voice = ProfileTimeline.Voice(book, state, actor, target),
                Associations = ProfileTimeline.Associations(book, state, actor),
                Adaptations = ProfileTimeline.Adaptations(book, state, actor),
                Expectations = target == null ? [] : ProfileTimeline.Expectations(book, state, target, actor),
                Forecasts = target == null ? [] : ProfileTimeline.Forecasts(book, state, target, actor),
                Subjects = ProfileTimeline.Subjects(book, state, actor, target),
                Intentions = ProfileTimeline.Intentions(book, state, actor, target),
                Opportunities = new(() => ProfileTimeline.Opportunities(book, state, actor, target)),
                Perspectives = target == null ? [] : ProfileTimeline.Perspectives(book, state, actor, target),
                ContextPatterns = target == null ? [] : ProfileTimeline.ContextPatterns(book, state, actor, target),
                // This closure exists only on the authorized server-side snapshot.
                // It cannot load another edition, reading or focus character.
                Graph = at => graph != null && graph.Chapter == at ? graph :
                    (graph = Network(book, state, editor.Cast, cast, actor, at))
            };
            report.IncludeResilience(book, state);
            report.IncludeInnerLife(book, state);
        }
        return new(row.Revision, cast.People, cast.Chapters, actor, target,
            cast.Chapters.Contains(chapter) ? chapter : cast.Chapters[0], minute,
            tracks, ProfileTimeline.Explain(book, state, actor, target),
            baseline, targets, editor.AuthorRevision,
            CanEstimate: editor.CanEstimate && !installation, Relationship: relationship, Dashboard: report);

        string? Source(ProfileCharacteristic trait, int? value)
        {
            if (value == null) return null;
            var curve = trait.Directed ? tracks.FirstOrDefault(t => t.Key == trait.Key)?.Reading
                : ProfileTimeline.Resolve(book, state, actor, null, trait.Key);
            if (curve == null || ProfileTimeline.SourcePoint(curve, chapter, minute) is not { } point) return null;
            // Temporary edits may have acquired a chapter boundary in the
            // resolved series. Use the actual source, never just its value.
            if (point.EditRevision is int revision) return $"Private override · after turn {revision}";
            if (point.Evidence == null && state.ProfileEdits?.Any(e => e.ActorId == actor &&
                e.TargetId == (trait.Directed ? target : null) && e.CatalogTrait == trait.Key &&
                e.Chapter == point.Chapter && e.Minute == point.Minute) == true)
                return "Private override";
            if (point.Evidence == "Author baseline") return "Author baseline";
            if (ProfileTrack.Derived(point.Evidence)) return "Derived estimate";
            if (point.Evidence == "Standing value at the start of the chapter.") return "Restored after a temporary edit";
            if (point.Evidence?.StartsWith("This reading · Turn ", StringComparison.Ordinal) == true)
                return "Changed during this reading";
            if (point.Evidence?.StartsWith("Cast assessment · ", StringComparison.Ordinal) == true)
                return "Cast assessment";
            if (point.Evidence?.StartsWith("Ollama estimate", StringComparison.Ordinal) == true)
                return "Shared estimate";
            return point.Value == value ? "Shared baseline" : "Interpolated score";
        }
    }

    private static GraphView Network(BookEdition book, Reading state, ProfileCast index, Cast cast, string actor, int chapter)
    {
        if (!cast.Chapters.Contains(chapter)) throw new InvalidOperationException("Choose a chapter in this edition.");
        // Names are search terms only. Rebuild membership at the preview date
        // so a short label cannot carry the previous holder's identity.
        var owners = cast.People.ToDictionary(p => p.Id, p => index.IdFor(p.Id, chapter), StringComparer.Ordinal);
        var focus = owners[actor];
        var registered = index.People.ToDictionary(p => p.Id, p => p.Name, StringComparer.Ordinal);
        var people = cast.People.GroupBy(p => owners[p.Id]).ToDictionary(group => group.Key, group =>
        {
            var roles = group.OrderByDescending(p => p.Id == group.Key).ThenBy(p => p.Id, StringComparer.Ordinal).ToArray();
            var labels = roles.Select(p => p.Name).Append(registered.GetValueOrDefault(group.Key))
                .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return new GraphPerson(roles[0].Name, roles.Select(p => p.Id).ToArray(), labels);
        }, StringComparer.Ordinal);
        return new(chapter, focus, owners, people, Edges);

        IReadOnlyList<GraphLink> Edges(string trait, int minute, IReadOnlySet<string>? include)
        {
            if (minute is < 0 or >= ProfileTimeline.MinutesPerChapter ||
                ProfileCharacteristic.Find(trait) is not { Directed: true }) return [];
            var allowed = include?.Where(people.ContainsKey).SelectMany(id => people[id].Roles).ToHashSet(StringComparer.Ordinal);
            var edges = people[focus].Roles.SelectMany(id => ProfileTimeline.Graph(book, state, id, trait, chapter, minute, allowed));
            var links = new List<GraphLink>();
            foreach (var group in edges.Where(e => owners.ContainsKey(e.ActorId) && owners.ContainsKey(e.TargetId))
                         .GroupBy(e => (From: owners[e.ActorId], To: owners[e.TargetId])))
            {
                var (from, to) = group.Key;
                if (from == to) continue;
                // Select an intact pair of receipts. Combining a private value
                // from one role with observations of another would invent history.
                var ranked = group.OrderByDescending(Evidence)
                    .ThenByDescending(e => e.ActorId == from && e.TargetId == to)
                    .ThenByDescending(e => e.ActorId == actor || e.TargetId == actor)
                    .ThenBy(e => e.ActorId, StringComparer.Ordinal).ThenBy(e => e.TargetId, StringComparer.Ordinal)
                    .ToArray();
                var best = ranked[0];
                var distinct = ranked.Where(e => e == best || Evidence(e) > 0 ||
                        e.Manuscript != best.Manuscript || e.Author != best.Author)
                    .DistinctBy(e => (e.Manuscript, e.Author, e.Actual, e.Expressed, e.Perceived, e.Change, e.Reason))
                    .ToArray();
                links.Add(new(from == focus ? to : from, from == focus, distinct));
            }
            return links;
        }

        static int Evidence(ProfileEdge edge) =>
            edge.Reason == "Private adjustment" ? 5 :
            edge.Expressed != null || edge.Perceived != null ? 4 :
            edge.Reason != null || edge.Actual != edge.Author ? 3 :
            edge.Author != edge.Manuscript ? 2 : 0;
    }

    private sealed record Cast(IReadOnlyDictionary<string, string> Names, ProfilePerson[] People, int[] Chapters)
    {
        internal void Validate(string actor, string? target)
        {
            if (!Names.ContainsKey(actor) || target != null && (!Names.ContainsKey(target) || actor == target))
                throw new InvalidOperationException("Choose a character and a different person for the relationship.");
        }

        internal static Cast For(PublishedBook edition, SavedRun reading)
        {
            var book = edition.Book;
            var names = book.Characters.Where(c => c.Id != "source-narrator")
                .ToDictionary(c => c.Id, c => c.Name, StringComparer.Ordinal);
            foreach (var (id, name) in book.ProfileCastNames) names.TryAdd(id, name);
            var chapters = new SortedSet<int>();
            foreach (var scene in book.Scenes)
            {
                if (PovChoices.IsPicker(book, scene)) continue;
                chapters.Add(scene.Chapter);
                if (scene.ViewpointId != "source-narrator")
                    names.TryAdd(scene.ViewpointId, scene.ViewpointName ?? "Main character");
                foreach (var person in scene.People) names.TryAdd(person.Id, person.Name);
            }
            if (names.Count == 0 || chapters.Count == 0)
                throw new InvalidOperationException("This edition has no character profiles.");
            var current = edition.Scene(reading.State.SceneId);
            var portraits = PassageLayout.Portraits(book, current, reading).ToLookup(p => p.Name, p => p.File);
            var counts = names.Values.CountBy(s => s, StringComparer.CurrentCultureIgnoreCase)
                .ToDictionary(StringComparer.CurrentCultureIgnoreCase);
            var people = names.Select(pair =>
            {
                var (id, name) = pair;
                var unique = counts[name] == 1;
                var label = unique ? ReaderName.Display(name) : $"{ReaderName.Display(name)} ({id})";
                string? portrait = null;
                if (unique && portraits[name].FirstOrDefault() is { } file &&
                    PassageLayout.AllowsArt(edition, reading, file, null, 0))
                    portrait = edition.AssetUrl(file, reading.State.Id);
                return new ProfilePerson(id, label, portrait);
            }).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            return new(names, people, [.. chapters]);
        }
    }
}
