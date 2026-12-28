namespace Numa.BookStudio;

internal static partial class AlternativeHistories
{
    private static bool KnownSite(AdaptedScene scene) => !string.IsNullOrWhiteSpace(scene.PlaceId) ||
        !string.IsNullOrWhiteSpace(scene.Location) && scene.Location!=FullBookCompiler.UnspecifiedLocation;

    internal static bool SameSite(AdaptedScene from,AdaptedScene to) => KnownSite(from) && KnownSite(to) &&
        from.PlaceId==to.PlaceId && (from.PlaceId!=null || from.Location==to.Location);

    private static bool Standalone(AdaptedScene scene,bool replace,StudioEvidence evidence)
    {
        if (!StudioSource.Short(scene.Passage,780) || !StudioSource.Short(scene.Title,140) ||
            scene.InterventionAfter!=null || scene.Speech is not { Count:0 } ||
            scene.ReviewFindings is not { Count:0 }) return false;
        // A replaced episode supplies evidence of what is *prevented*. No
        // original action, bystander, inventory or scene entry is inherited.
        if (replace) return true;
        return scene.SituationChanges is not { Count:>0 } && scene.Possessions is { Count:0 } &&
            scene.LocationClaims is { Count:0 } && scene.Participants is { Count:0 } &&
            scene.Present.All(p=>p==scene.Viewpoint) && scene.Passage.Contains(evidence.Quote,StringComparison.Ordinal);
    }

    private static ChapterJourney? Journey(AdaptedScene from,AdaptedScene to,SceneEvidenceIndex index)
    {
        if (!KnownSite(from) || !KnownSite(to) ||
            (from.PlaceId==null || to.PlaceId==null) && string.Equals(from.Location,to.Location,StringComparison.OrdinalIgnoreCase) ||
            from.World is not { Routes.Count:>0, Requirements.Count:0, HasContextRules:false, HasSocial:false,
                HasDevelopment:false, Laws:null, Reality:null, Body:null } world ||
            from.Capabilities?.Profile.Limits.Count>0 || to.Capabilities?.Profile.Limits.Count>0) return null;
        ChapterJourney? plan=null;
        foreach (var route in world.Routes)
        {
            if (route is not { Basis:"source", Rule: { RequiresFact:null, BlockedBy.Count:0,
                    Minutes:>0 and <=1440 } rule } || !Exact(index,route.Evidence,from.Chapter) ||
                !from.Passage.Contains(route.Evidence.Quote,StringComparison.Ordinal) ||
                !from.Evidence.Any(e=>Encloses(e,route.Evidence))) continue;
            var choices=from.Choices.Where(c=>c.Label==rule.ActionId).Take(2).ToArray();
            if (choices is not [var choice] || choice.Minutes>rule.Minutes ||
                choice.TargetOrder is {} target && target!=to.Order ||
                choice is not
                {
                    Local:false, OptionalInteraction:false, Requires.Count:0, Forbids.Count:0,
                    SituationRequires:null or { Count:0 }, SituationChanges:null or { Count:0 },
                    ArcRequires.Count:0, ArcChanges.Count:0, Timing:null, Held:null, Object:null,
                    KnowledgeRequires:null, BeliefRequires:null, MessageRequires:null, TeamRequires:null,
                    DisclosureRequires:null, Handoff:null, Exchange:null, AlternateEnding:null, Method:null,
                    Inspection:null, Discretion:null, Carrier:null, Document:null, Message:null, Team:null,
                    Account:null, EmotionalReaction:null, RelationshipTo:null or "", CallbackLabel:"", Knowledge:""
                }) continue;
            if (plan!=null) return null;
            plan=new(from.Order,rule.Minutes,route.Evidence);
        }
        return plan;
    }
}
