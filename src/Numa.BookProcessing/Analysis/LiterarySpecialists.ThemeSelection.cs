using Numa.Core;

namespace Numa.BookStudio;

internal static partial class LiterarySpecialists
{
    internal const int PairsPerTheme=3;
    private const string Manuscript="Manuscript passages";
    internal sealed record ThemeTarget(string Area,int EarlierChapter,int Chapter,ThemePair Pair);
    private sealed record Anchor(int Chapter,StudioEvidence Evidence,string? Observer,string[] People,
        string[] Terms,int Relevance);

    private static Focus[] ThemeFocus(ImportedBook source,IReadOnlyList<ThemeTarget> targets,CancellationToken token)
    {
        var index=new SceneEvidenceIndex(source);
        if (targets.Any(t=>t.Pair.CrossCheck is {} c && !CrossCheckValid(index,c,t.EarlierChapter,t.Chapter)))
            throw new InvalidDataException("A related theme passage must come from this manuscript.");
        LiteraryDirection.RouteMoment Passage(int chapter,StudioEvidence evidence)
        {
            if (!index.Locate(evidence,chapter,out var p,out int end) || !LiteraryCue.Anchored(p.Text,evidence.Quote))
                throw new InvalidDataException("A theme passage has changed since selection.");
            // Both readers see the same surrounding words, including qualifications
            // outside a long clause. Only the exact indexed phrase is citable.
            int offset=end-evidence.Quote.Length;
            int start=Math.Max(0,offset-150);
            if (start>0 && char.IsLowSurrogate(p.Text[start])) start--;
            int stop=Math.Min(p.Text.Length,end+150);
            if (stop<p.Text.Length && char.IsHighSurrogate(p.Text[stop-1])) stop++;
            token.ThrowIfCancellationRequested();
            return SourceMoment(chapter,Manuscript,new(evidence.ParagraphId,p.Text[start..stop]));
        }
        return targets.Where(t=>Cues(t.Pair.Earlier.Quote).Length>0 && Cues(t.Pair.Later.Quote).Length>0).Select(t=>
            new Focus(t.Area,FullBookCompiler.BaselineId,Manuscript,null,Passage(t.EarlierChapter,t.Pair.Earlier),
                Passage(t.Chapter,t.Pair.Later),[t.Pair.Earlier.Quote],[t.Pair.Later.Quote],true,t.Pair)).ToArray();
    }

