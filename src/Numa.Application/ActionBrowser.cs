using Numa.Core;

namespace Numa.Web.Services;

// A transient view of the extra public choices. Browsing never changes a
// reading, its submission token, or the menu saved alongside its passage.
public sealed class ActionBrowser
{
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
        return new(view, contacts, choices, "", "", null, 0);
    }

    private ActionBrowser(ReadingView view, IReadOnlyDictionary<string, DialoguePartner> contacts,
        IReadOnlyList<ChoiceCard> matches, string query, string person, int? minutes, int page)
    {
        this.view = view;
        this.contacts = contacts;
        this.matches = matches;
        Query = query;
        Person = person;
        Minutes = minutes;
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
    public bool BelongsTo(ReadingView reading) => ReferenceEquals(view, reading);
    public DecisionHint? Hint(ChoiceCard choice) => view.Plans?.RelatedHints?.Value.GetValueOrDefault(choice.Id);

    public ActionBrowser Move(int page) => new(view, contacts, matches, Query, Person, Minutes, page);

    public ActionBrowser Filter(string query, string person, int? minutes)
    {
        var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var target = contacts.GetValueOrDefault(person);
        var filtered = view.Plans!.RelatedActions.Where(choice =>
            terms.All(term => choice.Label.Contains(term, StringComparison.OrdinalIgnoreCase)) &&
            (person.Length == 0 || target != null && ReaderSubjects.MatchesContact(choice, target, view.Contacts, speechOnly: false)) &&
            (minutes is null || Hint(choice) is { } hint && hint.Minutes <= minutes.Value)).ToArray();
        return new(view, contacts, filtered, query, person, minutes, 0);
    }
}
