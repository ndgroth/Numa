namespace Numa.Core;

internal sealed partial class AmbitionIndex
{
    internal static bool SamePlace(Scene first,Scene next) =>
        first.PlaceId==next.PlaceId && (first.PlaceId!=null ||
            !string.IsNullOrWhiteSpace(first.Location) && first.Location==next.Location);

    private static StoryOccurrence? Decision(Reading state,Party party) =>
        state.Events.FindLast(e=>e.InitialRule==party.InitialId);

    internal bool IsLocalChoice(Scene scene,StoryAction move) =>
        actions.ContainsKey(new(scene.Id,move.Id));

    // Let the reader stay to see a local decision. Never announce a timer
    // for a different scene, an unseen person or a completed opportunity.
    internal int? NextVisible(BookEdition book,Scene scene,Reading state)
    {
        int? next=null;
        foreach (var rule in book.EventEntries[scene.Id])
        {
            if (rule.Initiative?.Ambition is not { Method:"claim" } ||
                Decision(state,plans[rule.PlanId!].Own) is not { Outcome:EventOutcome.Pending } scheduled ||
                scheduled.DueMinute<=state.Minute || scheduled.DueMinute>=next) continue;
            var local=scene.At(state);
            if (CharacterReality.ActorPresent(local,state,rule.ActorId) &&
                Attention.Sees(local,rule.ActorId,scene.ViewpointId) &&
                CharacterReality.Identity(state,scene.ViewpointId,rule.ActorId) is not { State:not "recognized" })
                next=scheduled.DueMinute;
        }
        return next;
    }

    // Every visible suggestion and every typed submission needs the same
    // real pending decision or the same witnessed, completed outcome.
    internal bool Eligible(Scene scene,Reading state,StoryAction move)
    {
        if (!actions.TryGetValue(new(scene.Id,move.Id),out var side)) return true;
        if (!scene.Canonical.Actions.Contains(move) || move.Forbids.Any(state.Facts.Contains)) return false;
        var own=side.Own;
        var action=Decision(state,own);
        if (move==own.Signal)
        {
            if (action is not { Outcome:EventOutcome.Pending } ||
                Decision(state,side.Rival) is not { Outcome:EventOutcome.Pending } other ||
                !Entry(state,action,scene.Id) || action.CauseRevision!=other.CauseRevision ||
                action.DueMinute<=state.Minute || other.DueMinute<=state.Minute) return false;
            static bool Here(Scene scene,Reading state,string actor) =>
                CharacterReality.ActorPresent(scene,state,actor) &&
                CharacterReality.Identity(state,scene.ViewpointId,actor) is not { State:not "recognized" };
            return Here(scene,state,own.Actor) && Here(scene,state,side.Rival.Actor);
        }
        if (move!=own.Followup || action is not { Outcome:EventOutcome.Applied,
            ResolvedRevision:int at,ResolvedMinute:int minute,ResolutionOrder:>0 } ||
            action.RuleId!=own.Claim.Id || minute!=action.DueMinute || minute>state.Minute ||
            at>state.Revision || at<=action.CauseRevision ||
            (long)action.CauseMinute+own.Claim.Delay!=minute ||
            !Entry(state,action,own.Claim.SiteSceneId)) return false;
        var trace=own.Claim.Discoveries[1];
        return state.CharacterMemories.Any(m=>m.EventId==own.Claim.Id && m.Kind=="event-observation" &&
            m.SceneId==scene.Id && m.CharacterId==scene.ViewpointId && m.SubjectId==scene.ViewpointId &&
            m.Item==trace.Text && m.Revision>=at && m.ObservedAt>=minute &&
            m.Revision>0 && m.Revision<=state.Turns.Count &&
            state.Turns[m.Revision-1].SceneId==scene.Id && KnowledgeHistory.Current(state,m));
    }

