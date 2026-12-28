namespace Numa.Core;

// Formed on finishing the earlier encounter, without identifying future opportunities.
public sealed record AmbitionPreparation(string Approach,int ObservationIndex);

internal sealed partial class AmbitionIndex
{
    private readonly Dictionary<string,Side> earlier=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Side> later=new(StringComparer.Ordinal);

    private void LinkExperiences(BookEdition book,IReadOnlyDictionary<string,Scene> scenes,
        IReadOnlyDictionary<(string,string),Side> actors)
    {
        foreach (var side in plans.Values)
        {
            if (side.Own.Aim.PreviousCompetition is not {} id) continue;
            var site=scenes[side.Own.Claim.SiteSceneId];
            if (book.FormatVersion<BookEdition.DevelopmentFormat ||
                side.Rival.Aim.PreviousCompetition!=id ||
                !actors.TryGetValue((id,side.Own.Actor),out var prior) ||
                prior.Rival.Actor!=side.Rival.Actor ||
                scenes[prior.Own.Aim.Followup!.SceneId] is not {} visit ||
                visit.Chapter>=site.Chapter || visit.ViewpointId!=site.ViewpointId ||
                StoryEngine.MatchText(prior.Own.Claim.Topic!)==StoryEngine.MatchText(side.Own.Claim.Topic!) ||
                !earlier.TryAdd(side.Own.Claim.PlanId!,prior) ||
                !later.TryAdd(prior.Own.Claim.PlanId!,side))
                throw new BookValidationException("A linked ambition needs a unique earlier encounter for the same people and a new opportunity.");
        }
    }

    private static bool Completed(BookEdition book,Reading state,Party party,StoryOccurrence occurrence) =>
        occurrence is { Outcome:EventOutcome.Applied,ResolutionOrder:>0,ResolvedRevision:int revision,ResolvedMinute:int at } &&
        occurrence.InitialRule==party.InitialId && revision>occurrence.CauseRevision && revision<=state.Revision &&
        at==occurrence.DueMinute && at<=state.Minute && at==(long)occurrence.CauseMinute+party.Claim.Delay &&
        book.EventsById.TryGetValue(occurrence.RuleId,out var act) && act.PlanId==party.Claim.PlanId &&
        Entry(state,occurrence,party.Claim.SiteSceneId);

    private static string Approach(BookEdition book,StoryOccurrence own) =>
        book.EventsById[own.RuleId].Initiative!.Ambition!.Method switch
        {
            "claim"=>"share",
            "help"=>"take-turn",
            _=>"retry"
        };

    // Called after recording the witnesses of the last decision. Only the
    // event queue's new list is edited, never the incoming saved reading.
    internal Reading Reflect(BookEdition book,StoryEventRule rule,Reading state,List<CharacterMemory> memories,int minute)
    {
        var side=plans[rule.PlanId!];
        if (side.Own.Claim.Delay<side.Rival.Claim.Delay ||
            ReaderIntentions.Freedom(state)!=NarrativeFreedom.Free) return state;
        var now=state with {Minute=minute,CharacterMemories=memories};
        var history=now.Events;
        int last=history.FindLastIndex(e=>e.InitialRule==side.Own.InitialId);
        int first=history.FindLastIndex(e=>e.InitialRule==side.Rival.InitialId);
        if (last<0 || first<0 || !Completed(book,now,side.Own,history[last]) ||
            !Completed(book,now,side.Rival,history[first]) ||
            history[last].CauseRevision!=history[first].CauseRevision ||
            history[last].ResolutionOrder<=history[first].ResolutionOrder) return state;
        var rival=plans[side.Rival.Claim.PlanId!];
        var claimed=history[last].RuleId==side.Own.Claim.Id;
        if (claimed==(history[first].RuleId==side.Rival.Claim.Id)) return state;
        var winner=claimed ? side : rival;
        var other=claimed ? rival : side;
        var success=history[claimed ? last : first];
        if (later.TryGetValue(rule.PlanId!,out var next) &&
            Decision(now,next.Own)==null && Decision(now,next.Rival)==null)
        {
            Prepare(first,side.Rival);
            Prepare(last,side.Own);
        }
        void Prepare(int index,Party actor)
        {
            int observed=Observation(now,actor.Actor,winner.Own.Claim,success);
            if (observed>=0)
                history[index]=history[index] with { Preparation=new(Approach(book,history[index]),observed) };
        }

        // A helper can value a returned favour or reconsider their loyalty
        // after seeing the beneficiary take both chances. Voluntarily
        // yielding a second time is not a rebuff.
        if (!earlier.ContainsKey(rule.PlanId!)) return state;
        var alternative=history[claimed ? first : last];
        var tactic=book.EventsById[alternative.RuleId];
        if (tactic.Initiative!.Ambition!.Method=="help" &&
            Prepared(book,winner,now)=="take-turn" && Prepared(book,other,now)=="share" &&
            Accepted(now,winner) && Witnessed(now,winner.Own.Actor,tactic,alternative))
            return Reassess(winner,1,0);
        if (tactic.Initiative.Ambition.Method=="withdraw" &&
            Prepared(book,other,now)=="take-turn" && Accepted(now,other) &&
            Witnessed(now,other.Own.Actor,winner.Own.Claim,success))
            return Reassess(other,0,-1);
        return state;

        Reading Reassess(Side observer,int trust,int loyalty)
        {
            var actor=observer.Own.Actor;
            var subject=observer.Rival.Actor;
            var before=SocialDynamics.Attitude(now,actor,subject);
            var after=SocialDynamics.Adjust(before,trust:trust,loyalty:loyalty);
            if (after==before) return state;
            var change=new SocialChange(now.Revision,rule.SiteSceneId,side.Own.Aim.Competition,actor,subject,"reaction")
                { Minute=minute,Attitude=after };
            return state with {SocialHistory=[..state.SocialHistory,change]};
        }
    }

