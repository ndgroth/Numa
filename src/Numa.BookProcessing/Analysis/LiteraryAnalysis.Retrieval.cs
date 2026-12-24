using System.Text.Json;

namespace Numa.BookStudio;

internal static partial class LiteraryAnalysis
{
    // Use batch-local indices so a revision that shifts paragraph IDs can reuse
    // valid analysis. Only the server can bind these back to a manuscript.
    internal sealed record Passage(int Index, int Chapter, string Quote, string Context, string Kind, string Basis,
        string Summary, IReadOnlyList<string> People, string? Observer, int Importance, bool Earlier);
    internal sealed record EvidenceBatch(Passage[] Passages, LiteraryObservation[] Items)
    {
        internal Func<StudioEvidence,string>? ExchangeAt { get; init; }
    }

    private const int EvidenceBytes = 42*1024;

    // An isolated spoken line often lacks its speaker. For the private
    // critique only, show nearby lines from the same chapter. The citations
    // and the words eligible for reader commentary remain exactly the same.
    private static Passage[] ReviewPassages(EvidenceBatch batch,Proposal proposal)
    {
        if (batch.ExchangeAt == null || !proposal.Links.Any(l => l.Behavior != null)) return batch.Passages;
        var result = batch.Passages.ToArray();
        int remaining = EvidenceBytes - JsonSerializer.SerializeToUtf8Bytes(result,JsonSerializerOptions.Web).Length;
        foreach (int index in proposal.Links.Where(l => l.Behavior != null)
            .SelectMany(l => new[] { l.To - 1,l.From - 1 }).Distinct())
        {
            var previous = result[index];
            if (previous.Context.IndexOfAny(['"','“','”','«','»','—']) < 0) continue;
            var exchange = batch.ExchangeAt(batch.Items[index].Evidence);
            int growth = JsonSerializer.SerializeToUtf8Bytes(exchange).Length -
                JsonSerializer.SerializeToUtf8Bytes(previous.Context).Length;
            if (growth <= 0 || growth > remaining) continue;
            result[index] = previous with { Context = exchange };
            remaining -= growth;
        }
        return result;
    }

    private sealed record Moment(int Order, int Offset, LiteraryObservation Item, string Context, string[] Keys);

    private static string[] Terms(LiteraryObservation item)
    {
        // Rare shared language is a retrieval signal only. Never infer identity,
        // access or a relationship from matching words or a repeated name.
        var text = StudioSource.Key(item.Evidence.Quote + " " + item.Summary);
        return text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(t => t.Length is >= 3 and <= 72)
            .Distinct(StringComparer.Ordinal).Take(40)
            .Concat(item.People.Select(n => "@" + StudioSource.Key(n))).ToArray();
    }

    internal static string Context(string text, int start, int length)
    {
        var from = Math.Max(0, start - 100);
        var end = Math.Min(text.Length, start + length + 100);
        if (char.IsLowSurrogate(text[from])) from--;
        if (end < text.Length && char.IsLowSurrogate(text[end])) end++;
        return text[from..end];
    }

    // Reviewers can see the surrounding exchange within this chapter. These
    // paragraphs never become part of a viewpoint's evidence or prompt.
    private static string Exchange(IReadOnlyList<SourceParagraph> section, int index, int offset, int length)
    {
        var paragraph = section[index].Text;
        var before = Math.Min(480,offset);
        var after = Math.Min(1150,paragraph.Length-offset-length);
        var start = offset-before;
        if (char.IsLowSurrogate(paragraph[start])) start--;
        var end = offset+length+after;
        if (end < paragraph.Length && char.IsLowSurrogate(paragraph[end])) end++;
        var text = paragraph[start..end];
        for (int i=index-1; i>=0 && before<480 && i>=index-8; i--)
        {
            var previous = section[i].Text;
            var from = Math.Max(0,previous.Length-(480-before));
            if (from>0 && char.IsLowSurrogate(previous[from])) from--;
            text = previous[from..] + "\n" + text;
            before += previous.Length;
        }
        for (int i=index+1; i<section.Count && after<1150 && i<=index+8; i++)
        {
            var next = section[i].Text;
            var take = Math.Min(next.Length,1150-after);
            if (take>0 && char.IsHighSurrogate(next[take-1])) take--;
            text += "\n" + next[..take];
            after += next.Length;
        }
        return text;
    }

