using static Numa.Web.Services.PeopleHistory;

namespace Numa.Web.Services;

// One person's public timeline at one notebook position. Searching only
// narrows the endpoints. It never removes the intervening evidence.
public sealed class RelationshipReview
{
    public sealed record Comparison(Interaction First, Interaction Last, IReadOnlyList<Interaction> Between);
    public sealed record Repetition(int Visits, Interaction First, Interaction Last);

    private readonly Dictionary<Interaction, Repetition> repeats = [];
    private readonly Interaction[] entries;
    public IReadOnlyList<Interaction> Entries => entries;
    public bool HasRepeats => repeats.Count != 0;

    public RelationshipReview(PeopleHistory history, string name)
    {
        entries = history.Timeline(name).ToArray();
        var spoken = entries.Where(e => e.Kind == InteractionKind.Dialogue && e.Text.Any(char.IsLetterOrDigit));
        foreach (var group in spoken.GroupBy(e => PassageSearch.Fold(e.Text.Trim(), out _), StringComparer.OrdinalIgnoreCase))
        {
            if (group.Count() < 2) continue;
            var visits = group.Select(e => e.Source!.Turn).Distinct().Count();
            if (visits < 2) continue;
            var repeat = new Repetition(visits, group.First(), group.Last());
            foreach (var entry in group) repeats.Add(entry, repeat);
        }
    }

    public Repetition? Repeated(Interaction entry) => repeats.GetValueOrDefault(entry);

    public Interaction? Restore(Interaction? selection) =>
        selection == null ? null : entries.FirstOrDefault(e => e.SameRecord(selection));

    public Comparison? Compare(Interaction one, Interaction two)
    {
        var first = Array.IndexOf(entries, one);
        var last = Array.IndexOf(entries, two);
        if (first < 0 || last < 0 || first == last) return null;
        if (first > last) (first, last) = (last, first);
        return new(entries[first], entries[last], entries[(first + 1)..last]);
    }
}
