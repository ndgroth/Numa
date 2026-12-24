using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

internal static partial class CapabilityPreparation
{
    // A conservative offline fallback. Only explicit present opportunities
    // qualify. A past use, a nearby noun or a species label proves no access.
    internal const string SensoryAct = @"sniffed|sniffs|(?:smelled|smelt|tasted)(?! (?:of|like)\b)|licked|ate|drank|nosed|pawed|pecked|nibbled|scented|scanned|swallowed|devoured";
    // The cast pass also matches the captured verb on its own. In prose, require
    // the whole placement before treating an unfamiliar predicate as an action.
    private const string Method = @"\w{2,24}(?:-\w{1,16})?";
    private const string Placement = @" the [\w’' -]{1,60} (?:on|from) the [\w’' -]{1,60}(?:\.|, making the )";
    private const string Limited = @"carry anything|use personal storage|exchange items";
    internal const string Opportunity = @"(?:can|could) " + Method + @"(?=$|" + Placement + @")|(?:cannot|could not) (?:" + Limited + @")";
    internal const string Apposition = @"(?:,\s+(?:a|an|the)\s+[\p{L}’'-]+(?:\s+[\p{L}’'-]+){0,3},)?";
    private const string Phrase = @"[\p{L}’'-]+(?:\s+[\p{L}’'-]+){0,3}";
    private const string Term = @"[\p{L}\p{N}]+(?:[’'-][\p{L}\p{N}]+)*";
    private const string ObjectName = Term + @"(?: " + Term + @"){0,5}";

    [GeneratedRegex(@"^(?<actor>" + Phrase + @")" + Apposition + @"\s+(?<tense>can|could) (?<verb>" + Method +
        @") the (?<item>" + ObjectName + @") (?:on|from) the (?<surface>" + ObjectName + @")" +
        DeclaredChanges + @"\.$", RegexOptions.CultureInvariant, 100)]
    private static partial Regex DirectUse();

    [GeneratedRegex(@"^(?<actor>" + Phrase + @")" + Apposition +
        @"\s+(?<limit>(?:cannot|could not) (?<action>" + Limited + @"))\.$", RegexOptions.CultureInvariant)]
    private static partial Regex ExplicitLimit();

    internal static AdaptedScene Local(AdaptedScene scene, CastProfile actor)
    {
        if (scene.Viewpoint != actor.Id || scene.Viewpoint == FullBookCompiler.BaselineId ||
            scene.Capabilities != null || scene.ItemUses is { Count:>0 } ||
            scene.Evidence.FirstOrDefault() is not { Quote.Length:>0 and <= 190 } source || scene.Passage != source.Quote)
            return scene;
        bool Named(Match m) => m.Success && actor.Aliases.Append(actor.Name)
            .Contains(m.Groups["actor"].Value,StringComparer.OrdinalIgnoreCase);
        var limit = ExplicitLimit().Match(source.Quote);
        var opportunity = DirectUse().Match(source.Quote);
        if (!Named(limit) && !Named(opportunity) || scene.Speech.Count != 0 ||
            !DirectStatement(scene.SourceContext, source.Quote)) return scene;
        if (limit.Success)
        {
            var action = limit.Groups["action"].Value;
            return scene with { Capabilities = new(new()
            {
                Limits = [limit.Groups["limit"].Value], CanCarry = action == "carry anything" ? false : null,
                CanUseStorage = action == "use personal storage" ? false : null, CanExchange = action == "exchange items" ? false : null
            }, "source", source) };
        }

        var verb = opportunity.Groups["verb"].Value;
        var item = opportunity.Groups["item"].Value;
        var surface = opportunity.Groups["surface"].Value;
        if (item.Length > 60 || surface.Length > 60 || !item.Any(char.IsLetter) || !surface.Any(char.IsLetter) ||
            Continuation().IsMatch(item) || Continuation().IsMatch(surface) ||
            Restricted().IsMatch(item) || Restricted().IsMatch(surface) || !CanOffer(scene, verb, item)) return scene;

        // A prior description can name the same prop. Reuse its identity only when the
        // citation, surface and custody agree. A fixed or guarded object stays fixed.
        bool SameName(string name) => (name.StartsWith("the ", StringComparison.OrdinalIgnoreCase) ? name[4..] : name)
            .Equals(item, StringComparison.OrdinalIgnoreCase);
        var matches = scene.Details.Where(d => SameName(d.Name)).Take(2).ToArray();
        if (matches.Length > 1 || scene.Possessions.Any(p => SameName(p.Name))) return scene;
        var existing = matches.FirstOrDefault();
        if (existing != null && (existing is not { Kind: "prop", Basis: "source", Evidence.Count: > 0 } ||
            existing.InitialSurface is { } location && !location.Equals(surface, StringComparison.OrdinalIgnoreCase) ||
            !CitesItem(existing.Evidence[0], source, opportunity.Groups["item"]))) return scene;
        var knownSurface = scene.Surfaces.Find(s => s.Equals(surface, StringComparison.OrdinalIgnoreCase));
        if (knownSurface == null && scene.Surfaces.Count >= 32) return scene;
        var id = existing?.PlacedItemId ?? PlacedItemIdentity.FromName(scene.PlaceId ?? source.ParagraphId, item);
        if (scene.World?.OutOfReach.Any(o => o.Rule == id) == true || scene.Possessions.Any(p => p.Id == id) ||
            scene.Details.Any(d => d != existing && d.PlacedItemId == id)) return scene;
        var past = opportunity.Groups["tense"].Value == "could";
        var familiar = Consumes(verb) || verb is "lick" or "sniff" or "read" or "touch" or "smell";
        var label = UseLabel(verb, item);
        var world = scene.World;
        CitedItemUse[]? uses = null;
        if (opportunity.Groups["condition"].Success)
        {
            // A second item command would bypass the law's condition and reach checks.
            if (DeclaredLaws(scene, source, opportunity, id, past) is not { } laws) return scene;
            world = (world ?? new CitedSceneWorld()) with { Laws = laws };
        }
        else
        {
            // Without a stated effect, unfamiliar methods only record an attempt.
            var actionVerb = !familiar ? (past ? "tried to " : "tries to ") + verb :
                !past ? (verb == "touch" ? "touches" : verb+"s") : verb switch
            {
                "eat" => "ate", "drink" => "drank", "consume" => "consumed", "read" => "read", _ => verb+"ed"
            };
            var use = new SceneItemUse(id, label, $"{opportunity.Groups["actor"].Value} {actionVerb} the {item}.", Consumes(verb))
            {
                Aliases = familiar ? [] : [$"Try to {verb} the {item}"],
                InferenceEvidence = familiar ? null : source.Quote
            };
            if (!use.IsValid || use.Aliases.Any(name => scene.Choices.Any(c => Command(c.Label) == Command(name)))) return scene;
            uses = [new(use, "source", source)];
        }
        var alternative = $"The {surface} no longer {(past ? "held" : "holds")} the {item}.";
        var prop = existing ?? new SceneDetail("prop", item, source.Quote, "source", [source]);
        var detail = prop with
        {
            Name = item, InitialSurface = knownSurface ?? surface, PlacedItemId = id,
            Evidence = prop.Evidence.Contains(source) ? prop.Evidence : [.. prop.Evidence, source],
            WhenAbsent = prop.WhenAbsent ?? new(source, alternative)
        };
        var details = scene.Details.ToList();
        if (existing == null) details.Add(detail);
        else details[details.IndexOf(existing)] = detail;
        return scene with
        {
            PlaceId = scene.PlaceId ?? PlacedItemIdentity.FromName("site", source.ParagraphId),
            Details = details, Surfaces = knownSurface == null ? [.. scene.Surfaces, surface] : scene.Surfaces,
            Capabilities = new(new() { Abilities = [familiar ? verb : label] }, "source", source),
            World = world, ItemUses = uses
        };
    }

