namespace Numa.Core;

// The server binds a temporary candidate number to the actual earlier turn.
// Neither the turn number nor any private edition keys go to the provider.
internal sealed record MemoryCandidate(int Revision, string Cue, string Evidence, string? Decision);

internal sealed record MemoryMatch(int Revision, string Relation, string Quote)
{
    // Explanations are only available on a passive connection. Do not
    // admit this category as a saved action, a prompt or a fact.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BehaviorReading? Behavior { get; init; }
    internal const int PassageLimit = 4000;
    internal const int CandidateLimit = ReaderIntentions.MaximumIntentions;

    // Only observed text and a closed interpretation category can come back.
    // The local categories require an independent, deterministic proof.
    internal static IReadOnlyList<string> Relations { get; } = ["promise-kept","promise-broken","supports-suspicion",
        "challenges-suspicion","deception-exposed","relationship-improved","relationship-strained","consequence","same-detail"];
    internal static bool ValidRelation(string relation) => Relations.Contains(relation,StringComparer.Ordinal);

    internal static bool ValidQuote(string passage, string quote) =>
        quote is { Length: >= 8 and <= 240 } && quote == quote.Trim() &&
        !quote.Any(char.IsControl) && quote.Any(char.IsLetterOrDigit) &&
        passage.Contains(quote,StringComparison.Ordinal);

    private static string? Description(string relation,bool french) => relation switch
    {
        "promise-kept" => french ? "Promesse tenue" : "A promise kept",
        "promise-broken" => french ? "Promesse rompue" : "A promise broken",
        "supports-suspicion" => french ? "Un indice à l’appui du soupçon" : "Support for a suspicion",
        "challenges-suspicion" => french ? "Un soupçon remis en question" : "A reason to doubt a suspicion",
        "deception-exposed" => french ? "Tromperie révélée" : "A deception uncovered",
        "relationship-improved" => french ? "Un rapprochement" : "A closer relationship",
        "relationship-strained" => french ? "Une relation tendue" : "A strained relationship",
        "consequence" => french ? "Une conséquence" : "A consequence",
        "same-detail" => french ? "Un même détail" : "The same detail",
        _ => null
    };

    internal string? Heading(bool french) => Relation switch
    {
        "behavior" when Behavior != null => french ? "Un geste sous un autre jour" : "An earlier moment in a new light",
        "alias" => french ? "Autre nom observé" : "Another name for the same detail",
        "cause" => french ? "Conséquence de votre choix" : "Consequence of your choice",
        _ => Description(Relation,french) is { } description
            ? (french ? "Lien possible · " : "Possible link · ") + description : null
    };
}

internal static partial class ReadingConnections
{
    internal static string Compare(BookEdition book,string earlier,string current,MemoryMatch? match)
    {
        bool french = StoryEnvironment.French(book);
        var heading = match?.Heading(french) is { } reason ? reason + "\n\n" : "";
        return heading + (french
            ? $"Passage précédent · {earlier}\n\nPassage actuel · {current}"
            : $"Earlier passage · {earlier}\n\nCurrent passage · {current}");
    }

    internal static MemoryCandidate Prior(Reading state,ReaderDirective directive)
    {
        var intention = directive.Intention!;
        var decision = state.Turns[directive.Revision-1].ActionId == "reader-detour"
            ? state.CharacterMemories.FindLast(m => m.Revision == directive.Revision &&
                m.CharacterId == directive.ActorId && m.SubjectId == directive.ActorId && m.Kind == "observed-detail")?.Item
            : null;
        return new(directive.Revision,intention.Cue,intention.Evidence,decision);
    }

