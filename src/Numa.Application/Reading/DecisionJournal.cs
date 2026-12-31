using Numa.Core;

namespace Numa.Web.Services;

public sealed record DecisionLink(int Turn, string Title);

public sealed record PastDecision(int Turn, string Title, int Chapter, string? Viewpoint, int? Minutes,
    IReadOnlyList<string> OtherSuggestions, IReadOnlyList<DecisionLink> Consequences)
{
    public int RestartTurn => Turn - 1;
    public DecisionLink? EarlierChoice { get; init; }
    public int? EarlierChoiceTurn => EarlierChoice?.Turn;
    [System.Text.Json.Serialization.JsonIgnore]
    public InteriorNote? Interior { get; init; }
    public bool Typed { get; init; }
}

// One private journal tab over an already loaded reading. Walk backwards so
// all later links are known when their originating choice comes into view.
// The journal never resolves historical actions against the present scene.
public sealed partial class DecisionJournal
{
    private const int BatchSize = 64;
    private readonly ReadingView? display;
    private ReadingView view=>display ?? throw new InvalidOperationException("No display for a knowledge projection.");
    private readonly PublishedBook published;
    private readonly BookEdition book;
    private readonly SavedRun save;
    private readonly List<PastDecision> decisions = [];
    private readonly Dictionary<int, List<DecisionLink>> effects = [];
    private readonly SortedSet<int> chapters = [];
    private readonly SortedSet<string> viewpoints = new(StringComparer.Ordinal);
    private int next;
    public bool HasOlder => next > 0;
    public int OldestReviewedTurn => next + 1;
    public IReadOnlyCollection<int> Chapters => chapters;
    public IReadOnlyCollection<string> Viewpoints => viewpoints;

    private DecisionJournal(PublishedBook published,SavedRun save)
    {
        this.published = published;
        this.book = published.Book;
        this.save = save;
    }

    internal DecisionJournal(ReadingView view, PublishedBook published, SavedRun save) : this(published,save)
    {
        display=view;
        next = view.History.Count - 1;
        LoadOlder();
    }

    public void LoadOlder()
    {
        int stop = Math.Max(0, next - BatchSize);
        var evidence = next > 0 && save.State.Turns.Count == save.State.Revision && save.EditionDigest == published.Digest
            ? Evidence(next) : null;
        while (next > stop)
        {
            int index = next--;
            if (Transition(index) is not { } step) continue;
            var card = view.History[index];
            if (card.Index != index) continue;
            var earlier = EarlierDecision(card, step.Origin);
            if (earlier != null) AddEffect(earlier.Turn,index,card.Title);
            if (evidence != null && evidence.Parents.TryGetValue(index,out var sources))
            {
                foreach (var link in sources)
                {
                    if (link.From == earlier?.Turn || Transition(link.From) is not { } parent ||
                        !ReadingContext.IsDecision(book,parent.Origin,parent.Before,parent.After,parent.Turn)) continue;
                    earlier ??= new(link.From,evidence.Points[link.From].Title);
                    AddEffect(link.From,index,evidence.Points[index].Title);
                }
            }
            if (!ReadingContext.IsDecision(book, step.Origin, step.Before, step.After, step.Turn)) continue;
            if (card.Chapter > 0) chapters.Add(card.Chapter);
            if (!string.IsNullOrWhiteSpace(card.Viewpoint)) viewpoints.Add(card.Viewpoint);
            decisions.Add(new(index, card.Title, card.Chapter, card.Viewpoint, step.Elapsed,
                Alternatives(book, step.Origin, step.Before, step.Turn), effects.Remove(index, out var later)
                    ? later.AsEnumerable().Reverse().ToArray() : []) { EarlierChoice = earlier, Typed = step.Typed,
                    Interior=InteriorNote.For(published,save,index) });
        }
    }

    private void AddEffect(int cause,int index,string title)
    {
        if (!effects.TryGetValue(cause,out var links)) effects[cause] = links = [];
        links.Add(new(index,title));
    }