    internal static IEnumerable<EvidenceBatch> Batches(ImportedBook source, LiteraryReading reading, CancellationToken token)
    {
        var paragraphs = source.Chapters.SelectMany(c => c.Paragraphs.Select((p,i) => (p.Id,p.Text,c.Paragraphs,Index:i)))
            .Select((p,i) => (p.Id,p.Text,p.Paragraphs,p.Index,Order:i)).ToDictionary(p => p.Id,StringComparer.Ordinal);
        string ExchangeAt(StudioEvidence citation)
        {
            var p = paragraphs[citation.ParagraphId];
            return Exchange(p.Paragraphs,p.Index,p.Text.IndexOf(citation.Quote,StringComparison.Ordinal),citation.Quote.Length);
        }
        var evidence = reading.Observations.Select(o =>
        {
            token.ThrowIfCancellationRequested();
            var p = paragraphs[o.Evidence.ParagraphId];
            var offset = p.Text.IndexOf(o.Evidence.Quote, StringComparison.Ordinal);
            return new Moment(p.Order, offset, o, Context(p.Text,offset,o.Evidence.Quote.Length), Terms(o));
        }).OrderBy(m => m.Order).ThenBy(m => m.Offset).ToArray();

        // Each observation is focal once. A compact index of earlier evidence keeps
        // a long-dormant clue eligible alongside recent activity in a large cast.
        var postings = new Dictionary<string, List<Moment>>(StringComparer.Ordinal);
        var importance = new List<Moment>();
        var recent = new Queue<Moment>();
        for (int first = 0; first < evidence.Length;)
        {
            token.ThrowIfCancellationRequested();
            int count = Math.Min(24, evidence.Length-first);
            EvidenceBatch batch;
            while (true)
            {
                var current = evidence[first..(first+count)];
                var score = new Dictionary<Moment,double>();
                foreach (var key in current.SelectMany(m => m.Keys).Distinct(StringComparer.Ordinal))
                {
                    if (!postings.TryGetValue(key,out var matches)) continue;
                    var weight = (key[0]=='@' ? 1.5 : 1.0) / Math.Sqrt(matches.Count);
                    foreach (var match in matches.Count <= 32 ? matches : matches.Take(8).Concat(matches.TakeLast(24)))
                        score[match] = score.GetValueOrDefault(match) + weight * match.Item.Importance;
                }
                var earlier = score.OrderByDescending(pair => pair.Value).Select(pair => pair.Key).Take(10)
                    .Concat(importance.Take(1)).Concat(importance.TakeLast(2)).Concat(recent).Distinct().ToList();
                while (true)
                {
                    var all = earlier.OrderBy(m => m.Order).ThenBy(m => m.Offset).Concat(current).ToArray();
                    var passages = all.Select((m,i) => new Passage(i+1, m.Item.Chapter, m.Item.Evidence.Quote,
                        m.Context, m.Item.Kind, m.Item.Basis, m.Item.Summary, m.Item.People, m.Item.Observer,
                        m.Item.Importance, i < earlier.Count)).ToArray();
                    batch = new(passages, all.Select(m => m.Item).ToArray()) { ExchangeAt=ExchangeAt };
                    // Also leave room for proposed choices, critique and revision.
                    if (JsonSerializer.SerializeToUtf8Bytes(passages, JsonSerializerOptions.Web).Length <= EvidenceBytes) break;
                    if (earlier.Count <= 1) { batch = new([],[]); break; }
                    earlier.RemoveRange((earlier.Count+1)/2, earlier.Count/2);
                }
                if (batch.Items.Length > 0) break;
                if (count == 1) throw new InvalidDataException("A single literary observation exceeds the evidence budget.");
                count = (count + 1)/2;
            }
            yield return batch;
            foreach (var m in evidence[first..(first+count)])
            {
                foreach (var key in m.Keys)
                {
                    if (!postings.TryGetValue(key,out var matches)) postings[key] = matches = [];
                    matches.Add(m);
                }
                if (m.Item.Importance == 3) importance.Add(m);
                recent.Enqueue(m);
                if (recent.Count > 3) recent.Dequeue();
            }
            first += count;
        }
    }
}
