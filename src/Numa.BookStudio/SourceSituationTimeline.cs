using Numa.Core;

namespace Numa.BookStudio;

// The same verified observation can be reached from a role or from the original
// text. Keep its exact position so a reader can leave the chapter before it happens.
internal static class SourceSituationTimeline
{
    internal static void Bind(BookEdition book, StudioDraft draft, ImportedBook source)
    {
        if (!draft.IncludesCompleteSource || !draft.Scenes.Any(s => s.SituationEvidence is { Count: > 0 })) return;
        var playable = book.Scenes.ToDictionary(s => s.Id);
        var chapters = book.Scenes.Where(s => s.ViewpointId == FullBookCompiler.BaselineId && !s.Ending)
            .ToDictionary(s => s.Chapter);
        var locations = new Dictionary<string,(int Start,string Text)>(StringComparer.Ordinal);
        foreach (var chapter in source.Chapters)
        {
            var start = 0;
            foreach (var p in chapter.Paragraphs)
            {
                locations.Add(p.Id,(start,p.Text));
                start += p.Text.Length + 2;
            }
        }

        foreach (var route in draft.Scenes.GroupBy(s => s.Viewpoint))
        foreach (var (index,episode) in route.OrderBy(s => s.Order).Index())
        {
            if (!chapters.TryGetValue(episode.Chapter,out var narrator) ||
                !playable.TryGetValue($"role.{episode.Viewpoint}.{index + 1}",out var role)) continue;
            if (role != narrator && role.SourceEntryOffset is null && episode.Evidence.FirstOrDefault() is { } anchor)
            {
                var marker = narrator.Interventions.FirstOrDefault(i =>
                    narrator.Actions.Any(a => a.Id == i.ActionId && a.To == role.Id));
                role.SourceEntryOffset = marker?.Offset ?? Position(anchor);
            }
            foreach (var observation in episode.SituationEvidence ?? [])
            {
                var id = SituationPreparation.Id(episode.Viewpoint,observation.Key);
                var seed = episode.SituationChanges!.Single(c => c.SituationId == id);
                if (Position(observation.Evidence) is not int at) continue;
                var quote = observation.Evidence.Quote;
                var change = new SourceSituation(at + quote.Length,quote,seed);
                if (!narrator.SourceSituations.Contains(change)) narrator.SourceSituations.Add(change);
            }
        }
        foreach (var narrator in chapters.Values)
            narrator.SourceSituations.Sort((a,b) => a.EndOffset.CompareTo(b.EndOffset));

        int? Position(StudioEvidence evidence)
        {
            if (!locations.TryGetValue(evidence.ParagraphId,out var p)) return null;
            var offset = p.Text.IndexOf(evidence.Quote,StringComparison.Ordinal);
            return offset >= 0 && offset == p.Text.LastIndexOf(evidence.Quote,StringComparison.Ordinal) ? p.Start + offset : null;
        }
    }
}
