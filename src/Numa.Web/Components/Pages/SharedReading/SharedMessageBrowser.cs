using Numa.Core;
using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

// SharedLibrary has already enforced hearing and seat history. Only use
// the lines delivered to this reader, in their original sending order.
internal sealed class SharedMessageBrowser
{
    internal const int PageSize = 20;
    internal const int QueryLimit = 100;
    private SharedView reading;
    private readonly bool speaking;
    private SharedLine[] channel = [];
    private SharedLine[] matches = [];
    private int end;
    private int Start => Math.Max(0, end - PageSize);

    public SharedMessageBrowser(SharedView view, bool speaking)
    {
        this.speaking = speaking;
        reading = view;
        Load(view);
    }

    public int? Speaker { get; set; }
    public bool Mine { get; set; }
    public bool CurrentScene { get; set; }
    public string Query { get; set; } = "";
    public bool Filtered => Speaker.HasValue || Mine || CurrentScene || Query.Length != 0;
    public int[] Speakers { get; private set; } = [];
    public int Count => matches.Length;
    public int First => Count == 0 ? 0 : Start + 1;
    public int Last => end;
    public bool HasOlder => Start > 0;
    public bool HasNewer => end < Count;
    public IEnumerable<SharedLine> Visible => matches.Skip(Start).Take(end - Start);

    public void Refresh(SharedView view)
    {
        if (ReferenceEquals(reading, view)) return;
        // Keep the last displayed message in place when another person
        // sends a line while this reader is browsing older messages.
        Guid? anchor = HasNewer ? matches[end - 1].Id : null;
        Load(view);
        if (anchor is Guid id)
        {
            var index = Array.FindIndex(matches, m => m.Id == id);
            if (index >= 0) end = index + 1;
        }
    }

    private void Load(SharedView view)
    {
        reading = view;
        channel = view.Lines.Where(m => m.InCharacter == speaking).ToArray();
        Speakers = channel.Select(m => m.Seat).Distinct()
            .OrderBy(seat => view.Book.Roles[seat], StringComparer.CurrentCultureIgnoreCase).ToArray();
        Filter();
    }

    public void Filter()
    {
        var term = Query.Trim();
        matches = term.Length > QueryLimit ? [] : channel.Where(line =>
            (Speaker == null || line.Seat == Speaker) &&
            (!Mine || reading.IsMine(line)) &&
            (!CurrentScene || line.Section == reading.Section) &&
            (term.Length == 0 || PassageSearch.MatchSpans(line.Text, term).Any())).ToArray();
        Latest();
    }

    public void Clear()
    {
        Query = "";
        Speaker = null;
        Mine = CurrentScene = false;
        Filter();
    }

    public void Older() { if (HasOlder) end = Start; }
    public void Newer() => end = Math.Min(Count, end + PageSize);
    public void Latest() => end = Count;
}
