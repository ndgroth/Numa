namespace Numa.BookStudio;

internal static partial class CausalReading
{
    private static bool Explanation(string? text) => StudioSource.Short(text,300) &&
        text!.Any(char.IsLetterOrDigit) && !text!.Any(char.IsControl);

    private static bool Ordered(IReadOnlyList<CausalPassage> sites,int from,int to) =>
        from>0 && to>from && to<=sites.Count && sites[from-1].Chapter<sites[to-1].Chapter;

    private static bool Consistent(Test test,CausalContext detail) => detail.Relation switch
    {
        "necessary" => test.Direct && test.Necessary,
        "contributor" => test.Direct && !test.Necessary,
        "indirect" => !test.Direct,
        _ => !test.Direct && !test.Necessary
    };

    // For an otherwise missing chapter we may nominate a complete sentence
    // from a longer paragraph. It has no scene order. The restoration check
    // still requires a whole paragraph and a fresh attribution.
    private static IEnumerable<string> Excerpts(string paragraph)
    {
        if (paragraph.Length<=240)
        {
            if (StudioSource.Short(paragraph,240) && !paragraph.Any(char.IsControl)) yield return paragraph;
            yield break;
        }
        foreach (var sentence in FullBookCompiler.Sentences(paragraph).Take(32))
        {
            var excerpt=sentence.Trim();
            if (Literal(paragraph,excerpt) && !excerpt.Any(char.IsControl)) yield return excerpt;
        }
    }

    private static CausalPerspective[] Select(StudioDraft draft,ImportedBook source,CancellationToken token)
    {
        var index=new SceneEvidenceIndex(source);
        var people=draft.Cast.Where(c=>c.Id!=FullBookCompiler.BaselineId).ToArray();
        var names=ManuscriptCast.UniqueNames(people);
        var cast=people.ToDictionary(p=>p.Id);
        var passages=new List<(string Actor,CausalPassage Point)>();
        foreach (var scene in draft.Scenes)
        {
            token.ThrowIfCancellationRequested();
            if (!cast.TryGetValue(scene.Viewpoint,out var actor)) continue;
            // Keep a single exact local citation. The supplied adaptation, its
            // private cast notes and all existing interpretations stay out.
            foreach (var citation in scene.Evidence)
            {
                if (!StudioSource.Short(citation.Quote,240) ||
                    !index.Locate(citation,scene.Chapter,out var paragraph,out int end) ||
                    paragraph.Text.LastIndexOf(citation.Quote,StringComparison.Ordinal)!=end-citation.Quote.Length)
                    continue;
                var name=actor.Aliases.Prepend(actor.Name).FirstOrDefault(n=>StudioSource.Short(n,120) &&
                    names.GetValueOrDefault(StudioSource.Key(n))?.Id==actor.Id &&
                    BookProjectImporter.ContainsPhrase(citation.Quote,n) && citation.Quote.Contains(n,StringComparison.Ordinal));
                if (name==null) continue;
                passages.Add((actor.Id,new(0,scene.Chapter,scene.Order,citation,name,false)));
                break;
            }
        }
        var selected=passages.GroupBy(p=>p.Actor).Select(g=>(g.Key,Points:g.Select(p=>p.Point).OrderBy(p=>p.Order)
                .DistinctBy(p=>p.Chapter).ToDictionary(p=>p.Chapter)))
            .OrderByDescending(g=>g.Points.Count).ThenBy(g=>g.Key,StringComparer.Ordinal).Take(Perspectives);
        var routes=new List<CausalPerspective>();
        foreach (var (id,points) in selected)
        {
            // A verb outside the opening scene detector need not remove a
            // chapter from editorial review. A source-only passage gets no
            // scene order and cannot by itself authorize an intervention.
            var actor=cast[id];
            var aliases=actor.Aliases.Prepend(actor.Name).Distinct().Where(name=>StudioSource.Short(name,120) &&
                names.GetValueOrDefault(StudioSource.Key(name))?.Id==id).Take(8).ToArray();
            foreach (var chapter in source.Chapters)
            {
                token.ThrowIfCancellationRequested();
                points.TryGetValue(chapter.Number,out var anchored);
                foreach (var p in chapter.Paragraphs)
                {
                    if (anchored!=null && (p.Id!=anchored.Evidence.ParagraphId || p.Text.Length>240) ||
                        !aliases.Any(n=>p.Text.Contains(n,StringComparison.Ordinal))) continue;
                    foreach (var excerpt in Excerpts(p.Text))
                    {
                        var name=aliases.FirstOrDefault(n=>excerpt.Contains(n,StringComparison.Ordinal) &&
                            BookProjectImporter.ContainsPhrase(excerpt,n));
                        if (name==null) continue;
                        if (anchored?.Evidence.Quote!=excerpt)
                            points[chapter.Number]=new(0,chapter.Number,null,new(p.Id,excerpt),name,false);
                        break;
                    }
                    if (points.ContainsKey(chapter.Number)) break;
                }
            }
            if (points.Count<2) continue;
            var samples=Panel(draft.Literary!,points.Values.OrderBy(p=>p.Chapter).ToArray());
            routes.Add(new(id,samples.Select((s,i)=>s with { Index=i+1 }).ToArray(),[],0,0));
        }
        return routes.ToArray();
    }

