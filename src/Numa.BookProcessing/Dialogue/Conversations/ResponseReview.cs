using Numa.Core;

namespace Numa.BookStudio;

// Draft coordinates survive scene renumbering. Resolve them against the final
// route order and reject edits to the evidence or wording after approval.
public sealed record ResponseSite(string ActorRole, string SubjectRole, int Order, int Chapter,
    string Title, int Choice, string Label, bool InPeriod, string Fingerprint)
{
    public bool Stays { get; init; }
    public int? TargetOrder { get; init; }
    internal bool CanPrecede(ResponseSite later) => Order == later.Order ? Stays && this != later :
        Order < later.Order && (TargetOrder == null || TargetOrder <= later.Order);
}

public sealed record RecallPlan(int Order,string Cue,string Label,string Passage,int Minutes=0);

public sealed record ApprovedResponse(string Id, string ActorId, string SubjectId, string Period,
    string SourceSha256, string EvidenceHash, string Trait, int Strength, string Passage,
    ResponseSite Cause, ResponseSite Effect, ResponseSite? Repair, ResponseSite? Opportunity,
    int? ExpiresMinutes, bool Spoken, bool FavorsTrust)
{
    public string CauseLabel => Cause.Label;
    public string EffectLabel => Effect.Label;
    public StudioEvidence? Observation { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? WitnessId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RecallPlan? Recall { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ApprovedDevelopment? DevelopmentPlan { get; init; }
}

internal sealed partial class ResponseReview(CastRelationshipReport report)
{
    internal static string Hash(CastRelationship record) =>
        ManuscriptCast.Hash(record with { RegisterSha256 = null });

    internal static int Strength(string? level) => level switch
    {
        "Low" => 1, "Moderate" => 2, "High" => 3, "Extreme" => 4, _ => 0
    };

    internal IReadOnlyList<ResponseSite> Sites(StudioDraft draft, CastRelationship record)
    {
        if (draft.CastIdentities is not { } review || record.SubjectId == null ||
            record.ConflictingRegisterEntry != null || record.ActorId == record.SubjectId ||
            record.CitedChapters.Count == 0) return [];
        var sites = new List<ResponseSite>();
        foreach (var scene in draft.Scenes.OrderBy(s => s.Order))
        {
            if (review.ActorFor(scene.Viewpoint, scene.Chapter) != record.SubjectId) continue;
            var actors = scene.Present.Where(role => review.ActorFor(role, scene.Chapter) == record.ActorId).ToArray();
            if (actors.Length != 1) continue;
            bool inPeriod = report.RelationshipAt(record.ActorId, record.SubjectId, scene.Chapter) == record;
            for (var i = 0; i < scene.Choices.Count; i++)
            {
                var choice = scene.Choices[i];
                if (choice.Timing != null || choice.Inspection != null || choice.Discretion != null || choice.Message != null ||
                    ReadingControls.Utility(new StoryAction { Id = EditionCompiler.RouteChoiceId(
                        EditionCompiler.RouteSceneId(scene.Viewpoint, scene.Order), i + 1), Label = choice.Label,
                        Passage = choice.Outcome, To = choice.OptionalInteraction || choice.Local ? null : "next" })) continue;
                sites.Add(new(actors[0], scene.Viewpoint, scene.Order, scene.Chapter, scene.Title, i+1, choice.Label,
                    inPeriod, Fingerprint(scene, choice))
                    { Stays = choice.Local || choice.OptionalInteraction, TargetOrder = choice.TargetOrder });
            }
        }
        return sites;
    }

    private static string Fingerprint(AdaptedScene scene, SceneChoice choice) =>
        ManuscriptCast.Hash(new { scene.Chapter, scene.Evidence, scene.Passage, choice.Label, choice.Outcome,
            choice.TargetOrder, choice.Local, choice.OptionalInteraction });

    internal StudioDraft Approve(StudioDraft draft, CastRelationship record, ResponseSite cause, ResponseSite effect,
        ResponseSite? repair, ResponseSite? opportunity, string trait, string passage, int? expiresMinutes, bool spoken,
        bool favorsTrust = false, StudioEvidence? observation = null, IReadOnlySet<ResponseSite>? verifiedSites = null,
        string? witnessId = null, RecallPlan? recall = null, DevelopmentPlan? development = null)
    {
        var strength = Strength(record.Levels.GetValueOrDefault(trait));
        if (strength == 0 || !effect.InPeriod || record.SubjectId == null ||
            !StudioSource.Short(passage, 500) || passage.Any(char.IsControl) ||
            !spoken && SpeechAttribution.QuotationRanges(passage).Any() ||
            ExposesPrivateText(record,passage) ||
            expiresMinutes is < 1 or > 525600 || draft.ApprovedResponses.Count >= 1024)
            throw new InvalidDataException("Choose a supported trait and write a new, observable response in the cited period.");
        var candidates = verifiedSites ?? Sites(draft, record).ToHashSet();
        if (new[] { cause, effect, repair, opportunity }.OfType<ResponseSite>().Any(site =>
                !candidates.Contains(site) || site.ActorRole != effect.ActorRole || site.SubjectRole != effect.SubjectRole) ||
            cause != effect && !cause.CanPrecede(effect) || repair != null && (!cause.CanPrecede(repair) || repair == effect) ||
            opportunity != null && (!effect.CanPrecede(opportunity) || opportunity == repair || opportunity == cause))
            throw new InvalidDataException("Choose distinct actions in chronological order for the same two characters.");

        AdaptedScene SceneAt(ResponseSite site) => draft.Scenes.Single(s => s.Order == site.Order &&
            s.Viewpoint == site.SubjectRole);
        SceneParticipant? Participant(ResponseSite site) => SceneAt(site).Participants.SingleOrDefault(p => p.PersonId == site.ActorRole);
        if (observation != null && (cause != effect || Participant(cause) != null ||
            string.IsNullOrWhiteSpace(observation.Quote) || !SceneAt(cause).Evidence.Contains(observation)))
            throw new InvalidDataException("Cite the selected scene for this specific observation.");
        if (observation == null && Participant(cause)?.ObservesActions != true ||
            repair != null && Participant(repair)?.ObservesActions != true)
            throw new InvalidDataException("The actor needs a cited opportunity to witness the choice and any correction.");
        if (spoken && Participant(effect)?.CanConverse != true)
            throw new InvalidDataException("This actor cannot speak in the selected scene.");
        if (witnessId != null && (witnessId==effect.ActorRole || witnessId==effect.SubjectRole ||
            !SceneAt(cause).Participants.Any(p=>p.PersonId==witnessId && p.ObservesActions)))
            throw new InvalidDataException("Choose another participant who can witness the triggering action.");
        if (recall!=null && (!StudioSource.Short(recall.Cue,240) || recall.Cue.Length<6 ||
            !StudioSource.Short(recall.Label,160) || !StudioSource.Short(recall.Passage,600) ||
            !draft.Scenes.Any(s=>s.Order==recall.Order && s.Order>effect.Order && s.Chapter>effect.Chapter &&
                s.Viewpoint==effect.SubjectRole && s.Passage.Contains(recall.Cue,StringComparison.Ordinal) &&
                draft.CastIdentities?.ActorFor(s.Viewpoint,s.Chapter)==record.SubjectId) ||
            ExposesPrivateText(record,recall.Label) || ExposesPrivateText(record,recall.Passage)))
            throw new InvalidDataException("Choose a later passage on this character’s route. Cite its exact wording and keep the author’s notes private.");
        var digest = witnessId==null ? ManuscriptCast.Hash(new { cause, effect, trait }) :
            ManuscriptCast.Hash(new { cause, effect, trait, witnessId });
        var id = "response-" + digest[..24].ToLowerInvariant();
        if (draft.ApprovedResponses.Any(r => r.Id == id))
            throw new InvalidDataException("Withdraw the earlier approval for this choice and trait before replacing it.");
        var response = new ApprovedResponse(id, record.ActorId, record.SubjectId, record.Period,
            record.SourceSha256, Hash(record), trait, strength, passage, cause, effect, repair, opportunity,
            expiresMinutes, spoken, favorsTrust)
        {
            Observation = observation, WitnessId = witnessId, Recall=recall
        };
        if (development!=null)
            response=response with { DevelopmentPlan=ApproveDevelopment(draft,record,response,development,candidates) };
        return draft with { ApprovedResponses = [..draft.ApprovedResponses, response] };
    }

    internal void Validate(StudioDraft draft)
    {
        if (draft.ApprovedResponses.Count > 1024)
            throw new InvalidDataException("An edition supports up to 1,024 approved responses.");
        var verified = draft with { ApprovedResponses = [] };
        var sites = new Dictionary<CastRelationship, HashSet<ResponseSite>>();
        foreach (var approval in draft.ApprovedResponses)
        {
            if (approval is null || approval.Effect == null || approval.Cause == null ||
                report.RelationshipAt(approval.ActorId, approval.SubjectId, approval.Effect.Chapter) is not { } record)
                throw new InvalidDataException("The response needs a cited and unambiguous relationship.");
            if (!sites.TryGetValue(record, out var choices))
                sites.Add(record, choices = Sites(draft, record).ToHashSet());
            verified = Approve(verified, record, approval.Cause, approval.Effect, approval.Repair, approval.Opportunity,
                approval.Trait, approval.Passage, approval.ExpiresMinutes, approval.Spoken, approval.FavorsTrust,
                approval.Observation, choices, approval.WitnessId, approval.Recall, approval.DevelopmentPlan?.Plan);
            if (verified.ApprovedResponses[^1] != approval)
                throw new InvalidDataException("The source or rating changed. Review the response again.");
        }
    }

    internal static CharacterResponse[]? Compile(StudioDraft draft)
    {
        if (draft.ApprovedResponses.Count == 0) return null;
        var routes = draft.Scenes.GroupBy(s => s.Viewpoint).SelectMany(route =>
            route.OrderBy(s => s.Order).Select((scene, index) => (scene, index)))
            .ToDictionary(item => (item.scene.Viewpoint, item.scene.Order));
        var tracks = draft.ApprovedResponses.Where(r => r.DevelopmentPlan != null)
            .Select(r => (r.ActorId, r.SubjectId, r.Trait)).ToHashSet();
        StoryTrigger Reference(ApprovedResponse approval, ResponseSite site)
        {
            if (!routes.TryGetValue((site.SubjectRole, site.Order), out var target) || site.Choice < 1 ||
                site.Choice > target.scene.Choices.Count || site.Chapter != target.scene.Chapter ||
                !target.scene.Present.Contains(site.ActorRole) ||
                draft.CastIdentities?.ActorFor(site.ActorRole, site.Chapter) != approval.ActorId ||
                draft.CastIdentities.ActorFor(site.SubjectRole, site.Chapter) != approval.SubjectId ||
                site.Fingerprint != Fingerprint(target.scene, target.scene.Choices[site.Choice-1]))
                throw new InvalidDataException("A reviewed choice or its evidence changed. Review the response again.");
            var id = EditionCompiler.RouteSceneId(site.SubjectRole, target.index);
            return new(id, EditionCompiler.RouteChoiceId(id, site.Choice));
        }
        return draft.ApprovedResponses.Select(r => new CharacterResponse(r.Id, r.Effect.ActorRole, r.Effect.SubjectRole,
            Reference(r, r.Cause), Reference(r, r.Effect), r.Passage, r.Strength)
        {
            Repair = r.Repair == null ? null : Reference(r, r.Repair),
            Opportunity = r.Opportunity == null ? null : Reference(r, r.Opportunity),
            ExpiresMinutes = r.ExpiresMinutes, Spoken = r.Spoken, FavorsTrust = r.FavorsTrust,
            NoticesCue = r.Observation != null, WitnessId = r.WitnessId,
            Tendency = tracks.Contains((r.ActorId,r.SubjectId,r.Trait)) ? Track(r,r.Trait) : null,
            DevelopmentPlan = r.DevelopmentPlan == null ? null : CompileDevelopment(draft, r, routes,site=>Reference(r,site)),
            Recall = r.Recall is {} plan && routes.TryGetValue((r.Effect.SubjectRole,plan.Order),out var later)
                ? new(EditionCompiler.RouteSceneId(r.Effect.SubjectRole,later.index),plan.Cue,plan.Label,plan.Passage,plan.Minutes)
                : r.Recall==null ? null : throw new InvalidDataException("The selected recall scene is no longer available.")
        }).ToArray();
    }

    internal bool ExposesPrivateText(CastRelationship record,string text) =>
        record.MotiveAndLimits.Length>0 && text.Contains(record.MotiveAndLimits,StringComparison.OrdinalIgnoreCase) ||
        record.Response.Length>0 && text.Contains(record.Response,StringComparison.OrdinalIgnoreCase) ||
        CopiesNote(record.Actor,text) || CopiesNote(record.Subject,text);

    private bool CopiesNote(string actor,string text) =>
        report.Psychology?.GetValueOrDefault(actor)?.Any(note=>note.Text.Length>=12 &&
            text.Contains(note.Text,StringComparison.OrdinalIgnoreCase))==true;
}
