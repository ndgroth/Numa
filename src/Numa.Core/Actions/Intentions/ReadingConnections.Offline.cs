namespace Numa.Core;

internal static partial class ReadingConnections
{
    // An intention is a reason to compare passages, never the cause of the
    // later event. Only an intervening action can establish that connection.
    internal static MemoryMatch? Offline(BookEdition book, Scene scene, Reading state,
        MemoryCandidate earlier, string passage, Lazy<SemanticGraph> graph)
    {
        if (earlier.Revision < 1 || earlier.Revision >= state.Revision || earlier.Revision > state.Turns.Count ||
            scene.Id != state.SceneId || book.FindScene(state.Turns[earlier.Revision-1].SceneId) is not { } origin ||
            origin.Id == scene.Id || origin.ViewpointId != scene.ViewpointId || origin.HistoryScope != scene.HistoryScope ||
            origin.Chapter > scene.Chapter) return null;
        if (ConditionalConsequence(book,scene,state,origin,earlier,passage) is { } consequence)
            return new(earlier.Revision,"cause",consequence);
        var quote = AliasQuote(book,scene,state,SemanticWorld.Clean(earlier.Cue),passage,graph.Value);
        return quote != null && MemoryMatch.ValidQuote(passage,quote) ? new(earlier.Revision,"alias",quote) : null;
    }

    // Reconstructed histories can append an exact consequence to a later
    // opening. A visit, a private prerequisite or an initial fact is not
    // evidence that the reader made the relevant choice.
    private static string? ConditionalConsequence(BookEdition book, Scene scene, Reading state, Scene origin,
        MemoryCandidate earlier, string passage)
    {
        if (SceneContinuity.Arrival(scene,state) is not { Held:null, Requires:[var fact] } arrival ||
            passage != arrival.Passage || !passage.StartsWith(scene.Passage+"\n\n",StringComparison.Ordinal))
            return null;
        var quote = passage[(scene.Passage.Length+2)..].Trim();
        if (!MemoryMatch.ValidQuote(passage,quote) || scene.Passage.Contains(quote,StringComparison.Ordinal)) return null;
        return EstablishedBy(book,scene,state,fact) is { } cause && cause.Turn.Revision > earlier.Revision &&
            cause.Turn.FromSceneId == origin.Id &&
            WorldStudy.FindPhrase(cause.Action.Label,earlier.Cue,StringComparison.OrdinalIgnoreCase) >= 0
            ? quote : null;
    }

    // Imported threads already bind later choices to specific, actor-visible
    // observations. Explain that dependency without revealing arc titles,
    // unused alternatives, or the outcome of the choice still on screen.
    internal static string? EarlierChoice(BookEdition book, Scene scene, Reading state, StoryAction action)
    {
        if (action.ContinuationOf is > 0 and int revision && revision <= state.Turns.Count &&
            state.Turns[revision - 1] is { Label.Length: <= 120 } earlier && earlier.Revision == revision &&
            book.FindScene(earlier.FromSceneId) is { } source && source.ViewpointId == scene.ViewpointId &&
            source.HistoryScope == scene.HistoryScope && source.Actions.Find(a => a.Id == earlier.ActionId) is { } prior &&
            PersonalSignal.Performed(source, prior, earlier) && PassageSafety.Allows(book, scene, state, earlier.Label))
            return earlier.Label;
        if (action.Requires is not [var fact] || scene.Interventions.Count != 0 ||
            scene.Id != state.SceneId || state.Branch != null || ReadingWorld.Position(state) >= 0 ||
            !scene.Actions.Any(a => a.Id == action.Id) || ReadingControls.Utility(action) ||
            EstablishedBy(book,scene,state,fact) is not { } cause ||
            cause.Action.Label == action.Label || cause.Action.Label.Length > 120 ||
            !PassageSafety.Allows(book,scene,state,cause.Action.Label)) return null;
        return cause.Action.Label;
    }

