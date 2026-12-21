using Numa.Core;
using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

// Only the reader's own projected history, earlier pages and pins can
// enter this search. Live choices, chat and the book itself stay outside.
internal sealed class SharedHistoryBrowser
{
    internal const int BatchSize = 6;
    internal const int QueryLimit = 160;
    private readonly SharedJournalEntry[] entries;
    private readonly SharedJournalEntry? earlier;
    private Row[] matches = [];

    public SharedHistoryBrowser(SharedView reading, bool saved, string query = "", bool choicesOnly = false)
    {
        if (saved) entries = reading.Memories;
        else
        {
            if (reading.EarlierPages.Length > 0)
                earlier = new(reading.Title, reading.EarlierPages, null) { FirstPage = new(reading.Seat, reading.Section, 0) };
            entries = earlier is null ? [.. reading.History.Reverse()] : [earlier, .. reading.History.Reverse()];
        }
        HasChoices = entries.Any(e => e.Choice != null);
        Filter(query, choicesOnly);
    }

    public bool HasChoices { get; }
    public int Total => entries.Length;
    public int Count => matches.Length;
    public int Batch { get; private set; }
    public int Batches => Math.Max(1, (Count + BatchSize - 1) / BatchSize);
    public IEnumerable<Row> Visible => matches.Skip(Batch * BatchSize).Take(BatchSize);
    public string Query { get; private set; } = "";
    public bool ChoicesOnly { get; private set; }

    public void Filter(string query, bool choicesOnly)
    {
        Query = query.Trim();
        ChoicesOnly = choicesOnly && HasChoices;
        Batch = 0;
        matches = Query.Length > QueryLimit ? [] : entries
            .Where(e => !ChoicesOnly || e.Choice != null)
            .Select(e => new Row(e, ReferenceEquals(e, earlier), Query))
            .Where(row => row.Matches).ToArray();
    }

    public void Move(int batch) => Batch = Math.Clamp(batch, 0, Batches - 1);

    internal sealed class Row
    {
        public Row(SharedJournalEntry entry, bool earlier, string query)
        {
            Entry = entry;
            Earlier = earlier;
            bool Found(string? text) => text != null && PassageSearch.MatchSpans(text, query).Any();
            Hits = query.Length == 0 ? [] : Enumerable.Range(0, entry.Pages.Length).Where(i => Found(entry.Pages[i])).ToArray();
            Matches = entry.Pages.Length > 0 && (query.Length == 0 || Hits.Length > 0 || Found(entry.Title) || Found(entry.Choice));
            Page = Hits.Length > 0 ? Hits[0] : earlier ? entry.Pages.Length - 1 : 0;
        }

        public SharedJournalEntry Entry { get; }
        public bool Earlier { get; }
        public bool Matches { get; }
        public int[] Hits { get; }
        public int Page { get; private set; }
        public SharedPage? Target => Entry.FirstPage is { } first ? first with { Page = first.Page + Page } : null;
        public void Move(int page) => Page = Math.Clamp(page, 0, Entry.Pages.Length - 1);
        public void NextHit()
        {
            if (Hits.Length > 0) Page = Hits.FirstOrDefault(i => i > Page, Hits[0]);
        }
    }
}