    // Keep an evenly spaced spine, including both ends. Reserve places for
    // complete pairs so distant payoffs can be considered with their setup.
    // Readers see the original text in order and no pair labels or judgments.
    internal static CausalPassage[] Panel(LiteraryReading reading,CausalPassage[] points)
    {
        if (points.Length<=Passages) return points;
        var index=points.ToDictionary(p=>p.Evidence.ParagraphId,StringComparer.Ordinal);
        CausalPassage? Bound(StudioEvidence evidence)=>index.TryGetValue(evidence.ParagraphId,out var p) &&
            Overlaps(evidence,p.Evidence) ? p : null;
        var anchors=reading.Reviews.Where(r=>r.Decision is "accept" or "arc" && r.Relation=="consequence")
            .Select(r=>(r.Earlier,r.Later))
            .Concat((reading.WholeBook?.Findings ?? []).Where(f=>f.Decision=="supported")
                .Select(f=>(f.Earlier,f.Later)))
            .Concat((reading.Assessment?.Findings ?? []).Where(f=>f.Earlier!=null && f.Importance==3)
                .Select(f=>(Earlier:f.Earlier!,Later:f.Evidence)))
            .Select(pair=>(From:Bound(pair.Earlier),To:Bound(pair.Later)))
            .Where(p=>p.From!=null && p.To!=null && p.From.Chapter<p.To.Chapter)
            .OrderByDescending(p=>p.From!.Order!=null && p.To!.Order!=null)
            .ThenByDescending(p=>p.To!.Chapter-p.From!.Chapter);
        var selected=StudioSource.Sample(points,10).ToHashSet();
        bool paired=false;
        foreach (var pair in anchors)
        {
            if (selected.Count==Passages) break;
            if (selected.Count==Passages-1 && !selected.Contains(pair.From!) && !selected.Contains(pair.To!)) continue;
            selected.Add(pair.From!);
            selected.Add(pair.To!);
            paired=true;
        }
        var spread=StudioSource.Sample(points,Passages);
        if (!paired) return spread;
        return selected.Concat(spread).Distinct().Take(Passages).OrderBy(p=>p.Chapter).ToArray();
    }

    private static bool Overlaps(StudioEvidence a,StudioEvidence b) =>
        a.ParagraphId==b.ParagraphId && (a.Quote.Contains(b.Quote,StringComparison.Ordinal) ||
            b.Quote.Contains(a.Quote,StringComparison.Ordinal));

