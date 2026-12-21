using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

internal static class ReaderDiscovery
{
    public static bool Contains(string? text, string query) =>
        string.IsNullOrWhiteSpace(query) || text is not null && PassageSearch.ContainsLabel(text, query);

    // Search only the public fields available on the picker.
    public static bool Matches(PersonaCard person, string query) =>
        Contains(person.DisplayName, query) || Contains(person.Introduction.Role, query) ||
        person.Aliases.Any(alias => Contains(alias, query));
}
