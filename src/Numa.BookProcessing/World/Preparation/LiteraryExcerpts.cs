namespace Numa.BookStudio;

// A reading can direct attention to a passage. Only the manuscript itself
// supplies words for the setting, world and chapter-choice writers.
internal sealed class LiteraryExcerpts
{
    internal sealed record Anchor(SourceParagraph Paragraph, int Order, int Offset, string Quote, string Kind, int Importance)
    {
        internal SourceSlice Excerpt(int limit)
        {
            var text = Paragraph.Text;
            if (text.Length <= limit) return new(Paragraph.Id, text);
            // Keep the entire citation even when it occurs near the end of a long PDF paragraph.
            var start = Math.Clamp(Offset - (limit - Quote.Length) / 2, 0, text.Length - limit);
            var end = start + limit;
            if (char.IsLowSurrogate(text[start])) start++;
            if (char.IsHighSurrogate(text[end - 1])) end--;
            return new(Paragraph.Id, text[start..end]);
        }

        internal string? WorldFocus => Kind switch
        {
            "place" => "location, access, travel and visible surroundings",
            "object" => "identity, placement, custody and possible uses",
            "constraint" => "resources, limits, deadlines and changes in state",
            "routine" => "daily routines, schedules and exceptions",
            "institution" => "institutions, authority and conditions of access",
            "relationship" => "current audience, who can hear, private exchanges and pressure from witnesses",
            "promise" => "speaker, recipient, actual terms, deadline and whether a commitment was accepted",
            "choice" => "physical alternatives still open now, their cost and any closing opportunity",
            "belief" => "separate reported or suspected information from visible facts and physical access",
            "motive" => "a present aim and which existing actions could credibly serve it without disclosing private thoughts",
            "revelation" => "who could perceive this now and which bystanders lack the evidence",
            _ => null
        };

        // A quotation can cross the 150-character divisions used for q-references.
        // Require the complete quote within this particular view of the paragraph.
        internal string? Reference(StudioCitations.Paragraph paragraph)
        {
            if (paragraph.Id != Paragraph.Id) return null;
            var text = string.Join(' ', paragraph.Spans.Select(s => s.Text));
            var at = text.IndexOf(Quote, StringComparison.Ordinal);
            if (at < 0) return null;
            foreach (var span in paragraph.Spans)
            {
                if (at < span.Text.Length) return span.Ref;
                at -= span.Text.Length + 1;
            }
            return null;
        }
    }

    private readonly ILookup<int, LiteraryObservation> observations;
    private readonly ILookup<StudioEvidence, StudioEvidence> earlier;

    internal LiteraryExcerpts(ImportedBook source, LiteraryReading? reading)
    {
        var candidates = reading is { Version: LiteraryAnalysis.Version, Observations: { } notes } &&
            reading.ReviewedWindows == reading.Windows && source.Sha256 == reading.SourceHash ? notes : [];
        observations = candidates.Where(o => o is { Basis: "source", Importance: >= 1 and <= 3,
                Evidence: { ParagraphId.Length: > 0, Quote.Length: > 0 and <= 240 } } &&
            !string.IsNullOrWhiteSpace(o.Evidence.Quote)).ToLookup(o => o.Chapter);
        earlier = (reading?.Reviews ?? []).Where(r => r is { Decision: "accept" or "arc", ThreadId: not null })
            .ToLookup(r => r.Later, r => r.Earlier);
    }

    internal IEnumerable<Anchor> In(ImportedChapter chapter)
    {
        if (!observations.Contains(chapter.Number)) yield break;
        var byParagraph = observations[chapter.Number].ToLookup(o => o.Evidence.ParagraphId, StringComparer.Ordinal);
        foreach (var (index, paragraph) in chapter.Paragraphs.Index())
        foreach (var observation in byParagraph[paragraph.Id])
        {
            var quote = observation.Evidence.Quote;
            var at = paragraph.Text.IndexOf(quote, StringComparison.Ordinal);
            if (at >= 0 && at == paragraph.Text.LastIndexOf(quote, StringComparison.Ordinal))
                yield return new(paragraph, index, at, quote, observation.Kind, observation.Importance);
        }
    }

    // Reserve room for different aspects of the world before filling the
    // remaining budget with more occurrences of the dominant kind.
    internal static Anchor[] World(IEnumerable<Anchor> anchors, int limit)
    {
        var ranked = anchors.Where(a => a.WorldFocus != null).OrderByDescending(a => a.Importance).ToArray();
        return ranked.DistinctBy(a => a.Kind).Concat(ranked)
            .DistinctBy(a => a.Paragraph.Id).Take(limit).ToArray();
    }

    // Keep an earlier measure in reach across a long gap. Only rank measures
    // already established for this viewpoint. Never transfer an amount, state,
    // identity or condition on the strength of the link itself.
    internal IEnumerable<CitedSituation> PriorSituations(IEnumerable<CitedSituation> established,
        IEnumerable<Anchor> anchors, StudioCitations local, IReadOnlyList<SourceSlice> section)
    {
        if (earlier.Count == 0) return established.TakeLast(16);
        var matches = anchors.Where(a => section.Any(p => p.Id == a.Paragraph.Id &&
                p.Text.Contains(a.Quote, StringComparison.Ordinal)) || local.Paragraphs.Any(p => a.Reference(p) != null))
            .SelectMany(a => earlier[new(a.Paragraph.Id, a.Quote)]).ToLookup(e => e.ParagraphId, StringComparer.Ordinal);
        if (matches.Count == 0) return established.TakeLast(16);
        var relevant = new Queue<CitedSituation>();
        var recent = new Queue<CitedSituation>();
        foreach (var measure in established)
        {
            var evidence = measure.Evidence;
            var queue = matches[evidence.ParagraphId].Any(e => e.Quote.Contains(evidence.Quote, StringComparison.Ordinal) ||
                evidence.Quote.Contains(e.Quote, StringComparison.Ordinal)) ? relevant : recent;
            queue.Enqueue(measure);
            if (queue.Count > 16) queue.Dequeue();
        }
        return recent.Concat(relevant).TakeLast(16);
    }
}
