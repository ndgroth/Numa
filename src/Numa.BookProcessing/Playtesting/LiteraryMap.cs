using Numa.Core;

namespace Numa.BookStudio;

// Private, derived views of a validated edition. A passage can have more
// than one dimension and several treatments. Neither is an authorization.
internal enum LiteraryOrigin { Authored, Profile, Proposal, Reviewed, Wording }
internal sealed record LiteraryMark(string Area,LiteraryOrigin Origin,string Label,string? Cue,string? Motif=null,
    string? ReviewKind=null,string? Word=null);
internal sealed record LiteraryPassage(ExpansionSite Site,IReadOnlyList<LiteraryMark> Marks)
{
    internal Scene Scene=>Site.Scene;
    internal StoryAction? Action=>Site.Action;
    internal int Chapter=>Scene.Chapter;
    internal bool Narration=>Scene.ViewpointId==FullBookCompiler.BaselineId;
    internal string Viewpoint=>Narration ? "Original narration" : Scene.ViewpointName ?? "Viewpoint";
    internal IReadOnlyList<LiteraryTreatment> Treatments=>Action==null ? Scene.Treatments ?? [] : [];
    internal IReadOnlyList<LiteraryMark> Suggestions { get; init; }=[];
    internal IReadOnlyList<ProposedTreatment> AfterDecision { get; init; }=[];
    internal bool IsApproved=>Site.Status==ExpansionStatus.Approved;
    internal bool Protected=>Site.Status==ExpansionStatus.Authored;
    internal bool HasEvidence=>Marks.Any(m=>m.Origin!=LiteraryOrigin.Wording);
}

