namespace Numa.Core;

// Values are rounded at the display boundary. Limits accounts for clipping
// of the combined private adjustment and the 0–100 scale.
public sealed record ProfileComponents(int Reference, int Retained, int Lasting, int Temporary, int Measured, int Limits)
{
    public int Total => Reference + Retained + Lasting + Temporary + Measured + Limits;
}

public sealed record ProfileCause(int Revision, int Chapter, int Minute, string Reason,
    int? Before, int? After, bool Lasting, bool Easing, int? Confidence, int? ParentRevision);
public sealed record ProfileConsequence(int Revision, int Chapter, int? ParentRevision, string Reason,
    int? Value, string Kind);
public sealed record ProfileBreakdown(string Trait, int? Manuscript, int? Author, int? Edited, int? Actual,
    ProfileComponents? Components, string? Estimate, IReadOnlyList<ProfileCause> Causes,
    IReadOnlyList<ProfileConsequence> Consequences);

public static partial class ProfileTimeline
{
    private sealed partial class ExperienceCurve
    {
        internal ProfileComponents? Parts(long at)
        {
            var memory = MemoryAt(at);
            if (Rating(Sample(at, memory)) is not int score) return null;
            int? initial = Evaluate(basis, (int)(at / MinutesPerChapter), (int)(at % MinutesPerChapter));
            int reference = initial ?? memory.Seed;
            if (memory.Last != null && (lifetime == Lifetime.Physical || initial == null && lifetime == Lifetime.Ledger))
                return new(initial ?? score, 0, 0, 0, score - (initial ?? score), 0);
            int balance = (int)Math.Round(Remaining(memory, at), MidpointRounding.AwayFromZero);
            return new(reference, memory.Retained, memory.Lasting, balance - memory.Retained, 0,
                score - reference - memory.Lasting - balance);
        }
    }

    // One selected trait on demand. The current score and the event graph
    // use exactly the same projection as the engine, including edit order,
    // a provisional first observation and corrections in the same minute.
    public static ProfileBreakdown? Breakdown(BookEdition book, Reading state, string actor, string? target, string trait)
    {
        if (state.BookId != book.Id || state.Edition != book.Edition || actor == target ||
            string.IsNullOrWhiteSpace(actor) || string.IsNullOrWhiteSpace(trait) ||
            book.FindScene(state.SceneId) is not { } site) return null;
        if (target != null) trait = ProfileCharacteristic.CatalogKey(trait);
        var history = Experiences(book, state, site);
        var key = history.Current(actor, target, trait);
        var address = (actor, target, trait);
        var manuscript = OnRoute(book, site, history, book.ProfileBaseline[address].Where(p =>
            book.ProfileIdentities.At(actor, target, p.Chapter) == key.Owners), []);
        var author = OnRoute(book, site, history, key);
        var basis = Edited(history, key, author);
        var now = Position(site.Chapter, history.Elapsed);
        int? Level(IReadOnlyList<ProfilePoint> points) => Evaluate(points, site.Chapter, history.Elapsed);
        var profile = Active(book, state, actor, target);
        int? score = target == null ? profile.Personal(trait) : profile.Directed(trait);
        bool show = UsesBaseline(state, actor, target) && CanRecall(book, state, actor, target, out _);
        var causes = new List<ProfileCause>();
        var decisions = new List<ProfileConsequence>();
        ProfileComponents? parts = null;
        string? estimate = null;
        if (show && history.Changes.TryGetValue(key, out var changes))
        {
            var curve = new ExperienceCurve(key, basis, changes, history.Edits.GetValueOrDefault(key) ?? [],
                now, history.Chapters, history, causes);
            parts = curve.Parts(now);
        }
        if (score.HasValue && parts == null && Level(basis) == null && show && target != null &&
            ProfileCharacteristic.Find(trait)?.DynamicRelationship == true)
            estimate = new RelationshipInputs(book, state, site, history, key)
                .Estimate(site.Chapter, history.Elapsed)?.Evidence;
        if (parts?.Total != score) parts = null;
        if (score is int final && parts == null) parts = new(final, 0, 0, 0, 0, 0);
        if (show)
        {
            var revisions = causes.Select(c => c.Revision).ToHashSet();
            foreach (var e in state.SocialHistory.TakeLast(HistoryLimit).Reverse())
            {
                if (e.ActorId != actor || e.Kind != "exchange" || target != null && e.SubjectId != target ||
                    e.ProfileReaction is not { } reaction || e.Revision < 1 || e.Revision > state.Turns.Count ||
                    e.Revision > state.Revision || state.Turns[e.Revision - 1] is not { } turn ||
                    turn.Revision != e.Revision || turn.Minute != e.Minute ||
                    (e.Response == "initiative" ? turn.SceneId : turn.FromSceneId) != e.SceneId ||
                    book.FindScene(e.SceneId) is not { } prior || prior.HistoryScope != site.HistoryScope ||
                    book.ProfileIdentities.At(actor, target, prior.Chapter) != key.Owners) continue;
                var factor = reaction.Factors.FirstOrDefault(f => f.Trait == trait && f.Directed == (target != null));
                int? parent = (reaction.Causes ?? []).Append(reaction.EpisodeRevision ?? 0)
                    .Where(i => i > 0 && i < e.Revision && revisions.Contains(i)).Cast<int?>().FirstOrDefault();
                if (factor == null && parent == null) continue;
                decisions.Add(new(e.Revision, prior.Chapter, parent, reaction.Summary, factor?.Value,
                    e.Response == "initiative" ? "Spoke first" : "Response"));
                if (decisions.Count == 12) break;
            }
        }
        return new(trait, Level(manuscript), Level(author), Level(basis), score, parts, estimate,
            causes.TakeLast(48).Reverse().ToArray(), decisions.ToArray());
    }
}
