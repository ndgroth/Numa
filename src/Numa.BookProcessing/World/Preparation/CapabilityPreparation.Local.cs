using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

internal static partial class CapabilityPreparation
{
    // A conservative offline fallback. Only explicit present opportunities
    // qualify. A past use, a nearby noun or a species label proves no access.
    internal const string SensoryAct = @"sniffed|sniffs|smelled|smelt|tasted|licked|ate|drank|nosed|pawed|pecked|nibbled|scented|scanned|swallowed|devoured";
    private const string UseVerb = @"eat|drink|consume|swallow|devour|lick|sniff|read|touch|smell";
    private const string Limited = @"carry anything|use personal storage|exchange items";
    internal const string Opportunity = @"(?:can|could) (?:" + UseVerb + @")|(?:cannot|could not) (?:" + Limited + @")";
    internal const string Apposition = @"(?:,\s+(?:a|an|the)\s+[\p{L}’'-]+(?:\s+[\p{L}’'-]+){0,3},)?";
    private const string Phrase = @"[\p{L}’'-]+(?:\s+[\p{L}’'-]+){0,3}";

    [GeneratedRegex(@"^(?<actor>" + Phrase + @")" + Apposition + @"\s+(?<tense>can|could) (?<verb>" + UseVerb +
        @") the (?<item>" + Phrase + @") (?:on|from) the (?<surface>" + Phrase + @")\.$", RegexOptions.CultureInvariant)]
    private static partial Regex DirectUse();

    [GeneratedRegex(@"^(?<actor>" + Phrase + @")" + Apposition +
        @"\s+(?<limit>(?:cannot|could not) (?<action>" + Limited + @"))\.$", RegexOptions.CultureInvariant)]
    private static partial Regex ExplicitLimit();

    internal static AdaptedScene Local(AdaptedScene scene, CastProfile actor)
    {
        if (scene.Capabilities != null || scene.ItemUses is { Count:>0 } ||
            scene.Evidence.FirstOrDefault() is not { Quote.Length:>0 and <= 190 } source || scene.Passage != source.Quote)
            return scene;
        bool Named(Match m) => m.Success && actor.Aliases.Append(actor.Name)
            .Contains(m.Groups["actor"].Value,StringComparer.OrdinalIgnoreCase);
        var limit = ExplicitLimit().Match(source.Quote);
        if (Named(limit))
        {
            var action = limit.Groups["action"].Value;
            return scene with { Capabilities = new(new()
            {
                Limits = [limit.Groups["limit"].Value], CanCarry = action == "carry anything" ? false : null,
                CanUseStorage = action == "use personal storage" ? false : null, CanExchange = action == "exchange items" ? false : null
            }, "source", source) };
        }

        var opportunity = DirectUse().Match(source.Quote);
        if (!Named(opportunity)) return scene;
        var item = opportunity.Groups["item"].Value;
        var surface = opportunity.Groups["surface"].Value;
        if (item.Length > 60 || surface.Length > 60 || !item.Any(char.IsLetter) || !surface.Any(char.IsLetter) ||
            Continuation().IsMatch(item) || Continuation().IsMatch(surface)) return scene;
        var verb = opportunity.Groups["verb"].Value;
        var past = opportunity.Groups["tense"].Value == "could";
        var consumes = verb is "eat" or "drink" or "consume" or "swallow" or "devour";
        var actionVerb = !past ? (verb == "touch" ? "touches" : verb+"s") : verb switch
        {
            "eat" => "ate", "drink" => "drank", "consume" => "consumed", "read" => "read", _ => verb+"ed"
        };
        var id = PlacedItemIdentity.FromName(source.ParagraphId, item);
        var label = $"{char.ToUpperInvariant(verb[0])}{verb[1..]} the {item}";
        var use = new SceneItemUse(id, label, $"{opportunity.Groups["actor"].Value} {actionVerb} the {item}.", consumes);
        if (!use.IsValid || scene.Choices.Any(c => Command(c.Label) == Command(label)) ||
            scene.Details.Any(d => d.Name.Equals(item,StringComparison.OrdinalIgnoreCase))) return scene;
        var alternative = $"The {surface} no longer {(past ? "held" : "holds")} the {item}.";
        var detail = new SceneDetail("prop", item, source.Quote, "source", [source])
        {
            InitialSurface = surface, PlacedItemId = id,
            WhenAbsent = consumes ? new(source,alternative) : null
        };
        return scene with
        {
            PlaceId = scene.PlaceId ?? PlacedItemIdentity.FromName("site", source.ParagraphId),
            Details = [..scene.Details, detail], Surfaces = scene.Surfaces.Append(surface).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Capabilities = new(new() { Abilities = [verb] }, "source", source),
            ItemUses = [new(use, "source", source)]
        };
    }

    [GeneratedRegex(@"\b(?:if|when|unless|but|after|and|or|once|before|while|until|without|behind|beyond|never|not|no|only)\b",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Continuation();
}