internal sealed record LiteraryMotif(string Name,IReadOnlyList<int> Chapters);
internal sealed record LiteraryMap(IReadOnlyList<LiteraryPassage> Passages,IReadOnlyList<LiteraryMotif> Motifs)
{
    internal static LiteraryMap Read(BookEdition book,IReadOnlyList<ExpansionSite> sites,
        IReadOnlyList<ThemeAnnotation> annotations,IReadOnlyList<WardrobeReference> clothes,
        SpecialistStudy? study,ILookup<CastRelationship,Scene>? relationships,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var readings=annotations.Where(n=>n.Valid(book)).ToLookup(a=>a.Site.SceneId);
        var articles=clothes.ToLookup(c=>c.SceneId);
        var profiles=(relationships?.SelectMany(g=>g.Where(s=>g.Key.CitedChapters.Contains(s.Chapter))
            .Select(s=>(Scene:s.Id,Profile:g.Key))) ?? []).ToLookup(p=>p.Scene,p=>p.Profile);
        var comparisons=(study?.Findings ?? []).Where(f=>f.Decision!="withheld")
            .SelectMany(f=>new[]{(f.EarlierChapter,f.Earlier),(f.Chapter,f.Later)}.Select(p=>
                (Chapter:p.Item1,Evidence:p.Item2,Finding:f))).ToLookup(p=>p.Chapter);
        var rows=new List<LiteraryPassage>();
        var source=book.Scenes.Where(s=>!s.Ending && s.ViewpointId==FullBookCompiler.BaselineId &&
            !PovChoices.IsPicker(book,s)).Select(s=>new ExpansionSite(s,null,ExpansionStatus.Authored,
                "The narrator’s original passage stays as written.",null));
        foreach (var site in sites.Concat(source))
        {
            token.ThrowIfCancellationRequested();
            var scene=site.Scene;
            var marks=new List<LiteraryMark>();
            string text=site.Action?.Passage ?? scene.Passage;
            if (site.Action==null)
            {
                LiterarySignals.Opening(scene,marks);
                foreach (var note in readings[scene.Id])
                {
                    marks.Add(new("interpretation",LiteraryOrigin.Proposal,note.Focus,note.Site.Quote,note.Focus,"reflection"));
                    if (note.Revisit!=null) marks.Add(new("adaptation",LiteraryOrigin.Proposal,
                        "A response may depend on an earlier decision",note.Site.Quote,ReviewKind:"memory"));
                }
                foreach (var note in articles[scene.Id])
                    if (text.Contains(note.Article.Evidence,StringComparison.Ordinal))
                    {
                        LiterarySignals.Article(note.Article,note.Use,marks,!note.Identified,note.Signal?.Sense);
                        if (note.Echo is {} link && book.FindScene(link.EarlierScene) is {} earlier &&
                            earlier.Passage.Contains(link.EarlierEvidence,StringComparison.Ordinal))
                            marks.Add(new("symbolism",LiteraryOrigin.Proposal,
                                $"Material comparison with chapter {earlier.Chapter} · {link.Relation}",
                                note.Article.Evidence,ReviewKind:"symbolism"));
                    }
                foreach (var profile in profiles[scene.Id])
                    LiterarySignals.Relationship(profile,marks);
                foreach (var comparison in comparisons[scene.Chapter])
                {
                    var finding=comparison.Finding;
                    if (!text.Contains(comparison.Evidence.Quote,StringComparison.Ordinal)) continue;
                    marks.Add(new(finding.Area,LiteraryOrigin.Reviewed,
                        finding.Assessment?.Decision=="supported" ?
                            finding.Assessment.Proposal.Position=="counters" ? "Counterevidence" : "Supported reading"
                            : "Question for review",comparison.Evidence.Quote,ReviewKind:finding.Decision=="supported"
                            ? finding.Area switch
                            {
                                "adaptation" or "vice" or "cruelty"=>"psychology","symbolism"=>"symbolism",
                                "embodiment"=>"physical",_=>null
                            } : null));
                }
            }
            if (site.Action?.Participation is {} participation)
                LiterarySignals.Participation(participation,marks);
            if ((site.Action==null ? scene.Expansion : site.Action.Expansion) is {} approved)
                marks.Add(new("intimacy",LiteraryOrigin.Authored,"Explicit expansion approved",approved.Cue,ReviewKind:"intimacy"));
            LiterarySignals.Wording(text,marks,token);
            var row=new LiteraryPassage(site,marks.Distinct().ToArray())
            {
                AfterDecision=site.Action==null ? readings[scene.Id].SelectMany(n=>n.Treatments).ToArray() : []
            };
            // Only a precisely anchored, editable opening can become an
            // editorial lead. Neither lexical matches nor profile ratings
            // establish an insertion point or a right to generate prose.
            if (!row.Narration && row.Action==null && !row.Protected && ExpansionRules.Reviewable(scene))
            {
                var existing=row.Treatments.Select(t=>t.Kind).ToHashSet();
                var leads=row.Marks.Where(m=>m.ReviewKind is {} kind && !existing.Contains(kind) &&
                    (kind!="intimacy" || row.IsApproved) && m.Cue is {} cue &&
                    LiteraryTreatment.Insertion(text,cue).HasValue).DistinctBy(m=>m.ReviewKind).ToArray();
                row=row with {Suggestions=leads};
            }
            rows.Add(row);
        }
        var passages=rows.OrderBy(r=>r.Chapter).ThenBy(r=>r.Narration).ThenByDescending(r=>r.IsApproved)
            .ThenByDescending(r=>r.Treatments.Count).ThenByDescending(r=>r.HasEvidence).ToArray();
        var motifs=passages.SelectMany(p=>p.Marks.Where(m=>m.Motif!=null).Select(m=>(Name:m.Motif!,p.Chapter)))
            .GroupBy(p=>p.Name,StringComparer.OrdinalIgnoreCase)
            .Select(g=>new LiteraryMotif(g.Key,g.Select(p=>p.Chapter).Distinct().Order().ToArray()))
            .Where(m=>m.Chapters.Count>=2).OrderByDescending(m=>m.Chapters.Count)
            .ThenBy(m=>m.Name,StringComparer.Ordinal).ToArray();
        return new(passages,motifs);
    }
}
