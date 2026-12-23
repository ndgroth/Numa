using System.Security.Cryptography;
using System.Text;

namespace Numa.BookStudio;

internal static class PossessionAnalysis
{
    // Infer custody only when a cited passage names the holder. A recurring object
    // with an ambiguous identity can be linked explicitly by an editor.
    internal static Dictionary<(string Role, int Order), List<CitedPossession>> Find(StudioDraft draft)
    {
        var cast = draft.Cast.ToDictionary(c => c.Id);
        var named = draft.Scenes.SelectMany(s => s.Possessions)
            .Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidates = new List<(AdaptedScene Scene, string Paragraph, CitedPossession Prop)>();
        foreach (var scene in draft.Scenes.Where(s => s.Viewpoint != FullBookCompiler.BaselineId))
        {
            var present = scene.Present.Append(scene.Viewpoint).Distinct().Select(id => cast[id]).ToArray();
            foreach (var citation in scene.Evidence)
            {
                foreach (var (subject, name) in SourcePhrases.Held(citation.Quote))
                {
                    var owners = present.Where(p => p.Aliases.Append(p.Name).Any(alias => alias.Length > 1 &&
                        subject.Equals(alias, StringComparison.OrdinalIgnoreCase))).ToArray();
                    if (owners.Length != 1 || named.Contains(name) ||
                        scene.Surfaces.Contains(name, StringComparer.OrdinalIgnoreCase) ||
                        scene.Location.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                        scene.Details.Any(d => d.PlacedItemId != null && d.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    var identity = Encoding.UTF8.GetBytes($"{citation.ParagraphId}/{owners[0].Id}/{name}");
                    var id = "source-" + Convert.ToHexStringLower(SHA256.HashData(identity).AsSpan(0,12));
                    candidates.Add((scene, citation.ParagraphId, new(id, name, owners[0].Id, citation)));
                }
            }
        }
        return candidates.GroupBy(c => c.Prop.Name)
            .Where(group => group.Select(c => (c.Paragraph, c.Prop.HolderId)).Distinct().Count() == 1)
            .SelectMany(group => group).GroupBy(c => (c.Scene.Viewpoint, c.Scene.Order))
            .ToDictionary(g => g.Key, g => g.Select(c => c.Prop).Distinct().Take(32).ToList());
    }
}
