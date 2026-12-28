namespace Numa.Core;

// Neither the material nor the wording determines a response. These
// weights belong to one reviewed actor, counterpart and history.
public sealed record ObserverAttention(int Threshold,int RetentionMinutes,IReadOnlyList<AttentionDetail> Details,
    RelationshipPath Attend,RelationshipPath Redirect,string? HideFrom=null,string? WitnessCue=null)
{
    public const int Limit=8;
}

public sealed record AttentionDetail(StoryTrigger Choice,string Sense,string Cue,int Pull,int Avoidance,
    int? EarlierRow=null,string? Adaptation=null);

internal sealed record PerceivedSignal(string Observer,string Sense);

internal sealed partial class ResponseIndex
{
    private readonly ILookup<StoryTrigger,PerceivedSignal> sensorySignals;

    private static void ValidateAttention(BookEdition book,CharacterResponse response,Scene effect,
        ObserverAttention plan,Func<StoryTrigger,Scene> siteOf,int format)
    {
        var development=response.DevelopmentPlan!;
        if (format<BookEdition.AttentionFormat || plan.Threshold is <1 or >6 ||
            plan.RetentionMinutes is <1 or >525600 || plan.Details is not {Count:>=1 and <=ObserverAttention.Limit} ||
            plan.Attend==null || plan.Redirect==null || book.FindScene(development.SceneId) is not {} encounter ||
            (plan.HideFrom==null)!=(plan.WitnessCue==null) ||
            plan.HideFrom is {} person && (person==response.ActorId || person==response.SubjectId ||
                !Text(plan.WitnessCue,240) || plan.WitnessCue!.Length<6 ||
                !encounter.Passage.Contains(plan.WitnessCue,StringComparison.Ordinal) ||
                !encounter.People.Any(p=>p.Id==person && p.ObservesActions && p.Aliases.Append(p.Name).Any(name=>
                    WorldStudy.FindPhrase(plan.WitnessCue,name,StringComparison.OrdinalIgnoreCase)>=0))))
            throw new BookValidationException($"'{response.Id}' needs bounded attention, two tactics and a cited observer if applicable.");

        var seen=new HashSet<(StoryTrigger,string)>();
        int chapter=effect.Chapter;
        foreach (var (index,detail) in plan.Details.Index())
        {
            if (detail?.Choice==null || !Text(detail.Cue,240) || detail.Cue.Length<3 ||
                detail.Sense is not ("sight" or "sound" or "words") || !seen.Add((detail.Choice,detail.Sense)) ||
                detail.Pull is <0 or >3 || detail.Avoidance is <0 or >3 || detail.Pull+detail.Avoidance==0 ||
                (detail.EarlierRow==null)!=(detail.Adaptation==null) ||
                detail.EarlierRow is int row && (row<1 || row>index || detail.Adaptation is not ("anticipate" or "habituate") ||
                    plan.Details[row-1].Choice.SceneId==detail.Choice.SceneId))
                throw new BookValidationException($"'{response.Id}' needs distinct sensory evidence with an earlier selected detail for each adaptation.");
            var scene=siteOf(detail.Choice);
            var action=scene.Actions.First(a=>a.Id==detail.Choice.ActionId);
            if (scene.Id==effect.Id || scene.HistoryScope!=effect.HistoryScope || scene.Interventions.Count!=0 ||
                scene.ReplyReturn!=null || scene.Chapter<chapter || scene.Chapter>encounter.Chapter ||
                scene.Id==encounter.Id && (action.To!=null || action.Minutes>=development.Delay) ||
                detail.Choice==response.Repair || action.Participation!=null || action.Quiet || action.Account!=null ||
                !SupportsDetail(scene,action,response.ActorId,detail.Sense,detail.Cue))
                throw new BookValidationException($"'{response.Id}' needs an exact, perceptible cue on a real choice before the later decision.");
            chapter=scene.Chapter;
        }
        if (plan.Details.All(d=>d.Pull+d.Avoidance<plan.Threshold))
            throw new BookValidationException($"'{response.Id}' needs a detail that can first draw this person's attention.");
    }

    private static bool SupportsDetail(Scene scene,StoryAction action,string actor,string sense,string cue)
    {
        if (sense=="words")
            return action.Hearing?.Lines.Any(l=>l.SpeakerId==scene.ViewpointId && l.Words==cue &&
                l.Audience.Any(person=>person.PersonId==actor))==true;
        if (sense=="sight" && (!scene.People.Any(p=>p.Id==actor && p.ObservesActions) ||
            action.Hearing!=null && action.Hearing.Sight!=cue)) return false;
        int start=action.Passage.IndexOf(cue,StringComparison.Ordinal);
        return start>=0 && start==action.Passage.LastIndexOf(cue,StringComparison.Ordinal) &&
            !SpeechAttribution.QuotationRanges(action.Passage).Any(q=>
                q.Start.Value<start+cue.Length && q.End.Value>start);
    }

