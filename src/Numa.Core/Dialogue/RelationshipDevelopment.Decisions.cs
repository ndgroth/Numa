namespace Numa.Core;

internal sealed partial class ResponseIndex
{
    // The trigger must actually have reached the actor. A later sighting,
    // correction or different winner supersedes this particular exchange.
    private static int? Source(Scene scene, Reading state, CharacterResponse response)
    {
        var after = Math.Max(0, state.Revision - Horizon);
        for (int i = state.Turns.Count - 1; i >= after; i--)
        {
            var turn = state.Turns[i];
            if (turn.Minute > state.Minute || turn.Revision != i + 1) continue;
            if (response.ExpiresMinutes is int duration && state.Minute - turn.Minute >= duration) break;
            if (response.Repair?.Matches(turn) == true && turn.Response?.Witnesses.Contains(response.ActorId) == true)
                return null;
            if (response.Effect.Matches(turn) && turn.Response?.ResponseId != null)
            {
                if (turn.Response.ResponseId != response.Id || turn.Response.CauseRevision is not int cause ||
                    cause <= after || cause > turn.Revision ||
                    !turn.Passage.EndsWith("\n\n" + response.Passage, StringComparison.Ordinal)) return null;
                var signal = state.Turns[cause-1];
                if (signal.Revision != cause || signal.Minute > turn.Minute || !response.Cause.Matches(signal) ||
                    response.ExpiresMinutes is int span && state.Minute - signal.Minute >= span ||
                    signal.Response?.Witnesses.Contains(response.ActorId) != true ||
                    response.WitnessId != null && !signal.Response.Witnesses.Contains(response.WitnessId)) return null;
                if (state.ExperienceHistory.TakeLast(Horizon).Any(e => e.Revision >= cause &&
                    e.Revision <= state.Revision && e.Minute <= state.Minute && e.Kind == "identity" &&
                    e.State != "recognized" && (e.ActorId == response.ActorId && e.SubjectId == scene.ViewpointId ||
                        e.ActorId == scene.ViewpointId && e.SubjectId == response.ActorId))) return null;
                return turn.Revision;
            }
            if (response.Cause.Matches(turn) && turn.Response?.Witnesses.Contains(response.ActorId) == true) return null;
        }
        return null;
    }

    internal int? RelationshipSource(BookEdition book, StoryEventRule rule, Reading state)
    {
        if (rule.Initiative?.Relationship is not { } link ||
            !developing.TryGetValue(link.ResponseId, out var response) || state.SceneId != rule.SiteSceneId ||
            state.Branch != null || ReadingWorld.Position(state) >= 0) return null;
        var site = book.ScenesById[rule.SiteSceneId].At(state);
        if (site.ViewpointId != response.SubjectId || !Present(site, state, response.ActorId) ||
            !SceneContinuity.Passage(site, state).Contains(response.DevelopmentPlan!.Cue, StringComparison.Ordinal))
            return null;
        return Source(site, state, response);
    }

    // Each distinct witnessed response contributes once to its own
    // tendency. Repeating one gesture cannot farm an attitude.
    private int Change(BookEdition book, Scene scene, Reading state, string actor, string key, bool reply=false)
    {
        int total = 0;
        foreach (var response in tendencies[(actor, scene.ViewpointId, key)])
        {
            var effect = book.ScenesById[response.Effect.SceneId];
            if (effect.HistoryScope != scene.HistoryScope || effect.Chapter > scene.Chapter ||
                Source(scene, state, response) is not int earlier) continue;
            var plan = response.DevelopmentPlan!;
            total += plan.Shift;
            if (reply && plan.Expectations!=null && !Stopped(book,scene,state,actor,plan.Topic))
                total+=Expectations(book,scene,state,response,earlier).Balance;
            if (reply && AudienceAt(state,response,earlier).Guarded) total-=2;
            if (reply && AdaptationAt(book,scene,state,response,earlier).Sensitive) total-=2;
            if (!laterShifts.Contains(response.Id)) continue;
            foreach (var e in state.Events.TakeLast(Horizon).Reverse())
                if (e.EarlierResponse == earlier && e.Outcome == EventOutcome.Applied &&
                    e.ResolvedMinute <= state.Minute && e.ResolvedRevision <= state.Revision &&
                    book.EventsById.TryGetValue(e.RuleId,out var rule) && rule.ActorId == actor &&
                    rule.Initiative?.Relationship is { } move && move.ResponseId == response.Id)
                {
                    var path = plan.Outcome(move);
                    total += path.Effects?.Recovery is { } recovery
                        ? CharacterGrowth.Remaining(path.AfterShift,state.Minute,e.ResolvedMinute!.Value,
                            recovery.EveryMinutes,recovery.Retained) : path.AfterShift;
                    break;
                }
        }
        return Math.Clamp(total, -3, 3);
    }

