namespace Numa.Core;

internal static partial class ParticipationRules
{
    private static bool Historical(string kind) =>
        kind is "asked" or "paused" or "refused" or "withdrawn" or "voluntary" or "pressured" or "imposed" or
            "suspended" or "resumed" or "honoured" or "ignored" or "checked-in";

    private static bool ValidScope(ParticipationScope? scope, Scene scene) =>
        scope != null && MotiveCue.Name(scope.PartnerId) && scope.PartnerId != scene.ViewpointId &&
        MotiveCue.Name(scope.Activity) && scope.Activity.Any(char.IsLetterOrDigit) &&
        MotiveCue.Name(scope.Circumstances) && scope.Circumstances.Any(char.IsLetterOrDigit);

    private static bool InContext(string text, string phrase) =>
        WorldStudy.FindPhrase(text, phrase, StringComparison.OrdinalIgnoreCase) >= 0;

    private static bool Spoken(StoryAction action, string? quote, string person) =>
        quote is { Length: >= 3 and <= 240 } && quote.Any(char.IsLetter) &&
        SpeechAttribution.IsQuotedLine(quote) && action.Speech.Count(s => s.CharacterId == person &&
            action.Passage.AsSpan(s.Start, s.Length).SequenceEqual(quote)) == 1;

    private static bool ValidDecision(Scene scene, StoryAction action, ParticipationDecision step)
    {
        if (!ValidScope(step.Scope, scene) || !scene.People.Any(p => p.Id == step.Scope.PartnerId) ||
            step.Evidence is not { Length: >= 3 and <= 240 } || !step.Evidence.Any(char.IsLetter) ||
            !action.Passage.Contains(step.Evidence, StringComparison.Ordinal) ||
            step.ByPartner && (step.Kind is not ("refused" or "withdrawn" or "suspended") ||
                !Spoken(action, step.Evidence, step.Scope.PartnerId))) return false;
        if (step.Kind != "agreed" && (step.ValidForMinutes != null || step.Stages != null || step.Witnesses != null))
            return false;
        if (step.Roles != null && (step.Kind != "agreed" || step.Stages == null) ||
            step.Leads != null && (step.Kind != "voluntary" || step.Stage == null || !MotiveCue.Name(step.Leads)))
            return false;
        if (step.Stage != null)
            return MotiveCue.Name(step.Stage) && (step.Kind == "withdrawn" && step.ByPartner && step.PartnerEvidence == null ||
                step.Kind == "voluntary" && Spoken(action, step.PartnerEvidence, step.Scope.PartnerId) &&
                InContext(step.PartnerEvidence!, step.Stage));
        if (step.Kind is not ("agreed" or "resumed"))
            return Historical(step.Kind) && step.PartnerEvidence == null &&
                (step.Kind != "suspended" || action.To == null || action.To == scene.Id);

        bool Stated(string term) => InContext(step.Evidence, term) || InContext(step.PartnerEvidence!, term);
        if ((action.To != null && action.To != scene.Id) || step.Kind == "agreed" && step.ValidForMinutes is not (>= 1 and <= 1440))
            return false;
        if (!(scene.People.Any(p => p.Id == step.Scope.PartnerId && p.CanConverse) &&
            InContext(scene.Passage, step.Scope.Circumstances) &&
            step.Evidence != step.PartnerEvidence && Spoken(action, step.Evidence, scene.ViewpointId) &&
            Spoken(action, step.PartnerEvidence, step.Scope.PartnerId) &&
            Stated(step.Scope.Activity) && Stated(step.Scope.Circumstances))) return false;
        if (step.Stages is not { } stages) return step.Witnesses == null;
        if (step.Roles is { } roles && (!MotiveCue.Name(roles.ViewpointRole) || !MotiveCue.Name(roles.PartnerRole) ||
            !MotiveCue.Name(roles.Limit) || !MotiveCue.Name(roles.StopSignal) ||
            StoryEngine.MatchText(roles.ViewpointRole)==StoryEngine.MatchText(roles.PartnerRole) ||
            !roles.StopSignal.Any(char.IsLetter) || ReaderIntentions.IsControl(roles.StopSignal) ||
            !InContext(step.Evidence,roles.ViewpointRole) || !InContext(step.PartnerEvidence!,roles.PartnerRole) ||
            !Stated(roles.Limit) || !Stated(roles.StopSignal))) return false;
        return stages.Count is >= 2 and <= 8 && stages.All(s => MotiveCue.Name(s) && s.Any(char.IsLetterOrDigit) && Stated(s)) &&
            stages.Distinct(StringComparer.OrdinalIgnoreCase).Count() == stages.Count &&
            (step.Witnesses == null || step.Witnesses.Count <= 8 &&
                step.Witnesses.Distinct().Count() == step.Witnesses.Count &&
                step.Witnesses.All(id => id != step.Scope.PartnerId && id != scene.ViewpointId &&
                    scene.People.Any(p => p.Id == id && Stated(p.Name))));
    }

