using Numa.Core;

namespace Numa.BookStudio;

// A rule is distinct from a descriptive world detail. Only a source citation
// or a reviewed inference can constrain a person, object or existing route.
internal static class SceneWorldPreparation
{
    internal const string Instructions = """

        For the non-narrator scenes in worldContext you can optionally propose a "world" object.
        Omit unsupported dimensions and omit world entirely when nothing applies. Every entry has
        {"rule": ...,"basis":"source" or "inferred","evidence":{"paragraphId":"...","quote":"exact local words"}}.
        Use literal short quotations through the current focal instant. Never invent evidence, identities,
        physical laws, routes or obstacles. Return at most eight entries per scene across these fields.
        * senses is ONE entry. Its rule is a complete array of the viewpoint's available sensory channels,
          only if clear restrictions or unusual senses are established. Include "sight" and "hearing" when
          available. Other channels can use the book's own names. Omit unknown profiles. [] means no perception.
          witnessSenses maps present counterpart IDs to equivalent entries. A blocked sightline or an inaudible
          conversation can remove a channel here. Do not infer sensory access from identity alone.
        * perceptions is an array of entries with rule {"sense":"smell","text":"one immediate sensory detail",
          "blockedBy":["wind"]}. Supply only sensations the viewpoint can actually register. Avoid hidden causes,
          thoughts, dialogue, later facts and descriptions of movable objects that could cease to be true.
          Omit already stated text and never copy a restricted perception into unconditional descriptions.
        * outOfReach is an array of entries whose rule is the ID of a local object visible but inaccessible.
          A loose prop can be physically present on a named surface yet out of reach of this particular actor.
          In that case include its prop identity and mark the restriction. Never invent an obstacle.
        * exposures is an array with rule {"itemId":"local id","environment":"rain","condition":"wet",
          "observation":"short visible consequence"}. Use a physically exposed prop on a named surface, never
          held property. The condition persists after the weather clears. Omit implausible or uncertain effects.
        * routes is an array with rule {"actionId":"exact existing choice label","minutes":3,"blockedBy":["fog"]}.
          Use only a travel choice marked canTravel, only an evidenced total duration 1..1440 minutes no shorter
          than the choice duration. Do not invent a destination. Omit requiresFact. Where the source gives
          the distance for that journey, copy that exact measure into distance. Never infer units or convert
          a distance into travel time. Omit distance when it is unknown.
        * requirements is an array with rule {"actionId":"exact existing choice label","sense":"sight",
          "itemId":"local id","blockedCondition":"wet","blockedBy":["dark"]}. Omit unused fields. For a choice
          which actually removes an exposure effect, use restoreItemId. Link conditions and restorations only
          to that object's proposed exposure. Do not generate actions or change their outcomes.
        * opportunities is an array with rule {"actionId":"exact existing choice label","label":"short public subject",
          "evidence":"exact local words","expiresAfter":5,"alternatives":["exact existing choice label"]}.
          Use only with a documented window available on arrival. The evidence must appear in this scene or
          the action label. Use expiresAfter only for an explicitly stated duration in minutes. If a choice
          depends on availability now and the duration is unknown, use untilWait:true instead, marked inferred.
        * contexts is an array with rule {"actionId":"exact existing choice label","evidence":"exact local words",
          "needsSpeech":true,"alternatives":["exact existing choice label"]}. Require speech only when the
          method specifically needs speech, and quote the scene or action label. Keep alternatives meaningful.
        In all rules use the exact ID of a current held or placed object, including new identities from elements.
        Use one rule per action per array. Optional blockedBy entries are the applicable environmental conditions
        rain, storm, wind, fog, snow, quiet, dark or other. A rainy storm includes rain. Leave at least one
        unguarded way forward if applying any restrictions. Write sensory and physical observations in the
        manuscript's language and voice, ready for the reader. No private material or names of hidden speakers.
        """;

    internal const string Review = """

        For world rules check every citation, sense, barrier, object, route and stated duration against the
        viewpoint's actual position at the focal instant. A list of senses narrows all channels for that actor.
        Reject unsupported limitations, private or later disclosures and cues duplicated as unconditional text.
        Check source vs inference for each physical consequence. Verify real exposure of the specific object,
        persistence of the condition, supporting evidence for each route's duration, and the precise prerequisites
        and any restoration implied by the named original choice. Check availability windows, alternative methods
        and any requirement to speak. Reject invented deadlines, speculative additions or changed outcomes.
        """;