    private sealed class PriorEvidence(StudioDraft draft)
    {
        private readonly ILookup<string,LiteraryObservation> observations=draft.Literary!.Observations
            .ToLookup(o=>o.Evidence.ParagraphId);
        private readonly Dictionary<string,CastProfile> names=ManuscriptCast.UniqueNames(
            draft.Cast.Where(c=>c.Id!=FullBookCompiler.BaselineId));

        internal bool ValidContext(CausalPassage from,CausalPassage to,CausalContext detail)
        {
            if (detail.Relation is not ("necessary" or "contributor" or "indirect" or "chronology" or
                "coincidence" or "similarity" or "speculation") ||
                detail.EventOrder is not ("before" or "overlapping" or "after" or "unknown") ||
                !Literal(from.Evidence.Quote,detail.CauseQuote) || !Literal(to.Evidence.Quote,detail.ResultQuote) ||
                detail.People is not { Count:<=3 }) return false;
            var roles=new HashSet<(int,string,string)>();
            foreach (var person in detail.People)
            {
                if (person==null || person.Index!=from.Index && person.Index!=to.Index ||
                    person.Role is not ("actor" or "contributor" or "witness" or "informed" or "mistaken" or "reporter") ||
                    !StudioSource.Short(person.Name,120) ||
                    !names.TryGetValue(StudioSource.Key(person.Name),out var cast) ||
                    !Literal((person.Index==from.Index ? from : to).Evidence.Quote,person.Quote) ||
                    !person.Quote.Contains(person.Name,StringComparison.Ordinal) ||
                    !BookProjectImporter.ContainsPhrase(person.Quote,person.Name) ||
                    !roles.Add((person.Index,cast.Id,person.Role))) return false;
            }
            return true;
        }

        internal bool IndirectKnowledge(string viewpoint,CausalContext? context) =>
            context?.People.Any(p=>p.Role is "mistaken" or "informed" or "reporter" &&
                names.GetValueOrDefault(StudioSource.Key(p.Name))?.Id==viewpoint)==true;

        private bool Incompatible(CausalPassage point) => observations[point.Evidence.ParagraphId].Any(o=>
            Overlaps(point.Evidence,o.Evidence) && (o.Kind=="belief" || o.Basis=="source" &&
                o.Observer is {} observer && names.GetValueOrDefault(StudioSource.Key(observer))?.Id!=
                names.GetValueOrDefault(StudioSource.Key(point.Name))?.Id));

        internal bool Conflicts(CausalPassage early,CausalPassage late) =>
            Incompatible(early) || Incompatible(late) || draft.Literary!.Reviews.Any(r=>Overlaps(r.Later,late.Evidence) &&
                (Overlaps(r.Earlier,early.Evidence) ? r.Decision is not ("accept" or "arc") || r.Relation!="consequence"
                    : r.Decision is "accept" or "arc" && r.Relation=="consequence"));
    }

    private static string Stamp(CausalStudy study) => ManuscriptCast.Hash(study with { Fingerprint="" });

