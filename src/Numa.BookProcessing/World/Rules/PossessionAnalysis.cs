using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

internal static partial class PossessionAnalysis
{
    // Infer custody only when a cited passage names the holder. A recurring object
    // with an ambiguous identity can be linked explicitly by an editor.
    internal static Dictionary<(string Role, int Order), List<CitedPossession>> Find(StudioDraft draft)
    {
        var cast = draft.Cast.ToDictionary(c => c.Id);
        var named = draft.Scenes.SelectMany(s => s.Possessions)
            .Select(p => (p.HolderId, Name:p.Name.ToLowerInvariant())).ToHashSet();
        var candidates = new List<(AdaptedScene Scene, string Paragraph, CitedPossession Prop)>();
        foreach (var scene in draft.Scenes.Where(s => s.Viewpoint != FullBookCompiler.BaselineId))
        {
            var present = scene.Present.Append(scene.Viewpoint).Distinct().Select(id => cast[id]).ToArray();
            foreach (var citation in scene.Evidence)
            {
                if (citation.Quote.IndexOfAny(['“','”','"','?']) >= 0) continue;
                foreach (Match match in HeldObject().Matches(citation.Quote))
                {
                    var lead = citation.Quote[..match.Index].TrimEnd();
                    var owners = present.Where(p => p.Aliases.Append(p.Name).Any(alias => alias.Length > 1 &&
                        lead.EndsWith(alias,StringComparison.OrdinalIgnoreCase) &&
                        (lead.Length == alias.Length || !char.IsLetterOrDigit(lead[lead.Length-alias.Length-1])))).ToArray();
                    if (owners.Length != 1) continue;
                    var name = match.Groups["item"].Value.ToLowerInvariant();
                    if (named.Contains((owners[0].Id,name))) continue;
                    var identity = Encoding.UTF8.GetBytes($"{citation.ParagraphId}/{owners[0].Id}/{name}");
                    var id = "source-" + Convert.ToHexStringLower(SHA256.HashData(identity).AsSpan(0,12));
                    candidates.Add((scene, citation.ParagraphId, new(id, name, owners[0].Id, citation)));
                }
            }
        }
        return candidates.GroupBy(c => (c.Prop.HolderId, c.Prop.Name))
            .Where(group => group.Select(c => c.Paragraph).Distinct().Count() == 1)
            .SelectMany(group => group).GroupBy(c => (c.Scene.Viewpoint, c.Scene.Order))
            .ToDictionary(g => g.Key, g => g.Select(c => c.Prop).Distinct().Take(32).ToList());
    }

    [GeneratedRegex(@"\b(?:held|carried|clutched|holds|carries|clutches)\s+(?:a|an|the|his|her|their)\s+(?<item>envelope|letter|map|chart|book|key|brush|apple|basket|coin|watch|glass|cup|purse|handkerchief|ticket|glove|notebook|tablet|scanner|radio)\b(?![-’'])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HeldObject();
}