    // Keep future scenes out of both model calls. A choice can carry route
    // metadata only when the compiler already knows its physical destination.
    internal sealed class Routes
    {
        private readonly Dictionary<(string,int),AdaptedScene> targets = [];
        private readonly Dictionary<(string,int),AdaptedScene> following = [];
        internal Routes(StudioDraft draft)
        {
            foreach (var route in draft.Scenes.Where(s => s?.Viewpoint is not null).GroupBy(s => s.Viewpoint))
            {
                AdaptedScene? prior = null;
                foreach (var scene in route.OrderBy(s => s.Order))
                {
                    targets[(scene.Viewpoint,scene.Order)] = scene;
                    if (prior is not null) following[(prior.Viewpoint,prior.Order)] = scene;
                    prior = scene;
                }
            }
        }

        internal bool CanTravel(AdaptedScene scene, SceneChoice choice)
        {
            if (choice.OptionalInteraction || choice.Local) return false;
            var target = choice.TargetOrder is int order ? targets.GetValueOrDefault((scene.Viewpoint,order)) :
                following.GetValueOrDefault((scene.Viewpoint,scene.Order));
            if (target is null || target.Order <= scene.Order) return false;
            return scene.PlaceId != null && target.PlaceId != null ? scene.PlaceId != target.PlaceId :
                !scene.Location.Equals(target.Location,StringComparison.OrdinalIgnoreCase);
        }

        internal static IEnumerable<SceneChoice> Offered(AdaptedScene scene) =>
            scene.Choices.Where(c => c.Label.Length <= 200).Take(12);

        internal object Offer(int index, AdaptedScene scene) => new
        {
            scene=index,
            actions=Offered(scene)
                .Select(c => new { actionId=c.Label, canTravel=CanTravel(scene,c), c.Minutes })
        };
    }

    internal static Dictionary<string,(bool Placed,StudioEvidence Evidence)> Items(AdaptedScene scene)
    {
        var items = new Dictionary<string,(bool,StudioEvidence)>(StringComparer.Ordinal);
        foreach (var item in scene.Possessions ?? [])
            if (item is { Id: not null, Basis: "source" or "inferred" }) items.TryAdd(item.Id,(false,item.Evidence));
        foreach (var prop in scene.Details ?? [])
            if (prop is { Kind:"prop", Basis: "source" or "inferred", InitialSurface:not null, PlacedItemId: { } id,
                Evidence.Count: > 0 } && scene.Surfaces?.Contains(prop.InitialSurface, StringComparer.OrdinalIgnoreCase) == true)
                items.TryAdd(id,(true,prop.Evidence[0]));
        return items;
    }