    private static bool Entry(Reading state,StoryOccurrence occurrence,string site)
    {
        int start=occurrence.CauseRevision;
        if (start==0) return state.Turns.Count==0 ? state.SceneId==site : state.Turns[0].FromSceneId==site;
        return start>0 && start<=state.Turns.Count && start<=state.Revision &&
            state.Turns[start-1] is {} arrival && arrival.SceneId==site && arrival.FromSceneId!=site &&
            arrival.Revision==start && arrival.Minute==occurrence.CauseMinute;
    }

    private static bool WitnessedSignal(Reading now,Scene site,Party party,string observer)
    {
        var occurrence=Decision(now,party);
        if (occurrence==null) return false;
        var signal=party.Signal;
        return now.CharacterMemories.AsEnumerable().Reverse().Take(4096).Any(m=>
            m.CharacterId==observer && m.Kind=="witnessed-action" && m.SceneId==site.Id &&
            m.SubjectId==site.ViewpointId && m.Item==signal.WitnessSummary &&
            m.Revision>occurrence.CauseRevision && m.Revision<=now.Turns.Count &&
            now.Turns[m.Revision-1] is {} t && t.Revision==m.Revision && t.Minute<occurrence.DueMinute &&
            t.FromSceneId==site.Id && t.SceneId==site.Id && t.ActionId==signal.Id &&
            t.Passage==signal.Passage && KnowledgeHistory.Current(now,m));
    }

    internal int Preference(BookEdition book,StoryEventRule rule,Scene site,Reading now)
    {
        var side=plans[rule.PlanId!];
        var actor=side.Own.Actor;
        var rival=side.Rival.Actor;
        var viewer=site.ViewpointId;
        var relationship=CharacterDeliberation.Profile(book,site,now,actor,rival,rule.Topic);
        var backing=StrategyStep.WillCooperate(now,actor,viewer) && !Negotiations.HasKnownBreach(now,actor,viewer);
        var rivalSupported=backing && WitnessedSignal(now,site,side.Rival,actor);
        var favored=backing && WitnessedSignal(now,site,side.Own,actor);
        int trust=relationship==null ? 0 : Math.Clamp(relationship.Attitude.Willingness,-3,3);
        bool pressured=relationship is { Aim:"distance" } ||
            relationship!=null && relationship.Pressure>=relationship.PressureLimit;
        var method=rule.Initiative!.Ambition!.Method;
        int experience=Reconsider(book,side,now,method,pressured,rivalSupported);
        if (method=="help")
        {
            if (!pressured) experience+=ReportSupport(book,now,side);
            int motive=trust+(relationship?.OwesDuty==true ? 4 : 0)+(relationship?.Aim=="support" ? 2 : 0);
            return experience+motive+(rivalSupported ? 4 : 0)-(favored ? 3 : 0)-(pressured ? 4 : 0);
        }
        if (method=="withdraw") return experience+(pressured ? 3 : 0);
        return experience+(favored ? 2 : 0)-(pressured ? 4 : 0);
    }

    internal bool Allows(BookEdition book,StoryEventRule rule,Scene site,Reading now)
    {
        var side=plans[rule.PlanId!];
        var rival=side.Rival;
        var other=Decision(now,rival);
        if (Decision(now,side.Own) is not { Outcome:EventOutcome.Pending } own ||
            !Entry(now,own,site.Id) || own.DueMinute!=now.Minute ||
            own.CauseMinute+(long)rule.Delay!=now.Minute ||
            book.FindScene(now.SceneId) is not { HistoryScope:null } here || here.Chapter<site.Chapter ||
            !SceneContinuity.Passage(site,now).Contains(rule.Evidence!,StringComparison.Ordinal)) return false;
        if (rule.Initiative!.Ambition!.Method=="withdraw") return true;
        if (rule==side.Own.Claim)
            return other is not { Outcome:EventOutcome.Applied } || other.RuleId!=rival.Claim.Id;
        if (other==null || other.CauseRevision!=own.CauseRevision ||
            !CharacterReality.ActorPresent(site,now,rival.Actor) ||
            !Attention.Sees(site,side.Own.Actor,rival.Actor) ||
            !StrategyStep.WillCooperate(now,side.Own.Actor,rival.Actor) ||
            Negotiations.HasKnownBreach(now,side.Own.Actor,rival.Actor)) return false;
        if (other.Outcome==EventOutcome.Pending) return other.DueMinute>now.Minute;
        // A later contender can still make room for an ally already at work.
        // This gesture cannot claim the resource or create reciprocal consent.
        return other.RuleId==rival.Claim.Id && Witnessed(now,rule.ActorId,rival.Claim,other) &&
            (CharacterDeliberation.Profile(book,site,now,rule.ActorId,rival.Actor,rule.Topic) is
                { OwesDuty:true } or { Attitude.Loyalty:>0 } or { Aim:"support" } ||
                ReaderIntentions.Freedom(now)==NarrativeFreedom.Free && Prepared(book,side,now)=="share");
    }