    private RecordedTurn? Transition(int index) =>
        RecordedTurn.At(book, save, index) is { SameViewpoint: true } step && !PovChoices.IsPicker(book, step.Origin)
            ? step : null;

    // History already checked disclosure at the effect. Check its single
    // named cause in the snapshot without loading intervening journal pages.
    private DecisionLink? EarlierDecision(HistoryCard card, Scene origin)
    {
        if (card.EarlierChoiceTurn is not int cause || cause <= 0 || cause >= card.Index ||
            Transition(cause) is not { } step || step.Origin.ViewpointId != origin.ViewpointId) return null;
        var choice = view.History[cause];
        return choice.Index == cause && ReadingContext.IsDecision(book, step.Origin, step.Before, step.After, step.Turn)
            ? new(cause, choice.Title) : null;
    }

    internal static string[] Alternatives(BookEdition book, Scene origin, Moment before, Turn turn) =>
        AlternativeCards(book, origin, before, turn).Select(c => c.Label).ToArray();

    private static ChoiceCard[] AlternativeCards(BookEdition book, Scene origin, Moment before, Turn turn)
    {
        // A marker can have different choices from the stored end-of-chapter
        // menu. Never recover an unpublished alternative from the full book.
        if (before.ReadThrough != null || before.Detour != null || origin.Interventions.Count > 0 ||
            before.Menu is not { Count: > 0 and <= StoryEngine.MaximumSuggestions } menu ||
            turn.Offered is not { Count: > 0 and <= StoryEngine.MaximumSuggestions } offered) return [];
        var chosen = ActionTiming.SelectedActionId(turn);
        return menu.Where(c => c.Id != chosen && c.Label != turn.Label && !string.IsNullOrWhiteSpace(c.Label) &&
                offered.Contains(c.Id, StringComparer.Ordinal) &&
                (RecordedTurn.AuthoredAction(book, origin, c.Id) is not { } action || !RecordedTurn.IsControl(action)))
            .DistinctBy(c => c.Label, StringComparer.Ordinal).ToArray();
    }

    public IEnumerable<PastDecision> Search(string query, bool withConsequences = false, int chapter = 0,
        string viewpoint = "", bool withAlternatives = false, bool mostConsequencesFirst = false, bool? typed = null)
    {
        var term = PassageSearch.Fold(query.Trim(), out _);
        bool Match(string? label) => label != null &&
            PassageSearch.ContainsFoldedLabel(PassageSearch.Fold(label, out _), term);
        var matches = decisions.Where(d => (chapter == 0 || d.Chapter == chapter) &&
            (typed == null || d.Typed == typed) &&
            (viewpoint.Length == 0 || d.Viewpoint == viewpoint) &&
            (!withAlternatives || d.OtherSuggestions.Count > 0) &&
            (!withConsequences || d.Consequences.Count > 0) &&
            (term.Length == 0 || Match(d.Title) || Match(d.Viewpoint) || Match(view.ChapterLabel(d.Chapter)) ||
             Match(d.EarlierChoice?.Title) || d.OtherSuggestions.Any(Match) || d.Consequences.Any(link => Match(link.Title))));
        // Stable ordering keeps the most recent decision first on a tie.
        return mostConsequencesFirst ? matches.OrderByDescending(d => d.Consequences.Count) : matches;
    }
}

public sealed partial class ReaderLibrary
{
    public DecisionJournal ReviewDecisions(ReadingView view)
    {
        if (view.Snapshot is not { } row || row.Revision != view.Revision || row.Save.State.Id != view.Id ||
            row.Save.Moments.Count != view.History.Count || row.Save.State.Revision != view.History.Count - 1)
            throw new InvalidOperationException("Reopen the reading to review its decisions.");
        return new(view, view.ReadingEdition ?? catalog.For(row.Save), row.Save);
    }
}