    private bool Accepted(Reading now,Side formerHelper)
    {
        var prior=earlier[formerHelper.Own.Claim.PlanId!];
        return Decision(now,prior.Rival) is {} claim && Allied(now,prior,claim);
    }

    private static bool Allied(Reading now,Side observer,StoryOccurrence claim) =>
        now.SocialHistory.Exists(h=>h.Kind=="alliance" && h.Key==observer.Own.Aim.Competition &&
            h.SceneId==observer.Own.Claim.SiteSceneId && h.ActorId==observer.Own.Actor &&
            h.SubjectId==observer.Rival.Actor && h.Minute==claim.ResolvedMinute && h.Revision==claim.ResolvedRevision);

    private string? Prepared(BookEdition book,Side side,Reading now)
    {
        if (!earlier.TryGetValue(side.Own.Claim.PlanId!,out var prior) ||
            Decision(now,side.Own) is not {} entry ||
            Decision(now,prior.Own) is not { Preparation:{} intent } own ||
            Decision(now,prior.Rival) is not {} rival ||
            !Completed(book,now,prior.Own,own) || !Completed(book,now,prior.Rival,rival) ||
            own.CauseRevision!=rival.CauseRevision || own.ResolvedRevision>=entry.CauseRevision ||
            rival.ResolvedRevision>=entry.CauseRevision || own.DueMinute>entry.CauseMinute ||
            rival.DueMinute>entry.CauseMinute || intent.Approach!=Approach(book,own) ||
            (uint)intent.ObservationIndex>=(uint)now.CharacterMemories.Count) return null;
        bool won=own.RuleId==prior.Own.Claim.Id;
        if (won==(rival.RuleId==prior.Rival.Claim.Id)) return null;
        return Observed(now,side.Own.Actor,won ? prior.Own.Claim : prior.Rival.Claim,
            won ? own : rival,now.CharacterMemories[intent.ObservationIndex]) ? intent.Approach : null;
    }

    private int Reconsider(BookEdition book,Side side,Reading now,string method,bool pressured,bool rivalSupported)
    {
        if (pressured || Prepared(book,side,now) is not {} intention) return 0;
        if (intention=="share") return method=="help" ? 4 : 0;
        if (intention=="take-turn" && !rivalSupported && Accepted(now,side) &&
            Decision(now,side.Rival) is { } earlierClaim && earlierClaim.RuleId==side.Rival.Claim.Id &&
            Witnessed(now,side.Own.Actor,side.Rival.Claim,earlierClaim))
            return method=="withdraw" ? 3 : method=="help" ? -3 : 0;
        return method=="claim" ? 1 : 0;
    }
}