    // Let the reader stay for a visible encounter without forecasting
    // the actor's decision or publishing a motive or any unseen move.
    internal int? NextEncounter(BookEdition book, Scene scene, Reading state)
    {
        if (developing.Count == 0 || state.SceneId != scene.Id) return null;
        int? next = null;
        foreach (var entry in state.Events.TakeLast(Horizon))
        {
            if (entry.Outcome != EventOutcome.Pending || entry.EarlierResponse is not int earlier ||
                entry.DueMinute <= state.Minute || entry.DueMinute >= next ||
                !book.EventsById.TryGetValue(entry.RuleId, out var rule) || rule.SiteSceneId != scene.Id ||
                !Attention.Sees(scene.At(state),rule.ActorId,scene.ViewpointId) ||
                RelationshipSource(book, rule, state) != earlier) continue;
            next = entry.DueMinute;
        }
        return next;
    }

    internal SocialDecision? LaterReply(BookEdition book, Scene scene, Reading state, string actor, string question)
    {
        if (developing.Count == 0) return null;
        var words = " " + StoryEngine.NormalizeWords(question) + " ";
        foreach (var e in state.Events.TakeLast(Horizon).Reverse())
        {
            if (e.EarlierResponse is not int earlier || e.Outcome != EventOutcome.Applied ||
                e.ResolvedRevision >= state.Revision || e.ResolvedMinute > state.Minute ||
                !book.EventsById.TryGetValue(e.RuleId, out var rule) || rule.ActorId != actor ||
                rule.Initiative?.Relationship is not { } move ||
                !developing.TryGetValue(move.ResponseId,out var response) || response.SubjectId != scene.ViewpointId ||
                book.FindScene(rule.SiteSceneId) is not { } site || site.Chapter > scene.Chapter ||
                site.HistoryScope != scene.HistoryScope || SocialDynamics.Mention(words,response.DevelopmentPlan!.Topic) < 0 ||
                Source(scene,state,response) != earlier) continue;
            if (Stopped(book,scene,state,actor,response.DevelopmentPlan.Topic)) return SocialDecision.Decline;
            if (AudienceAt(state,response,earlier).Guarded) return SocialDecision.WeighRisk;
            var adaptation=AdaptationAt(book,scene,state,response,earlier);
            if (adaptation.Sensitive) return SocialDecision.WeighRisk;
            if (adaptation.Phase=="interrupted") return SocialDecision.CheckUnderstanding;
            if (move.Tactic is "divert" or "redirect") return SocialDecision.Defer;
            var outlook=Expectations(book,scene,state,response,earlier);
            return outlook.Conflicted ? SocialDecision.AskForEvidence :
                outlook.Concern>0 ? SocialDecision.WeighRisk :
                outlook.Hope>0 ? SocialDecision.Clarify :
                move.Compromise ? SocialDecision.AskForEvidence :
                move.Reconsider ? SocialDecision.WeighRisk : SocialDecision.Clarify;
        }
        return ObserverReply(book,scene,state,actor,words);
    }

    // Stopping an exchange constrains future approaches. Other activities,
    // bystanders, unrelated routes and historical permission confer nothing.
    internal static bool Stopped(BookEdition book, Scene scene, Reading state, string actor, string topic)
    {
        var superseded = new HashSet<ParticipationScope>();
        foreach (var turn in state.Turns.TakeLast(Horizon).Reverse())
        {
            if (turn.Participation is not { } decision || decision.ViewpointId != scene.ViewpointId ||
                decision.Scope.PartnerId != actor || !decision.Scope.Activity.Equals(topic,StringComparison.OrdinalIgnoreCase) ||
                superseded.Contains(decision.Scope) ||
                turn.Revision > state.Revision || turn.Minute > state.Minute ||
                book.FindScene(turn.FromSceneId) is not { } origin || origin.ViewpointId != scene.ViewpointId ||
                origin.Chapter > scene.Chapter || origin.HistoryScope != scene.HistoryScope) continue;
            if (decision.Boundary != null || decision.Kind is "pressured" or "imposed" or "suspended") return true;
            if (decision.Kind is "agreed" or "resumed") superseded.Add(decision.Scope);
        }
        return false;
    }

