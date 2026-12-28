namespace Numa.Core;

public sealed record ProfileEdge(string ActorId, string TargetId, int? Manuscript, int? Author,
    int? Actual, int? Expressed, int? Perceived, int? Change, string? Reason);

public static partial class ProfileTimeline
{
    // One anchor per position. A conflict between alternate routes needs
    // a specific reading before it can supply a value.
    public static ProfilePoint[] Manuscript(IEnumerable<ProfilePoint> points) =>
        points.GroupBy(p => (p.Chapter, p.Minute)).Select(group =>
            group.FirstOrDefault(p => p.SceneId == null) ??
            (group.All(p => p.Value == group.First().Value && p.Step == group.First().Step) ? group.First() : null))
            .OfType<ProfilePoint>().OrderBy(Position).ToArray();

    // Developer projection of one neighborhood. A person can be the source
    // or the destination. Never fill in a reverse edge by symmetry.
    public static IReadOnlyList<ProfileEdge> Graph(BookEdition book, Reading state, string actorId,
        string trait, int chapter, int minute, IReadOnlySet<string>? include = null)
    {
        trait = ProfileCharacteristic.CatalogKey(trait);
        if (state.BookId != book.Id || state.Edition != book.Edition || string.IsNullOrWhiteSpace(actorId) ||
            chapter < 0 || minute is < 0 or >= MinutesPerChapter ||
            ProfileCharacteristic.Find(trait) is not { Directed: true } descriptor || descriptor.Key != trait ||
            book.FindScene(state.SceneId) is not { } here) return [];
        var history = Experiences(book, state, here);
        var neighbors = new HashSet<string>(StringComparer.Ordinal);
        void Include(string who, string? other)
        {
            if (other == null || who == other || who != actorId && other != actorId) return;
            var id = who == actorId ? other : who;
            if (include == null || include.Contains(id)) neighbors.Add(id);
        }
        foreach (var pair in history.Encounters.Keys) Include(pair.Observer, pair.Actor);
        foreach (var key in history.Changes.Keys.Concat(history.Edits.Keys))
            if (descriptor.DynamicRelationship || key.Trait == trait) Include(key.Actor, key.Target);
        foreach (var group in book.ProfileBaseline.Concat(book.ProfileAuthors))
            if (descriptor.DynamicRelationship || group.Key.Trait == trait) Include(group.Key.Actor, group.Key.Target);
        var edges = new List<ProfileEdge>();
        foreach (var other in neighbors.Take(512))
        {
            Add(actorId, other);
            Add(other, actorId);
        }
        return edges;

        void Add(string actor, string target)
        {
            var key = (actor, target, trait);
            var owner = book.ProfileIdentities.At(actor, target, chapter);
            bool Belongs(ProfilePoint point) => owner == book.ProfileIdentities.At(actor, target, point.Chapter);
            var manuscript = Manuscript(book.ProfileBaseline[key].Where(Belongs));
            var author = AuthorBaseline(manuscript, book.ProfileAuthors[key].Where(Belongs).ToArray());
            var raw = Evaluate(manuscript, chapter, minute);
            var shared = Evaluate(author, chapter, minute);
            var series = Resolve(book, state, actor, target, trait);
            bool current = chapter == here.Chapter && minute == history.Elapsed;
            int? actual = current ? Active(book, state, actor, target).Directed(trait) :
                Evaluate(series, chapter, minute);
            int? prior = chapter > 0 && owner == book.ProfileIdentities.At(actor, target, chapter - 1)
                ? Evaluate(series, chapter - 1, minute) : null;

            int? expressed = null, perceived = null;
            if (Position(chapter, minute) <= Position(here.Chapter, history.Elapsed) &&
                owner == book.ProfileIdentities.At(actor, target, here.Chapter) &&
                history.Encounters.TryGetValue((target, actor), out var encounters))
            {
                var samples = encounters.Displays.Where(e => e.Cue.Trait == trait && e.Time <= Position(chapter, minute))
                    .OrderByDescending(e => e.Revision).Take(12).ToArray();
                if (samples.Length != 0 && Interpret(AtDelivery(book, state, target, actor, samples[0].Revision),
                        trait, Position(chapter, minute), samples) is { } impression)
                {
                    expressed = impression.Expressed;
                    perceived = impression.Perceived;
                }
            }
            if (raw == null && shared == null && actual == null && expressed == null) return;
            var point = actual == null ? null : SourcePoint(series, chapter, minute);
            var reason = point?.Evidence?.StartsWith("Relationship estimate · ", StringComparison.Ordinal) == true
                ? point.Evidence : point?.EditRevision != null ? "Private adjustment" :
                point?.Evidence?.StartsWith("This reading · ", StringComparison.Ordinal) == true
                    ? "Changed by an event in this reading" : null;
            edges.Add(new(actor, target, raw, shared, actual, expressed, perceived, actual - prior, reason));
        }
    }
}
