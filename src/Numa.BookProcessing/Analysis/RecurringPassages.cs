namespace Numa.BookStudio;

// A second way to locate evidence when a model ignored an early sentence or a
// brief reply. Repeated wording nominates a pair for criticism. It proves nothing
// about the identity, motivation or knowledge of anyone in the two scenes.
internal static class RecurringPassages
{
    internal sealed record Pair(LiteraryObservation First, LiteraryObservation Last);
    private sealed record Excerpt(int Chapter, StudioEvidence Evidence, string[] Terms);
    private sealed record Match(int First, int Last, double Score);

    internal const int Limit = 16;
    internal static IReadOnlyList<Pair> Find(ImportedBook source, CancellationToken token,
        IReadOnlyList<LiteraryObservation>? observations = null)
    {
        if (source.Chapters.Count < 2) return [];
        var known = (observations ?? []).ToLookup(o => o.Evidence.ParagraphId, StringComparer.Ordinal);
        const int postingLimit = 32;
        var all = new List<Excerpt>();
        var index = new Dictionary<string,List<int>>(StringComparer.Ordinal);
        foreach (var window in StudioSource.Windows(source))
        {
            token.ThrowIfCancellationRequested();
            var citations = new StudioCitations(window.Paragraphs);
            foreach (var paragraph in citations.Paragraphs)
            foreach (var span in paragraph.Spans)
            {
                var terms = StudioSource.Key(span.Text).Split(' ',StringSplitOptions.RemoveEmptyEntries)
                    .Where(s => s.Length is >= 4 and <= 56).Distinct(StringComparer.Ordinal).ToArray();
                if (terms.Length < 2) continue;
                foreach (var word in terms)
                {
                    if (!index.TryGetValue(word,out var occurrences)) index[word] = occurrences = [];
                    if (occurrences.Count <= postingLimit) occurrences.Add(all.Count);
                }
                all.Add(new(window.Chapter,new(paragraph.Id,span.Text),terms));
            }
        }
        // A short answer and its explanation often lie on opposite sides of a
        // paragraph break. Look for corroborating vocabulary nearby, retaining
        // the exact span that triggered retrieval as the anchor.
        var nearby = new HashSet<string>[all.Count];
        for (int i=0; i<all.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            nearby[i] = new(StringComparer.Ordinal);
            for (var j=Math.Max(0,i-12); j<Math.Min(i+13,all.Count); j++)
                if (all[j].Chapter == all[i].Chapter)
                    foreach (var t in all[j].Terms)
                        if (index[t].Count is >1 and <= postingLimit) nearby[i].Add(t);
        }
        var best = new List<Match>();
        var scores = new Dictionary<int,double>();
        for (var i = 0; i < all.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            scores.Clear();
            foreach (var term in all[i].Terms)
            {
                var matches = index[term];
                if (matches.Count is < 2 or > postingLimit) continue;
                foreach (var j in matches)
                {
                    if (j >= i) break;
                    if (all[j].Chapter == all[i].Chapter || all[j].Evidence.Quote == all[i].Evidence.Quote) continue;
                    scores[j] = scores.GetValueOrDefault(j) + 1.0 / Math.Sqrt(matches.Count);
                }
            }
            Match? bestHere=null;
            foreach (var (j,score) in scores)
            {
                var previous = known[all[j].Evidence.ParagraphId];
                var later = known[all[i].Evidence.ParagraphId];
                if (previous.Any() && later.Any()) continue;
                var support = nearby[i].Count(nearby[j].Contains);
                if (support < 2) continue;
                var distance = Math.Abs(all[i].Chapter-all[j].Chapter);
                var brevity = Math.Min(4,150.0 / Math.Max(1,all[i].Evidence.Quote.Length));
                var significant = previous.Concat(later).Any(o => o.Importance == 3 &&
                    o.Kind is "clue" or "promise" or "revelation" or "belief");
                var rank = Math.Min(3, support) * (1+score) * brevity * Math.Log2(2+distance) * (significant ? 3 : 1);
                if (bestHere == null || rank > bestHere.Score) bestHere = new(j,i,rank);
            }
            if (bestHere != null) best.Add(bestHere);
        }
        var pairs = new List<Pair>();
        var seen = new HashSet<string>();
        var limit = Math.Clamp(source.Chapters.Count / 2,4,Limit);
        foreach (var match in best.OrderByDescending(m => m.Score)
            .GroupBy(m => all[m.Last].Chapter).SelectMany(g => g.Take(4)).OrderByDescending(m => m.Score))
        {
            var a = all[match.First];
            var b = all[match.Last];
            if (seen.Contains(a.Evidence.ParagraphId) || seen.Contains(b.Evidence.ParagraphId)) continue;
            pairs.Add(new(Anchor(a),Anchor(b)));
            seen.Add(a.Evidence.ParagraphId);
            seen.Add(b.Evidence.ParagraphId);
            if (pairs.Count == limit) break;
        }
        return pairs;

        static LiteraryObservation Anchor(Excerpt e) => new(e.Chapter,e.Evidence,"clue","source",e.Evidence.Quote,[],null,2);
    }
}
