namespace Numa.Core;

public static class FactVisibility
{
    public static bool ForViewpoint(FactDefinition fact, Scene scene) => ForObserver(fact,scene.ViewpointId);

    internal static bool ForObserver(FactDefinition fact, string observer) => fact.ReaderVisible &&
        (fact.Relationship is { } relation ? relation.From == observer :
            fact.KnownTo.Count == 0 ? observer == "protagonist" : fact.KnownTo.Contains(observer, StringComparer.Ordinal));

    public static IEnumerable<FactDefinition> ForPrompt(BookEdition book, Scene scene, Reading reading)
    {
        var held = reading.Facts.ToHashSet(StringComparer.Ordinal);
        var visible = book.Facts.Where(fact => held.Contains(fact.Id) && ForViewpoint(fact, scene)).ToArray();
        return visible.Where(fact => fact.Relationship is null).Concat(
            visible.Where(fact => fact.Relationship is not null)
                .OrderByDescending(fact => scene.People.Any(person => person.Id == fact.Relationship!.To)).Take(8));
    }
}