    internal static bool Valid(StudioDraft draft,ImportedBook source)
    {
        if (draft.Causality is not {} study) return true;
        if (study.Version is not (1 or Version) || study.SourceHash!=source.Sha256 || draft.Literary?.SourceHash!=source.Sha256 ||
            !draft.IncludesCompleteSource || study.Perspectives is not {Count:>0 and <=Perspectives} ||
            draft.Scenes==null || draft.Scenes.Any(s=>s?.Evidence==null || s.Evidence.Contains(null!)) ||
            draft.Cast==null || draft.Cast.Any(p=>p?.Id==null || p.Aliases==null) ||
            draft.Cast.DistinctBy(p=>p.Id).Count()!=draft.Cast.Count) return false;
        foreach (var row in study.Perspectives)
        {
            if (row?.Passages is not { Count:>=2 and <=Passages } || row.Findings is not { Count:<=2*MaxLinks } ||
                row.Rejected is <0 or >48 || row.Unverified is <0 or >6 || row.Passages.Contains(null!) ||
                row.Findings.Contains(null!) || row.Findings.DistinctBy(f=>(f.From,f.To)).Count()!=row.Findings.Count)
                return false;
        }
        if (study.Fingerprint!=Stamp(study)) return false;
        if (study.Perspectives.DistinctBy(p=>p.Viewpoint).Count()!=study.Perspectives.Count) return false;
        var index=new SceneEvidenceIndex(source);
        var scenes=draft.Scenes.ToLookup(s=>(s.Viewpoint,s.Order));
        var names=ManuscriptCast.UniqueNames(draft.Cast.Where(c=>c.Id!=FullBookCompiler.BaselineId));
        var prior=new PriorEvidence(draft);
        foreach (var row in study.Perspectives)
        {
            if (!ValidDiscovery(row)) return false;
            foreach (var (i,p) in row.Passages.Index())
            {
                if (p.Index!=i+1 || i>0 && row.Passages[i-1].Chapter>=p.Chapter ||
                    !StudioSource.Short(p.Name,120) || names.GetValueOrDefault(StudioSource.Key(p.Name))?.Id!=row.Viewpoint ||
                    p.Evidence?.ParagraphId==null || !StudioSource.Short(p.Evidence.Quote,240) ||
                    !p.Evidence.Quote.Contains(p.Name,StringComparison.Ordinal) ||
                    !index.Locate(p.Evidence,p.Chapter,out var paragraph,out int end) ||
                    paragraph.Text.LastIndexOf(p.Evidence.Quote,StringComparison.Ordinal)!=end-p.Evidence.Quote.Length ||
                    (p.Order is int order ? !scenes[(row.Viewpoint,order)].Any(s=>s.Chapter==p.Chapter &&
                        s.Evidence.Contains(p.Evidence)) : p.Evidence.Quote!=paragraph.Text &&
                        (study.Version<2 || !Excerpts(paragraph.Text).Contains(p.Evidence.Quote)))) return false;
            }
            foreach (var f in row.Findings)
            {
                if (!Ordered(row.Passages,f.From,f.To) || !Explanation(f.Reason) ||
                    f.Decision is not ("supported" or "unsupported" or "conflict" or "disputed" or "unverified" or "conditional"))
                    return false;
                var from=row.Passages[f.From-1];
                var to=row.Passages[f.To-1];
                if (f.Context is {} detail && (study.Version<2 || !prior.ValidContext(from,to,detail) ||
                    f.Decision=="supported" && detail is not { Relation:"necessary",EventOrder:"before" }) ||
                    f.Decision=="conditional" && f.Context is not { Relation:"contributor" or "indirect",EventOrder:"before" })
                    return false;
                if (f.Decision!="supported") continue;
                if (f.Discovery is { ExcerptOrder:int excerptOrder } proof &&
                    (from.Order!=null || !scenes[(row.Viewpoint,excerptOrder)].Any(s=>s.Chapter==from.Chapter &&
                        s.Evidence.Contains(new StudioEvidence(from.Evidence.ParagraphId,proof.CauseQuote))))) return false;
                bool agreement=f.Discovery!=null || (f.Specialist==null ? Explanation(f.Forward) && Explanation(f.Backward) :
                    Explanation(f.Specialist) && (Explanation(f.Forward) ^ Explanation(f.Backward)));
                if (!from.Observed || !to.Observed || !agreement ||
                    !Explanation(f.Mechanism) || !Explanation(f.Alternative) || prior.Conflicts(from,to) ||
                    prior.IndirectKnowledge(row.Viewpoint,f.Context)) return false;
                var related=row.Findings.Where(other=>other.To==f.To &&
                    other.Decision is "supported" or "disputed").ToArray();
                if ((related.Length>1 || f.EffectQuote!=null) && !DistinctEffects(to.Evidence.Quote,related,
                    related.Select(r=>new Effect(r.From,r.To,r.EffectQuote ?? "")).ToArray())) return false;
            }
        }
        return true;
    }
}
