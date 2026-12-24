using System.Text.Json;
using Numa.Core;

namespace Numa.BookStudio;

public static partial class WorldPreparation
{
    private const int MaximumMethods = 2;
    private sealed record ProposedMethod(string ItemId, string Label, string Attempt, StudioEvidence Evidence);

    private const string MethodInstructions = """

        For a character scene you may propose up to two optional "methods" where the current passage
        supports a specific, unfamiliar way of interacting with one accessible object but leaves its effect
        uncertain. Omit methods if unsure. Use the language and point of view of the passage.
        "methods":[{"itemId":"local identity","label":"one short action naming the item",
        "attempt":"one sentence describing only the attempt","evidence":{"paragraphId":"...","quote":"..."}}]
        Quote exact words in the current focus naming the actor and the object. Use only a source-backed
        prop on a reachable surface or a possession held by this actor. Include the exact item name in the
        label and attempt. Never introduce a skill, permission, transfer, consumption, damage, disclosure,
        new resource or successful result. Leave established actions and rules alone. Do not also put the
        method in capabilities or itemUses. Respect methodContext restrictions and existing commands.
        Do not replace an existing capability profile. Omit inferenceEvidence everywhere.
        """;

    private const string MethodReview = """

        Add "methodVerdicts", a boolean array in proposed scene order then methods order. Approve only
        when the exact quotation gives this actor the means and opportunity to attempt the named method
        on this specific, accessible item now, without borrowing an ability from another actor or story.
        Reject ambiguous targets, figurative, reported, hypothetical, negated or future events, unavailable
        tools, forbidden acts, consumption, transfers, known outcomes, hidden facts and commands that skip
        a rule. The label must be one action in the passage's language. Its attempt must describe only that
        attempt, with no claimed result or other change. A false verdict discards this method alone.
        """;

    // Both passes need the current operational limits. Omit other characters'
    // profiles, the outcomes of existing items and unpublished rule text.
    private static object MethodContext(object input, Work[] work)
    {
        var limits = work.Where(w => w.Scene.Viewpoint != FullBookCompiler.BaselineId &&
            (w.Scene.Capabilities != null || w.Scene.ItemUses is { Count: > 0 } || w.Scene.World != null))
            .Select(w => new
            {
                scene = w.Index, current = w.Scene.Capabilities?.Profile,
                commands = w.Scene.ItemUses?.Select(c => c.Use.Label),
                reserved = CapabilityPreparation.Reachable(w.Scene).Where(pair =>
                    (w.Scene.World?.OutOfReach.Any(o => o.Rule == pair.Key) == true ||
                     w.Scene.World?.Laws?.Any(l => l.Rule.Operation?.Targets.Contains(pair.Key) == true) == true) &&
                    BookProjectImporter.ContainsPhrase(w.Scene.Passage, pair.Value.Name))
                    .Select(pair => pair.Value.Name).Distinct().Take(32)
            }).ToArray();
        if (limits.Length == 0) return input;
        var payload = JsonSerializer.SerializeToNode(input, StudioModelCalls.Options)!.AsObject();
        payload["methodContext"] = JsonSerializer.SerializeToNode(limits, StudioModelCalls.Options);
        return payload;
    }

    // Verdicts follow the provider's submission order, before the scenes are
    // matched back to their draft indices. A missing verdict grants no action.
    private static Report ApprovedMethods(Report report, Review review)
    {
        var count = report.Scenes.Sum(p => p.Methods?.Count ?? 0);
        if (count == 0) return report;
        var verdicts = review.MethodVerdicts;
        var index = 0;
        return new(report.Scenes.Select(p => p with
        {
            Methods = p.Methods?.Where(_ => verdicts?.Length == count && verdicts[index++]).ToList()
        }).ToList());
    }

