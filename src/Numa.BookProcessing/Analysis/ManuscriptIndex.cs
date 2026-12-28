using System.Text.RegularExpressions;

namespace Numa.BookStudio;

// Retrieval only. Neither co-occurrence, a possible antecedent nor a matching
// alias can establish an identity, an event, or what a character has learned.
internal sealed partial class ManuscriptIndex
{
    private const int PostingLimit=64;
    private readonly Dictionary<string,List<int>> postings=new(StringComparer.Ordinal);
    private readonly Dictionary<string,int> positions=new(StringComparer.Ordinal);
    private readonly List<(int Chapter,SourceParagraph Text,string[] Hints)> rows=[];
    private readonly Dictionary<string,string> aliases;
    private readonly CancellationToken token;

    internal ManuscriptIndex(ImportedBook source,LiteraryReading reading,CancellationToken token,
        IEnumerable<CastProfile>? cast=null)
    {
        this.token=token;
        token.ThrowIfCancellationRequested();
        aliases=ManuscriptCast.UniqueNames(cast??[]).ToDictionary(p=>p.Key,p=>p.Value.Id,StringComparer.Ordinal);
        var multi=aliases.Keys.Where(k=>k.Contains(' ')).GroupBy(k=>k[..k.IndexOf(' ')])
            .ToDictionary(g=>g.Key,g=>g.Select(k=>k.Count(c=>c==' ')+1).Where(n=>n<=8).Distinct().ToArray());
        var observations=reading.Observations.Where(o=>o.Basis!="proposal").ToLookup(o=>o.Evidence.ParagraphId);
        foreach (var chapter in source.Chapters)
        {
            string? previous=null;
            foreach (var paragraph in chapter.Paragraphs)
            {
                token.ThrowIfCancellationRequested();
                int at=rows.Count;
                positions.Add(paragraph.Id,at);
                var hints=new HashSet<string>(StringComparer.Ordinal);
                var text=paragraph.Text;
                var words=StudioSource.Key(text).Split(' ',StringSplitOptions.RemoveEmptyEntries);
                var terms=new HashSet<string>(StringComparer.Ordinal);
                for (int i=0;i<words.Length;i++)
                {
                    var word=words[i];
                    if (aliases.TryGetValue(word,out var id)) hints.Add("@"+id);
                    if (multi.TryGetValue(word,out var lengths))
                        foreach (var length in lengths)
                            if (words.Length-i>=length && aliases.TryGetValue(string.Join(" ",words,i,length),out var person))
                                hints.Add("@"+person);
                    if (word.Length is >=3 and <=56 && terms.Add(word)) Add(word,at);
                }
                foreach (var note in observations[paragraph.Id].Take(12))
                {
                    foreach (var name in note.People.Where(n=>BookProjectImporter.ContainsPhrase(text,n)))
                    {
                        var key=StudioSource.Key(name);
                        hints.Add("@"+aliases.GetValueOrDefault(key,key));
                    }
                    // A recurring concept can have different literal wording.
                    // Summary terms select excerpts, never enter the evidence.
                    foreach (var term in Terms(note.Summary).Take(12)) hints.Add(term);
                    if (note.Kind is "promise" or "choice" or "belief" or "revelation" or "clue")
                        hints.Add("#"+note.Kind);
                }
                var actors=hints.Where(h=>h.StartsWith('@')).Take(2).ToArray();
                if (actors.Length==0 && previous!=null && Continuation().IsMatch(text))
                    hints.Add(previous);
                previous=actors is [var actor] && !text.Contains('“') && !text.Contains('"') ? actor : null;
                foreach (var hint in hints)
                    if (!terms.Contains(hint)) Add(hint,at);
                rows.Add((chapter.Number,paragraph,[..hints]));
            }
        }
        foreach (var key in postings.Keys.Where(k=>k.StartsWith('@') && postings[k].Count>PostingLimit).ToArray())
            postings[key]=[..StudioSource.Sample(postings[key],PostingLimit)];
    }