    private static (Turn Turn, StoryAction Action)? EstablishedBy(BookEdition book, Scene scene, Reading state, string fact)
    {
        if (!state.Facts.Contains(fact) || !book.FactsById.TryGetValue(fact,out var definition) ||
            !FactVisibility.ForViewpoint(definition,scene)) return null;
        for (int i = state.Turns.Count-1; i >= Math.Max(0,state.Turns.Count-256); i--)
        {
            var turn = state.Turns[i];
            if (turn.Audit is not { } audit) continue;
            var receipt = audit.Changes.FirstOrDefault(c => c.Kind == "fact" && c.Subject == fact);
            if (receipt == null) continue;
            return EstablishingAction(book,scene,turn,receipt) is { } decision ? (turn,decision) : null;
        }
        return null;
    }

    internal static StoryAction? EstablishingAction(BookEdition book,Scene scene,Turn turn,StoryChange receipt)
    {
        if (book.FindScene(turn.FromSceneId) is not { Interventions.Count:0 } origin ||
            origin.Id == scene.Id || origin.HistoryScope != scene.HistoryScope || origin.Chapter > scene.Chapter ||
            origin.ViewpointId != scene.ViewpointId || turn.Audit?.Actor != scene.ViewpointId ||
            receipt.Kind != "fact" || receipt.Effect != "established" || receipt.CauseRevision != turn.Revision ||
            !receipt.KnownTo.Contains(scene.ViewpointId)) return null;
        var decision = origin.Actions.Find(a => a.Id == turn.ActionId && a.Add.Contains(receipt.Subject));
        return decision != null && !ReadingControls.Utility(decision) ? decision : null;
    }

    private static string? AliasQuote(BookEdition book, Scene scene, Reading state, string cue, string passage,
        SemanticGraph graph)
    {
        // The graph is already projected for the acting character. Confirm
        // history as well, using the source revision of each definition.
        bool SameRoute(SemanticRelation edge)
        {
            if (edge.Source == "passage") return edge.Revision == state.Revision;
            // A passage was visible before leaving it, including revision
            // zero. The outcome of that same turn was seen one revision later.
            int index = edge.Source switch
            {
                "earlier passage" => edge.Revision,
                "performed action" => edge.Revision-1,
                _ => -1
            };
            return index >= 0 && index < state.Turns.Count &&
                book.FindScene(state.Turns[index].FromSceneId) is { } source &&
                source.HistoryScope == scene.HistoryScope && source.ViewpointId == scene.ViewpointId &&
                source.Chapter <= scene.Chapter;
        }

        var comparer = StringComparer.OrdinalIgnoreCase;
        var forward = new Dictionary<string,string>(comparer);
        var backward = new Dictionary<string,string>(comparer);
        var ambiguous = new HashSet<string>(comparer);
        foreach (var edge in graph.Relations)
        {
            if (edge.Relation is not ("means" or "also called" or "no longer means") || !SameRoute(edge)) continue;
            if (edge.Relation == "no longer means" || edge.Confidence == KnowledgeConfidence.Disputed)
            {
                ambiguous.Add(edge.Subject);
                continue;
            }
            if (edge.Confidence != KnowledgeConfidence.Inferred) continue;
            Add(forward,edge.Subject,edge.Object);
            Add(backward,edge.Object,edge.Subject);
        }

        void Add(Dictionary<string,string> links,string key,string term)
        {
            if (!links.TryAdd(key,term) && !comparer.Equals(links[key],term)) ambiguous.Add(key);
        }

        // Match a whole name, never a shared word in a longer description.
        // Two unambiguous definitions can bridge a book's local vocabulary.
        var seen = new HashSet<string>(comparer) { cue };
        var pending = new Queue<(string Term,int Depth)>();
        pending.Enqueue((cue,0));
        string? match = null;
        while (pending.TryDequeue(out var current))
        {
            if (ambiguous.Contains(current.Term)) continue;
            foreach (var term in new[] { forward.GetValueOrDefault(current.Term), backward.GetValueOrDefault(current.Term) })
            {
                if (term == null || term.Length < 2 || ambiguous.Contains(term) || !seen.Add(term)) continue;
                if (current.Depth == 0) pending.Enqueue((term,1));
                int at = WorldStudy.FindPhrase(passage,term,StringComparison.OrdinalIgnoreCase);
                if (at < 0) continue;
                if (match != null) return null;
                match = passage.Substring(at,term.Length);
            }
        }
        return match == null ? null : WorldStudy.Excerpt(passage,match,exact:true);
    }
}
