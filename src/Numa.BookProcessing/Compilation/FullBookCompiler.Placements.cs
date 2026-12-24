using Numa.Core;

namespace Numa.BookStudio;

public static partial class FullBookCompiler
{
    // A named actor put something down. The support and item are local evidence,
    // not proof that the actor still holds it or can take it away.
    private static void BindSourcePlacements(StudioDraft draft, List<Section> sections,
        HashSet<(string Viewpoint, int Order)> reviewed, StudioDraft? reference, CancellationToken token)
    {
        var placements = new Dictionary<StudioEvidence, SourceHandling>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ambiguous = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in sections)
        {
            token.ThrowIfCancellationRequested();
            foreach (var line in section.Lines)
            {
                if (SourcePhrases.Placement(line.Sentence, line.Paragraph.Text) is not { } relation) continue;
                if (!seen.Add(relation.Item)) ambiguous.Add(relation.Item);
                else placements.Add(Cite(line), relation);
            }
        }
        if (placements.Count == 0) return;

        var people = draft.Cast.SelectMany(p => p.Aliases.Append(p.Name).Select(name => (name, p.Id)))
            .ToLookup(p => p.name, p => p.Id, StringComparer.OrdinalIgnoreCase);
        // An inferred type is scoped by name in a package. Never let it change
        // an existing possession, a fixture or a reviewed item's permissions.
        foreach (var definition in reference?.PhysicalItems ?? []) ambiguous.Add(definition.Name);
        foreach (var scene in draft.Scenes)
        {
            foreach (var held in scene.Possessions) ambiguous.Add(held.Name);
            foreach (var evidence in scene.Evidence)
                foreach (var held in SourcePhrases.Held(evidence.Quote)) ambiguous.Add(held.Item);
            foreach (var detail in scene.Details.Where(d => d.Kind is "prop" or "fixture"))
                ambiguous.Add(detail.Name);
        }

        for (var index = 0; index < draft.Scenes.Count; index++)
        {
            var scene = draft.Scenes[index];
            if (scene.Viewpoint == BaselineId || reviewed.Contains((scene.Viewpoint, scene.Order)) ||
                scene.Evidence is not [var evidence] || scene.Passage != evidence.Quote ||
                !placements.TryGetValue(evidence, out var item) || ambiguous.Contains(item.Item) ||
                people[item.Actor].Distinct().Take(2).ToArray() is not [var owner] || owner != scene.Viewpoint ||
                people.Contains(item.Item) || scene.Surfaces.Count >= 32 || scene.Details.Any(d =>
                    d.Name.Equals(item.Item, StringComparison.OrdinalIgnoreCase) ||
                    d.Name.Equals("the " + item.Item, StringComparison.OrdinalIgnoreCase))) continue;

            var detail = new SceneDetail("prop", item.Item, evidence.Quote, "source", [evidence])
            {
                PlacedItemId = PlacedItemIdentity.FromName(evidence.ParagraphId, item.Item),
                InitialSurface = item.Surface,
                WhenAbsent = new(evidence, $"The {item.Item} is no longer there.")
            };
            draft.Scenes[index] = scene with
            {
                PlaceId = scene.PlaceId ?? PlacedItemIdentity.FromName("site", evidence.ParagraphId),
                Surfaces = scene.Surfaces.Append(item.Surface).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                Details = [.. scene.Details, detail]
            };
            draft.PhysicalItems.Add(new(item.Item) { Portable = false });
        }
    }
}
