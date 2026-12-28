namespace Numa.Core;

internal static partial class ParticipationRules
{
    private sealed record Exchange(int Revision, StoryAction Offer, ParticipationProgress Progress)
    {
        internal ParticipationDecision Terms => Offer.Participation!;
        internal string Next => Terms.Stages![Progress.Completed];
    }

    // The last committed decision points directly to both statements. No
    // search for an older permission after leaving, declining or interrupting.
    private static Exchange? Ongoing(Scene scene, Reading state)
    {
        if (state.Turns.LastOrDefault() is not { Participation: { Progress: { } progress } receipt } last ||
            last.Revision != state.Revision || last.FromSceneId != scene.Id || last.SceneId != scene.Id ||
            last.Minute > state.Minute || receipt.ViewpointId != scene.ViewpointId ||
            receipt.Kind is not ("agreed" or "voluntary" or "suspended" or "resumed") ||
            progress.Paused != (receipt.Kind == "suspended") ||
            progress.Completed < 0 || progress.Completed >= progress.Total) return null;
        var index = receipt.Kind == "agreed" ? last.Revision : receipt.AgreementRevision ?? 0;
        if (index < 1 || index > state.Turns.Count ||
            state.Turns[index - 1] is not { Participation: { Kind: "agreed",
                Progress: { Completed:0, Paused:false } original } grant } start ||
            start.Revision != index || start.FromSceneId != scene.Id || start.SceneId != scene.Id ||
            start.Minute > last.Minute || grant.Scope != receipt.Scope || grant.ViewpointId != scene.ViewpointId ||
            scene.Actions.Find(a => a.Id == start.ActionId) is not
                { Participation: { Kind: "agreed", Stages: { } stages, ValidForMinutes: int span } terms } offer ||
            terms.Scope != grant.Scope || terms.Roles != original.Roles || terms.Roles != progress.Roles ||
            stages.Count != progress.Total || original.Total != progress.Total ||
            original.Deadline != progress.Deadline ||
            (long)start.Minute + span != progress.Deadline) return null;
        if (receipt.Kind != "agreed" &&
            (index >= last.Revision || scene.Actions.Find(a=>a.Id==last.ActionId)?.Participation is not { } step ||
             step.Kind != receipt.Kind || step.Scope != receipt.Scope ||
             step.Kind == "voluntary" && (progress.Completed == 0 || step.Stage != stages[progress.Completed - 1])))
            return null;
        return new(index, offer, progress);
    }

    internal static bool HoldsRole(BookEdition book, Scene scene, Reading state, string partner, string activity,
        string role, string cue) =>
        Ongoing(scene, state) is { Progress.Paused:false } active &&
        active.Terms.Scope.PartnerId == partner && active.Terms.Scope.Activity == activity &&
        InContext(cue, active.Terms.Scope.Circumstances) &&
        active.Terms.Roles?.PartnerRole == role && Continuous(scene, state, active) &&
        StoryEngine.Available(book,state).Any(a => a.Participation is { Kind:"voluntary" } act && act.Scope == active.Terms.Scope &&
            act.Stage == active.Next && act.Leads == role);

    internal static StoryAction? Stop(BookEdition book, Scene scene, Reading state, string partner, string words)
    {
        if (Ongoing(scene,state) is not { } active || active.Terms.Scope.PartnerId != partner ||
            active.Terms.Roles is not { } roles || StoryEngine.MatchText(roles.StopSignal) != StoryEngine.MatchText(words))
            return null;
        return StoryEngine.Available(book,state).FirstOrDefault(a =>
            a.Participation is { Kind:"withdrawn", ByPartner:false } step && step.Scope == active.Terms.Scope) ??
            throw new InvalidOperationException("The agreed activity is no longer available.");
    }

    private static bool SameAudience(Scene scene, Reading state, ParticipationDecision terms)
    {
        var actor = scene.ViewpointId;
        var other = terms.Scope.PartnerId;
        var count = 0;
        foreach (var person in scene.People)
        {
            if (person.Id == other || person.Id == actor) continue;
            if (!Attention.NoticesPair(scene,state,actor,other,person)) continue;
            if (person.Masked || terms.Witnesses?.Contains(person.Id) != true) return false;
            count++;
        }
        return count == (terms.Witnesses?.Count ?? 0);
    }

    private static bool Continuous(Scene scene, Reading state, Exchange active)
    {
        var partner = active.Terms.Scope.PartnerId;
        if (!Recognized(scene, state, partner) || state.Minute > active.Progress.Deadline ||
            !active.Offer.Requires.All(state.Facts.Contains) ||
            active.Offer.Forbids.Any(f => !active.Offer.Add.Contains(f) && state.Facts.Contains(f)) ||
            !active.Offer.SituationRequires.All(r => Situations.Meets(state, r, scene.ViewpointId)) ||
            !InContext(SceneContinuity.Passage(scene, state), active.Terms.Scope.Circumstances) ||
            !SameAudience(scene, state, active.Terms)) return false;
        // A departure, an interruption or a change of identity breaks the
        // original encounter even if the room subsequently looks the same.
        for (int i = state.ExperienceHistory.Count - 1; i >= 0; i--)
        {
            var change = state.ExperienceHistory[i];
            if (change.Revision < active.Revision) break;
            if (state.ExperienceHistory.Count - i > 4096) return false;
            if (change.SceneId != scene.Id) continue;
            if (change.Kind == "encounter" || change.Kind == "identity" &&
                (change.ActorId == scene.ViewpointId || change.ActorId == partner)) return false;
        }
        return true;
    }

