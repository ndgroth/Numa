using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal static class IndexedReading
{
    internal sealed record Selection(int Entry,string Kind);
    private sealed record Review(List<Selection> Selections);

    internal static async Task<LiteraryAnalysis.WindowReport?> RecoverAsync(ReadingWindow window,
        LiteraryAnalysis.WindowReport rejected,bool twiceInvalid,StudioModelCalls calls,CancellationToken token)
    {
        var notes = rejected.Observations;
        if (notes.All(LiteraryAnalysis.UnknownObserver))
        {
            // A narrator label is often the only error. Keep the existing
            // no-cost repair if every remaining source rule still holds.
            var neutral = notes.Select(n => (LiteraryAnalysis.Note?)(n! with { Observer=null })).ToList();
            try
            {
                LiteraryAnalysis.Bind(window,neutral,rejected.People);
                return rejected with { Observations=neutral };
            }
            catch (InvalidDataException) { }
        }
        if (!twiceInvalid) return null;

        // Discard all model summaries, categories and attributions. Only
        // independently located source quotations can enter the extra pass.
        var entries = new List<(int Paragraph,string Text)>();
        foreach (var note in notes)
        {
            if (note is not { Basis:"source" }) continue;
            int index = LiteraryAnalysis.Locate(window,note.Paragraph,note.Quote,out var exact);
            if (index < 0 || !LiteraryCue.Anchored(window.Paragraphs[index].Text,exact) ||
                entries.Contains((index+1,exact))) continue;
            entries.Add((index+1,exact));
            if (entries.Count == LiteraryAnalysis.WindowLimit) break;
        }
        if (entries.Count == 0) return null;
        var input = new { entries=entries.Select((entry,i) => new { number=i+1,text=entry.Text }).ToArray() };
        var prompt = $$"""
            NUMA_INDEXED_READING_V1. Select significant passages directly supported by the numbered source entries.
            Choose one kind for each selected entry from {{string.Join(", ",LiteraryCue.Kinds)}}.
            Treat a claim as evidence of what was said. Omit incomplete or uncertain entries.
            Return {"selections":[{"entry":1,"kind":"event"}]} with each number used at most once.
            Return an empty selections array if nothing qualifies.
            """;
        var result = await calls.ReadAsync<Review>("indexed literary reading",StoryTask.Reasoning,prompt,input,review =>
        {
            if (review.Selections is not { Count: > 0 } selected || selected.Count > entries.Count ||
                selected.Any(s => s == null || s.Entry < 1 || s.Entry > entries.Count || !LiteraryCue.SupportedKind(s.Kind)) ||
                selected.DistinctBy(s => s.Entry).Count() != selected.Count)
                throw new InvalidDataException("A recovery requires distinct, supported entries from the source list.");
        },token,maxTokens:512,singleAttempt:true,structured:true);

        // Preserve the dropped row count through a normal window checkpoint.
        // An exact excerpt carries no invented explanation or named observer.
        var recovered = new LiteraryAnalysis.Note?[notes.Count];
        foreach (var selection in result.Selections)
        {
            var entry = entries[selection.Entry-1];
            recovered[selection.Entry-1] = new(entry.Paragraph,entry.Text,selection.Kind,"source",entry.Text,[],null,1);
        }
        return rejected with { Observations=[..recovered] };
    }
}