    // Keep candidates from the entire text, including paragraphs that never became
    // scenes. Direct observations can nominate a passage in the book's own vocabulary.
    // A summary, a matching term or a common name can rank it but cannot be cited.
    internal static IReadOnlyList<ThemeTarget> ThemeTargets(ImportedBook source,IReadOnlyList<LiteraryObservation> observations,
        IReadOnlyList<string> disciplines,CancellationToken token,List<ThemeTarget>? candidates=null)
    {
        var topics=Disciplines.Where(d=>disciplines.Contains(d.Id)).ToArray();
        var hints=SearchTerms().Where(p=>disciplines.Contains(p.Id)).ToLookup(p=>p.Term,p=>p.Id);
        var kinds=topics.SelectMany(d=>d.Kinds.Split(' ').Select(kind=>(kind,d.Id))).ToLookup(p=>p.kind,p=>p.Id);
        var notes=observations.Where(o=>o.Basis is "source" or "inference")
            .ToLookup(o=>o.Evidence.ParagraphId);
        var anchors=new Dictionary<(string Area,int Slice),List<Anchor>>();
        // A person who is the grammatical subject in one paragraph can be
        // the object of someone else's attention much later. Index names
        // once, then require their actual spelling in each selected line.
        var firstSeen=new Dictionary<string,int>(StringComparer.Ordinal);
        var names=new HashSet<string>(StringComparer.Ordinal);
        foreach (var chapter in source.Chapters)
        foreach (var paragraph in chapter.Paragraphs)
        {
            token.ThrowIfCancellationRequested();
            foreach (var name in PrintedNames(paragraph.Text))
            {
                if (firstSeen.TryGetValue(name,out int prior))
                {
                    if (prior!=chapter.Number) names.Add(name);
                }
                else if (firstSeen.Count<2048) firstSeen.Add(name,chapter.Number);
            }
        }
        var encounters=new Dictionary<string,List<Anchor>>(StringComparer.Ordinal);
        foreach (var (position,chapter) in source.Chapters.Index())
        {
            int slice=position*12/source.Chapters.Count;
            foreach (var paragraph in chapter.Paragraphs)
            {
                token.ThrowIfCancellationRequested();
                var local=notes[paragraph.Id].Where(n=>n.Chapter==chapter.Number).Take(12).ToArray();
                foreach (var sentence in FullBookCompiler.Sentences(paragraph.Text))
                foreach (var text in sentence.Length<=240 ? [sentence] : PassageIndex.Phrases(sentence))
                {
                    if (text.Length<8) continue;
                    var exact=local.Where(n=>text.Contains(n.Evidence.Quote,StringComparison.Ordinal)).ToArray();
                    var relevance=new Dictionary<string,int>();
                    void Offer(string id,int score) => relevance[id]=Math.Max(score,relevance.GetValueOrDefault(id));
                    var terms=StudioSource.Key(text).Split(' ').Distinct().ToArray();
                    foreach (var group in terms.SelectMany(word=>hints[word]).GroupBy(id=>id))
                        Offer(group.Key,7+Math.Min(3,group.Count()));
                    foreach (var n in exact)
                    {
                        foreach (var id in kinds[n.Kind]) Offer(id,Math.Clamp(n.Importance,1,3));
                        foreach (var word in StudioSource.Key(n.Summary).Split(' '))
                        foreach (var id in hints[word]) Offer(id,5);
                    }
                    var repeated=PrintedNames(text).Where(names.Contains).Distinct().Take(4).ToArray();
                    if (relevance.Count==0 && repeated.Length==0 || !LiteraryCue.Anchored(paragraph.Text,text)) continue;
                    var evidence=new StudioEvidence(paragraph.Id,text);
                    var observer=SourceObserver(exact,evidence);
                    // A name in a source clause is a retrieval hint even when no
                    // cast analysis is available. Never infer a witness from it.
                    var people=exact.Where(n=>n.Basis=="source").SelectMany(n=>n.People)
                        .Where(name=>Named(text,name)).Concat(FullBookCompiler.NamedSubjects(text).Select(p=>p.Name))
                        .Concat(repeated)
                        .Select(StudioSource.Key).Distinct().Take(4).ToArray();
                    var keywords=terms.Where(t=>t.Length>=5).Take(48).ToArray();
                    // A correction may never repeat the word that led to the
                    // first passage. Keep a small spread of other encounters.
                    foreach (var mention in repeated)
                    {
                        var name=StudioSource.Key(mention);
                        if (!encounters.TryGetValue(name,out var timeline)) encounters[name]=timeline=[];
                        if (timeline.Count>0 && timeline[^1].Chapter==chapter.Number) continue;
                        if (timeline.Count==8) timeline.RemoveAt(4);
                        timeline.Add(new(chapter.Number,evidence,observer,people,keywords,0));
                    }
                    foreach (var (id,score) in relevance)
                    {
                        if (!anchors.TryGetValue((id,slice),out var list)) anchors[(id,slice)]=list=[];
                        var anchor=new Anchor(chapter.Number,evidence,observer,people,keywords,
                            score+(observer!=null ? 2 : 0)+(people.Length>0 ? 2 : 0));
                        int same=list.FindIndex(a=>a.Chapter==chapter.Number);
                        if (same>=0)
                        {
                            if (list[same].Relevance>=anchor.Relevance) continue;
                            list.RemoveAt(same);
                        }
                        list.Add(anchor);
                        if (list.Count>3) list.Remove(list.MinBy(a=>a.Relevance)!);
                    }
                }
            }
        }
        if (candidates!=null)
        {
            var options=encounters.Values.Where(v=>v.Count>1).SelectMany(rows=>
                rows.Skip(1).Select((b,i)=>(A:rows[i],B:b)).Append((A:rows[0],B:rows[^1])))
                .Where(p=>p.A.Evidence.Quote!=p.B.Evidence.Quote)
                .DistinctBy(p=>(p.A.Evidence,p.B.Evidence)).ToArray();
            foreach (var (a,b) in StudioSource.Sample(options,256))
                candidates.Add(new("",a.Chapter,b.Chapter,new(a.Evidence,b.Evidence,a.Observer,b.Observer)
                    {SemanticMatch=true}));
        }
        var result=new List<ThemeTarget>();
        foreach (var topic in topics)
        {
            token.ThrowIfCancellationRequested();
            var seeds=anchors.Where(p=>p.Key.Area==topic.Id).SelectMany(p=>p.Value).ToArray();
            bool expanded=seeds.Length==0;
            if (expanded)
                seeds=ThemeQueries.RelatedEncounters(topic.Id,encounters,token);
            var chapters=seeds.Select(a=>a.Chapter).ToHashSet();
            var followups=seeds.SelectMany(a=>a.People.SelectMany(person=>encounters.GetValueOrDefault(person) ?? [])
                .Where(b=>!chapters.Contains(b.Chapter) && b.Evidence.Quote!=a.Evidence.Quote)
                .Select(b=>(Encounter:b,Weight:b.Terms.Intersect(a.Terms).Count()+2*b.People.Intersect(a.People).Count())))
                .OrderByDescending(p=>p.Weight).Select(p=>p.Encounter).DistinctBy(p=>p.Chapter).Take(12);
            var sample=seeds.Concat(followups).OrderBy(a=>a.Chapter).ToArray();
            var pairs=(from a in sample from b in sample
                where a.Chapter<b.Chapter && a.Evidence.Quote!=b.Evidence.Quote
                let overlap=a.People.Intersect(b.People).Count()
                where !expanded || overlap>0
                let echo=a.Terms.Intersect(b.Terms).Count()
                let turn=a.Observer!=null && b.Observer!=null && a.Observer!=b.Observer
                let span=(b.Chapter-a.Chapter)*10/source.Chapters.Count
                where a.Relevance==0 || b.Relevance==0 ? overlap>0 && a.Relevance+b.Relevance>0 :
                    echo>0 || overlap>0 || a.Relevance>=5 && b.Relevance>=5
                select new { A=a,B=b,Span=span,Turn=turn,Overlap=overlap,
                    Rank=a.Relevance+b.Relevance+Math.Min(6,echo*2)+Math.Min(20,overlap*15) }).ToList();
            var seen=new HashSet<int>();
            for (int pass=0;pass<PairsPerTheme && pairs.Count>0;pass++)
            {
                var pair=pairs.MaxBy(p=>p.Rank+(pass switch
                {
                    0=>p.Span,
                    1=>p.Turn ? 16 : 0,
                    _=>Math.Min(16,p.Overlap*8)
                })-(seen.Contains(p.A.Chapter) ? 4 : 0)-(seen.Contains(p.B.Chapter) ? 4 : 0))!;
                pairs.Remove(pair);
                var first=pair.A;
                var last=pair.B;
                seen.Add(first.Chapter);
                seen.Add(last.Chapter);
                // Seek a later challenge to this reading before turning to an
                // intervening account. A third citation is context only.
                var shared=first.People.Intersect(last.People).ToHashSet();
                var third=sample.Where(p=>p.Chapter>first.Chapter && p.Chapter!=last.Chapter &&
                        p.People.Any(shared.Contains) && p.Evidence.Quote!=first.Evidence.Quote &&
                        p.Evidence.Quote!=last.Evidence.Quote)
                    .OrderByDescending(p=>p.Chapter>last.Chapter)
                    .ThenByDescending(p=>p.Terms.Intersect(last.Terms).Count())
                    .ThenByDescending(p=>p.Relevance).FirstOrDefault();
                result.Add(new(topic.Id,first.Chapter,last.Chapter,
                    new(first.Evidence,last.Evidence,first.Observer,last.Observer)
                        {CrossCheck=third==null ? null : new(third.Chapter,third.Evidence),QuestionMatch=expanded}));
            }
        }
        return result;
    }