    private static bool Witnessed(Reading state,string viewer,StoryEventRule act,StoryOccurrence occurrence) =>
        Observation(state,viewer,act,occurrence)>=0;

    private static int Observation(Reading state,string viewer,StoryEventRule act,StoryOccurrence occurrence)
    {
        var memories=state.CharacterMemories;
        return memories.FindLastIndex(memories.Count-1,Math.Min(4096,memories.Count),
            m=>Observed(state,viewer,act,occurrence,m));
    }

    private static bool Observed(Reading state,string viewer,StoryEventRule act,StoryOccurrence occurrence,CharacterMemory m) =>
        occurrence is { Outcome:EventOutcome.Applied,ResolvedMinute:int then,ResolvedRevision:int revision } &&
        then<=state.Minute && revision<=state.Revision &&
        m.EventId==act.Id && m.Kind=="event-observation" && m.CharacterId==viewer &&
        m.SubjectId==act.ActorId && m.ObservedAt==then && m.Revision==revision &&
        m.SceneId==act.SiteSceneId && m.Item==act.Discoveries[0].Text && ReadingConcepts.Remembered(state,m);

    // An offer of help cannot grant the other person's consent. Only their
    // own subsequent claim, seen by the helper, can complete an alliance.
    internal Reading Accept(BookEdition book,StoryEventRule rule,Scene site,Reading state,int minute,string previousViewpoint)
    {
        var side=plans[rule.PlanId!];
        var helper=side.Rival;
        if (rule!=side.Own.Claim || Decision(state,helper) is not {} earlier ||
            previousViewpoint==helper.Actor || earlier.ResolvedMinute>=minute ||
            !book.EventsById.TryGetValue(earlier.RuleId,out var offer) || offer.PlanId!=helper.Claim.PlanId ||
            offer.Initiative?.Ambition?.Method!="help" || !Witnessed(state,rule.ActorId,offer,earlier)) return state;
        var now=state with {Minute=minute};
        var local=site.At(now);
        if (book.ScenesById[now.SceneId].ViewpointId==helper.Actor ||
            !CharacterReality.ActorPresent(local,now,helper.Actor) ||
            !Attention.Sees(local,rule.ActorId,helper.Actor) ||
            !StrategyStep.WillCooperate(now,rule.ActorId,helper.Actor) ||
            !StrategyStep.WillCooperate(now,helper.Actor,rule.ActorId) ||
            Negotiations.HasKnownBreach(now,rule.ActorId,helper.Actor)) return state;
        SocialChange Bond(string actor,string other) =>
            new(now.Revision,site.Id,side.Own.Aim.Competition,actor,other,"alliance")
            {
                Minute=minute,Attitude=SocialDynamics.Adjust(SocialDynamics.Attitude(now,actor,other),loyalty:1)
            };
        return state with {SocialHistory=[..state.SocialHistory,Bond(rule.ActorId,helper.Actor),
            Bond(helper.Actor,rule.ActorId)]};
    }
}
