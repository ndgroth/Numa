using Numa.Core;

namespace Numa.BookStudio;

// Capabilities describe this actor at this moment. They can change without
// changing character identity. The engine resolves custody and access on use.
internal static partial class CapabilityPreparation
{
    internal const string PhysicalEvidence = """

        For an explicitly established and openly observable physical description relevant to action, prefer
        characterDetails labels "species", "body form", "locomotion", "reach" or "physical ability".
        Use these labels only for physical characteristics. Exclude private information, ethnic or racial
        classifications, personal identity, clinical details and conjecture from these fields.
        """;

    internal const string Agency = """

        A viewpoint can belong to a person, animal, machine or other agent. Match each proposed action to this
        character's current form, reach, senses, skills, understanding, equipment, resources and actual local access.
        Ordinary constraints apply unless the story establishes an exception. Do not infer a body from a name, deny
        explicit abilities because of a category, or silently give a character human hands, speech, money or devices.
        Changes to a body, skill or tool apply only after their source moment. Keep the choices and outcomes feasible.
        """;

    internal const string Instructions = Agency + """

        capabilityContext gives this actor's earlier physical observations and prior reviewed capabilities.
        Treat them as historical context. Verify what still applies against the current focal passage.
        A change in the story takes precedence. Give only practical directions, without reproducing
        identity labels or the background observations. Cite the local words supporting this application.
        In each character scene (never source-narrator), optionally include
        "capabilities":{"profile":{"abilities":["concise observable ability"],"limits":["current practical limit"],
        "canCarry":false,"canUseStorage":false,"canExchange":false},"basis":"inferred",
        "evidence":{"paragraphId":"...","quote":"exact local words"}}. Supply only supported fields. Omit unknown
        flags. Carry concerns taking an item away, storage concerns personal containers, exchange concerns deliberate
        handoffs. Something usable in place need not be portable. Include practical restrictions where warranted by
        this character's body, tools and circumstances, without private thoughts, hidden identity or future knowledge.
        For immediate, plausible uses of items at hand include up to four entries in optional
        "itemUses":[{"use":{"itemId":"local element identity","label":"verb and specific object",
        "passage":"short outcome in the local voice","consumedOnUse":true,"aliases":["equivalent command"]},
        "basis":"inferred","evidence":{"paragraphId":"...","quote":"exact local words"}}].
        Use the identity of a prop physically within reach on a named surface here or a possession held by the actor now.
        Supply a prop and surface in elements when the source places it there. Use true only when the whole item is
        consumed or exhausted. False leaves the object intact in place. Avoid multi-step actions, other state changes,
        actions duplicating existing choices and actions requiring imagined tools, authority or movement elsewhere.
        Include suitable everyday uses the viewpoint can perform immediately, including direct consumption where
        physically and narratively supported. Include whenAbsent for replaceable placement claims.
        For these optional fields use basis source for explicitly established facts or inferred for a grounded deduction.
        Copy literal short quotations through the focal instant from this scene's own source paragraph. Omit uncertain
        claims. No invented props, character type assumptions or secret information in a use or capability.
        """;

    internal const string Review = Agency + """

        Independently verify each capability and item use against the cited source through this actor's focal instant.
        Check every verb and alias, object identity, current holder, location, accessibility, the character's means,
        practical effect, consume flag and the passage describing that effect. A mention, a subsequent action, a
        hypothetical scenario or a different actor using it is insufficient. Reject an unsupported capability,
        impossible action, an unearned absence of restrictions, a hidden disclosure or additional untracked effects.
        """;

    internal static Dictionary<string,(string Name, StudioEvidence Evidence)> Reachable(AdaptedScene scene)
    {
        var items = new Dictionary<string,(string,StudioEvidence)>(StringComparer.Ordinal);
        foreach (var item in scene.Possessions ?? [])
            if (item is { Id: not null, Basis: "source" or "inferred" } && item.HolderId == scene.Viewpoint)
                items.TryAdd(item.Id,(item.Name,item.Evidence));
        foreach (var prop in scene.Details ?? [])
            if (prop is { Kind:"prop", Basis: "source" or "inferred", InitialSurface:not null, PlacedItemId: { } id,
                Evidence.Count: > 0 } && scene.Surfaces?.Contains(prop.InitialSurface, StringComparer.OrdinalIgnoreCase) == true)
                items.TryAdd(id,(prop.Name, prop.Evidence[0]));
        return items;
    }

