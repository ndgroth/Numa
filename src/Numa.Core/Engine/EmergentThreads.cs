namespace Numa.Core;

// Authors can mark an existing optional route as earned through sustained interest.
// The topic key is an internal index and never serves as narration.
public sealed record PursuitRequirement(string Topic,int DistinctActions,int DistinctScenes=1);

public static class EmergentThreads
{
    internal const int RecentTurnLimit = 128;
    // A qualified route stays unlocked across chapter boundaries. Count only
    // real actions from the same viewpoint. Repeating one command is not progress.
    internal static bool Meets(BookEdition book,Scene scene,Reading state,PursuitRequirement requirement)
    {
        if (state.Turns.Count<requirement.DistinctActions) return false;
        var acts=new HashSet<(string,string)>();
        var scenes=new HashSet<string>(StringComparer.Ordinal);
        for(int i=state.Turns.Count-1;i>=0;i--)
        {
            var turn=state.Turns[i];
            if(turn.Topic!=requirement.Topic || !Contributes(book,scene,turn)) continue;
            if(acts.Count<requirement.DistinctActions) acts.Add((turn.FromSceneId,turn.ActionId));
            scenes.Add(turn.FromSceneId);
            if(acts.Count>=requirement.DistinctActions && scenes.Count>=requirement.DistinctScenes) return true;
        }
        return false;
    }

    internal static bool Contributes(BookEdition book,Scene scene,Turn turn) =>
        turn.Topic != null && OwnAction(book,scene,turn) &&
        book.ScenesById[turn.FromSceneId].Actions.Any(a => a.Pursuit == null && a.Id == turn.ActionId &&
            a.Topic == turn.Topic);

    private static bool OwnAction(BookEdition book,Scene scene,Turn turn) =>
        turn.ActionId is not ("reader:instruction" or "reader-detour" or "correct-reading" or CharacterRecall.ActionId) &&
        book.FindScene(turn.FromSceneId) is { Interventions.Count:0 } origin && origin.ViewpointId==scene.ViewpointId;

    // Only public action labels and already-known state names become prose.
    // The local projection is short even when the underlying reading spans volumes.
    public static IReadOnlyList<ArcPosition> Visible(BookEdition book,Reading state) =>
        NarrativeDepth.Remembered(book,state).Take(4).Concat(Recent(book,state))
            .OrderByDescending(entry=>entry.Revision).DistinctBy(entry=>(entry.Position.ArcTitle,entry.Position.BeatTitle))
            .Take(4).Select(entry=>entry.Position).ToArray();

    public static bool Advanced(BookEdition book,Reading state) =>
        Recent(book,state).Any(entry=>entry.Revision==state.Revision) ||
        state.Revision>=2 && NarrativeDepth.Remembered(book,state)
            .Any(entry=>entry.Revision==state.Revision && entry.Position.ArcTitle!=entry.Position.BeatTitle);

    private static IEnumerable<(int Revision,ArcPosition Position)> Recent(BookEdition book,Reading state)
    {
        if(state.Revision<2 || state.BookId!=book.Id || state.Edition!=book.Edition ||
            book.FindScene(state.SceneId)?.At(state) is not { } scene || !ReaderIntentions.Available(scene,state) ||
            state.Turns.LastOrDefault()?.ActionId=="reader-detour") return [];
        var groups=new Dictionary<(string Kind,string Key),List<Turn>>();
        var seen=new HashSet<(string Kind,string Key,string Scene,string Act)>();
        void Add(string kind,string key,Turn turn)
        {
            if(!seen.Add((kind,key,turn.FromSceneId,turn.ActionId)))return;
            var id=(kind,key);
            if(!groups.TryGetValue(id,out var turns)) groups.Add(id,turns=[]);
            turns.Add(turn);
        }
        var offset = state.Revision - state.Turns.Count;
        var start = Math.Max(offset, state.Revision - RecentTurnLimit);
        foreach(var turn in state.Turns.Skip(start - offset))
            if(turn.Topic!=null && OwnAction(book,scene,turn)) Add("topic",turn.Topic,turn);
        foreach(var record in state.SituationHistory.TakeLast(RecentTurnLimit))
            if(record.Revision>start && record.Revision<=state.Revision && record.Cause==SituationCause.Action &&
                !record.Observation && record.KnownTo.Contains(scene.ViewpointId) &&
                state.Turns[record.Revision-1-offset] is { } turn && OwnAction(book,scene,turn))
                Add("situation",record.SituationId,turn);
        foreach(var change in state.Concepts.TakeLast(RecentTurnLimit))
            if(change.Revision>start && change.Revision<=state.Revision && change.ActorId==scene.ViewpointId &&
                change.KnownTo.Contains(scene.ViewpointId) && change.Basis!="reader correction" &&
                state.Turns[change.Revision-1-offset] is { } turn && turn.ActionId.StartsWith("concept.",StringComparison.Ordinal) &&
                OwnAction(book,scene,turn))
                Add("concept",change.Origin.ToString(System.Globalization.CultureInfo.InvariantCulture),turn);

        // Item identity, rather than a repeated noun, links these actions.
        // An identical object handled by a different character cannot join them.
        foreach(var focus in state.Directives.TakeLast(RecentTurnLimit))
            if(focus.Kind=="focus" && focus.ActorId==scene.ViewpointId && focus.ItemId is { } item &&
                focus.Revision>start && focus.Revision<=state.Revision &&
                state.Turns[focus.Revision-1-offset] is { } turn && OwnAction(book,scene,turn))
                Add("item",item.ToString("N"),turn);
        foreach(var change in state.DevelopmentHistory.TakeLast(RecentTurnLimit))
            if(change.ActorId==scene.ViewpointId && change.Revision>start && change.Revision<=state.Revision &&
                book.FindScene(change.SceneId)?.HistoryScope==scene.HistoryScope &&
                state.Turns[change.Revision-1-offset] is { } turn && turn.ActionId==change.ActionId &&
                OwnAction(book,scene,turn))
                Add("practice",change.Key,turn);

        var results=new List<(int Revision,ArcPosition Position)>();
        IReadOnlyList<ConceptCard>? mechanisms=null;
        var labels=new HashSet<(string,string)>();
        foreach(var (key,turns) in groups.Where(g=>g.Value.Count>=2).OrderByDescending(g=>g.Value[^1].Revision))
        {
            var first=turns[0];
            var last=turns[^1];
            var title=first.Label;
            var step=last.Label;
            if(key.Kind=="concept")
            {
                // A first step may have the reader's raw wording. Use only
                // the reviewed name and the latest known value in the prompt.
                mechanisms??=ReadingConcepts.Visible(scene,state);
                var card=mechanisms.FirstOrDefault(c=>c.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)==key.Key);
                if(card==null) continue;
                title=card.Label;
                step=card.Value;
            }
            if(key.Kind=="situation" && book.SituationsById.TryGetValue(key.Key,out var definition))
                title=definition.Label;
            if(title==step || !Safe(title) || !Safe(step) || !labels.Add((title,step))) continue;
            // Several visible quantities can change on one turn. Use the
            // displayed titles to distinguish them without publishing rule IDs.
            var digest=System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(title));
            var id=$"reading:{key.Kind}:{first.Revision}:{Convert.ToHexString(digest.AsSpan(0,6))}";
            results.Add((last.Revision,new ArcPosition(id,title,$"step:{last.Revision}",step,true){Kind="emergent"}));
            if(results.Count>=4)break;
        }
        return results;
        bool Safe(string value)=>value is { Length:>0 and <=160 } && !value.Any(char.IsControl) &&
            PassageSafety.Allows(book,scene,state,value);
    }
}
