using Numa.Web.Services;

namespace Numa.BookStudio;

internal static partial class LiteraryAnalysis
{
    private sealed record Reference(int Chapter, string Quote, string Context);
    private sealed record Comparison(Reference Earlier, Reference Later);
    private sealed record ComparisonReport(string Relation, string Interpretation);
    private sealed record Assessment(bool Supported, string Reason);

    private static IEnumerable<(RecurringPassages.Pair Pair, Comparison Input)> Comparisons(ImportedBook source,
        IReadOnlyList<RecurringPassages.Pair> pairs)
    {
        if (pairs.Count == 0) yield break;
        var positions = source.Chapters.SelectMany(c => c.Paragraphs.Select((p,i) => (p.Id,p.Text,c.Paragraphs,Index:i)))
            .ToDictionary(p => p.Id, StringComparer.Ordinal);
        Reference Cite(LiteraryObservation o)
        {
            var p = positions[o.Evidence.ParagraphId];
            var quote = o.Evidence.Quote;
            var at = p.Text.IndexOf(quote,StringComparison.Ordinal);
            return new(o.Chapter,quote,Exchange(p.Paragraphs,p.Index,at,quote.Length));
        }
        // Isolate each exchange. Nearby unrelated speakers in a different pair
        // cannot supply missing identities or change the reviewer’s judgment.
        foreach (var p in pairs) yield return (p,new(Cite(p.First),Cite(p.Last)));
    }

    private static async Task CompareAsync(Comparison input, RecurringPassages.Pair pair,
        StudioModelCalls writer, StudioModelCalls reviewer, List<DevelopmentReview> findings, CancellationToken token)
    {
        var report = await writer.ReadAsync<ComparisonReport>("recurring evidence",StoryTask.Reasoning,ComparisonPrompt,
            input, result =>
            {
                if (!Relation(result.Relation) || !StudioSource.Short(result.Interpretation,320))
                    throw new InvalidDataException("Use a supported relation and an explanation of 320 characters or fewer.");
            },token,maxTokens:550);
        if (report.Relation == "unresolved") return;
        var review = await reviewer.ReadAsync<Assessment>("recurring evidence review",StoryTask.Reasoning,ComparisonCritique,
            new { input.Earlier,input.Later,report.Relation,report.Interpretation }, result =>
            {
                if (!StudioSource.Short(result.Reason,240))
                    throw new InvalidDataException("Give a reason of 240 characters or fewer.");
            },token,maxTokens:450);
        // Word matches get an editorial note, never a playable arc or character knowledge.
        findings.Add(new(null,review.Supported ? "compare" : "withhold", review.Reason,
            pair.First.Evidence,pair.Last.Evidence,report.Relation,report.Interpretation));
    }
}
