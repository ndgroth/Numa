namespace Numa.Core;

internal static partial class PerspectiveHistory
{
    // Use the reviewed recipient's account for incoming words. Looking up
    // the sender's assertion would expose cover stories or undo a mistranslation.
    private static IEnumerable<PerspectiveRecord> Receipts(BookEdition book,Scene here,Reading state,
        string actor,IReadOnlyList<AccountReview.Entry>? accounts)
    {
        Scene? Origin(string id) => book.FindScene(id) is { } source && source.HistoryScope == here.HistoryScope &&
            source.Chapter <= here.Chapter ? source : null;
        foreach (var receipt in state.SocialHistory.TakeLast(192))
        {
            if (receipt.ActorId != actor || receipt.Revision < 0 || receipt.Revision > state.Revision ||
                receipt.Minute > state.Minute || Origin(receipt.SceneId) is not { } source ||
                receipt.SubjectId == actor) continue;
            // A companion deciding how to answer can remember a line they
            // actually addressed to this listener from another viewpoint.
            // This does not add the companion's account to the reader's notes.
            if (source.ViewpointId != actor &&
                (book.FormatVersion < BookEdition.InfluenceFormat || actor == here.ViewpointId ||
                    receipt.Kind != "asserted" || receipt.SubjectId != here.ViewpointId ||
                    !source.People.Any(p => p.Id == actor && !p.Masked))) continue;
            if (source.ViewpointId != receipt.SubjectId &&
                !source.People.Any(p => p.Id == receipt.SubjectId && !p.Masked)) continue;
            if (receipt is { Kind:"asserted", Claim:{ } claim })
                yield return new(source,receipt.Revision,null,
                    new(receipt.Key,claim.Cover ? "pretends" : "tells",claim.Text,receipt.SubjectId));
            else if (receipt is { Kind:"estimate", Estimate:{ AboutId:null, Aspect:"knowledge" or "heard" } estimate } &&
                estimate.SubjectId == receipt.SubjectId && CharacterDeliberation.CurrentEstimate(state,receipt))
                yield return new(source,receipt.Revision,null,new(estimate.Topic,
                    estimate.Aspect == "heard" ? "tells" : "estimates",estimate.Text,receipt.SubjectId));
        }
        if (actor != here.ViewpointId) yield break;

        foreach (var reviewed in (accounts ?? AccountReview.Entries(book,here,state)).Reverse())
        {
            var memory = reviewed.Memory;
            if (Origin(memory.SceneId) is not { } source || memory.CharacterId != actor) continue;
            var peer = reviewed.Row.Direct ? null : memory.ReportedBy ?? memory.SubjectId;
            yield return new(source,memory.Revision,null,
                new(reviewed.Row.Topic,reviewed.Row.Direct ? "knows" : "heard",memory.Item,peer),
                !reviewed.Row.Stale && reviewed.Supporting) { Other=reviewed.Row.Speaker };
        }
        foreach (var memory in state.CharacterMemories.TakeLast(192))
        {
            if (memory.CharacterId != actor || memory.Kind is not ("account-inferred" or "account-mistaken") ||
                !CharacterAccounts.Reportable(book,state,memory) || KnowledgeHistory.LearnedMinute(state,memory) > state.Minute ||
                Origin(memory.SceneId) is not { } source) continue;
            yield return new(source,memory.Revision,null,new(memory.Topic!,"believes",memory.Item),
                KnowledgeHistory.Current(state,memory));
        }
    }

    // Existing editions can substantiate a memory with the same audited
    // choice that supports a later callback. Never infer one from a visit.
    internal static IEnumerable<PerspectiveRecord> Decisions(BookEdition book,Scene here,Reading state)
    {
        if (state.Facts.Count == 0) yield break;
        var held = state.Facts.ToHashSet(StringComparer.Ordinal);
        for (int i = state.Turns.Count-1; i >= Math.Max(0,state.Turns.Count-256) && held.Count > 0; i--)
        {
            var turn = state.Turns[i];
            if (turn.Revision != i+1 || turn.Revision > state.Revision || turn.Audit == null) continue;
            foreach (var change in turn.Audit.Changes)
            {
                if (change.Kind != "fact" || !held.Remove(change.Subject) ||
                    !book.FactsById.TryGetValue(change.Subject,out var fact) || fact.Kind != "knowledge" ||
                    !FactVisibility.ForViewpoint(fact,here) || !fact.KnownTo.Contains(here.ViewpointId) ||
                    ReadingConnections.EstablishingAction(book,here,turn,change) is not { } action ||
                    action.Passage.Length is 0 or > 480 || !turn.Passage.StartsWith(action.Passage,StringComparison.Ordinal))
                    continue;
                yield return new(book.FindScene(turn.FromSceneId)!,turn.Revision,null,new(fact.Label,"knows",action.Passage));
            }
        }
    }
}