    // When the main index has no lead, use the actual editorial question as
    // a search query. Matching requires a returning person and a distinctive
    // term. A common name alone would nominate every pair for every question.
    private static class ThemeQueries
    {
        private static readonly ILookup<string,string> Terms=Disciplines.SelectMany(d=>
                StudioSource.Key(string.Join(' ',d.Label,d.Hints,ThemeQuestion(d.Id))).Split(' ')
                    .Where(w=>w.Length>=5).Distinct().Select(word=>(d.Id,Word:word)))
            .GroupBy(t=>t.Word).Where(g=>g.Count()==1).Select(g=>g.Single()).ToLookup(t=>t.Id,t=>t.Word);

        private static bool Related(string term,string query)
        {
            // Only a short extension of a whole word can match. A common
            // initial stem alone gives unrelated words too many votes.
            if (Math.Abs(term.Length-query.Length)>3) return false;
            return term.Length<query.Length ? query.StartsWith(term,StringComparison.Ordinal) :
                term.StartsWith(query,StringComparison.Ordinal);
        }

        internal static Anchor[] RelatedEncounters(string area,Dictionary<string,List<Anchor>> encounters,
            CancellationToken token)
        {
            var query=Terms[area].ToLookup(w=>w[..5]);
            var result=new List<Anchor>();
            foreach (var rows in encounters.Values)
            {
                token.ThrowIfCancellationRequested();
                if (rows.Count<2) continue;
                foreach (var row in rows)
                {
                    int matches=row.Terms.Count(word=>!row.People.Contains(word) &&
                        query[word[..5]].Any(q=>Related(word,q)));
                    if (matches!=0) result.Add(row with {Relevance=Math.Min(4,matches)});
                }
            }
            return result.OrderByDescending(row=>row.Relevance).DistinctBy(row=>row.Chapter).Take(36).ToArray();
        }
    }

    internal static IEnumerable<string> PrintedNames(string text) =>
        text.Split([' ','.',',','\t','\n',';',':','!','?','“','”','’','‘','"', '—','(',')'],StringSplitOptions.RemoveEmptyEntries)
            .Where(s=>s.Length is >=2 and <=80 && char.IsUpper(s[0]) && s.Any(char.IsLower) &&
                FullBookCompiler.PossibleName(s));

    private static string? SourceObserver(IEnumerable<LiteraryObservation> notes,StudioEvidence passage) =>
        notes.Where(o=>o.Basis=="source" && o.Observer!=null && o.People.Contains(o.Observer) &&
            passage.Quote.Contains(o.Evidence.Quote,StringComparison.Ordinal) && Named(passage.Quote,o.Observer))
            .Select(o=>o.Observer!).Distinct().Take(2).ToArray() is [var name] ? name : null;
}