    internal static string? Problem(AdaptedScene scene, CitedSceneWorld world, Routes routes,
        IReadOnlyDictionary<string,(bool Placed,StudioEvidence Evidence)> items, Func<string,string?> paragraph,
        StudioCitations? citations = null)
    {
        if (scene.Viewpoint == FullBookCompiler.BaselineId) return "World rules require a character's own viewpoint.";
        if (scene.Choices is null || scene.Present is null || scene.Choices.Any(c => c?.Label == null))
            return "World rules need a local cast and choices.";
        bool Current(StudioEvidence? e) => e is { ParagraphId: not null, Quote.Length: > 0 and <= 240 } &&
            paragraph(e.ParagraphId) is { } text && CitedEmotionalReaction.AvailableBy(e, scene.Evidence ?? [],text);
        bool Cited<T>(CitedWorldRule<T>? entry) => entry is { Rule:not null, Basis: "source" or "inferred" } &&
            Current(entry.Evidence) && (citations == null || citations.Resolve(entry.Evidence) == entry.Evidence);
        bool Item(string id, bool placed = false) => items.TryGetValue(id,out var item) &&
            (!placed || item.Placed) && Current(item.Evidence);
        if (world.WitnessSenses == null || world.Perceptions == null || world.OutOfReach == null ||
            world.Reality!=null && !Cited(world.Reality) ||
            world.Social is { } social && (social.Profiles == null || social.Conversations == null || social.Requirements == null ||
                social.PayPeriod != null && (!Cited(social.PayPeriod) || social.PayPeriod.Rule.Evidence != social.PayPeriod.Evidence.Quote) ||
                social.Attention != null && !social.Attention.All(entry => Cited(entry) && entry.Rule.Evidence == entry.Evidence.Quote) ||
                social.Experiences == null || !social.Experiences.All(Cited) ||
                !social.Profiles.All(Cited) || !social.Conversations.All(Cited) || !social.Requirements.All(Cited)) ||
            world.Laws != null && !world.Laws.All(Cited) ||
            world.Contexts != null && !world.Contexts.All(Cited) ||
            world.Opportunities != null && !world.Opportunities.All(Cited) ||
            world.Development != null && !world.Development.All(Cited) ||
            world.Plans != null && !world.Plans.All(Cited) ||
            world.Exposures == null || world.Routes == null || world.Requirements == null ||
            world.Senses != null && !Cited(world.Senses) ||
            !world.WitnessSenses.Values.All(Cited) || !world.Perceptions.All(Cited) || !world.OutOfReach.All(Cited) ||
            !world.Exposures.All(Cited) || !world.Routes.All(Cited) || !world.Requirements.All(Cited))
            return "Each world rule needs an exact source citation available at this encounter and a source or inferred basis.";
        var choices = citations == null ? scene.Choices : Routes.Offered(scene);
        bool LocalReference(string? label) => choices.Any(c => c.Label == label);
        bool Supported(string? action, string? evidence, IReadOnlyList<string>? alternatives) =>
            LocalReference(action) && evidence is { Length: >= 3 and <= 500 } &&
            (action!.Contains(evidence, StringComparison.Ordinal) || scene.Passage.Contains(evidence, StringComparison.Ordinal)) &&
            alternatives is { Count: <= 4 } && alternatives.All(LocalReference);
        if (world.Opportunities?.Any(c => !Supported(c.Rule.ActionId, c.Rule.Evidence, c.Rule.Alternatives) ||
                !c.Rule.ControlledActions().All(LocalReference)) == true ||
            world.Contexts?.Any(c => !Supported(c.Rule.ActionId, c.Rule.Evidence, c.Rule.Alternatives)) == true)
            return "Each opportunity or contextual requirement needs a local citation and exact choice labels.";
        if (world.Body is { } body && (!Cited(body) || !Embodiment.Valid(body.Rule) ||
            body.Rule.Demands.Any(d=>!choices.Any(c=>c.Label==d.ActionId))))
            return "A physical profile needs evidence and exact choice labels.";
        if (citations != null && (Wardrobe.RequiresMaterialFormat(world.Body?.Rule) ||
            Wardrobe.RequiresAttentionFormat(world.Body?.Rule) ||
            Wardrobe.RequiresTreatmentFormat(world.Body?.Rule) ||
            world.Body?.Rule.Wardrobe?.Any(w => w.Reminders != null) == true ||
            world.Body?.Rule.Demands.Any(d => d.Wear is { Encounter:not null } or { Recall:not null }) == true))
            return "Link remembered encounters through the scene editor after reviewing both choices.";
        if (world.Body?.Rule.Wardrobe != null &&
            Wardrobe.Problem(world.Body.Rule,scene.Viewpoint,scene.Passage,
                id => scene.Present.Contains(id),id => Item(id),label => scene.Choices.Find(c=>c.Label==label)?.Outcome,
                skill => world.Development?.Any(t => (t.Rule.ActorId ?? scene.Viewpoint) == scene.Viewpoint &&
                    t.Rule.Key == skill && t.Rule.Kind == "ability" && t.Rule.EquipmentId==null && t.Rule.Condition==null) == true)
                    is { } wardrobeProblem)
            return wardrobeProblem;
        foreach (var (law,_,_) in world.Laws ?? [])
        {
            bool Learned(string key) => world.Development?.Any(c=>c.Rule.Key==key &&
                (c.Rule.ActorId==null || c.Rule.ActorId==scene.Viewpoint))==true;
            if (law.Adjustment is { } change &&
                (scene.SituationEvidence?.FirstOrDefault(s=>s.Key==change.SituationId) is not { Value:not null } amount ||
                 (change.Delta<0 ? amount.Minimum==null : amount.Maximum==null) ||
                 !SituationPreparation.AllowedAmount(amount,change.Delta)))
                return "A change needs a current quantity and a supported bound for that direction.";
            if (law.Governs==null || law.Governs.Any(id=>!choices.Any(c=>c.Label==id)) ||
                law.RequiresTool is { } tool && !Item(tool) ||
                law.RequiresSkill is { } skill && !Learned(skill) ||
                law.Operation?.Trial?.HelpfulSkill is { } helpful && !Learned(helpful) ||
                law.Operation is { } operation && (operation.Targets==null || operation.Targets.Any(id=>!Item(id))) ||
                citations!=null && (law.RequiresFact!=null || law.RequiresSituation!=null))
                return "World laws require local actions, existing items and supported skills.";
        }
        if (world.DevelopmentProblem(scene,choices,id=>Item(id),citations!=null) is { } issue) return issue;
        if (world.Social != null)
        {
            if (Attention.Problem(world.Social.Publish(),scene.Passage,
                actor => actor == scene.Viewpoint || scene.Present.Contains(actor)) is { } attention) return attention;
            var local = choices.Where(c=>c.Local || c.OptionalInteraction).Select(c=>c.Label).ToHashSet(StringComparer.Ordinal);
            if (SocialDynamics.Problem(world.Social.Publish(),scene.Viewpoint,scene.Present.ToHashSet(StringComparer.Ordinal),local,
                (world.Development ?? []).Select(c=>c.Rule).ToArray()) is { } problem) return problem;
            if (citations != null && world.Social.Conversations.Any(c=>c.Rule.Believes!=null))
                return "A new social exchange cannot invent an earlier account.";
        }
        if (world.Reality!=null)
        {
            var local = choices.Where(c=>c.Local || c.OptionalInteraction).Select(c=>c.Label).ToHashSet(StringComparer.Ordinal);
            if (CharacterReality.Problem(world.Reality.Rule,scene.Viewpoint,scene.Present.ToHashSet(StringComparer.Ordinal),
                    local,world.Social?.Publish().Conversations ?? []) is { } problem) return problem;
            if (CharacterReality.SubtextProblem(world.Reality.Rule,choices.SelectMany(c=>new[]{c.Label,c.Outcome}).Prepend(scene.Passage)
                .Concat(scene.Details.Select(d=>d.Description)).Concat(world.Perceptions.Select(c=>c.Rule.Text))) is {} exposed)
                return exposed;
        }
        var rules = world.Publish(scene) ?? new();
        if (!world.OnlyPlans && !rules.IsValid) return "Invalid or duplicate perception, exposure, route or requirement in the world rules.";
        if (rules.WitnessSenses.Keys.Any(id => id == scene.Viewpoint || !scene.Present.Contains(id)))
            return "Witness senses require another participant here.";
        if (rules.Perceptions.Any(cue => (cue.BlockedBy.Count > 0 ||
                rules.Senses != null && !rules.Senses.Contains(cue.Sense,StringComparer.OrdinalIgnoreCase)) &&
                (scene.Passage?.Contains(cue.Text,StringComparison.OrdinalIgnoreCase)==true ||
                 (scene.Details ?? []).Any(d => d?.Description?.Contains(cue.Text,StringComparison.OrdinalIgnoreCase)==true))))
            return "A conditional perception cannot also appear as an unconditional description.";
        if (rules.OutOfReach.Any(id => !Item(id)) || rules.Exposures.Any(e => !Item(e.ItemId,true)))
            return "A reach rule requires a local object. Exposure requires a specific local prop on a surface.";
        if (world.Routes.Any(r=>r.Rule.Distance is { } distance && !r.Evidence.Quote.Contains(distance,StringComparison.Ordinal)))
            return "A route distance must match the measure stated in the cited passage.";
        foreach (var route in rules.Routes)
        {
            var choice = choices.FirstOrDefault(c => c.Label == route.ActionId);
            if (choice is null || !routes.CanTravel(scene,choice) || route.Minutes < choice.Minutes ||
                citations != null && route.RequiresFact != null)
                return "Travel needs an existing choice moving to a different location and a supported total duration.";
        }
        foreach (var rule in rules.Requirements)
        {
            if (!choices.Any(c => c.Label == rule.ActionId) ||
                rule.ItemId is { } item && !Item(item) || rule.RestoreItemId is { } restore && !Item(restore))
                return "A requirement needs an exact action label and any referenced object must be local.";
            if (citations != null && (rule.BlockedCondition is { } blocked &&
                !rules.Exposures.Any(e => e.ItemId == rule.ItemId && e.Condition == blocked) ||
                rule.RestoreItemId != null && !rules.Exposures.Any(e => e.ItemId == rule.RestoreItemId)))
                return "A new condition check or restoration must reference its evidenced exposure.";
        }
        if (!SituationPreparation.HasAlternative(scene with { World=world },scene.SituationEvidence ?? []))
            return "Leave an unguarded way forward across world and situation rules.";
        return null;
    }
}
