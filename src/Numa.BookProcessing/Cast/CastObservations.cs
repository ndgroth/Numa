using Numa.Core;

namespace Numa.BookStudio;

internal static class CastObservations
{
    // Do not publish private labels, summaries or the rest of the source
    // paragraph. Only point into text on this viewpoint's own page.
    internal static IReadOnlyList<CharacterDetail>? Disclosed(AdaptedScene scene, IReadOnlyDictionary<string,CastProfile> cast)
    {
        if (scene.Viewpoint == FullBookCompiler.BaselineId) return null;
        var found = new HashSet<CharacterDetail>();
        Range[]? quoted = null;
        foreach (var id in scene.Present.Append(scene.Viewpoint))
        foreach (var detail in cast[id].CharacterDetails)
        {
            var citation = detail.Evidence;
            if (!scene.Evidence.Any(e => e.ParagraphId == citation.ParagraphId)) continue;
            var at = scene.Passage.IndexOf(citation.Quote,StringComparison.Ordinal);
            if (at < 0 || at != scene.Passage.LastIndexOf(citation.Quote,StringComparison.Ordinal)) continue;
            quoted ??= SpeechAttribution.QuotationRanges(scene.Passage).ToArray();
            if (quoted.Any(q => q.Start.Value < at + citation.Quote.Length && q.End.Value > at)) continue;
            found.Add(new(id,at,citation.Quote.Length));
        }
        return found.Count == 0 ? null : found.OrderBy(d => d.Start).ThenBy(d => d.CharacterId,StringComparer.Ordinal).Take(32).ToArray();
    }
}
