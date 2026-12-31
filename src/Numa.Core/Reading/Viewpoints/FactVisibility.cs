namespace Numa.Core;

public static class FactVisibility
{
    public static bool ForViewpoint(FactDefinition fact, Scene scene) => ForObserver(fact,scene.ViewpointId);

    internal static bool ForObserver(FactDefinition fact, string observer) => fact.ReaderVisible &&
        (fact.Relationship is { } relation ? relation.From == observer :
            fact.KnownTo.Count == 0 ? observer == "protagonist" : fact.KnownTo.Contains(observer, StringComparer.Ordinal));

    internal static IReadOnlyList<FactDefinition> CurrentlyVisible(BookEdition book,Scene scene,Reading reading)
    {
        var held = reading.Facts.ToHashSet(StringComparer.Ordinal);
        return book.Facts.Where(f=>held.Contains(f.Id) && ForViewpoint(f,scene) &&
            (reading.PreviousVolume?.Inherited?.Contains(f.Id)!=true ||
             (f.Relationship==null || !CharacterReality.Masked(scene,reading,f.Relationship.To)) &&
             PassageSafety.Allows(book,scene,reading,f.Label))).ToArray();
    }

    public static IEnumerable<FactDefinition> ForPrompt(BookEdition book, Scene scene, Reading reading)
    {
        var visible=CurrentlyVisible(book,scene,reading);
        return visible.Where(fact => fact.Relationship is null).Concat(
            visible.Where(fact => fact.Relationship is not null)
                .OrderByDescending(fact => scene.People.Any(person => person.Id == fact.Relationship!.To)).Take(8));
    }
}
