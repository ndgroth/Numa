namespace Numa.Core;

// A function is supplied by the edition. Only an explicit declaration allows
// an item to serve in place, or to substitute for another tool.
public sealed record ItemFunction(string Key)
{
    public bool InPlace { get; init; }
    public int FreeGrips { get; init; }
    public IReadOnlyList<string> DisabledBy { get; init; } = [];
}

public static partial class PhysicalItems
{
    internal static void ValidateFunctions(BookEdition book)
    {
        static bool ValidName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 60 &&
            name == name.Trim() && !name.Any(char.IsControl);
        foreach (var item in book.PhysicalItems)
        {
            if (item.Fragile && book.FormatVersion < 16)
                throw new BookValidationException($"'{item.Name}' needs format 16 for fragile handling.");
            if (item.Functions is not { } functions) continue;
            if (book.FormatVersion < 15 || functions.Count is 0 or > 12 ||
                functions.Any(f => f == null || !ValidName(f.Key) || f.FreeGrips is < 0 or > 32 ||
                    f.DisabledBy is not { Count: <= 12 } || !f.DisabledBy.All(ValidName) ||
                    f.DisabledBy.Distinct(StringComparer.OrdinalIgnoreCase).Count() != f.DisabledBy.Count) ||
                functions.DistinctBy(f => f.Key).Count() != functions.Count)
                throw new BookValidationException($"'{item.Name}' needs distinct, bounded item functions in format 15.");
        }
    }

    internal static IEnumerable<PersonalItem> Tools(BookEdition book, Scene scene, Reading state,
        string function, string? target = null)
    {
        var held = state.PersonalItems.Where(i => i.HolderId == scene.ViewpointId && i.Placement == null);
        var nearby = IncidentalActions.PlacedHere(scene, state).Where(i =>
            i is { HolderId: null, Placement.Preposition: "on" } && IncidentalActions.VisibleInScene(scene, i));
        foreach (var item in held.Concat(nearby))
        {
            if (item.Consumed || item.Container != null || target != null && item.SourceId == target ||
                Type(book, item.Name)?.Functions?.FirstOrDefault(f => f.Key == function) is not { } use ||
                item.Placement != null && !use.InPlace ||
                !Embodiment.HasFreeGrips(scene, state, use.FreeGrips)) continue;
            if (item.SourceId is { } source && (!WorldRules.CanReach(scene, state, source) ||
                WorldRules.ItemCondition(state, source) is { } damage &&
                use.DisabledBy.Contains(damage, StringComparer.OrdinalIgnoreCase))) continue;
            if (Condition(book, state, item) is { } condition &&
                use.DisabledBy.Contains(condition, StringComparer.OrdinalIgnoreCase)) continue;
            if (PassageSafety.Allows(book, scene, state, item.Name)) yield return item;
        }
    }
}
