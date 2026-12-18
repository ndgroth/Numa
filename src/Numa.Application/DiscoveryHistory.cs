namespace Numa.Web.Services;

public enum DiscoveryKind { Learned, Firsthand, Report, ToAnswer, AwaitingReply, Overheard, Change, Connection, Observation }

public sealed record Discovery(DiscoveryKind Kind, string Text, RecordedVisit? Visit,
    string? Person = null, string? Topic = null, bool Conflict = false, bool Stale = false);

// Each visit belongs to the current viewpoint. A character can know a fact
// without having a visit on this path which explains where it came from.
public sealed class DiscoveryHistory
{
    private readonly ReadingView view;
    private readonly int segment, seenThrough;
    private readonly Discovery[] entries;

    public DiscoveryHistory(ReadingView view, int segment, int seenThrough)
    {
        this.view = view;
        this.segment = segment;
        this.seenThrough = seenThrough;
        if (view.Personas.Count != 0 || segment < 0 || segment >= Math.Max(1, view.SourceSegments.Count) ||
            view.SourceSegments.ElementAtOrDefault(segment)?.AfterParagraph != null ||
            view.Notes?.Value is not { } notes)
        {
            entries = [];
            return;
        }

        var visits = notes.Visits.ToDictionary(v => v.Turn);
        var rows = new List<Discovery>();
        foreach (var (account, turn) in notes.Accounts)
            rows.Add(new(account.Direct ? DiscoveryKind.Firsthand : DiscoveryKind.Report, account.Text,
                visits.GetValueOrDefault(turn), account.Speaker, account.Topic, account.Conflict, account.Stale));
        AddNotes(DiscoveryKind.ToAnswer, notes.ToAnswer);
        AddNotes(DiscoveryKind.AwaitingReply, notes.AwaitingReply);
        AddNotes(DiscoveryKind.Overheard, notes.Overheard);
        AddNotes(DiscoveryKind.Learned, notes.Discoveries);
        var present = rows.Select(r => r.Text).ToHashSet(StringComparer.Ordinal);
        AddSummary(DiscoveryKind.Change, view.Plans?.Causes ?? []);
        AddSummary(DiscoveryKind.Connection, view.Plans?.Connections ?? []);
        AddSummary(DiscoveryKind.Observation, notes.OtherObservations);
        entries = rows.OrderByDescending(row => row.Visit?.Turn).ToArray();

        void AddNotes(DiscoveryKind kind, IReadOnlyList<ReadingNote> list)
        {
            foreach (var note in list)
                rows.Add(new(kind, note.Text, visits.GetValueOrDefault(note.Turn), note.Person));
        }

        void AddSummary(DiscoveryKind kind, IReadOnlyList<string> lines)
        {
            foreach (var text in lines)
                if (present.Add(text)) rows.Add(new(kind, text, null));
        }
    }

    public IEnumerable<Discovery> Search(string query, DiscoveryKind? kind = null, bool conflicts = false, bool stale = false)
    {
        var term = query.Trim();
        bool Match(string? text) => text?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;
        return entries.Where(e => (kind == null || e.Kind == kind) && (!conflicts || e.Conflict) &&
            (!stale || e.Stale) && (term.Length == 0 || Match(e.Text) || Match(e.Topic) ||
                Match(e.Person) || Match(e.Visit?.Location)));
    }

    // Load only the requested visit, and only when expanded. HistoryCard.Text
    // may include hidden transitions and unseen words on the current page.
    public IReadOnlyList<PassageBlock> Passage(Discovery entry) =>
        entry.Visit is { } visit && Array.Exists(entries, item => ReferenceEquals(item, entry))
            ? ReadingPaths.SeenPassage(view, visit.Turn, segment, seenThrough) : [];
}
