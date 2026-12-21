using Numa.Core;

namespace Numa.Web.Services;

// A transient view of the extra public choices. Browsing never changes a
// reading, its submission token, or the menu saved alongside its passage.
public sealed class ActionBrowser
{
    public readonly record struct TimeOptions(bool ShortestFirst = false, bool InstantOnly = false,
        bool ExcludePauses = false, bool ExcludeCautions = false);

    private readonly ReadingView view;
    private readonly IReadOnlyList<ChoiceCard> matches;
    private readonly IReadOnlyDictionary<string, DialoguePartner> contacts;

    public static bool CanOpen(ReadingView view) =>
        !view.Ended && view.Personas.Count == 0 && view.SourceSegments.Count == 0 &&
        view.Plans is { Freedom: not NarrativeFreedom.Faithful, RelatedActions.Count: > 0 };

    public static ActionBrowser? Open(ReadingView view)
    {
        if (!CanOpen(view)) return null;
        var choices = view.Plans!.RelatedActions;
        var contacts = view.Contacts.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() == 1).Select(g => g.First())
            .Where(person => choices.Any(c => ReaderSubjects.MatchesContact(c, person, view.Contacts, speechOnly: false)))
            .ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        return new(view, contacts, choices, "", "", null, default, 0);
    }

    private ActionBrowser(ReadingView view, IReadOnlyDictionary<string, DialoguePartner> contacts,
        IReadOnlyList<ChoiceCard> matches, string query, string person, int? minutes, TimeOptions time, int page)
    {
        this.view = view;
        this.contacts = contacts;
        this.matches = matches;
        Query = query;
        Person = person;
        Minutes = minutes;
        Time = time;
        Page = Math.Clamp(page, 0, PageCount - 1);
        Choices = matches.Skip(Page * StoryEngine.MaximumSuggestions).Take(StoryEngine.MaximumSuggestions).ToArray();
    }

    public int Page { get; }
    public int Total => matches.Count;
    public int PageCount => Math.Max(1, (Total + StoryEngine.MaximumSuggestions - 1) / StoryEngine.MaximumSuggestions);
    public IReadOnlyList<ChoiceCard> Choices { get; }
    public IEnumerable<string> People => contacts.Keys;
    public string Query { get; }
    public string Person { get; }
    public int? Minutes { get; }
    public TimeOptions Time { get; }
    public bool Filtered => Query.Length > 0 || Person.Length > 0 || Minutes is not null || Time != default;
    public bool BelongsTo(ReadingView reading) => ReferenceEquals(view, reading);
    public DecisionHint? Hint(ChoiceCard choice) => view.Plans?.RelatedHints?.Value.GetValueOrDefault(choice.Id);

    public ActionBrowser Move(int page) => new(view, contacts, matches, Query, Person, Minutes, Time, page);
    public ActionBrowser Clear() => new(view, contacts, view.Plans!.RelatedActions, "", "", null, default, 0);
    public ActionBrowser Filter(TimeOptions time) => Filter(Query, Person, Minutes, time);
    public ActionBrowser Filter(string query, string person, int? minutes) => Filter(query, person, minutes, Time);

    private ActionBrowser Filter(string query, string person, int? minutes, TimeOptions time)
    {
        var terms = PassageSearch.Fold(query, out _).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var target = contacts.GetValueOrDefault(person);
        var filtered = view.Plans!.RelatedActions.Where(choice =>
            MatchesLabel(choice.Label) &&
            (person.Length == 0 || target != null && ReaderSubjects.MatchesContact(choice, target, view.Contacts, speechOnly: false)) &&
            MatchesTime(choice));
        // Keep authored order for ties. An unknown duration sorts after every known one.
        if (time.ShortestFirst) filtered = filtered.OrderBy(choice => (long?)Hint(choice)?.Minutes ?? long.MaxValue);
        return new(view, contacts, filtered.ToArray(), query, person, minutes, time, 0);

        bool MatchesLabel(string label)
        {
            if (terms.Length == 0) return true;
            var text = PassageSearch.Fold(label, out _);
            return terms.All(term => PassageSearch.ContainsFoldedLabel(text, term));
        }

        bool MatchesTime(ChoiceCard choice)
        {
            if (minutes is null && !time.InstantOnly && !time.ExcludePauses && !time.ExcludeCautions) return true;
            return Hint(choice) is { } hint && (minutes is null || hint.Minutes <= minutes.Value) &&
                (!time.InstantOnly || hint.Minutes == 0) &&
                (!time.ExcludePauses || hint.PauseAfter is null) &&
                (!time.ExcludeCautions || hint.Caution is null);
        }
    }
}
