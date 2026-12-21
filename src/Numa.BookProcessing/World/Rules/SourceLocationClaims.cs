using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

internal static class SourceLocationClaims
{
    internal static void Bind(BookEdition book, ImportedBook source, StudioDraft draft)
    {
        var chapters = source.Chapters.ToDictionary(c => c.Number);
        var playable = book.Scenes.ToDictionary(s => s.Id);
        var originals = book.Scenes.Where(s => s.ViewpointId == FullBookCompiler.BaselineId && !s.Ending)
            .ToDictionary(s => s.Chapter);
        var proposals = new Dictionary<Scene,List<LocationClaim>>();
        foreach (var route in draft.Scenes.GroupBy(s => s.Viewpoint))
        foreach (var (index,episode) in route.OrderBy(s => s.Order).Index())
        {
            if (!playable.TryGetValue($"role.{episode.Viewpoint}.{index + 1}",out var scene) || scene.PlaceId is null) continue;
            originals.TryGetValue(episode.Chapter,out var original);
            foreach (var claim in scene.LocationClaims)
                if (original is not null && original != scene) Propose(original,claim);
            foreach (var detail in episode.Details)
            {
                if (detail.WhenAbsent is not { } alternative || detail.PlacedItemId is not { } id ||
                    detail.InitialSurface is not { } surface) continue;
                var evidence = alternative.Evidence;
                if (scene.LocationClaims.Any(c => c.ParagraphId == evidence.ParagraphId && c.Quote == evidence.Quote)) continue;
                var claim = new LocationClaim(id,scene.PlaceId,surface,evidence.ParagraphId,0,evidence.Quote,alternative.Text);
                Propose(scene,claim);
                if (original is not null && original != scene) Propose(original,claim);
            }
        }

        foreach (var (scene,claims) in proposals)
        {
            // Independent viewpoints can cite the same words. Disagreeing identities or
            // alternatives leave the source alone. A directly authored claim takes priority.
            foreach (var group in claims.Distinct().GroupBy(c => c.Start))
            {
                var claim = group.First();
                if (group.Count() == 1 && !claims.Any(other => other != claim && Overlaps(other,claim.Start,claim.Quote.Length)))
                    TryBind(scene,claim);
            }
        }

        BindLegacyPlacements(book,chapters,proposals);
        foreach (var scene in book.Scenes.Where(s => s.LocationClaims.Count > 1))
            scene.LocationClaims.Sort((a,b) => a.Start.CompareTo(b.Start));

        void Propose(Scene target, LocationClaim claim)
        {
            var paragraph = chapters[target.Chapter].Paragraphs.FirstOrDefault(p => p.Id == claim.ParagraphId);
            if (paragraph is null) return;
            var cited = UniqueAt(paragraph.Text,claim.Quote);
            if (cited < 0 || SpeechAttribution.QuotationRanges(paragraph.Text)
                .Any(q => q.Start.Value < cited + claim.Quote.Length && q.End.Value > cited)) return;
            var at = UniqueAt(target.Passage,claim.Quote);
            if (at < 0) return;
            if (!proposals.TryGetValue(target,out var list)) proposals.Add(target,list=[]);
            list.Add(claim with { Start=at });
        }
    }

    private static int UniqueAt(string text, string quote)
    {
        int at = text.IndexOf(quote,StringComparison.Ordinal);
        return at >= 0 && at == text.LastIndexOf(quote,StringComparison.Ordinal) ? at : -1;
    }

    private static bool Overlaps(LocationClaim claim, int start, int length) =>
        claim.Start < start + length && claim.Start + claim.Quote.Length > start;

    private static void TryBind(Scene scene, LocationClaim claim)
    {
        int start = claim.Start, end = start + claim.Quote.Length;
        if (scene.LocationClaims.Count >= 32 || scene.LocationClaims.Any(c => Overlaps(c,start,claim.Quote.Length)) ||
            scene.Interventions.Any(i => i.Offset > start && i.Offset < end) ||
            scene.Speech.Any(s => s.Start < end && s.Start + s.Length > start) ||
            SpeechAttribution.QuotationRanges(scene.Passage).Any(q => q.Start.Value < end && q.End.Value > start)) return;
        scene.LocationClaims.Add(claim);
    }

    // Older drafts can lack an explicit alternative. Infer only a self-contained
    // assertion of continued presence with one matching identity at this site.
    private static void BindLegacyPlacements(BookEdition book, IReadOnlyDictionary<int,ImportedChapter> chapters,
        IReadOnlyDictionary<Scene,List<LocationClaim>> proposals)
    {
        var placements = book.Scenes.Where(s => s.PlaceId is not null)
            .SelectMany(s => s.InitialPlacements.Select(p => (Scene: s, Prop: p)))
            .ToLookup(x => x.Scene.PlaceId!, StringComparer.Ordinal);
        foreach (var scene in book.Scenes.Where(s => s.PlaceId is not null && !s.Ending))
        {
            if (!chapters.TryGetValue(scene.Chapter, out var chapter)) continue;
            var here = placements[scene.PlaceId!];
            var earlier = here.Where(x => x.Scene.Chapter < scene.Chapter).Select(x => x.Prop.Id).ToHashSet(StringComparer.Ordinal);
            if (earlier.Count == 0) continue;
            var candidates = here.Where(x => x.Scene.Chapter <= scene.Chapter)
                .GroupBy(x => (Name: x.Prop.Name.ToUpperInvariant(), Surface: x.Prop.Surface.ToUpperInvariant()))
                .Where(g => earlier.Contains(g.First().Prop.Id) && g.Select(x => x.Prop.Id).Distinct().Take(2).Count() == 1)
                .Select(g => g.First().Prop);
            foreach (var prop in candidates)
            {
                if (scene.LocationClaims.Count >= 32) break;
                if (!scene.Passage.Contains(prop.Name,StringComparison.OrdinalIgnoreCase) ||
                    !scene.Passage.Contains(prop.Surface,StringComparison.OrdinalIgnoreCase)) continue;
                var name = Regex.Escape(prop.Name);
                var surface = Regex.Escape(prop.Surface);
                const string verb = "(?:(?<present>lies|sits|stands|rests|remains|hangs|is)|lay|sat|stood|rested|remained|hung|was)";
                var match = Regex.Match(scene.Passage,
                    $@"(?:^|(?<=[.!?…]\s)|(?<=\n))(?:The {name} (?:still {verb}|(?<present>remains)|remained) on the {surface}|" +
                    $@"The same {name} {verb} on the {surface}|On the {surface} (?:still {verb} the|{verb} the same) {name})\.(?=\s|$)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (!match.Success || UniqueAt(scene.Passage,match.Value) < 0) continue;
                if (proposals.TryGetValue(scene,out var known) && known.Any(c => Overlaps(c,match.Index,match.Length))) continue;
                var evidence = chapter.Paragraphs.Where(p => p.Text.Contains(match.Value, StringComparison.Ordinal)).Take(2).ToArray();
                if (evidence.Length != 1) continue;
                var tense = match.Groups["present"].Success ? "is" : "was";
                TryBind(scene,new(prop.Id,scene.PlaceId!,prop.Surface,evidence[0].Id,match.Index,
                    match.Value,$"The {prop.Name} {tense} gone from the {prop.Surface}."));
            }
        }
    }
}