    private static bool CanFinish(Scene scene, Reading state, StoryAction action, ParticipationDecision terms, int limit)
    {
        var duration = WorldRules.Duration(scene, action);
        var finish = (long)state.Minute + duration;
        if (finish > limit || CharacterReality.NextEncounter(scene, state, (int)finish) < finish) return false;
        if (scene.Schedules == null) return true;
        if (scene.Schedules.NextFree(state, terms.Scope.PartnerId, scene, state.Minute, duration, state.Minute) != state.Minute)
            return false;
        foreach (var witness in terms.Witnesses ?? [])
            if (scene.Schedules.NextFree(state, witness, scene, state.Minute, duration, state.Minute) != state.Minute)
                return false;
        return SameAudience(scene.At(state with { Minute = (int)finish }), state, terms);
    }

    private static bool SequenceEligible(BookEdition book, Scene scene, Reading state, StoryAction action,
        ParticipationDecision step)
    {
        if (step.Kind is "honoured" or "ignored")
            return Latest(book, scene, state, step.Scope) is
                { Kind: "refused" or "withdrawn" or "asked" or "paused", Boundary: not null };
        var other = step.Scope.PartnerId;
        bool ExchangeHeard() => Heard(scene, state, action, scene.ViewpointId, other, step.Evidence) &&
            Heard(scene, state, action, other, scene.ViewpointId, step.PartnerEvidence!);
        var ongoing = Ongoing(scene, state);
        if (step.Kind == "agreed")
            return (ongoing == null || ongoing.Terms.Scope != step.Scope || !Continuous(scene, state, ongoing)) &&
                InContext(SceneContinuity.Passage(scene, state), step.Scope.Circumstances) &&
                SameAudience(scene, state, step) && ExchangeHeard() &&
                CanFinish(scene, state, action, step, int.MaxValue - step.ValidForMinutes!.Value);
        if (ongoing is not { } active || active.Terms.Scope != step.Scope) return false;
        if (step.Kind == "withdrawn") return step.Stage == null || step.Stage == active.Next;
        if (!Continuous(scene, state, active) || !CanFinish(scene, state, action, active.Terms, active.Progress.Deadline))
            return false;
        return step.Kind switch
        {
            "suspended" => !active.Progress.Paused,
            "resumed" => active.Progress.Paused && ExchangeHeard(),
            "voluntary" => !active.Progress.Paused && step.Stage == active.Next &&
                Heard(scene, state, action, other, scene.ViewpointId, step.PartnerEvidence!),
            _ => false
        };
    }

    private static ParticipationReceipt SequenceReceipt(Scene scene, Reading before, StoryAction action, ParticipationDecision step)
    {
        if (step.Stages is { } stages)
        {
            var due = checked(before.Minute + WorldRules.Duration(scene, action) + step.ValidForMinutes!.Value);
            return new(scene.ViewpointId, step.Scope, step.Kind, null, null, null)
                { Progress = new(0, stages.Count, due, false) { Roles=step.Roles } };
        }
        var active = Ongoing(scene, before) ?? throw new InvalidOperationException("The earlier agreement has ended.");
        if (step.Kind == "withdrawn")
            return new(scene.ViewpointId, step.Scope, step.Kind, "withdrawn",
                step.ByPartner ? step.Scope.PartnerId : scene.ViewpointId, active.Revision);
        var count = active.Progress.Completed + (step.Kind == "voluntary" ? 1 : 0);
        return new(scene.ViewpointId, step.Scope, step.Kind, null, null, active.Revision)
            { Progress = active.Progress with { Completed = count, Paused = step.Kind == "suspended" } };
    }

    // A partner's authored interruption becomes binding once its own
    // prerequisites hold. Never suggest continuing if withdrawal is blocked.
    internal static void Filter(Reading state, List<StoryAction> actions)
    {
        if (state.Turns.LastOrDefault()?.Participation is not { } last ||
            last.Kind != "agreed" && last.Progress == null) return;
        if (!actions.Any(a => a.Participation is { Kind:"withdrawn", ByPartner:false } stop && stop.Scope == last.Scope) ||
            actions.Any(a => a.Participation is { Kind:"withdrawn", ByPartner:true, Stage:not null }))
            actions.RemoveAll(a => a.Participation?.Kind is "voluntary" or "resumed");
    }

    internal static ParticipationProgress? Visible(Scene scene, Reading state) =>
        Ongoing(scene, state) is { } active && Continuous(scene, state, active) ? active.Progress : null;
}