    internal static string? Problem(AdaptedScene scene, CitedCapabilities? capabilities, IReadOnlyList<CitedItemUse>? uses,
        IReadOnlyDictionary<string,(string Name, StudioEvidence Evidence)> items, Func<string,string?> paragraph,
        StudioCitations? source = null)
    {
        if (scene.Viewpoint == FullBookCompiler.BaselineId) return "Only a character viewpoint can perform these actions.";
        bool Current(StudioEvidence? e) => e is { ParagraphId: not null, Quote.Length: > 0 and <= 240 } &&
            paragraph(e.ParagraphId) is { } text && CitedEmotionalReaction.AvailableBy(e, scene.Evidence ?? [], text);
        bool Cited(string basis, StudioEvidence e) => basis is "source" or "inferred" && Current(e) &&
            (source is null || source.Resolve(e) == e);
        if (capabilities != null && (capabilities.Profile is not { IsValid:true } ||
            !Cited(capabilities.Basis, capabilities.Evidence)))
            return "A capability needs a valid profile and an exact source citation available at this encounter.";
        if (uses is null) return null;
        if (uses.Count > 16) return "Too many item uses for one encounter.";
        var commands = (scene.Choices ?? []).Where(c => c?.Label != null).Select(c => Command(c.Label)).ToHashSet();
        foreach (var entry in uses)
        {
            if (entry?.Use is not { IsValid:true } use || !Cited(entry.Basis, entry.Evidence))
                return "An item use needs a valid action and a local source citation available at this encounter.";
            if (use.InferenceEvidence is { } citation && (entry.Basis != "source" || citation != entry.Evidence.Quote))
                return "An unresolved method must retain its exact source citation.";
            if (!items.TryGetValue(use.ItemId, out var item) || !Current(item.Evidence))
                return "An item use needs an identifiable prop placed within reach or an item held by this actor now.";
            if (use.Aliases.Prepend(use.Label).Select(Command).Distinct().Any(command => command.Length == 0 || !commands.Add(command)))
                return "Give each item use and alias a distinct command, separate from prepared actions.";
        }
        return null;
    }

    private static string Command(string text) => StoryEngine.MatchText(text);

    // Whitelist only operational fields from the cited dossier. Do not copy
    // quotes, general profiles, ancestry or private interpretations into a plan.
    internal sealed class Context(StudioDraft draft, ImportedBook source)
    {
        private readonly Dictionary<string, CastProfile> cast = draft.Cast.ToDictionary(c => c.Id);
        private readonly Dictionary<string,(int Order, string Text)> paragraphs = source.Chapters
            .SelectMany(c => c.Paragraphs).Select((p,i) => (p.Id, Order:i, p.Text))
            .ToDictionary(p => p.Id, p => (p.Order,p.Text));
        private readonly Dictionary<string,CitedCapabilities> previous = [];

        internal void Remember(AdaptedScene scene)
        {
            if (scene.Capabilities is { } profile) previous[scene.Viewpoint] = profile;
        }

        internal object For(int index, AdaptedScene scene)
        {
            var focus = scene.Evidence[0];
            bool Available(StudioEvidence e) => paragraphs.TryGetValue(focus.ParagraphId, out var end) &&
                paragraphs.TryGetValue(e.ParagraphId, out var point) &&
                (point.Order < end.Order && point.Text.Contains(e.Quote, StringComparison.Ordinal) ||
                    point.Order == end.Order && CitedEmotionalReaction.AvailableBy(e, [focus], point.Text));
            var observations = cast[scene.Viewpoint].CharacterDetails.Where(d =>
                    StudioSource.Key(d.Label) is "species" or "body form" or "physical form" or "locomotion" or "reach" or "physical ability" &&
                    CastEvidence.Valid(d) && Available(d.Evidence))
                .OrderBy(d => paragraphs[d.Evidence.ParagraphId].Order)
                .TakeLast(4).Select(d => new { d.Label, d.Value, d.Evidence.ParagraphId }).ToArray();
            var prior = previous.GetValueOrDefault(scene.Viewpoint);
            return new
            {
                scene = index, observations,
                previous = prior != null && Available(prior.Evidence) ? new
                {
                    prior.Evidence.ParagraphId, abilities = prior.Profile.Abilities.Take(2), limits = prior.Profile.Limits.Take(2),
                    prior.Profile.CanCarry, prior.Profile.CanUseStorage, prior.Profile.CanExchange
                } : null,
                existingCommands = scene.Choices.Take(8).Select(c => c.Label),
                placed = scene.Details.Where(d => d.PlacedItemId != null).Take(12).Select(d => new { d.PlacedItemId,d.Name,d.InitialSurface })
            };
        }
    }
}
