namespace Numa.Core;

// Compile one character's observation into a fact that only that character can recall.
internal static class WorldInteractions
{
    internal static void Bind(BookEdition book, WorldGuide guide)
    {
        var inspections = new List<(WorldEntry Entry, string Key, Scene[] Scenes)>();
        foreach (var entry in guide.Entries.Where(e => e.Status == "established" && e.InspectAs is not null))
        {
            if (string.IsNullOrWhiteSpace(entry.InspectAs) || entry.PublicFrom is null)
                throw new BookValidationException($"Inspection '{entry.Id}' needs a public detail and an object name.");
            var sites = book.Scenes.Where(s => s is not null && !s.Ending && entry.IsPublicBy(s.Chapter) && entry.Tags.Contains($"scene:{s.Id}")).ToArray();
            if (sites.Length == 0) throw new BookValidationException($"Inspection '{entry.Id}' has no observable scene.");
            var viewpoints = sites.Where(s => WorldRules.CanSense(s,s.ViewpointId,"sight"))
                .GroupBy(s => s.ViewpointId).ToArray();
            foreach (var group in viewpoints)
            {
                var key = viewpoints.Length == 1 || group.Key == "protagonist" ? entry.Id : $"{entry.Id}-as-{group.Key}";
                book.Facts.Add(new FactDefinition { Id = $"examined-{key}", Kind = "knowledge", Label = entry.Description,
                    ReaderVisible = true, KnownTo = [group.Key] });
                inspections.Add((entry, key, group.ToArray()));
            }
        }
        foreach (var (entry, key, scenes) in inspections)
        {
            var requires = Values(entry, "requires:");
            var visits = Values(entry, "visited:");
            // A character can inspect only when their own knowledge and visits meet the disclosure conditions.
            // Story rules can separately use private events to cause an observable outcome.
            if (requires.Any(id => !book.Facts.Any(f => f.Id == id && FactVisibility.ForViewpoint(f, scenes[0]))) ||
                visits.Any(id => !book.Scenes.Any(s => s.Id == id && s.ViewpointId == scenes[0].ViewpointId))) continue;
            var observed = $"examined-{key}";
            book.Inspections[$"examine-{key}"]=(observed,entry.InspectAs!,entry.InspectText ?? entry.Description,entry.PublicFrom!.Value);
            book.Rules.Add(new ActionRule
            {
                Scenes = scenes.Select(s => s.Id).ToList(),
                Visited = visits,
                Action = new StoryAction
                {
                    Id = $"examine-{key}", Label = $"Examine {entry.InspectAs}", Minutes = 1,
                    Aliases = new[] { $"look at {entry.InspectAs}", $"check {entry.InspectAs}", $"inspect {entry.InspectAs}" }
                        .Concat(entry.InspectAliases).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                    Requires = requires, Forbids = entry.Repeatable ? [] : [observed], Add = [observed],
                    Passage = entry.InspectText ?? entry.Description
                }
            });
        }
    }

    private static List<string> Values(WorldEntry entry, string prefix) => entry.Tags
        .Where(tag => tag.StartsWith(prefix, StringComparison.Ordinal)).Select(tag => tag[prefix.Length..]).ToList();
}
