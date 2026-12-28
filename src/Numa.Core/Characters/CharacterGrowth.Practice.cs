namespace Numa.Core;

public static partial class CharacterGrowth
{
    // Both Studio and Core check the same source quotation, observer and
    // outcome before this schedule can enter a playable edition.
    public static string? PracticeProblem(DevelopmentTrack track,string viewpoint,string? passage,
        Func<string,string?> outcome)
    {
        if (track.Adaptation is not {} rate) return null;
        if (passage?.Contains(rate.Evidence,StringComparison.Ordinal)!=true)
            return "Cite the practice schedule in this passage.";
        if (rate.Encounter==null || track.Experiences.Count==0) return null;
        if (rate.Cue==null || track.ActorId!=null && track.ActorId!=viewpoint && rate.Sense==null ||
            track.Experiences.Any(e=>outcome(e.ActionId)?.Contains(rate.Cue,StringComparison.Ordinal)!=true))
            return "Cite the exact practice cue in each outcome and the sense used by any other observer.";
        return null;
    }

    private static bool Experienced(Scene scene,Reading state,DevelopmentTrack track,string actor,
        StoryAction action,Turn turn)
    {
        var practice=track.Adaptation is { Encounter:not null } rate ? rate : null;
        if (practice!=null && (!scene.Actions.Contains(action) || !PersonalSignal.Performed(scene,action,turn) ||
            practice.Sense is {} sense && !WorldRules.CanSense(scene,actor,sense))) return false;
        if (actor==scene.ViewpointId) return true;
        return CharacterReality.ActorPresent(scene,state,actor) &&
            Received(scene,state,actor,action,turn,practice);
    }

    private static bool Received(Scene scene,Reading state,string actor,StoryAction action,Turn turn,Adaptation? practice)
    {
        // A separate event, a gesture accompanying an unheard line or a
        // fragment of speech cannot supply the specified practice evidence.
        var memories=state.CharacterMemories;
        int low=0,high=memories.Count;
        while (low<high)
        {
            int middle=low+(high-low)/2;
            if (memories[middle].Revision<turn.Revision) low=middle+1;
            else high=middle;
        }
        for (int i=low;i<memories.Count && memories[i].Revision==turn.Revision;i++)
        {
            var m=memories[i];
            if (m.CharacterId!=actor || m.SceneId!=scene.Id || m.EventId!=null || Attention.Partial(m) ||
                m.ObservedAt>turn.Minute || m.ReceivedAt>turn.Minute ||
                m.TriggerActionId!=null && m.TriggerActionId!=action.Id) continue;
            if (practice==null && action.Hearing==null) return true;
            if (m.SubjectId!=scene.ViewpointId) continue;
            bool saw=m.Kind=="witnessed-action";
            bool heard=m.Kind is "heard-action" or "heard-from" or "overheard-speech";
            if (practice==null && (saw || heard)) return true;
            if (practice?.Cue is {} cue && m.Item.Contains(cue,StringComparison.Ordinal) &&
                (saw && practice.Sense=="sight" || heard && practice.Sense=="hearing")) return true;
        }
        return false;
    }

    // A later receipt cannot replace an unheard earlier encounter. Follow
    // the actor's chain back to the initial level or a linked volume. Work
    // is bounded independently of the number of unrelated reader turns.
    private static CharacterDevelopment? VerifiedPractice(Scene scene,Reading state,List<CharacterDevelopment> rows,int index)
    {
        var latest=rows[index];
        var track=scene.DevelopmentSites![latest.SceneId].World!.Development!.First(t=>
            t.Actor(scene.DevelopmentSites[latest.SceneId])==latest.ActorId && t.Key==latest.Key);
        var next=latest;
        var used=new HashSet<string>(StringComparer.Ordinal) { latest.Encounter! };
        for (int i=index-1;i>=0 && used.Count<=4096;i--)
        {
            if ((next.AfterInactivity ?? next.Previous)==track.Initial) return latest;
            var prior=rows[i];
            if (prior.ActorId!=latest.ActorId || prior.Key!=latest.Key ||
                scene.DevelopmentSites.GetValueOrDefault(prior.SceneId)?.HistoryScope!=scene.HistoryScope) continue;
            if (prior.Revision>=next.Revision || prior.Level!=next.Previous || prior.PractisedAt is not int at ||
                next.PractisedAt is not int now || (long)now-at<track.Adaptation!.MinimumSpacing ||
                LevelAt(prior,now,track)!=(next.AfterInactivity ?? next.Previous) || !Current(scene,state,prior,now))
                return null;
            if (prior.Revision==0) return latest;
            if (prior.Encounter==null || !used.Add(prior.Encounter)) return null;
            next=prior;
        }
        return (next.AfterInactivity ?? next.Previous)==track.Initial ? latest : null;
    }
}
