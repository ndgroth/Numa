using System.Text.RegularExpressions;

namespace Numa.Core;

public sealed partial class Scene
{
    internal IReadOnlyList<SceneItemUse> DiscoveredUses { get; set; } = [];
}

// Derive candidate methods once from the actor's passage. Recheck the actual
// target and the applicable rules in the current branch before offering one.
internal static partial class ActionDiscovery
{
    internal sealed record Target(string? ItemId, string Name, bool Held, string? Surface);

    private static bool Playable(Scene scene) => !scene.Ending && scene.ReplyReturn == null &&
        scene.Interventions.Count == 0 && scene.ViewpointId != "source-narrator" && scene.Id != "choose-viewpoint";

    internal static void Index(BookEdition book, Scene scene)
    {
        scene.DiscoveredUses = [];
        if (!Playable(scene) || scene.Passage.Length is < 12 or > 4096) return;
        var sparse = scene.Possessions.Count + scene.InitialPlacements.Count == 0;
        if (sparse && (scene.World != null || scene.Fixtures.Count != 0 ||
            scene.People.Count != 0 || !scene.Passage.Contains(" on", StringComparison.Ordinal))) return;
        var actor = book.CastById?.GetValueOrDefault(scene.ViewpointId);
        bool Attribution(string name) =>
            (name == "I" && FirstPerson(book) || name.Equals(scene.ViewpointName, StringComparison.OrdinalIgnoreCase) ||
             actor != null && actor.Aliases.Append(actor.Name).Contains(name, StringComparer.OrdinalIgnoreCase)) &&
            !scene.People.Any(p => name.Equals(p.Name, StringComparison.OrdinalIgnoreCase) || p.Aliases.Contains(name, StringComparer.OrdinalIgnoreCase));

        var candidates = new List<SceneItemUse>(2);
        var sentences = Evidence(scene.Passage).ToArray();
        foreach (var line in sentences)
        {
            if (SourceHandling.Read(line) is { } handled && Attribution(handled.Actor))
            {
                var ids = scene.InitialPlacements.Where(p => Same(p.Name, handled.Item) && Same(p.Surface, handled.Surface))
                    .Select(p => p.Id).Concat(scene.Possessions.Where(p => p.HolderId == scene.ViewpointId &&
                        Same(p.Name, handled.Item)).Select(p => p.Id)).Take(2).ToArray();
                var noun = handled.Item;
                if (sparse && (scene.Passage != line || book.ItemTypes.ContainsKey(noun) ||
                    IncidentalActions.IsProtected(book, new(noun, null)))) continue;
                if (!sparse && ids.Length != 1) continue;
                var id = sparse ? scene.Id + ".observed" : ids[0];
                var past = StoryEnvironment.Past(book, scene) || handled.Verb is "rested" or "placed" or "balanced" or "steadied" or "stood";
                var firstPerson = handled.Actor == "I";
                string label, passage;
                if (handled.OwnSupport)
                {
                    label = $"Test the {noun}’s balance";
                    passage = past ? $"{handled.Actor} tested how the {noun} sat on its {handled.Surface}." :
                        $"{handled.Actor} {(firstPerson ? "test" : "tests")} how the {noun} sits on its {handled.Surface}.";
                }
                else
                {
                    label = $"Check how the {noun} sits on the {handled.Surface}";
                    passage = $"{handled.Actor} {(past ? "checked" : firstPerson ? "check" : "checks")} the position of the {noun} on the {handled.Surface}.";
                }
                // Only an adjacent, direct statement about this exact object
                // can answer the check locally. Never look into a later scene.
                var observation = ObservedState(scene.Passage, sentences, line, noun);
                Add(new(id, label, observation == null ? passage : passage + " " + observation, false)
                {
                    Aliases = handled.OwnSupport ? [$"Test the balance of the {noun}"] : [],
                    InferenceEvidence = line, Discovered = true, ObservedName = sparse ? noun : null, Observation = observation
                });
            }
            else if (Held().Match(line) is { Success: true } grip && Attribution(grip.Groups["actor"].Value) &&
                !Rejected().IsMatch(line))
            {
                var noun = grip.Groups["item"].Value;
                if (scene.Possessions.Where(p => Same(p.Name, noun) && p.HolderId == scene.ViewpointId)
                    .Take(2).ToArray() is not [var held]) continue;
                var actorName = grip.Groups["actor"].Value;
                Add(new(held.Id, $"Gauge the weight of the {noun}",
                    $"{actorName} {(grip.Groups["verb"].Value.EndsWith('s') ? "weighs" : "weighed")} the {noun} by feel.", false)
                {
                    InferenceEvidence = line, Discovered = true, Aliases = [$"Gauge the {noun}’s weight"]
                });
            }
            else if (PartObservation().Match(line) is { Success: true } match)
            {
                var noun = match.Groups["item"].Value;
                var part = match.Groups["part"].Value;
                var subject = match.Groups["actor"].Value;
                if (Rejected().IsMatch(line) || !Attribution(subject) &&
                    !(subject is "He" or "She" or "They" && scene.ViewpointName != null &&
                        PhysicalItems.NamesItem(scene.ViewpointName, noun))) continue;
                if (scene.Possessions.Where(p => Same(p.Name,noun) && p.HolderId == scene.ViewpointId)
                    .Take(2).ToArray() is not [var possession]) continue;
                Add(new(possession.Id, $"Check the {noun}’s {part}",
                    $"{subject} checked the {part} of the {noun}.", false)
                {
                    InferenceEvidence = line, Discovered = true, Aliases = [$"Check the {part} of the {noun}"]
                });
            }
            if (candidates.Count >= 2) break;
        }
        scene.DiscoveredUses = candidates;

        void Add(SceneItemUse method)
        {
            if (!method.IsValid || candidates.Any(c => c.ItemId == method.ItemId) ||
                Reserved(scene, method.ItemId) ||
                method.Aliases.Prepend(method.Label).Any(name =>
                    scene.Actions.Concat(book.Rules.Where(r => r.AppliesTo(scene)).Select(r => r.Action))
                        .Any(a => a.Aliases.Append(a.Id).Append(a.Label).Any(s => ReaderIntentions.EquivalentCommands(s, name))) ||
                    PhysicalItems.NamesUse(book, scene, name) || WorldLaws.NamesOperation(scene, name))) return;
            candidates.Add(method);
        }
    }

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^The (?<item>[\p{L}\p{N}’'-]+(?: [\p{L}\p{N}’'-]+){0,4}) (?:is|was|remains|remained) [\p{Ll}-]{2,40}[.!]$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex DirectState();

    private static string? ObservedState(string passage, string[] sentences, string line, string item)
    {
        var index = Array.IndexOf(sentences, line);
        if (index < 0 || index + 1 >= sentences.Length) return null;
        var next = sentences[index + 1];
        var state = DirectState().Match(next);
        return state.Success && Same(state.Groups["item"].Value, item) && !Rejected().IsMatch(next) &&
            passage.Contains(line + " " + next, StringComparison.Ordinal) ? next : null;
    }

    private static bool FirstPerson(BookEdition book) =>
        book.NarrativeStyle?.Perspective.Replace('-', ' ').Contains("first person", StringComparison.OrdinalIgnoreCase) == true;

    // Use whole, unquoted sentences. A cue buried inside a report, a denial,
    // a question or a second actor's hypothetical is not direct experience.
    private static IEnumerable<string> Evidence(string passage)
    {
        var ranges = SpeechAttribution.QuotationRanges(passage).ToArray();
        int start = 0;
        while (start < passage.Length)
        {
            var end = passage.IndexOfAny(['.', '!', '?', '\n'], start);
            if (end < 0) yield break;
            var offset = start;
            start = end + 1;
            if (passage[end] is not ('.' or '!') || end - offset is < 10 or > 239 ||
                ranges.Any(q => q.Start.Value <= end && q.End.Value > offset)) continue;
            var line = passage[offset..start].Trim();
            if (line.IndexOfAny(['"', '“', '”', '«', '»']) >= 0 ||
                passage.IndexOf(line, StringComparison.Ordinal) != passage.LastIndexOf(line, StringComparison.Ordinal)) continue;
            yield return line;
        }
    }

    [GeneratedRegex(@"^(?<actor>\p{Lu}[\p{L}’'-]+(?: \p{Lu}[\p{L}’'-]+)?) (?:pulled|pushed|turned|moved|lifted|held|guided) the (?<item>[\p{L}-]+(?: [\p{L}-]+){0,3}?) (?:[^.!?;,]{1,48} )?and felt (?:its|the) (?<part>[\p{L}-]+(?: [\p{L}-]+){0,2}?) (?:catch|slip|move|shift|stick|shake|vibrate|turn|bend|wobble)\b[^.!?;,]{0,80}[.!]$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex PartObservation();

    [GeneratedRegex(@"^(?<actor>\p{Lu}[\p{L}’'-]+(?: \p{Lu}[\p{L}’'-]+)?) (?<verb>held|holds|carried|carries|clutched|clutches) (?:a|an|the|her|his|their) (?<item>[\p{L}\p{N}’'-]+(?: [\p{L}\p{N}’'-]+){0,4})[.!]$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Held();

    [GeneratedRegex(@"\b(?:not|never|unless|if|without|imagined|thought|would|might|could|seemed)\b|n['’]t\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Rejected();

    private static bool Reserved(Scene scene, string id) =>
        scene.ItemUses?.Any(u => u.ItemId == id) == true ||
        scene.World?.Laws?.Any(l => l.Operation?.Targets.Contains(id) == true || l.RequiresTool == id) == true ||
        scene.World?.OutOfReach.Contains(id) == true;

    // A personal technique can be inferred from actor-local prose even in a
    // book with no object registry. Never substitute it for an inaccessible prop.
    internal static IEnumerable<Target> ReviewTargets(BookEdition book, Scene scene, Reading state)
    {
        if (!Playable(scene) || !ReaderIntentions.Available(scene, state) ||
            ReaderIntentions.Freedom(state) != NarrativeFreedom.Free) yield break;
        if (scene.InitialPlacements.Count + scene.Possessions.Count == 0)
        {
            var actor = FirstPerson(book) ? "I" : scene.ViewpointName;
            if (scene.DiscoveredUses.Count == 0 && actor is { Length: > 0 } && scene.Capabilities?.Limits.Count is not > 0 &&
                scene.People.Count == 0 && scene.World?.Laws is not { Count: > 0 } &&
                scene.Communication == null && PassageSafety.Allows(book, scene, state, actor) &&
                PhysicalItems.NamesItem(SceneContinuity.Passage(scene, state), actor))
                yield return new(null, actor, false, null);
            yield break;
        }
        foreach (var item in Targets(book, scene, state))
            if (!scene.DiscoveredUses.Any(use => use.ItemId == item.SourceId))
                yield return new(item.SourceId, item.Name, item.HolderId == scene.ViewpointId, item.Placement?.Surface);
    }

    private static bool CanHandle(Scene scene, Reading state) =>
        Playable(scene) && ReaderIntentions.Available(scene, state) &&
        ReaderIntentions.Freedom(state) != NarrativeFreedom.Faithful &&
        scene.Capabilities is not ({ Limits.Count: > 0 } or { CanCarry: false }) &&
        scene.World?.Body?.Grips != 0 && WorldRules.CanSense(scene, scene.ViewpointId, "touch");

    internal static IEnumerable<PersonalItem> Targets(BookEdition book, Scene scene, Reading state)
    {
        if (!CanHandle(scene, state) || scene.Possessions.Count + scene.InitialPlacements.Count == 0) yield break;
        var text = SceneContinuity.Passage(scene, state);
        var items = PhysicalItems.AccessibleItems(scene, state).Where(i => i.Container == null).ToList();
        foreach (var item in items)
        {
            if (item.SourceId is not { } id || Reserved(scene, id) ||
                !(scene.Possessions.Any(p => p.Id == id && p.HolderId == scene.ViewpointId && item.HolderId == scene.ViewpointId) ||
                  scene.InitialPlacements.Any(p => p.Id == id && item.Placement?.Surface == p.Surface) && Embodiment.CanHold(scene, state)) ||
                WorldRules.ItemCondition(state, id) != null || WorldRules.UnderExposure(scene, state, id) ||
                items.Count(other => other.SourceId == id || Same(other.Name, item.Name)) != 1 ||
                scene.People.Any(p => p.GuardedItems.Contains(item.Name, StringComparer.OrdinalIgnoreCase)) ||
                !PhysicalItems.NamesItem(text, item.Name) || !PassageSafety.Allows(book, scene, state, item.Name)) continue;
            yield return item;
        }
    }

    internal static IEnumerable<StoryAction> Methods(BookEdition book, Scene scene, Reading state)
    {
        if (scene.DiscoveredUses.Count == 0 || !CanHandle(scene, state)) yield break;
        var targets = Targets(book, scene, state).ToDictionary(i => i.SourceId!, StringComparer.Ordinal);
        foreach (var (index, use) in scene.DiscoveredUses.Index())
        {
            var visible = SceneContinuity.Passage(scene, state);
            targets.TryGetValue(use.ItemId, out var item);
            if (use.ObservedName is { } name ? state.PersonalItems.Any(i => Same(i.Name, name)) || visible != scene.Passage :
                item == null) continue;
            if (use.InferenceEvidence is not { } citation ||
                visible != scene.Passage && (use.Observation != null || !Evidence(visible).Contains(citation, StringComparer.Ordinal)) ||
                !PassageSafety.Allows(book, scene, state, citation)) continue;
            yield return new StoryAction
            {
                Id = $"{scene.Id}.discover.{index + 1}", Label = use.Label, Aliases = [..use.Aliases],
                Passage = use.Passage, SourceUse = use, ItemUpdate = item == null ? null : PhysicalItems.Materialize(state, item),
                Minutes = 1, Quiet = true
            };
        }
    }

    internal static void Append(BookEdition book, Scene scene, Reading state, List<StoryAction> available)
    {
        if (scene.DiscoveredUses.Count == 0) return;
        foreach (var use in Methods(book, scene, state))
        {
            if (state.CharacterMemories.Any(m => m.SceneId == scene.Id && m.CharacterId == scene.ViewpointId &&
                m.TriggerActionId == use.Id) || ReadingConcepts.CurrentUse(book, scene, state, use) is not { } current)
                continue;
            ConsequenceActions.TryOffer(book, scene, state, available, current);
        }
    }
}