    internal decimal RelationshipScore(BookEdition book, StoryEventRule rule, Reading state, bool travelling)
    {
        var initiative = rule.Initiative!;
        var move = initiative.Relationship!;
        var net = initiative.Value - initiative.Cost;
        if (net <= 0 || travelling || RelationshipSource(book, rule, state) is not int earlier) return 0;
        var site = book.ScenesById[rule.SiteSceneId].At(state);
        var actor = rule.ActorId;
        var person = site.ViewpointId;
        var response=developing[move.ResponseId];
        var plan=response.DevelopmentPlan!;
        if (CharacterReality.Interrupted(state) || !Attention.Sees(site, actor, person) ||
            !PassageSafety.Allows(book, site, state, rule.Discoveries[0].Text)) return 0;
        var profile = CharacterDeliberation.Profile(book, site, state, actor, person, plan.Topic);
        if (profile == null) return 0;
        var audience=plan.Audience?.Decision(book,site,state,actor,plan.Topic);
        var focus=FocusAt(book,state,response,earlier);
        var adaptation=AdaptationAt(book,site,state,response,earlier);
        bool restraint=audience=="hold" || focus.Avoids || Stopped(book, site, state, actor, plan.Topic) ||
            profile.Aim == "distance" || profile.Pressure >= profile.PressureLimit ||
            profile.Outlook == SocialDecision.Decline;
        if (!move.Reconsider && restraint) return 0;
        if (!move.Reconsider)
        {
            var guarded=AudienceAt(state,response,earlier).Guarded;
            if (move.Guarded!=guarded) return 0;
            var tactic=focus.Tactic(plan.Attention,site,state,actor,audience);
            if (adaptation.Sensitive)
            {
                if (guarded || tactic is "divert" or "redirect") return 0;
                tactic="cope";
            }
            else if (adaptation.Familiar && tactic==null && !move.Compromise) tactic="practised";
            if (!guarded && move.Tactic!=tactic) return 0;
            // Practice can alter the method, never increase the actor's
            // willingness to undertake an otherwise unwanted activity.
            if (move.AdaptationTactic=="practised")
            {
                net=Math.Min(net,3+plan.Strength-plan.Pursue.Cost);
                if (net<=0) return 0;
            }
        }
        if (plan.Outcome(move).Effects?.Expense is { } debit &&
            !Situations.HasCurrentKnowledge(state,Situations.Last(state,debit.SituationId),actor)) return 0;
        if (!move.Reconsider && plan.Context?.Power?.Active(book,site,state,actor,plan.Topic)==false)
            return 0;
        int Weight(MotiveEvidence? signal) =>
            signal?.Active(book,site,state,actor,plan.Topic)==true ? signal.Weight : 0;
        var desire = Weight(plan.Context?.Desire);
        var inhibition = Weight(plan.Context?.Inhibition);
        var outlook=restraint || adaptation.Sensitive ? default : Expectations(book,site,state,response,earlier);
        if (move.Compromise && (desire==0 || inhibition==0) && !outlook.Conflicted) return 0;

        var evidence = KnowledgeHistory.Evidence(state, actor, plan.Topic,
            state.CharacterMemories.TakeLast(Horizon).Reverse().Where(m =>
                book.FindScene(m.SceneId) is { } source && source.HistoryScope == site.HistoryScope &&
                source.Chapter <= site.Chapter));
        var doubt = KnowledgeHistory.Weigh(state, evidence).Rival != null || profile.ConflictingMotives ||
            profile.Outlook is SocialDecision.WeighRisk or SocialDecision.Defer or SocialDecision.AskForEvidence;
        var caution = doubt ? 2 : 0;
        if (profile.Attitude.Suspicion > 0 || profile.Attitude.Resentment > 0) caution++;
        if (profile.OwesDuty && !profile.OwedDuty) caution--;
        if (move.AdaptationTactic=="cope")
            return Math.Max(0,net+Change(book,site,state,actor,plan.Counter)+caution+inhibition+Math.Min(2,adaptation.Strain));
        if (move.Compromise) return net + desire + inhibition + Math.Min(outlook.Hope,outlook.Concern)*2;
        var drive = Change(book, site, state, actor, move.Reconsider ? plan.Counter : plan.Focus);
        var emphasis=move.Reconsider ? focus.Avoidance : move.AttentionTactic!=null ? focus.Pull : 0;
        return Math.Max(0, net + drive + emphasis + (move.Reconsider ?
            caution+inhibition-outlook.Balance : desire-caution+outlook.Balance));
    }
}
