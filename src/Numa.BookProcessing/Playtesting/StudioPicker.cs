using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Keep the full set of opening actions separate from the page of visible
// choices. Filtering a route must never move its action into the ordinary menu.
internal sealed record StudioPicker(
    IReadOnlyList<(StoryCharacter Person, StoryAction Action)> Choices,
    IReadOnlyDictionary<string, string> Names, int Total, int Page, int Pages)
{
    internal const int PageSize = 6;

    internal static StudioPicker Browse(PublishedBook edition,
        IReadOnlyList<(StoryCharacter Person, StoryAction Action)> openings,
        string? query = null, int? chapter = null, string? length = null, string? order = null, int page = 1)
    {
        var term = StudioSource.Key(query?.Trim() ?? "");
        bool Contains(string value) => StudioSource.Key(value).Contains(term, StringComparison.Ordinal);
        var names = Distinguish(edition, openings);
        var matches = openings.Where(role =>
        {
            var person = role.Person;
            var coverage = edition.Coverage(person.Id);
            if (chapter is int number && !coverage.Runs.Any(r => r.First <= number && number <= r.Last)) return false;
            if (length == "one" && coverage.Scenes != 1 || length == "many" && coverage.Scenes < 2) return false;
            return term.Length == 0 || Contains(person.Name) || person.Aliases.Any(Contains) ||
                Contains(edition.Introduction(person).Role);
        });
        var ordered = (order switch
        {
            "name" => matches.OrderBy(r => r.Person.Name, StringComparer.CurrentCultureIgnoreCase),
            "coverage" => matches.OrderByDescending(r => edition.TotalChapters > 0
                ? edition.Coverage(r.Person.Id).Count : edition.Coverage(r.Person.Id).Scenes),
            _ => matches
        }).ToArray();
        int pages = Math.Max(1, (ordered.Length + PageSize - 1) / PageSize);
        page = Math.Clamp(page, 1, pages);
        return new(ordered.Skip((page - 1) * PageSize).Take(PageSize).ToArray(), names, ordered.Length, page, pages);
    }

    private static Dictionary<string, string> Distinguish(PublishedBook edition,
        IReadOnlyList<(StoryCharacter Person, StoryAction Action)> openings)
    {
        // Only use the opening chapter and public coverage, never the scene title
        // or passage. Number indistinguishable routes in the original book order.
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var group in openings.GroupBy(r => r.Person.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            var routes = group.Select(r =>
            {
                var coverage = edition.Coverage(r.Person.Id);
                var first = r.Action.To is { } id ? edition.Book.FindScene(id)?.Chapter : null;
                var start = first is > 0 ? $"Starts in chapter {edition.Metadata.ChapterLabel(first.Value)}" : "";
                return (r.Person, Start: start, coverage.Summary);
            }).ToArray();
            bool uniqueStart = routes.All(r => r.Start.Length > 0) && routes.DistinctBy(r => r.Start).Count() == routes.Length;
            bool number = routes.DistinctBy(r => (r.Start, r.Summary)).Count() != routes.Length;
            foreach (var (index, route) in routes.Index())
            {
                var detail = uniqueStart ? route.Start : route.Start.Length == 0 ? route.Summary : $"{route.Start} · {route.Summary}";
                if (number) detail = $"Route {index + 1} · {detail}";
                names[route.Person.Id] = $"{route.Person.Name} ({detail})";
            }
        }
        return names;
    }
}
