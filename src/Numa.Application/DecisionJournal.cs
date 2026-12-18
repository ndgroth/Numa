using Numa.Core;

namespace Numa.Web.Services;

public sealed record DecisionLink(int Turn, string Title);

public sealed record PastDecision(int Turn, string Title, int Chapter, string? Viewpoint, int? Minutes,
    IReadOnlyList<string> OtherSuggestions, IReadOnlyList<DecisionLink> Consequences)
{
    public int RestartTurn => Turn - 1;
}

// One private journal tab over an already loaded reading. Walk backwards so
// all later links are known when their originating choice comes into view.
// The journal never resolves historical actions against the present scene.
public sealed class DecisionJournal
{
    private const int BatchSize = 64;
    private readonly ReadingView view;
    private readonly BookEdition book;
    private readonly SavedRun save;
    private readonly List<PastDecision> decisions = [];
    private readonly Dictionary<int, List<DecisionLink>> effects = [];
    private int next;
    public bool HasOlder => next > 0;

    internal DecisionJournal(ReadingView view, BookEdition book, SavedRun save)
    {
        this.view = view;
        this.book = book;
        this.save = save;
        next = view.History.Count - 1;
        LoadOlder();
    }

    public void LoadOlder()
    {
        int stop = Math.Max(0, next - BatchSize);
        while (next > stop)
        {
            int index = next--;
            var before = save.Moments[index - 1];
            var moment = save.Moments[index];
            if (book.FindScene(before.SceneId) is not { } origin || PovChoices.IsPicker(book, origin) ||
                moment.ViewpointId != origin.ViewpointId ||
                book.FindScene(moment.SceneId)?.ViewpointId != origin.ViewpointId ||
                PassageLayout.IncomingTurn(save.State, index, save.State.Revision) is not { } turn ||
                turn.Revision != index || turn.FromSceneId != origin.Id || turn.SceneId != moment.SceneId)
                continue;

            var card = view.History[index];
            if (card.EarlierChoiceTurn is int cause && cause > 0 && cause < index)
            {
                if (!effects.TryGetValue(cause, out var links)) effects[cause] = links = [];
                links.Add(new(index, card.Title));
            }
            if (!ReadingContext.IsDecision(book, origin, before, moment, turn)) continue;
            // Use the time actually spent, including interruptions. An older
            // save with a clock reset cannot establish a duration.
            int? elapsed = before.Minute >= 0 && moment.Minute >= before.Minute ? moment.Minute - before.Minute : null;
            decisions.Add(new(index, card.Title, card.Chapter, card.Viewpoint, elapsed,
                Alternatives(origin, before, turn), effects.Remove(index, out var later)
                    ? later.AsEnumerable().Reverse().ToArray() : []));
        }
    }

    private static string[] Alternatives(Scene origin, Moment before, Turn turn)
    {
        // A marker can have different choices from the stored end-of-chapter
        // menu. Never recover an unpublished alternative from the full book.
        if (before.ReadThrough != null || before.Detour != null || origin.Interventions.Count > 0 ||
            before.Menu is not { Count: > 0 and <= StoryEngine.MaximumSuggestions } menu ||
            turn.Offered is not { Count: > 0 and <= StoryEngine.MaximumSuggestions } offered) return [];
        var chosen = ActionTiming.SelectedActionId(turn);
        return menu.Where(c => c.Id != chosen && c.Label != turn.Label && !string.IsNullOrWhiteSpace(c.Label) &&
                offered.Contains(c.Id, StringComparer.Ordinal) &&
                !origin.Actions.Any(a => a.Id == c.Id && ReadingControls.Utility(a)))
            .Select(c => c.Label).Distinct(StringComparer.Ordinal).ToArray();
    }

    public IEnumerable<PastDecision> Search(string query, bool withConsequences = false)
    {
        var term = query.Trim();
        bool Match(string? label) => label?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;
        return decisions.Where(d => (!withConsequences || d.Consequences.Count > 0) &&
            (term.Length == 0 || Match(d.Title) || Match(d.Viewpoint) || Match(view.ChapterLabel(d.Chapter)) ||
             d.OtherSuggestions.Any(Match) || d.Consequences.Any(link => Match(link.Title))));
    }
}

public sealed partial class ReaderLibrary
{
    public DecisionJournal ReviewDecisions(ReadingView view)
    {
        if (view.Snapshot is not { } row || row.Revision != view.Revision || row.Save.State.Id != view.Id ||
            row.Save.Moments.Count != view.History.Count || row.Save.State.Revision != view.History.Count - 1)
            throw new InvalidOperationException("Reopen the reading to review its decisions.");
        return new(view, catalog.For(row.Save).Book, row.Save);
    }
}
