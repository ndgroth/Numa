using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Numa.BookStudio;

internal static class PlacedItemIdentity
{
    internal static string FromName(string site, string name) =>
        "loose-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(site + "/" + StudioSource.Key(name))).AsSpan(0,12));

    // Older prepared drafts identified a placed object by its label. Recover a
    // shorter label only when the cited passage explicitly describes continuity.
    // For other languages or different names, new drafts carry the reviewed ID.
    internal static StudioDraft Resolve(StudioDraft draft, IReadOnlyDictionary<string,string?> places)
    {
        var known = new Dictionary<(string Site, string Surface), Dictionary<string,HashSet<string>>>();
        var scenes = draft.Scenes.ToArray();
        foreach (var (scene,index) in draft.Scenes.Select((s,i)=>(s,i)).OrderBy(v=>v.s.Chapter).ThenBy(v=>v.s.Order))
        {
            var site = scene.PlaceId ?? places[scene.Location];
            if (site == null || !scene.Details.Any(d => d.InitialSurface != null)) continue;
            var details = scene.Details.ToList();
            for (var n = 0; n < details.Count; n++)
            {
                var detail = details[n];
                if (detail.InitialSurface == null) continue;
                var surface = (site, StudioSource.Key(detail.InitialSurface));
                if (!known.TryGetValue(surface, out var references)) known[surface] = references = new();
                var name = StudioSource.Key(detail.Name);
                var id = detail.PlacedItemId;
                references.TryGetValue(name, out var exact);
                if (id == null)
                {
                    if (exact is {Count:1}) id = exact.Single();
                    else if (exact == null && detail.Evidence.Any(e => ExplicitlyContinues(StudioSource.Key(e.Quote), name)))
                    {
                        var candidates = references.Where(r => r.Key.EndsWith(" " + name, StringComparison.Ordinal))
                            .SelectMany(r => r.Value).Distinct().Take(2).ToArray();
                        // A second plausible counterpart on the same surface makes the reference ambiguous.
                        var othersHere = details.Any(d => d != detail && d.InitialSurface == detail.InitialSurface &&
                            StudioSource.Key(d.Name).EndsWith(" " + name,StringComparison.Ordinal));
                        if (candidates.Length == 1 && !othersHere) id = candidates[0];
                    }
                    // A legacy reference with several known namesakes must stay local.
                    id ??= FromName(exact is {Count:>1} ? site+"/"+detail.Evidence[0].ParagraphId : site, name);
                }
                details[n] = detail with { PlacedItemId = id };
                if (exact == null) references[name] = exact = new();
                exact.Add(id);
            }
            scenes[index] = scene with { Details = details };
        }
        return draft with { Scenes = scenes.ToList() };
    }

    private static bool ExplicitlyContinues(string quote, string name) =>
        Regex.IsMatch(quote, @"\b(?:the same " + Regex.Escape(name) + @"\b|the " + Regex.Escape(name) +
            @" (?:still (?:lay|stood|hung|sat|rested|lies|stands|hangs|sits|rests)|remained|remains)\b)",
            RegexOptions.CultureInvariant);
}