    private static void ValidateMethods(Work work, Plan plan, IReadOnlyDictionary<string,string>? names,
        Func<string,string?> paragraph)
    {
        var scene = work.Scene;
        if (names == null || scene.Viewpoint == FullBookCompiler.BaselineId ||
            plan.Methods is not { Count: <= MaximumMethods } methods || methods.Any(m => m == null))
            throw new InvalidDataException("Give at most two methods in a character scene.");
        var existing = scene.ItemUses ?? [];
        var fixedUses = plan.ItemUses ?? [];
        Require(existing.Count + fixedUses.Count + methods.Count <= 16,
            "Leave space for all established item uses.");
        Require(scene.Capabilities == null || plan.Capabilities == null,
            "Retain the existing capability profile when adding methods.");
        var profile = (scene.Capabilities ?? plan.Capabilities)?.Profile;
        var commands = scene.Choices.SelectMany(c => (c.Phrasings ?? []).Select(p => p.Phrase)
                .Append(c.Label).Append(c.CallbackLabel))
            .Concat((plan.Phrasings ?? []).Select(p => p.Phrase))
            .Concat(existing.Concat(fixedUses).SelectMany(c => c.Use.Aliases.Prepend(c.Use.Label)))
            .Concat(profile?.Limits ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        var targets = CapabilityPreparation.Reachable(scene);
        foreach (var e in plan.Elements.Where(e => e.Identity != null && e.Basis == "source" &&
            (e.Kind == "prop" && e.Surface != null || e.Kind == "held" && e.Holder == scene.Viewpoint)))
            targets.TryAdd(e.Identity!, (e.Name, work.Source.Resolve(new(e.Paragraph, e.Quote))));

        var world = scene.World ?? plan.World;
        foreach (var method in methods)
        {
            if (string.IsNullOrWhiteSpace(method.ItemId) || !targets.TryGetValue(method.ItemId, out var item))
                throw new InvalidDataException("A method needs an accessible, source-backed item identity.");
            bool Same(string name) => StoryEngine.MatchText(name) == StoryEngine.MatchText(item.Name);
            Require(!scene.Details.Any(d => Same(d.Name) && (d.Basis != "source" || d.PlacedItemId != method.ItemId)) &&
                !scene.Possessions.Any(p => Same(p.Name) && (p.Basis != "source" || p.Id != method.ItemId)) &&
                !plan.Elements.Any(e => e.Kind is "prop" or "held" && Same(e.Name) &&
                    (e.Basis != "source" || e.Identity != method.ItemId)) &&
                world?.OutOfReach.Any(o => o.Rule == method.ItemId) != true &&
                world?.Laws?.Any(l => l.Rule.Operation?.Targets.Contains(method.ItemId) == true) != true,
                "A method cannot override a guarded, ambiguous or rule-bound target.");
            var evidence = work.Source.Resolve(method.Evidence);
            var quote = evidence.Quote;
            var start = scene.Passage.IndexOf(quote, StringComparison.Ordinal);
            Require(quote.Length is >= 6 and <= 240 && !quote.Any(char.IsControl) &&
                start >= 0 && start == scene.Passage.LastIndexOf(quote, StringComparison.Ordinal) &&
                !SpeechAttribution.QuotationRanges(scene.Passage).Any(q =>
                    q.Start.Value < start + quote.Length && q.End.Value > start) &&
                scene.Evidence.Any(e => e.ParagraphId == evidence.ParagraphId && e.Quote.Contains(quote, StringComparison.Ordinal)) &&
                paragraph(item.Evidence.ParagraphId) is { } text &&
                CitedEmotionalReaction.AvailableBy(item.Evidence, scene.Evidence, text) &&
                BookProjectImporter.ContainsPhrase(quote, names[scene.Viewpoint]) &&
                !scene.Present.Any(id => BookProjectImporter.ContainsPhrase(quote, names[id])) &&
                BookProjectImporter.ContainsPhrase(quote, item.Name),
                "Quote one exact, current passage naming this actor and the item.");
            Require(method.Label is { Length: > 0 and <= 120 } label && label == label.Trim() &&
                method.Attempt is { Length: > 0 and <= 240 } attempt && attempt == attempt.Trim() &&
                !label.Any(char.IsControl) && !attempt.Any(char.IsControl) &&
                label.IndexOfAny([';',':','?','"','“','”','«','»','{','}']) < 0 &&
                attempt.TrimEnd('.', '!', '。').IndexOfAny(['.', '!', '?', ';', ':', '。', '{', '}']) < 0 &&
                BookProjectImporter.ContainsPhrase(label, item.Name) && !Same(label) &&
                BookProjectImporter.ContainsPhrase(attempt, item.Name) && StoryEngine.MatchText(label) != StoryEngine.MatchText(attempt) &&
                plan.Capabilities?.Profile.Abilities.Contains(label, StringComparer.OrdinalIgnoreCase) != true &&
                !ReaderIntentions.IsControl(ReaderIntentions.Normalize(label)) &&
                IncidentalActions.ParsePickup(label) == null &&
                !commands.Any(command => ReaderIntentions.EquivalentCommands(label, command)),
                "Supply one distinct item command and a short attempt naming the same item.");
            try { ReaderIntentions.ValidateUtterance(method.Label); }
            catch (InvalidOperationException ex) { throw new InvalidDataException(ex.Message, ex); }
            commands.Add(method.Label);
        }
        Require(WithMethods(profile, methods).IsValid, "The added methods must fit the actor's current abilities and limits.");
    }

    private static ViewpointCapabilities WithMethods(ViewpointCapabilities? profile, List<ProposedMethod> methods)
    {
        profile ??= new();
        return profile with { Abilities = profile.Abilities.Concat(methods.Select(m => m.Label))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray() };
    }

    // Only the accepted subset reaches this point. Use the same identity
    // remapping as fixed uses when the provider supplied a provisional prop.
    private static Plan BindMethods(Work work, Plan plan)
    {
        var methods = plan.Methods!;
        var additions = methods.Select(m =>
        {
            var evidence = work.Source.Resolve(m.Evidence);
            var use = new SceneItemUse(m.ItemId, m.Label, m.Attempt, false) { InferenceEvidence = evidence.Quote };
            return new CitedItemUse(use, "source", evidence);
        }).ToArray();
        var prior = work.Scene.Capabilities ?? plan.Capabilities;
        var profile = WithMethods(prior?.Profile, methods);
        return plan with
        {
            ItemUses = [..plan.ItemUses ?? [], ..additions],
            Capabilities = prior == null ? new(profile, "source", additions[0].Evidence) : prior with { Profile = profile }
        };
    }
}