    // Capture physical access at the action. The actor may have left or a
    // door may have closed by the time the later decision is evaluated.
    // Words use the existing complete hearing receipt after delivery.
    private IReadOnlyList<PerceivedSignal>? Perceived(Scene scene,Reading state,StoryTrigger key)
    {
        if (!sensorySignals.Contains(key)) return null;
        List<PerceivedSignal>? heardOrSeen=null;
        foreach (var item in sensorySignals[key])
        {
            if (!CharacterReality.ActorPresent(scene,state,item.Observer) ||
                CharacterReality.Identity(state,item.Observer,scene.ViewpointId) is {State:not "recognized"}) continue;
            if (item.Sense=="sight" ? Attention.Sees(scene,scene.ViewpointId,item.Observer) :
                Attention.SoundReaches(scene,state,scene.ViewpointId,item.Observer,strict:true))
                (heardOrSeen??=[]).Add(item);
        }
        return heardOrSeen;
    }

    private readonly record struct Salience(int Pull,int Avoidance)
    {
        internal int Strength=>Pull+Avoidance;
        internal bool Avoids=>Avoidance>Pull;
        internal bool Outranks(Salience other)=>Strength>other.Strength ||
            Strength==other.Strength && Avoidance>other.Avoidance;

        internal string? Tactic(ObserverAttention? plan,Scene site,Reading state,string actor,string? audience)
        {
            if (Strength==0 || audience=="divert") return audience;
            if (Avoidance>0 || plan?.HideFrom is {} observer && Attention.NoticesWatching(site,state,actor,observer))
                return "redirect";
            return audience ?? "attend";
        }
    }

    private static bool Received(BookEdition book,Reading state,CharacterResponse response,Turn turn,string sense,string cue)
    {
        var origin=book.ScenesById[turn.FromSceneId];
        if (!origin.Actions.Any(action=>PersonalSignal.Performed(origin,action,turn))) return false;
        if (sense!="words")
            return turn.Response?.Perceived?.Contains(new(response.ActorId,sense))==true;
        return state.CharacterMemories.TakeLast(Horizon).Any(m=>m.Revision==turn.Revision &&
            m.SubjectId==response.SubjectId && m.CharacterId==response.ActorId &&
            m.Kind is "heard-from" or "overheard-speech" && m.SceneId==turn.FromSceneId &&
            m.TriggerActionId==turn.ActionId && m.Item==cue &&
            KnowledgeHistory.LearnedMinute(state,m)<=state.Minute && KnowledgeHistory.Current(state,m));
    }

    // Only the detail that won attention can prime a later cue. Repeating
    // the same button cannot ratchet up the effect. Each action can draw
    // attention to just one detail, even if several channels were available.
    private static Salience FocusAt(BookEdition book,Reading state,CharacterResponse response,int reply)
    {
        if (response.DevelopmentPlan?.Attention is not {} plan || reply<1 || reply>state.Revision ||
            reply<=state.Revision-Horizon || state.Revision!=state.Turns.Count ||
            state.Branch!=null || ReadingWorld.Position(state)>=0) return default;
        Span<int> attended=stackalloc int[ObserverAttention.Limit];
        attended.Fill(-1);
        int used=0, latest=-1;
        Salience active=default;
        var all=(1<<plan.Details.Count)-1;
        for (int n=reply;n<state.Revision && used!=all;n++)
        {
            var turn=state.Turns[n];
            if (turn.Revision!=n+1 || turn.Minute>state.Minute || turn.Minute<state.Turns[n-1].Minute ||
                turn.FromSceneId!=state.Turns[n-1].SceneId || turn.Participation!=null ||
                turn.Interior is {Kind:not "acted"}) continue;
            int winner=-1;
            Salience strongest=default;
            for (int i=0;i<plan.Details.Count;i++)
            {
                var cue=plan.Details[i];
                if ((used & (1<<i))!=0 || !cue.Choice.Matches(turn) ||
                    !Received(book,state,response,turn,cue.Sense,cue.Cue)) continue;
                used|=1<<i;
                int pull=cue.Pull, avoidance=cue.Avoidance;
                if (cue.EarlierRow is int row && attended[row-1]>=0 &&
                    turn.Minute-attended[row-1]<plan.RetentionMinutes)
                {
                    if (cue.Adaptation=="anticipate")
                    {
                        if (pull>=avoidance) pull++;
                        else avoidance++;
                    }
                    else
                    {
                        pull=Math.Max(0,pull-1);
                        avoidance=Math.Max(0,avoidance-1);
                        if (latest==row-1) latest=-1;
                    }
                }
                var current=new Salience(pull,avoidance);
                if (current.Strength>=plan.Threshold && current.Outranks(strongest))
                    (winner,strongest)=(i,current);
            }
            if (winner<0) continue;
            attended[winner]=turn.Minute;
            (latest,active)=(winner,strongest);
        }
        return latest>=0 && state.Minute-attended[latest]<plan.RetentionMinutes ? active : default;
    }
}
