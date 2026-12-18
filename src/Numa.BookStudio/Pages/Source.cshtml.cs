using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Numa.BookStudio.Pages;

public sealed class SourceModel(StudioWorkspace workspace) : PageModel
{
    public StudioProject Book { get; private set; } = null!;
    public ImportedChapter Chapter { get; private set; } = null!;
    public int Batch { get; private set; }
    public IActionResult OnGet(Guid id, int section = 1, int batch = 1, string? paragraph = null)
    {
        if (!System.IO.File.Exists(Path.Combine(workspace.Folder(id), "project.json"))) return NotFound();
        Book = workspace.Project(id);
        var chapters = workspace.Source(id).Chapters;
        var chapter = paragraph is null ? chapters.FirstOrDefault(c => c.Number == section)
            : chapters.FirstOrDefault(c => c.Paragraphs.Any(p => p.Id == paragraph));
        if (paragraph is not null && chapter is not null)
            batch = chapter.Paragraphs.TakeWhile(p => p.Id != paragraph).Count() / 25 + 1;
        if (chapter is null) return NotFound();
        Chapter = chapter;
        Batch = Math.Clamp(batch, 1, Math.Max(1, (chapter.Paragraphs.Count + 24) / 25));
        return Page();
    }
}