    private static bool Consumes(string method) => method is "eat" or "drink" or "consume" or "swallow" or "devour";

    private static string UseLabel(string verb, string item) => $"{char.ToUpperInvariant(verb[0])}{verb[1..]} the {item}";

    private static bool CanOffer(AdaptedScene scene, string verb, string item)
    {
        if (!verb.All(c => char.IsLetter(c) || c == '-') || UnsupportedMethod().IsMatch(verb)) return false;
        var label = UseLabel(verb, item);
        return IncidentalActions.ParsePickup(label) == null && !scene.Choices.Any(c => Command(c.Label) == Command(label));
    }

    internal static bool DirectStatement(string? paragraph, string sentence)
    {
        if (paragraph == null || paragraph == sentence) return true;
        if (paragraph.Length > 4096) return false;
        var start = paragraph.IndexOf(sentence, StringComparison.Ordinal);
        if (start < 0 || start != paragraph.LastIndexOf(sentence, StringComparison.Ordinal)) return false;
        var prefix = paragraph.AsSpan(0, start).TrimEnd();
        return (prefix.IsEmpty || prefix[^1] is '.' or '!' or '?') &&
            !SpeechAttribution.QuotationRanges(paragraph).Any(q => q.Start.Value < start + sentence.Length && q.End.Value > start);
    }

    // Descriptions, perceptions and changes of rights, custody or permanent
    // state need separate evidence and rules. They cannot be generic item uses.
    [GeneratedRegex(@"^(?:not|never|no|only|be|have|see|hear|watch|notice|remember|imagine|picture|wish|want|think|believe|know|describe|mention|" +
        @"unlock|lock|open|close|break|destroy|delete|erase|burn|cut|kill|sell|buy|give|hand|borrow|lend|move|remove|drop|carry|hide|throw|steal|transfer|take)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnsupportedMethod();

    [GeneratedRegex(@"\b(?:guarded|locked|hidden|inaccessible|unreachable|forbidden|private|secret|sealed|imagined|hypothetical|missing|absent)\b|['’]s\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Restricted();

    private static bool CitesItem(StudioEvidence evidence, StudioEvidence source, Group item)
    {
        if (evidence.ParagraphId != source.ParagraphId) return false;
        var start = source.Quote.IndexOf(evidence.Quote, StringComparison.Ordinal);
        return start >= 0 && start <= item.Index && start + evidence.Quote.Length >= item.Index + item.Length;
    }

    [GeneratedRegex(@"\b(?:if|when|unless|but|after|and|or|once|before|while|until|without|behind|beyond|never|not|no|only|provided|assuming|tomorrow|later|instead|with|on|from|under|in|through|that|which|where|would|might)\b",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Continuation();
}
