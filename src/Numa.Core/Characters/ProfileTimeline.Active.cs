namespace Numa.Core;

// A short-lived view for one decision. Never cache this on the edition or
// share it between readings. Missing evidence is distinct from a score of 0.
public sealed class ActiveProfile
{
    private readonly Func<string, bool, int?>? resolve;
    private readonly Dictionary<(string Trait, bool Directed), int?> values = [];
    internal ActiveProfile(Func<string, bool, int?>? resolve) => this.resolve = resolve;
    internal static ActiveProfile Empty { get; } = new(null);
    public bool Enabled => resolve != null;
    public int? Personal(string trait) => Read(trait, false);
    public int? Directed(string trait) => Read(trait, true);
    public int? Value(string trait) => Directed(trait) ?? Personal(trait);

    private int? Read(string trait, bool directed)
    {
        if (resolve == null) return null;
        if (!values.TryGetValue((trait, directed), out int? result))
            values[(trait, directed)] = result = resolve(trait, directed);
        return result;
    }
}

public static partial class ProfileTimeline
{
    public static bool Enabled(BookEdition book, Reading state) =>
        book.Id == state.BookId && book.Edition == state.Edition &&
        (book.ProfileBaseline.Count > 0 || book.ProfileAuthors.Count > 0 ||
         book.ProfileReasoning && state.Turns.Count > 0 ||
         state.ProfileEdits is { Count: > 0 } || state.ProfileInfluences is { Count: > 0 });

    public static bool UsesBaseline(Reading state, string actorId, string? targetId) =>
        state.ProfileInfluences?.Contains(new(actorId, targetId, Disabled: true)) != true;

    public static ActiveProfile Active(BookEdition book, Reading state, string actorId, string? targetId = null) =>
        ProfileAt(book, state, actorId, targetId, true);

    // A derived estimate cannot corroborate its own source or colour
    // the same observations from which it was inferred.
    internal static ActiveProfile Direct(BookEdition book, Reading state, string actorId, string? targetId = null) =>
        ProfileAt(book, state, actorId, targetId, false);

    private static ActiveProfile ProfileAt(BookEdition book, Reading state, string actorId, string? targetId, bool estimates)
    {
        if (!Enabled(book, state) || string.IsNullOrWhiteSpace(actorId) || actorId == targetId ||
            book.FindScene(state.SceneId) is not { } here) return ActiveProfile.Empty;

        bool personal = UsesBaseline(state, actorId, null);
        bool directed = targetId != null && UsesBaseline(state, actorId, targetId);
        var history = Experiences(book, state, here);
        int minute = history.Elapsed;
        long now = Position(here.Chapter, minute);
        if (!personal && !directed && history.Edits.Count == 0) return ActiveProfile.Empty;
        return new(Read);

        int? Read(string trait, bool relationship)
        {
            if (relationship && targetId == null) return null;
            string? other = relationship ? targetId : null;
            bool useBaseline = relationship ? directed : personal;
            var sourceTrait = trait;
            if (relationship) trait = ProfileCharacteristic.CatalogKey(trait);
            var key = (actorId, other, trait);
            var track = history.Current(actorId, other, trait);
            var edit = history.Edits.GetValueOrDefault(track)?.LastOrDefault(p =>
                p.Duration == ProfileDuration.ChapterOnly
                    ? p.Chapter == here.Chapter && (!p.Step || p.Minute <= minute)
                    : Position(p) <= now);
            bool derived = estimates && relationship && useBaseline && ProfileCharacteristic.Find(trait)?.DynamicRelationship == true;
            if (!derived && edit == null && (!useBaseline || !book.ProfileBaseline.Contains(key) &&
                !book.ProfileAuthors.Contains(key) && !history.Changes.ContainsKey(track))) return null;
            // A private adjustment can still be auditioned in isolation.
            // Stop using it as soon as the next editorial anchor takes over.
            if (!useBaseline && edit is { Duration: ProfileDuration.UntilNextPoint } &&
                HasReset(book, state, here, actorId, other, trait, Position(edit), now)) return null;
            var (basis, curve) = Project(book, here, history, track);
            // A general score cannot be used as evidence for a specific
            // interest. Only an explicit legacy source can answer that query.
            if (sourceTrait != trait && SourcePoint(basis, here.Chapter, minute)?.Trait is not
                (ProfileCharacteristic.LegacyDomination or "femdomInterest")) return null;
            int? direct = curve == null ? Evaluate(basis, here.Chapter, minute) : Rating(curve.At(now));
            return direct ?? (derived ? new RelationshipInputs(book, state, here, history, track)
                .Estimate(here.Chapter, minute)?.Value : null);
        }
    }
}
