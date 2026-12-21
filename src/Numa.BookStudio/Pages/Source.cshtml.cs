using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Numa.Web.Services;

namespace Numa.BookStudio.Pages;

[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class SourceModel(StudioWorkspace workspace) : PageModel
{
    internal const int PageSize = 25;
    internal const int QueryLimit = 160;
    internal const int ChapterMenuLimit = 200;
    private const int MarkLimit = 64;
    internal sealed record Destination(int Section, int Batch, string Label);
    internal sealed record Excerpt(int Chapter, string Title, string Id, string Before, string Match, string After);

    public StudioProject Book { get; private set; } = null!;
    public ImportedChapter Chapter { get; private set; } = null!;
    public IReadOnlyList<ImportedChapter> Chapters { get; private set; } = [];
    public int Batch { get; private set; }
    public int Batches { get; private set; }
    public string Query { get; private set; } = "";
    public int? SearchChapter { get; private set; }
    public int? ReturnPage { get; private set; }
    public bool Searching => Query.Length > 0 && ReturnPage == null;
    public int Matches { get; private set; }
    internal IReadOnlyList<Excerpt> Results { get; private set; } = [];
    internal Destination? Previous { get; private set; }
    internal Destination? Next { get; private set; }

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken token, int section = 1, int batch = 1,
        string? paragraph = null, string? q = null, int? chapter = null, int? returnPage = null)
    {
        if (!ModelState.IsValid || q?.Length > QueryLimit || chapter <= 0 || returnPage <= 0) return BadRequest();
        if (await workspace.ReadReviewAsync(id, token, includeDraft: false) is not { } review) return NotFound();
        Book = review.Project;
        Chapters = review.Source.Chapters;
        Query = q?.Trim() ?? "";
        if (chapter != null && !Chapters.Any(c => c.Number == chapter)) return NotFound();
        SearchChapter = chapter;
        // A citation always wins over section and page numbers in a referring URL.
        var index = 0;
        for (; index < Chapters.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var candidate = Chapters[index];
            if (paragraph == null)
            {
                if (candidate.Number == section) break;
                continue;
            }
            var offset = candidate.Paragraphs.TakeWhile(p => p.Id != paragraph).Count();
            if (offset == candidate.Paragraphs.Count) continue;
            batch = offset / PageSize + 1;
            returnPage ??= 1;
            break;
        }
        if (index == Chapters.Count) return NotFound();
        Chapter = Chapters[index];
        ReturnPage = Query.Length > 0 ? returnPage : null;
        if (Searching)
        {
            Search(Math.Max(1, batch), token);
            return Page();
        }

        Batches = PageCount(Chapter.Paragraphs.Count);
        Batch = Math.Clamp(batch, 1, Batches);
        if (Batch > 1) Previous = new(Chapter.Number, Batch - 1, "Previous paragraphs");
        else if (index > 0)
        {
            var prior = Chapters[index - 1];
            Previous = new(prior.Number, PageCount(prior.Paragraphs.Count), "Previous chapter");
        }
        if (Batch < Batches) Next = new(Chapter.Number, Batch + 1, "Next paragraphs");
        else if (index + 1 < Chapters.Count) Next = new(Chapters[index + 1].Number, 1, "Next chapter");
        return Page();
    }

    private static int PageCount(int count) => Math.Max(1, (count + PageSize - 1) / PageSize);

    // Imported Markdown headings and runs of whitespace inside a match can be arbitrarily long.
    internal static string Preview(string value)
    {
        const int limit = 240;
        if (value.Length <= limit) return value;
        // A run of spaces can exceed the excerpt limit by itself. Keep both
        // ends of the phrase visible while leaving the source text untouched.
        value = System.Text.RegularExpressions.Regex.Replace(value, @"\s+", " ");
        if (value.Length <= limit) return value;
        int end = char.IsLowSurrogate(value[limit]) ? limit - 1 : limit;
        return value[..end] + "…";
    }

    internal IEnumerable<(string Text, bool Match)> Highlight(string text)
    {
        int offset = 0;
        if (Query.Length > 0 && (SearchChapter == null || SearchChapter == Chapter.Number))
        {
            foreach (var (start, end) in PassageSearch.MatchSpans(text, Query).Take(MarkLimit))
            {
                if (start > offset) yield return (text[offset..start], false);
                yield return (text[start..end], true);
                offset = end;
            }
        }
        if (offset < text.Length) yield return (text[offset..], false);
    }

    private void Search(int requested, CancellationToken token)
    {
        // Count matching paragraphs once. Keep only the requested window,
        // or the last one if an old results URL points beyond the end.
        var hits = new List<(ImportedChapter Chapter, SourceParagraph Paragraph, int Start, int End)>(PageSize);
        foreach (var chapter in Chapters)
        {
            if (SearchChapter != null && chapter.Number != SearchChapter) continue;
            foreach (var paragraph in chapter.Paragraphs)
            {
                token.ThrowIfCancellationRequested();
                var (start, end) = PassageSearch.MatchSpans(paragraph.Text, Query).FirstOrDefault();
                if (end == 0) continue;
                if (Matches / PageSize < requested)
                {
                    if (hits.Count == PageSize) hits.Clear();
                    hits.Add((chapter, paragraph, start, end));
                }
                Matches++;
            }
        }
        Batches = PageCount(Matches);
        Batch = Math.Min(requested, Batches);
        Results = hits.Select(hit =>
        {
            var text = hit.Paragraph.Text;
            var left = Math.Max(0, hit.Start - 72);
            var right = Math.Min(text.Length, hit.End + 72);
            if (left > 0 && char.IsLowSurrogate(text[left])) left--;
            if (right < text.Length && char.IsLowSurrogate(text[right])) right++;
            return new Excerpt(hit.Chapter.Number, Preview(hit.Chapter.Title), hit.Paragraph.Id,
                (left > 0 ? "…" : "") + text[left..hit.Start], Preview(text[hit.Start..hit.End]),
                text[hit.End..right] + (right < text.Length ? "…" : ""));
        }).ToArray();
    }
}