    // A prior quotation is evidence of what this character read then. Never
    // send the reflection, unchosen alternatives or another actor's memories.
    internal static IReadOnlyList<MemoryCandidate> Candidates(BookEdition book, Scene scene, Reading state,
        string passage, IReadOnlyList<StoryAction> available, string? requestedCue = null)
    {
        if (state.Directives.Count == 0 || !ReaderIntentions.Available(scene,state) ||
            ReaderIntentions.Freedom(state) != NarrativeFreedom.Free || scene.ReplyReturn != null ||
            passage.Length is < 8 or > MemoryMatch.PassageLimit) return [];
        var candidates = new List<MemoryCandidate>();
        foreach (var entry in ReaderIntentions.EarlierIntentions(book,scene,state))
        {
            var intention = entry.Intention!;
            if (requestedCue != null && requestedCue != intention.Cue || intention.RecursIn(passage) ||
                available.Any(a => a.FulfillsIntention == entry.Revision)) continue;
            var earlier = Prior(state,entry);
            // A stable passage the actor actually marked is earlier evidence
            // even if its words do not occur in today's scene. Do not recover
            // an alternative opening or a mutable claim by scene ID alone.
            var origin = book.FindScene(state.Turns[entry.Revision-1].SceneId);
            var cited = origin is { Interventions.Count:0, Arrivals.Count:0, Claims.Count:0 } &&
                origin.Passage.Contains(earlier.Evidence,StringComparison.Ordinal) &&
                PassageSafety.Allows(book,origin,state,earlier.Evidence,visiblePassage:origin.Passage)
                ? earlier.Evidence : null;
            if (!PassageSafety.Allows(book,scene,state,earlier.Evidence,approvedOutcome:cited) ||
                !PassageSafety.Allows(book,scene,state,intention.Label) ||
                earlier.Decision is { } decision && !PassageSafety.Allows(book,scene,state,decision)) continue;
            candidates.Add(earlier);
            if (candidates.Count >= MemoryMatch.CandidateLimit) break;
        }
        return candidates;
    }

    // A reviewed suggestion belongs to one arrival. A new turn, changed
    // passage, different character or fork cannot reuse it at another site.
    internal static MemoryMatch? Reviewed(Reading state,Scene scene,int revision,string passage)
    {
        if (state.Turns.Count == 0 || state.Turns[^1].SceneId != scene.Id) return null;
        var entry = state.Directives.FindLast(d => d.Revision == state.Revision && d.ActorId == scene.ViewpointId &&
            d.Kind == "connection" && d.Reference == revision);
        return entry?.Connection is { } match && match.Revision == revision && MemoryMatch.ValidRelation(match.Relation) &&
            MemoryMatch.ValidQuote(passage,match.Quote) ? match : null;
    }

    // Validate the proposal by rebuilding the same eligible pool used by
    // typed commands and menu choices. A failed review never leaves a receipt.
    internal static (Reading State, StoryAction Action)? Propose(BookEdition book, Reading state, MemoryMatch match)
    {
        if (!MemoryMatch.ValidRelation(match.Relation) || book.FindScene(state.SceneId) is not { } scene) return null;
        var record = new ReaderDirective(state.Revision,scene.ViewpointId,"connection",match.Relation)
            { Reference = match.Revision, Connection = match };
        var proposed = state with { Directives = [.. state.Directives,record] };
        var pool = StoryEngine.Available(book,proposed);
        var action = pool.FirstOrDefault(a => a.FulfillsIntention == match.Revision && a.Connection == match);
        return action != null && StoryEngine.MatchAction(pool,action.Label) == action.Id ? (proposed,action) : null;
    }

    // A one-shot check explicitly selects the comparison. Resolve it through
    // the same eligible pool as a saved suggestion, but retain only the new
    // turn's fulfillment. A fork before the request predates this review.
    internal static (StoryAction Action,Reading State)? Compare(BookEdition book,Reading state,MemoryMatch match)
    {
        if (Propose(book,state,match) is not { } proposed) return null;
        var after = StoryEngine.Apply(book,proposed.State,proposed.Action.Id);
        return (proposed.Action,after with
        {
            Directives = [..state.Directives,..after.Directives.Skip(proposed.State.Directives.Count)]
        });
    }
}