    private static void ValidateSequence(Scene scene, ParticipationScope scope, StoryAction[] actions)
    {
        var offers = actions.Where(a => a.Participation!.Kind == "agreed").ToArray();
        bool Local(StoryAction action) => action.To == null || action.To == scene.Id;
        if (offers is not [{ Participation.Stages: { } stages }] ||
            !actions.Any(a => a.Participation is { Kind:"suspended", ByPartner:false } &&
                a.ParticipationRequires == null && a.Requires.Count == 0 && a.Forbids.Count == 0) ||
            !actions.Any(a => a.Participation!.Kind == "resumed") ||
            stages.Any(stage => !actions.Any(a => a.Participation is { Kind:"voluntary" } play && play.Stage == stage)) ||
            actions.Any(a => a.Participation!.Stage is { } stage && !stages.Contains(stage) ||
                a.Participation is { Kind:"voluntary" } play &&
                    (play.Stage == null || play.Stage != stages[^1] && !Local(a))))
            throw new BookValidationException($"'{scene.Id}' needs one agreement, each named stage, a pause and a fresh exchange to resume '{scope.Activity}'.");
        var roles=offers[0].Participation!.Roles;
        foreach (var act in actions.Select(a=>a.Participation!))
        {
            if (act.Kind=="voluntary" && (roles == null ? act.Leads!=null :
                act.Leads==null || act.Leads!=roles.ViewpointRole && act.Leads!=roles.PartnerRole ||
                !InContext(act.PartnerEvidence!,act.Leads)))
                throw new BookValidationException($"Check the explicitly named lead at each stage of '{scope.Activity}'.");
            if (roles != null && act.Kind=="resumed" &&
                (!InContext(act.Evidence,roles.ViewpointRole) || !InContext(act.PartnerEvidence!,roles.PartnerRole) ||
                 !InContext(act.Evidence,roles.Limit) && !InContext(act.PartnerEvidence!,roles.Limit)))
                throw new BookValidationException($"Both roles and the original limit must be reaffirmed for '{scope.Activity}'.");
        }
        if (roles != null && (StoryEngine.MatchAction(scene.Actions,roles.StopSignal) is not { } stop ||
            !actions.Any(a=>a.Id==stop && a.Participation is { Kind:"withdrawn",ByPartner:false } &&
                a.Requires.Count==0 && a.Forbids.Count==0 && a.ParticipationRequires==null)))
            throw new BookValidationException($"'{scope.Activity}' needs a unique stop phrase for its withdrawal choice.");
    }

    internal static void Validate(BookEdition book)
    {
        static bool UsesRule(StoryAction action) => action.Participation != null || action.ParticipationRequires != null;
        if (book.Rules.Any(r => UsesRule(r.Action)))
            throw new BookValidationException("Participation needs an identified local viewpoint and encounter.");

        var sources = new HashSet<(string?, string, ParticipationScope, string)>();
        var requirements = new List<(Scene, ParticipationRequirement)>();
        foreach (var scene in book.Scenes)
        {
            if (!scene.Actions.Any(UsesRule)) continue;
            if (book.FormatVersion < BookEdition.EncounterFormat || scene.ViewpointId == "source-narrator" ||
                scene.Interventions.Count != 0 || scene.ReplyReturn != null || PovChoices.IsPicker(book, scene))
                throw new BookValidationException($"'{scene.Id}' needs a character encounter in format {BookEdition.EncounterFormat}.");
            foreach (var action in scene.Actions.Where(UsesRule))
            {
                if (action.Timing != null || action.Inspection != null || ReadingControls.Utility(action) ||
                    action.To is { } to && book.FindScene(to)?.ViewpointId != scene.ViewpointId)
                    throw new BookValidationException($"'{action.Id}' needs a direct decision on the same viewpoint's route.");
                if (action.ParticipationRequires is { } guard)
                {
                    if (!ValidScope(guard.Scope, scene) || !Historical(guard.Kind) && guard.Kind != "completed")
                        throw new BookValidationException($"'{action.Id}' needs a specific participation history.");
                    requirements.Add((scene, guard));
                }
                if (action.Participation is not { } step) continue;
                if (step.UsesRoles && book.FormatVersion < BookEdition.MotiveFormat ||
                    step.UsesSequence && book.FormatVersion < BookEdition.ThematicFormat ||
                    !ValidDecision(scene, action, step))
                    throw new BookValidationException($"'{action.Id}' needs an evidenced decision and attributed words for agreement.");
                sources.Add((scene.HistoryScope, scene.ViewpointId, step.Scope, step.Kind));
                if (step.Stages != null) sources.Add((scene.HistoryScope, scene.ViewpointId, step.Scope, "completed"));
                if (step.Kind == "agreed" && !scene.Actions.Any(a => a.Participation is
                        { Kind: "withdrawn", ByPartner: false } stop && stop.Scope == step.Scope &&
                        a.ParticipationRequires == null && a.Requires.Count == 0 && a.Forbids.Count == 0) ||
                    step.Kind is "voluntary" or "withdrawn" && !scene.Actions.Any(a =>
                        a.Participation is { Kind: "agreed" } grant && grant.Scope == step.Scope))
                    throw new BookValidationException($"'{action.Id}' needs matching agreement and withdrawal choices here.");
            }
            foreach (var group in scene.Actions.Where(a => a.Participation != null).GroupBy(a => a.Participation!.Scope))
                if (group.Any(a => a.Participation is { Stages:not null } or { Stage:not null } or { Kind:"suspended" or "resumed" }))
                    ValidateSequence(scene, group.Key, group.ToArray());
        }
        foreach (var (scene, guard) in requirements)
            if (!sources.Contains((scene.HistoryScope, scene.ViewpointId, guard.Scope, guard.Kind)))
                throw new BookValidationException($"'{scene.Id}' requires a decision absent from this character's history.");
    }
}