    private void Add(string key,int at)
    {
        if (!postings.TryGetValue(key,out var list)) postings.Add(key,list=[]);
        // Name mentions are sampled across the completed timeline above.
        // Common words lose their vote once they pass the posting limit.
        if (list.Count<=PostingLimit || key.StartsWith('@')) list.Add(at);
    }

    private static IEnumerable<string> Terms(string text) => StudioSource.Key(text)
        .Split(' ',StringSplitOptions.RemoveEmptyEntries).Where(t=>t.Length is >=3 and <=56);

    internal IReadOnlyList<StudioEvidence> Related(StudioEvidence anchor,int limit=4)
    {
        token.ThrowIfCancellationRequested();
        if (limit<=0 || !positions.TryGetValue(anchor.ParagraphId,out var index) ||
            !StudioSource.Short(anchor.Quote,4096) ||
            !rows[index].Text.Text.Contains(anchor.Quote,StringComparison.Ordinal)) return [];
        var scores=new Dictionary<int,(double Score,string Term)>();
        var here=rows[index];
        foreach (var key in Terms(anchor.Quote).Concat(here.Hints).Distinct().Take(96))
        {
            if (!postings.TryGetValue(key,out var list) || list.Count<2 ||
                list.Count>PostingLimit && !key.StartsWith('@')) continue;
            var weight=(key[0] switch {'@'=>2.0,'#'=>0.35,_=>1.0})/Math.Sqrt(list.Count);
            foreach (var at in list)
            {
                if (at==index || rows[at].Chapter==here.Chapter) continue;
                var old=scores.GetValueOrDefault(at);
                scores[at]=(old.Score+weight,old.Term??key);
            }
        }
        // One manuscript-local expansion. Two distinct seed passages must
        // suggest the new vocabulary. No external dictionary or model call.
        var seeds=scores.OrderByDescending(p=>p.Value.Score).Take(6).Select(p=>p.Key).ToArray();
        var bridge=seeds.SelectMany(i=>Terms(Excerpt(rows[i].Text.Text,scores[i].Term)).Distinct())
            .GroupBy(s=>s).Where(g=>g.Count()>=2 && postings.TryGetValue(g.Key,out var p) &&
                p.Count is >=3 and <=PostingLimit).OrderBy(g=>postings[g.Key].Count).Take(8);
        foreach (var term in bridge)
        foreach (var at in postings[term.Key])
        {
            if (rows[at].Chapter==here.Chapter) continue;
            var old=scores.GetValueOrDefault(at);
            scores[at]=(old.Score+0.25/Math.Sqrt(postings[term.Key].Count),old.Term??term.Key);
        }
        var ranked=scores.OrderByDescending(p=>p.Value.Score)
            .ThenByDescending(p=>Math.Abs(index-p.Key)).Select(p=>p.Key).ToArray();
        var distinct=ranked.DistinctBy(i=>rows[i].Chapter).ToArray();
        return distinct.DistinctBy(i=>i<index).Concat(distinct).Concat(ranked)
            .Distinct().Take(Math.Min(limit,12))
            .Select(i=>new StudioEvidence(rows[i].Text.Id,Excerpt(rows[i].Text.Text,scores[i].Term)))
            .Where(e=>!string.IsNullOrWhiteSpace(e.Quote)).ToArray();
    }

    internal static string Excerpt(string text,string? focus=null)
    {
        const int length=360;
        if (text.Length<=length) return text;
        int offset=focus==null ? 0 : text.IndexOf(focus,StringComparison.OrdinalIgnoreCase);
        int start=Math.Clamp(offset-(length-Math.Min(length,focus?.Length??0))/2,0,text.Length-length);
        if (char.IsLowSurrogate(text[start])) start++;
        int end=Math.Min(start+length,text.Length);
        if (char.IsHighSurrogate(text[end-1])) end--;
        return text[start..end];
    }

    [GeneratedRegex(@"^\s*(?:she|he|they|elle|il|elles|ils)\b",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase)]
    private static partial Regex Continuation();
}
