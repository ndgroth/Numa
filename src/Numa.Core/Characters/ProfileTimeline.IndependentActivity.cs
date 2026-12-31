namespace Numa.Core;

public sealed record IndependentActivity(int Revision,int Minute,string Kind,string Result,int? RelatedRevision,
    int Exchanges);

public static partial class ProfileTimeline
{
    private static bool ConfirmedActivity(BookEdition book,Reading state,Scene here,string actor,string? other,
        StoryOccurrence e)
    {
        if (e.ResolvedRevision is not int at || e.ResolvedMinute is not int when ||
            at<Math.Max(1,state.Revision-HistoryLimit+1) || at>state.Revision ||
            when!=e.DueMinute || when>state.Turns[at-1].Minute || when>state.Minute ||
            at>1 && when<state.Turns[at-2].Minute || e.CauseRevision<0 || e.CauseRevision>at || e.CauseMinute>when ||
            !book.EventsById.TryGetValue(e.RuleId,out var rule) ||
            book.FindScene(rule.SiteSceneId) is not {} site) return false;
        return site.HistoryScope==here.HistoryScope && site.Chapter<=here.Chapter &&
            book.ProfileIdentities.At(actor,other,site.Chapter)==book.ProfileIdentities.At(actor,other,here.Chapter) &&
            AuthorialIntegrity.CanInitiate(book,site,actor);
    }

    public static IReadOnlyList<IndependentActivity> Timeline(BookEdition book,Reading state,string actor)
    {
        if (state.Events.Count==0 || !CanConsider(book,state,actor,null,out var here) ||
            !AuthorialIntegrity.CanInitiate(book,here,actor)) return [];
        var result=new List<IndependentActivity>();
        foreach (var e in state.Events.TakeLast(512).Where(e=>e.Outcome==EventOutcome.Applied ||
                e is { Outcome:EventOutcome.Cancelled,NoticedMissingTool:true })
            .OrderByDescending(e=>e.ResolvedMinute).ThenByDescending(e=>e.ResolutionOrder))
        {
            if (result.Count==16) break;
            if (!ConfirmedActivity(book,state,here,actor,null,e)) continue;
            var rule=book.EventsById[e.RuleId];
            var site=book.FindScene(rule.SiteSceneId)!;
            var at=e.ResolvedRevision!.Value;
            var minute=e.ResolvedMinute!.Value;
            int? earlier=null;
            if (e.ParentOccurrence is int index && (uint)index<state.Events.Count &&
                state.Events[index] is {Outcome:EventOutcome.Applied} prior && prior.ResolvedMinute<=minute &&
                prior.ResolvedRevision<=at && ConfirmedActivity(book,state,here,actor,null,prior) &&
                book.EventsById[prior.RuleId].ActorId==actor) earlier=prior.ResolvedRevision;
            if (rule.Exchange is {} lines)
            {
                var delivered=lines.Where(b=>(b.SpeakerId==actor || b.ToId==actor) &&
                    PeerDialogue.Delivered(state,site,b,at,minute)).ToArray();
                if (delivered.Length==0) continue;
                var sent=delivered.Any(b=>b.SpeakerId==actor);
                var received=delivered.Any(b=>b.ToId==actor);
                var kind=sent && received ? "exchanged remarks" : sent ? "spoke" : "listened";
                // Only a participant's own response can qualify this entry.
                // An absent reader cannot inherit it or replay the words.
                var reaction=state.SocialHistory.TakeLast(512).LastOrDefault(s=>s.ActorId==actor &&
                    s.Key==rule.Id && s.Kind=="reaction" && s.Revision==at && s.Minute==minute &&
                    s.SceneId==site.Id && delivered.Any(b=>b.ToId==actor && b.SpeakerId==s.SubjectId));
                if (reaction?.Response is "refused" or "doubted" or "conflicted" or "corrected" or "accepted")
                    kind=reaction.Response;
                result.Add(new(at,minute,"peer conversation",kind,earlier,delivered.Length));
            }
            else if ((e.Bookings?.LastOrDefault()?.ActorId ?? rule.ActorId)==actor &&
                (rule.Routine!=null || rule.Initiative!=null || rule.Strategy!=null || rule.Appointment!=null ||
                    rule.Fulfils!=null || e.Bookings!=null))
                result.Add(new(at,minute,rule.Routine!=null ? "routine" : rule.Fulfils!=null ? "commitment" :
                    rule.Initiative!=null ? "initiative" : "scheduled work",e.NoticedMissingTool ? "blocked" : "completed",earlier,0));
        }
        result.Reverse();
        return result;
    }
}
