using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

// The page draft lives only for the open dialog. Editing a saved note or
// annotating an earlier passage uses a separate draft with a fixed anchor.
internal sealed class PersonalNoteEditor
{
    internal sealed class Draft
    {
        public PersonalMarkKind Kind { get; set; }
        public string Subject { get; set; } = "";
        public string Body { get; set; } = "";
        public int AnchorIndex { get; set; }
    }

    private Draft page = new();
    public Draft Active { get; private set; }
    public PersonalMark? Target { get; private set; }
    public bool FromSearch { get; private set; }
    public bool Editing => Target != null && !FromSearch;

    public PersonalNoteEditor() => Active = page;

    public void Reset(bool selection)
    {
        page = new() { Kind = selection ? PersonalMarkKind.Highlight : PersonalMarkKind.Note };
        Finish();
    }

    public void Begin(PersonalMark mark)
    {
        Target = mark;
        FromSearch = false;
        Active = new() { Kind = mark.Kind, Body = mark.Body, Subject = mark.Subject };
    }

    public void Annotate(PassageMatch hit)
    {
        Begin(new(Guid.NewGuid(), hit.Turn, hit.Start, hit.End, PersonalMarkKind.Note, "", ""));
        FromSearch = true;
    }

    public void Finish()
    {
        Target = null;
        FromSearch = false;
        Active = page;
    }

    public PersonalMark Create(IReadOnlyList<ReadingExcerpt> anchors)
    {
        if (Target is { } mark)
            return mark with { Kind = Editing ? mark.Kind : Active.Kind, Subject = Active.Subject, Body = Active.Body };
        var anchor = anchors[page.AnchorIndex];
        return new(Guid.NewGuid(), anchor.Turn, anchor.Start, anchor.End, page.Kind, page.Subject, page.Body);
    }
}

internal sealed record SavedNotesPage(int Offset, IReadOnlyList<PersonalMark> Marks)
{
    // Editing a note can remove it from the search or move it to the front.
    // Only refetch the previous page when the current one became empty.
    public static async Task<SavedNotesPage> ReadAsync(int offset, Func<int, Task<IReadOnlyList<PersonalMark>>> fetch)
    {
        var rows = await fetch(offset);
        if (rows.Count == 0 && offset > 0)
        {
            offset = Math.Max(0, offset - ReaderLibrary.MarksPerPage);
            rows = await fetch(offset);
        }
        return new(offset, rows);
    }
}
