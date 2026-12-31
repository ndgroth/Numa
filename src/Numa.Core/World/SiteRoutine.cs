namespace Numa.Core;

// A public local reading of a quantity maintained by someone other than the
// viewpoint. A receiver names an actual item in the scene, never a mere alias.
// No new mutable clock or inventory is needed. The ordinary event and situation
// histories retain both the real balance and each observer's last report.
public sealed record SiteRoutine(string Sense, string? ToolId = null, string? ClosedBy = null,
    string? ReceiverId = null, string? ReceiverSense = null)
{
    internal void Validate(BookEdition book, StoryEventRule rule, Scene site)
    {
        if (book.FormatVersion < BookEdition.SimulationFormat ||
            rule.Recurrence is not { } cycle || rule.Delay != cycle.EveryMinutes ||
            rule.OnEntry is not [var siteId] || siteId != site.Id || rule.Trigger != null ||
            rule.AlsoTriggeredBy.Count != 0 || rule.ResetBy.Count != 0 || rule.ActorId == site.ViewpointId ||
            rule.LocationIndependent || rule.SituationChanges is not [{ Delta: not null } change] ||
            change.KnownTo is not [var keeper] || keeper != rule.ActorId ||
            book.SituationsById[change.SituationId].SubjectId != site.ViewpointId ||
            !site.SituationChanges.Any(s => s.SituationId == change.SituationId && s.Initialize.HasValue) ||
            rule.Add.Count + rule.Remove.Count + rule.Discoveries.Count + rule.Witnesses.Count != 0 ||
            rule.Initiative != null || rule.Appointment != null || rule.Exchange != null ||
            Sense is not ("sight" or "hearing") ||
            ClosedBy != null && (!EnvironmentCondition.KnownKind(ClosedBy) || cycle.WhileEnvironment == ClosedBy) ||
            ToolId != null && !site.Possessions.Any(i => i.Id == ToolId && i.HolderId == rule.ActorId) &&
                !site.InitialPlacements.Any(i => i.Id == ToolId) ||
            (ReceiverId == null ? ReceiverSense != null : ReceiverSense is not ("sight" or "hearing") ||
                !site.Possessions.Any(i => i.Id == ReceiverId && i.HolderId == site.ViewpointId)))
            throw new BookValidationException($"'{rule.Id}' needs a cited local routine, one private ledger and a valid reporting channel.");
    }

    private bool Ready(Scene site, Reading state, string actor, out bool missingTool)
    {
        missingTool = false;
        if (ClosedBy != null && WorldRules.Active(state,ClosedBy)) return false;
        if (ToolId == null) return true;
        if (WorldRules.ItemCondition(state,ToolId) != null) return false;
        var inPlace = site.Possessions.Any(p => p.Id == ToolId)
            ? state.PersonalItems.Any(i => i.SourceId == ToolId && i.HolderId == actor &&
                !i.Consumed && i.Placement == null && i.Container == null)
            : WorldRules.AtInitialSurface(site,state,ToolId);
        // The worker can notice the absence, never the new holder, location
        // or reason. No receipt is earned for weather, damage or a missed shift.
        missingTool = !inPlace && WorldRules.CanSense(site, actor, "sight") &&
            state.PersonalItems.Any(i => i.SourceId == ToolId && i.HolderId != actor);
        return inPlace;
    }

    internal Reading? Perform(BookEdition book, StoryEventRule rule, Scene site, Scene destination,
        Reading state, int minute, bool travelling, out bool missingTool)
    {
        missingTool = false;
        if (destination.ViewpointId == rule.ActorId || !Ready(site,state,rule.ActorId,out missingTool)) return null;
        var observer = site.ViewpointId;
        var local = !travelling && state.Branch == null && ReadingWorld.Position(state) < 0 &&
            destination.Id == site.Id && WorldRules.CanSense(site,observer,Sense);
        var receiver = ReceiverId != null && destination.ViewpointId == observer &&
            WorldRules.CanSense(destination,observer,ReceiverSense!) &&
            state.PersonalItems.Any(i => i.SourceId == ReceiverId && i.HolderId == observer &&
                i.Container == null && !i.Consumed && i.Placement == null) &&
            WorldRules.ItemCondition(state,ReceiverId) == null;
        if (local || receiver)
        {
            var change = rule.SituationChanges[0] with { KnownTo = [rule.ActorId,observer] };
            rule = rule with { SituationChanges=[change] };
        }
        return Situations.ApplyEvent(book,state,rule,minute);
    }

    internal bool MissingAt(Scene site, Reading state, string actor)
    {
        Ready(site,state,actor,out var missing);
        return missing;
    }

    // A long transaction may finish after a scheduled debit. Reuse the normal
    // event calculation only for competing measures. Explicitly timed actions
    // already recheck eligibility at each phase and can be interrupted.
    internal static bool CanFinish(BookEdition book, Scene scene, Reading state, StoryAction action)
    {
        if (book.FormatVersion < BookEdition.SimulationFormat || action.Timing != null ||
            action.SituationRequires.Count + action.SituationChanges.Count == 0) return true;
        var minutes = WorldRules.Duration(scene,action);
        if (minutes < 2) return true;
        if (minutes > int.MaxValue-state.Minute) return false;
        var conflict = false;
        foreach (var entry in state.Events)
        {
            if (entry.Outcome != EventOutcome.Pending || entry.DueMinute >= state.Minute+minutes ||
                !book.EventsById.TryGetValue(entry.RuleId,out var rule) || rule.Routine == null) continue;
            var measure = rule.SituationChanges[0].SituationId;
            if (!action.SituationRequires.Any(s=>s.SituationId == measure) &&
                !action.SituationChanges.Any(s=>s.SituationId == measure)) continue;
            // Do not consult a remote operator's private circumstances to offer
            // a transaction. First wait for the next local reading or report.
            if (scene.Id != rule.SiteSceneId) return false;
            conflict = true;
        }
        if (!conflict) return true;
        var destination = action.To == null ? scene : book.ScenesById[action.To];
        var elapsed = StoryEvents.BeforeCompletion(book,scene,destination,state,minutes);
        return elapsed == null || Situations.Eligible(book,scene,elapsed,action);
    }

    // Only the posted result persists. Someone arriving after an announcement
    // cannot hear it retroactively, and no visit manufactures a second payment.
    internal static Reading Observe(BookEdition book, Scene scene, Reading state)
    {
        if (book.FormatVersion < BookEdition.SimulationFormat || !book.EventEntries.Contains(scene.Id) ||
            !WorldRules.CanSense(scene,scene.ViewpointId,"sight")) return state;
        foreach (var rule in book.EventEntries[scene.Id])
        {
            if (rule.Routine is not { Sense: "sight" }) continue;
            var id = rule.SituationChanges[0].SituationId;
            var last = Situations.Last(state,id);
            if (last is not { Cause: SituationCause.Event, Observation:false } || last.SourceId != rule.Id ||
                last.KnownTo.Contains(scene.ViewpointId)) continue;
            state = Situations.Apply(book,state,[new(id){ Observe=true,KnownTo=[scene.ViewpointId],Evidence=last.Evidence }],
                SituationCause.Entry,scene.Id,scene.Id);
        }
        return state;
    }
}
