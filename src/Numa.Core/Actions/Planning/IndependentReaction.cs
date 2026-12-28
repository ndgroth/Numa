using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed partial record Initiative
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IndependentReaction? Reaction { get; init; }
}

public sealed partial class StoryAction
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AfterReaction { get; init; }
}

// Two competing approaches to a witnessed choice. Preparing can cost
// something immediately. Following through requires a second decision.
public sealed record IndependentReaction(string Stage, string Signal)
{
    internal void Validate(BookEdition book, StoryEventRule rule, Scene site, IReadOnlyDictionary<string,Scene> scenes)
    {
        var initiative = rule.Initiative!;
        if (book.FormatVersion < BookEdition.TreatmentFormat || Stage is not ("prepare" or "defer" or "follow") ||
            Signal is not {Length:>=3 and <=240} || string.IsNullOrWhiteSpace(Signal) || Signal.Any(char.IsControl) ||
            string.IsNullOrWhiteSpace(rule.Topic) || !rule.Permanent || rule.ActorId == site.ViewpointId ||
            rule.OnEntry.Count!=0 || initiative.Request!=null || initiative.MessageId!=null || initiative.Inquiry!=null ||
            initiative.Relationship!=null || initiative.Ambition!=null || initiative.Relay!=null || rule.Exchange!=null ||
            rule.Strategy != null || rule.Forecast != null || rule.Add.Count+rule.Remove.Count!=0 ||
            rule.Witnesses is not [var observer] || observer!=site.ViewpointId ||
            !site.People.Any(p=>p.Id==rule.ActorId && p.ObservesActions && !p.Masked) ||
            rule.Discoveries.Count != (Stage=="prepare" ? 1 : 2) ||
            rule.Reactions is {} responses && (responses.Count!=1 || responses[0].Association!=rule.Discoveries[0].Text) ||
            rule.Discoveries[0].SceneId!=site.Id || rule.Discoveries.Any(d=>d.Sense!="sight" || d.Text==rule.Intention) ||
            rule.Discoveries.Count==2 && (!scenes.TryGetValue(rule.Discoveries[1].SceneId,out var later) ||
                later.Id==site.Id || later.Chapter<site.Chapter || later.ViewpointId!=site.ViewpointId ||
                later.HistoryScope!=site.HistoryScope || !AmbitionIndex.SamePlace(site,later) ||
                rule.Discoveries[1].Text==rule.Discoveries[0].Text))
            throw new BookValidationException($"'{rule.Id}' needs a local observer, a witnessed cause and a distinct later physical trace.");
        if (Stage=="follow")
        {
            if (rule.PlanId!=null || rule.AfterEvent==null || initiative.AfterResult!="completed" ||
                !book.EventsById.TryGetValue(rule.AfterEvent,out var parent) ||
                parent.Initiative?.Reaction!=this with {Stage="prepare"} || parent.Topic!=rule.Topic)
                throw new BookValidationException($"'{rule.Id}' needs a completed preparation by the same actor.");
        }
        else if (rule.PlanId==null || rule.Trigger is not {} trigger || !site.Actions.Any(a=>a.Id==trigger.ActionId &&
            a.WitnessSummary==Signal && a.Passage.Contains(Signal,StringComparison.Ordinal) && a.Timing==null &&
            a.Participation==null && a.Speech.Count==0 && a.Account==null && a.Message==null &&
            !a.Audible && !ReadingControls.Utility(a)))
            throw new BookValidationException($"'{rule.Id}' needs a visible, cited real choice.");
        if (rule.SituationChanges.Count != (Stage=="prepare" ? 1 : 0) ||
            Stage=="prepare" && (rule.SituationChanges[0] is not {Delta:<0,KnownTo:[var owner]} charge ||
                owner!=rule.ActorId || !book.SituationsById.TryGetValue(charge.SituationId,out var resource) ||
                resource.SubjectId!=owner || resource.Minimum is not >=0 || resource.KnownTo is not [var person] ||
                person!=owner))
            throw new BookValidationException($"'{rule.Id}' needs an affordable debit from the actor's private resource.");
    }

    internal static void ValidatePlans(BookEdition book)
    {
        foreach (var group in book.Plans)
        {
            if (!group.Any(r=>r.Initiative?.Reaction!=null)) continue;
            if (group.ToArray() is not [var start,var defer] || start.Initiative?.Reaction is not {Stage:"prepare"} method ||
                defer.Initiative?.Reaction != method with {Stage="defer"} || start.Topic!=defer.Topic ||
                defer.Intention==start.Intention || book.EventChildren[start.Id].ToArray() is not [var end] ||
                end.Initiative?.Reaction?.Stage!="follow" || end.Discoveries[1].SceneId!=defer.Discoveries[1].SceneId ||
                end.Discoveries[1].Text==defer.Discoveries[1].Text)
                throw new BookValidationException($"'{group.Key}' needs competing motives, a follow-up and distinguishable traces.");
        }
        foreach (var scene in book.Scenes)
        foreach (var action in scene.Actions)
            if (action.AfterReaction is {} id && (!book.EventsById.TryGetValue(id,out var rule) ||
                rule.Initiative?.Reaction?.Stage is not ("defer" or "follow") ||
                rule.Discoveries[1].SceneId!=scene.Id || ReadingControls.Utility(action) || action.Participation!=null))
                throw new BookValidationException($"'{action.Id}' needs a visible return to this decision's aftermath.");
        if (book.Rules.Any(r=>r.Action.AfterReaction!=null))
            throw new BookValidationException("Only a local choice can depend on seeing a physical trace.");
    }

