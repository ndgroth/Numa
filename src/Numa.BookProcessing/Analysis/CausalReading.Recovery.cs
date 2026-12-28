using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal static partial class CausalReading
{
    private sealed record Permission(int Index,bool Present,bool Direct,bool Complete,bool Unambiguous);
    private sealed record Permissions(Permission[] Passages);
    private const string Attribution="""
        NUMA_CAUSE_ATTRIBUTION. Check each excerpt independently, with no assumptions about other chapters.
        A reader could experience the entire paragraph from this character's point of view. Is this safe?
        Return passages with each supplied index exactly once. Present requires the named actor to be physically
        present. Direct requires the character's own actual action or direct perception. Complete means every
        detail of this paragraph is available to this character at that moment. Unambiguous requires a specific,
        unambiguous identity and chronology. A mention, a possible event, an imagined scene, a report of absent
        people, a recollection, or another person's private knowledge is insufficient. Mark uncertainties false.
        """;

    private sealed record LocalPassage(CausalPassage Point,SourceParagraph Paragraph,int? ExistingIndex);

    // Fresh automatic routes only, before any choice or transition is authored.
    // The verified paragraph may supply a missing opening or complete an
    // untouched source excerpt. Other passages in its chapter stay separate.
    private static async Task<(StudioDraft Draft,List<CausalPerspective> Readings)> RestoreRolesAsync(
        StudioDraft draft,ImportedBook source,List<CausalPerspective> readings,StudioModelCalls reviewer,
        CancellationToken token)
    {
        var chapters=source.Chapters.ToDictionary(c=>c.Number);
        var occupied=draft.Scenes.Index().ToLookup(row=>(row.Item.Viewpoint,row.Item.Chapter));
        var final=draft.Scenes.GroupBy(s=>s.Viewpoint).ToDictionary(g=>g.Key,g=>g.Max(s=>s.Order));
        List<AdaptedScene>? revised=null;
        var results=readings.ToList();
        foreach (var (position,reading) in readings.Index())
        {
            token.ThrowIfCancellationRequested();
            var actor=draft.Cast.Single(c=>c.Id==reading.Viewpoint);
            var endpoints=reading.Findings.Where(f=>f.Decision=="supported")
                .SelectMany(f=>new[]{f.From,f.To}).ToHashSet();
            var candidates=new List<LocalPassage>();
            foreach (var point in reading.Passages)
            {
                if (point.Order!=null || !point.Observed || !endpoints.Contains(point.Index) ||
                    point.Name!=actor.Name || !BookProjectImporter.ContainsPhrase(point.Evidence.Quote,actor.Name) ||
                    SpeechAttribution.QuotationRanges(point.Evidence.Quote).Any() ||
                    !chapters.TryGetValue(point.Chapter,out var chapter) ||
                    chapter.Paragraphs.FirstOrDefault(p=>p.Id==point.Evidence.ParagraphId) is not {} paragraph ||
                    paragraph.Text!=point.Evidence.Quote) continue;
                var openings=occupied[(actor.Id,point.Chapter)].Take(2).ToArray();
                if (openings.Length>1) continue;
                if (openings is [var existing] &&
                    !FullBookCompiler.IsAutomaticExcerpt(actor,chapter,paragraph,existing.Item,
                        existing.Item.Order==final[actor.Id])) continue;
                candidates.Add(new(point,paragraph,openings.Length==0 ? null : openings[0].Index));
                if (candidates.Count==6) break;
            }
            if (candidates.Count==0) continue;
            var input=new { source.Sha256,actor=actor.Name,
                entries=candidates.Select(c=>new { c.Point.Index,text=c.Point.Evidence.Quote }).ToArray() };
            var points=reading.Passages.ToArray();
            var findings=reading.Findings.ToArray();
            try
            {
                var response=await reviewer.ReadAsync<Permissions>("viewpoint attribution",StoryTask.Reasoning,
                    Attribution,input,v=>
                    {
                        if (v.Passages==null || v.Passages.Contains(null!) ||
                            !v.Passages.Select(p=>p.Index).Order().SequenceEqual(candidates.Select(c=>c.Point.Index)))
                            throw new InvalidDataException("A separate attribution is required for every supplied excerpt.");
                    },token,maxTokens:720,singleAttempt:true,structured:true);
                foreach (var check in response.Passages)
                {
                    if (!check.Present || !check.Direct || !check.Unambiguous) continue;
                    var candidate=candidates.Single(c=>c.Point.Index==check.Index);
                    var point=candidate.Point;
                    if (!check.Complete)
                    {
                        // Keep the original excerpt, even when the actor cannot
                        // see a second event in the same paragraph. An exact
                        // match permits considering the existing opening only.
                        if (candidate.ExistingIndex is not int at) continue;
                        var excerpt=draft.Scenes[at];
                        foreach (var (i,link) in findings.Index())
                        {
                            if (link.From!=point.Index || link.Decision!="supported" ||
                                link.Discovery is not {} proof || proof.CauseQuote!=excerpt.Passage ||
                                excerpt.Evidence is not [var visible] || visible.Quote!=proof.CauseQuote ||
                                visible.ParagraphId!=point.Evidence.ParagraphId) continue;
                            findings[i]=link with { Discovery=proof with { ExcerptOrder=excerpt.Order } };
                        }
                        continue;
                    }
                    AdaptedScene scene;
                    if (candidate.ExistingIndex is int slot)
                    {
                        var excerpt=draft.Scenes[slot];
                        scene=excerpt with { Passage=point.Evidence.Quote,Evidence=[point.Evidence,..excerpt.Evidence] };
                        revised??=[..draft.Scenes];
                        revised[slot]=scene;
                    }
                    else
                    {
                        scene=FullBookCompiler.ReviewedSourceScene(actor,chapters[point.Chapter],candidate.Paragraph);
                        if (draft.Scenes.Any(s=>s.Viewpoint==actor.Id && s.Order==scene.Order)) continue;
                        revised??=[..draft.Scenes];
                        revised.Add(scene);
                    }
                    points[check.Index-1]=point with { Order=scene.Order };
                }
                results[position]=reading with { Passages=points,Findings=findings };
            }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex,true) || reviewer.CacheOnlyMode)
            {
                results[position]=reading with { Unverified=reading.Unverified+1 };
            }
        }
        return (revised==null ? draft : draft with { Scenes=revised },results);
    }
}
