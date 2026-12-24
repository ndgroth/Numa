namespace Numa.BookStudio;

internal static partial class AlternativeHistories
{
    // A summary, a name in a remote cast record, or two similar words cannot
    // authorize a fork. Both ends must come from the same verified development.
    private static Candidate[] Select(StudioDraft draft, ImportedBook source)
    {
        if (draft.Literary is not { Reviews.Count: >0 } reading || reading.SourceHash != source.Sha256) return [];
        var people = ManuscriptCast.UniqueNames(draft.Cast.Where(c => c.Id != FullBookCompiler.BaselineId));
        var observations = reading.Observations.Where(o => o.Basis == "source").ToLookup(o => o.Evidence);
        var episodes = draft.Scenes.Where(s => s.Viewpoint != FullBookCompiler.BaselineId &&
                StudioSource.Short(s.Passage,1800))
            .SelectMany(s => s.Evidence.Select(e => (Scene:s,Evidence:e)))
            .ToLookup(item => (item.Scene.Chapter,item.Evidence.ParagraphId));
        var developments = VerifiedDevelopments(draft,observations);
        var later = developments.ToLookup(r => r.Earlier);
        var result = new List<Candidate>();
        foreach (var review in developments)
        {
            foreach (var a in observations[review.Earlier])
            {
                if (a.Kind == "belief") continue;
                foreach (var item in episodes[(a.Chapter,a.Evidence.ParagraphId)])
                {
                    var scene = item.Scene;
                    if (!item.Evidence.Quote.Contains(a.Evidence.Quote,StringComparison.Ordinal) ||
                        !TryActor(a,scene.Viewpoint,people,out var actor)) continue;
                    var b = observations[review.Later].FirstOrDefault(o => o.Chapter > a.Chapter &&
                        o.Kind != "belief" && TryActor(o,scene.Viewpoint,people,out _));
                    if (b == null) continue;
                    var other = a.People.FirstOrDefault(name => people.TryGetValue(StudioSource.Key(name),out var person) &&
                        person.Id != scene.Viewpoint && scene.Present.Contains(person.Id) &&
                        scene.Passage.Contains(name,StringComparison.Ordinal));
                    var dependencies = Descendants(b.Evidence,later);
                    var score = a.Importance + b.Importance + Math.Min(dependencies.Count,3)
                        + (review.Relation == "consequence" ? 4 : 0) + (a.Observer != null ? 2 : 0)
                        + (b.Observer != null ? 2 : 0) + (other != null ? 1 : 0);
                    result.Add(new(review.ThreadId!,scene,actor,b.Chapter,a.Evidence,b.Evidence,dependencies,
                        other == null ? null : people[StudioSource.Key(other)].Id,other,score));
                }
            }
        }
        // Prefer coverage across characters before revisiting a long central route.
        var ranked = result.OrderByDescending(c => c.Score).ThenBy(c => c.Origin.Order)
            .DistinctBy(c => (c.Origin.Viewpoint,c.Origin.Order)).ToArray();
        return ranked.DistinctBy(c => c.Origin.Viewpoint).Concat(ranked)
            .DistinctBy(c => c.ThreadId).Take(MaximumPaths).ToArray();
    }

    internal static bool TryActor(LiteraryObservation o,string role,IReadOnlyDictionary<string,CastProfile> people,
        out string name)
    {
        name = o.Observer ?? o.People.FirstOrDefault(n => people.GetValueOrDefault(StudioSource.Key(n))?.Id == role) ?? "";
        return name.Length > 0 && people.GetValueOrDefault(StudioSource.Key(name))?.Id == role &&
            (o.Observer != null || o.Evidence.Quote.Contains(name,StringComparison.Ordinal));
    }

    private static DevelopmentReview[] VerifiedDevelopments(StudioDraft draft,
        ILookup<StudioEvidence,LiteraryObservation> observations)
    {
        var threads = draft.Threads.ToLookup(t => t.Id);
        return (draft.Literary?.Reviews ?? []).Where(r => r is { Decision:"accept" or "arc", ThreadId:not null,
                Relation: "consequence" or "change" or "disclosure" } &&
            observations.Contains(r.Earlier) && observations.Contains(r.Later) &&
            threads[r.ThreadId].Any(t => t.Beats.Count >= 2 && t.Beats[0].Evidence == r.Earlier &&
                t.Beats[^1].Evidence == r.Later)).ToArray();
    }

    // The full editorial graph can include correlations and competing explanations.
    // Only an uninterrupted chain of unique, verified causes can invalidate events.
    internal static IReadOnlyList<StudioEvidence> CausalDescendants(StudioDraft draft, AlternativeHistory path)
    {
        var reconstructed = path.Continuation?.Reconstruction is { Version: PlanVersion };
        if (draft.Literary == null || !reconstructed && path.Dependencies.Count == 0) return [];
        var source = draft.Literary.Observations.Where(o => o.Basis == "source" && o.Kind != "belief").ToLookup(o => o.Evidence);
        var causes = UniqueCauses(VerifiedDevelopments(draft,source),source,path);
        // Only a new, checked reconstruction can supersede the twelve editorial
        // references used by a short history. Never trust a proposal's treatment
        // as proof that a timer should stop. The same source graph must prove it.
        if (reconstructed) return DescendantCauses(path.Later,causes).Keys.ToArray();
        var scope = path.Dependencies.ToHashSet();
        return Descendants(path.Later,causes.Where(r => scope.Contains(r.Later)).ToLookup(r => r.Earlier));
    }

    // Follow exact evidence edges, not chapter adjacency or a shared subject.
    // These are possible knock-on effects for editorial review, never reader knowledge.
    private static IReadOnlyList<StudioEvidence> Descendants(StudioEvidence initial,
        ILookup<StudioEvidence,DevelopmentReview> edges)
    {
        var found = new HashSet<StudioEvidence> { initial };
        var order = new List<StudioEvidence>();
        var pending = new Queue<StudioEvidence>();
        pending.Enqueue(initial);
        while (pending.TryDequeue(out var current))
        foreach (var link in edges[current])
        {
            if (!found.Add(link.Later)) continue;
            order.Add(link.Later);
            if (order.Count == 12) return order;
            pending.Enqueue(link.Later);
        }
        return order;
    }
}