    internal bool Saw(Scene scene, StoryEventRule rule, Reading result, Turn turn) =>
        turn.Minute<=int.MaxValue-rule.Delay && turn.Passage.Contains(Signal,StringComparison.Ordinal) &&
        rule.Trigger?.Matches(turn)==true && turn.Interior is not {Kind:not "acted"} &&
        CharacterReality.Identity(result,rule.ActorId,scene.ViewpointId) is not {State:not "recognized"} &&
        CharacterReality.ActorPresent(scene,result,rule.ActorId) &&
        result.CharacterMemories.TakeLast(256).Any(m=>m.Revision==turn.Revision && m.Kind=="witnessed-action" &&
            m.SubjectId==scene.ViewpointId && m.CharacterId==rule.ActorId && m.SceneId==scene.Id && m.Item==Signal);

    // Close the outstanding initiative immediately. Later agreement or a
    // return to this role cannot resurrect a plan cancelled by a boundary.
    internal static bool Interrupted(BookEdition book, StoryEventRule rule, Scene destination, Turn turn)
    {
        var site=book.ScenesById[rule.SiteSceneId];
        return site.ViewpointId!=destination.ViewpointId || site.HistoryScope!=destination.HistoryScope ||
            destination.Chapter<site.Chapter || turn.Participation is {} decision &&
            decision.ViewpointId==site.ViewpointId && decision.Scope.PartnerId==rule.ActorId &&
            decision.Scope.Activity.Equals(rule.Topic,StringComparison.OrdinalIgnoreCase) &&
            (decision.Boundary!=null || decision.Kind is "imposed" or "pressured" or "suspended");
    }

    internal static bool Visible(BookEdition book,Scene site,Reading state,StoryEventRule rule,int minute) =>
        state.SceneId==site.Id && EventConsequences.SeesActor(site,state,rule,site.ViewpointId,minute) &&
        PassageSafety.Allows(book,site,state with {Minute=minute},rule.Discoveries[0].Text);

    internal decimal Score(BookEdition book, StoryEventRule rule, Reading state)
    {
        var site=book.ScenesById[rule.SiteSceneId];
        var here=book.ScenesById[state.SceneId];
        if (here.HistoryScope!=site.HistoryScope || here.Chapter<site.Chapter ||
            here.ViewpointId!=site.ViewpointId ||
            CharacterDeliberation.Profile(book,site,state,rule.ActorId,site.ViewpointId,rule.Topic) is not {} profile ||
            ResponseIndex.Stopped(book,here,state,rule.ActorId,rule.Topic!)) return 0;
        var relation=profile.Attitude;
        var confidence=relation.Willingness + relation.Reputation + (profile.OwesDuty ? 1 : 0) -
            profile.Pressure - (profile.ConflictingMotives ? 1 : 0);
        if (profile.Aim=="distance" || profile.Pressure>=profile.PressureLimit ||
            profile.Outlook==SocialDecision.Decline)
        {
            if (Stage!="defer") return 0;
            confidence=Math.Min(0,confidence);
        }
        var initiative=rule.Initiative!;
        return initiative.Value - initiative.Cost - initiative.DisclosureCost +
            (Stage=="defer" ? -confidence : confidence);
    }

    internal static bool Eligible(BookEdition book, Scene scene, Reading state, StoryAction action) =>
        action.AfterReaction is not {} id || Trace(book,scene,state,id,state.Revision)!=null;

    internal static CharacterMemory? Trace(BookEdition book, Scene scene, Reading state, string id, int through)
    {
        if (!book.EventsById.TryGetValue(id,out var rule) || rule.Initiative?.Reaction==null ||
            rule.Discoveries[1] is not {} discovery || discovery.SceneId!=scene.Id ||
            state.Events.FindLast(e=>e.RuleId==id && e.Outcome==EventOutcome.Applied) is not
                {ResolvedRevision:int revision,ResolvedMinute:int minute} || minute>state.Minute) return null;
        return state.CharacterMemories.TakeLast(4096).LastOrDefault(m=>m.EventId==id && m.SceneId==scene.Id &&
            m.CharacterId==scene.ViewpointId && m.SubjectId==scene.ViewpointId && m.Topic==rule.Topic &&
            m.Kind=="event-observation" && !m.Confidential && m.Item==discovery.Text &&
            m.Revision>=revision && m.Revision<=through && m.ObservedAt>=minute && m.ObservedAt<=state.Minute);
    }
}
