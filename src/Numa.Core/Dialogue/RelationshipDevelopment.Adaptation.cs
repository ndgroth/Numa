namespace Numa.Core;

// Each episode refers to the same person's reviewed experience of a
// routine. Only the observable evidence and its effects enter the edition.
public sealed record ObserverAdaptation(int FamiliarAfter,int SensitiveAfter,int? RecoveryMinutes,
    IReadOnlyList<RoutineEpisode> Experiences,RelationshipPath Practised,RelationshipPath Cope,bool CopingRelieves)
{
    public const int Limit=AdaptationHistory.Limit;
}

public sealed record RoutineEpisode(StoryTrigger Choice,string Sense,string Cue,string Effect);

internal sealed partial class ResponseIndex
{
    private readonly Dictionary<string,Dictionary<(string Scene,string Action),RoutineEpisode>> routineSites;

    private static void ValidateAdaptation(BookEdition book,CharacterResponse response,Scene effect,
        ObserverAdaptation plan,Func<StoryTrigger,Scene> siteOf,int format)
    {
        if (format<BookEdition.AdaptationFormat || plan.FamiliarAfter is <2 or >AdaptationHistory.Limit ||
            plan.SensitiveAfter is <1 or >AdaptationHistory.Limit || plan.RecoveryMinutes is <1 or >525600 ||
            plan.Experiences is not {Count:>=2 and <=AdaptationHistory.Limit} ||
            plan.Practised==null || plan.Cope==null || book.FindScene(response.DevelopmentPlan!.SceneId) is not {} decision)
            throw new BookValidationException($"'{response.Id}' needs a repeated routine, two thresholds and a coping strategy.");
        var choices=new HashSet<StoryTrigger>();
        var sites=new HashSet<string>(StringComparer.Ordinal);
        var practice=new HashSet<string>(StringComparer.Ordinal);
        var strain=new HashSet<string>(StringComparer.Ordinal);
        var hasRelief=plan.RecoveryMinutes!=null;
        var chapter=effect.Chapter;
        foreach (var row in plan.Experiences)
        {
            if (row?.Choice==null || !Text(row.Cue,240) || row.Cue.Length<3 ||
                row.Sense is not ("sight" or "sound" or "words") || !AdaptationHistory.ValidEffect(row.Effect) ||
                !choices.Add(row.Choice) || row.Choice==response.Repair)
                throw new BookValidationException($"'{response.Id}' needs distinct, cited experiences and supported changes.");
            var scene=siteOf(row.Choice);
            var action=scene.Actions.First(a=>a.Id==row.Choice.ActionId);
            if (scene.Id==effect.Id || scene.Id==decision.Id || scene.Chapter<chapter ||
                scene.HistoryScope!=effect.HistoryScope || scene.Interventions.Count!=0 || scene.ReplyReturn!=null ||
                action.Participation!=null || action.Quiet || action.Account!=null ||
                !SupportsDetail(scene,action,response.ActorId,row.Sense,row.Cue))
                throw new BookValidationException($"'{response.Id}' needs an observable routine on the same route, separate from the decision.");
            sites.Add(scene.Id);
            chapter=scene.Chapter;
            if (chapter>decision.Chapter) continue;
            if (row.Effect=="routine") practice.Add(scene.Id);
            if (row.Effect=="strain") strain.Add(scene.Id);
            if (row.Effect=="relief") hasRelief=true;
        }
        // When strain cannot subside, every strained encounter beyond the
        // threshold selects protection instead of the practised technique.
        int extra=strain.Count(id=>!practice.Contains(id));
        if (!hasRelief) extra=Math.Min(extra,plan.SensitiveAfter-1);
        if (practice.Count+extra<plan.FamiliarAfter || strain.Count<plan.SensitiveAfter ||
            sites.Count+(plan.CopingRelieves ? 1 : 0)>AdaptationHistory.Limit)
            throw new BookValidationException($"'{response.Id}' needs enough distinct earlier encounters to support the selected thresholds.");
    }

    // Both positive and adverse experience can make the task more familiar.
    // The branch records gestures, hearing and actual initiatives. Rebuild
    // the actor's current state without storing private labels in the journal.
    private AdaptationState AdaptationAt(BookEdition book,Scene current,Reading state,
        CharacterResponse response,int reply)
    {
        if (response.DevelopmentPlan?.Adaptation is not {} plan || reply<1 || reply>state.Revision ||
            reply<=state.Revision-Horizon || state.Revision!=state.Turns.Count || state.Branch!=null ||
            ReadingWorld.Position(state)>=0) return default;
        var history=new AdaptationHistory(plan.FamiliarAfter,plan.SensitiveAfter,plan.RecoveryMinutes);
        var sites=routineSites[response.Id];
        var used=new HashSet<string>(StringComparer.Ordinal);
        var coping=plan.CopingRelieves ? state.Events.TakeLast(Horizon).LastOrDefault(e=>
            e.EarlierResponse==reply && e.Outcome==EventOutcome.Applied && e.ResolvedMinute==e.DueMinute &&
            e.ResolvedRevision<=state.Revision && e.DueMinute<=state.Minute &&
            book.EventsById.TryGetValue(e.RuleId,out var rule) && rule.ActorId==response.ActorId &&
            rule.Initiative?.Relationship is {AdaptationTactic:"cope"} move && move.ResponseId==response.Id) : null;
        for (int i=reply;i<state.Revision;i++)
        {
            var turn=state.Turns[i];
            if (turn.Revision!=i+1 || turn.Minute>state.Minute || turn.Minute<state.Turns[i-1].Minute ||
                turn.FromSceneId!=state.Turns[i-1].SceneId) continue;
            if (coping?.ResolvedRevision==turn.Revision && turn.FromSceneId==response.DevelopmentPlan.SceneId &&
                turn.SceneId==turn.FromSceneId && turn.Minute>=coping.DueMinute)
                history.Apply(turn.Revision,coping.DueMinute,"relief");
            if (!sites.TryGetValue((turn.FromSceneId,turn.ActionId),out var row) || used.Contains(turn.FromSceneId) ||
                book.ScenesById[turn.FromSceneId].Chapter>current.Chapter ||
                !Received(book,state,response,turn,row.Sense,row.Cue)) continue;
            used.Add(turn.FromSceneId);
            history.Apply(turn.Revision,turn.Minute,row.Effect);
        }
        return history.Read(state.Minute);
    }
}
