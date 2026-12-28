using Numa.Core;

namespace Numa.BookStudio;

// Private editorial projections only. A reviewed interpretation can add
// coverage of a question without becoming knowledge in a playable scene.
internal sealed partial class EditorialReview
{
    internal IReadOnlyList<(string Id,string Label)> Views { get; private init; } = [];
    internal IReadOnlyList<(string Label,int Count)> Metrics { get; private init; } = [];
    internal DirectionStudy? Study { get; private init; }
    internal DecisionDevelopment? Choices { get; private init; }
    internal DecisionRepairCoverage? Replay { get; set; }
    internal int RoleSample { get; private init; }
    internal int Before { get; private init; }
    internal int After { get; private init; }
    private readonly List<(string View,ReviewEntry Entry)> records=[];
    internal IEnumerable<ReviewEntry> Entries(string? view) =>
        records.Where(r=>view==null || r.View==view ||
            view=="specialists" && Specialists!=null && SpecialistAreas.Any(a=>a.Id==r.View) ||
            view=="themes" && ThemeStudy!=null && LiterarySpecialists.ThemeAreas.Any(a=>a.Id==r.View)).Select(r=>r.Entry);

    internal static EditorialReview Imported(StudioDraft draft,ImportedBook source,List<string> notices,CancellationToken token,
        StoryPackage? currentEdition=null)
    {
        var scan=LiteraryDirection.Scan(draft,source,token);
        var study=draft.Direction;
        if (study!=null && !LiteraryDirection.Valid(draft,source))
        {
            notices.Add("The editorial readings no longer match the source or cast. Studio has hidden them until the next review.");
            study=null;
        }
        var specialists=draft.Specialists;
        if (specialists!=null && !LiterarySpecialists.Valid(draft,source))
        {
            notices.Add("The specialist readings no longer match the source or cast. Studio has hidden them until the next review.");
            specialists=null;
        }
        var themes=draft.ThemeStudy;
        if (themes!=null && !LiterarySpecialists.ThemesValid(draft,source))
        {
            notices.Add("Studio has hidden a theme review whose passages or judgements no longer match. Run a new review.");
            themes=null;
        }
        var choices=draft.DecisionReview;
        if (choices!=null && (choices.SourceHash!=source.Sha256 || !choices.Matches(draft)))
        {
            notices.Add("The saved choice comparisons do not match these routes. Run a new playtest.");
            choices=null;
        }
        var targets=study?.Targets ?? scan.Targets;
        var findings=study?.Findings.ToDictionary(f=>f.Number) ?? [];
        var additions=targets.Index().Where(p=>findings.GetValueOrDefault(p.Index+1)?.Decision=="supported")
            .ToLookup(p=>p.Item.ActorId,p=>findings[p.Index+1].Kind,StringComparer.Ordinal);
        var rows=scan.Roles.Select(role=>
            (Role:role,Added:role.Missing.Intersect(additions[role.ActorId],StringComparer.Ordinal).ToArray())).ToArray();
        int before=rows.Sum(r=>r.Role.Supported.Count);
        var review=new EditorialReview
        {
            Study=study,Specialists=specialists,ThemeStudy=themes,Choices=choices,Before=before,
            After=before+rows.Sum(r=>r.Added.Length),RoleSample=rows.Length,
            Views=[("character","Character evidence"),("narrative","Story development"),
                ("consistency","Consistency checks"),("gaps","Sections to revisit"),("choices","Choice comparisons"),
                ..SpecialistFilters(specialists),..SpecialistFilters(themes)],
            Metrics=[("Sections in the manuscript",scan.Chapters),("With direct observations",scan.ObservedChapters),
                ("Recurring roles",scan.RecurringRoles),("Passage pairs selected",targets.Count),
                ("Supported readings",findings.Values.Count(f=>f.Decision=="supported")),
                ("Ambiguous readings",findings.Values.Count(f=>f.Decision=="ambiguous")),
                ("Withheld interpretations",findings.Values.Count(f=>f.Decision=="withheld"))]
        };
        if (specialists!=null) review.AddSpecialists(specialists,draft,currentEdition,token);
        if (themes!=null) review.AddSpecialists(themes,draft,null,token);
        if (draft.Literary?.Connections is {} links && NarrativeConnections.Valid(links,source))
        {
            var chapters=source.Chapters.SelectMany(c=>c.Paragraphs.Select(p=>(p.Id,c.Number))).ToDictionary(p=>p.Id,p=>p.Number);
            review.records.Add(("narrative",new("Independent readings","Narrative connections",
                Summary:$"{links.Selected} pairs selected. {links.Failed} lacked two valid responses. " +
                "Agreement can direct another review. It cannot grant an event, relationship or memory.")));
            foreach (var link in links.Findings)
            {
                var a=chapters[link.Earlier.ParagraphId];
                var b=chapters[link.Later.ParagraphId];
                review.records.Add(("narrative",new($"Sections {a} and {b} · {Label(link.Kind)}",Label(link.Decision),
                    Summary:link.Reading)
                {
                    Chapters=[a,b],
                    Fields=[new("First reading of event order",Label(link.EventOrder)),
                        new("Status of later account",Label(link.Basis)),new("Independent reading",link.Challenge),
                        new("Proposed direction",link.From==null ? "Unspecified" : $"{link.From} → {link.To}")],
                    Evidence=[Citation(link.Earlier,"Earlier in the text",a),Citation(link.Later,"Later in the text",b)]
                }));
            }
        }
        foreach (var (position,target) in targets.Index())
        {
            token.ThrowIfCancellationRequested();
            review.records.Add((target.Area,Reading(target,findings.GetValueOrDefault(position+1))));
        }
        if (choices!=null) review.AddChoices(choices,draft);
        foreach (var gap in scan.Gaps)
            review.records.Add(("gaps",new($"Section {gap.Chapter}","Passage to revisit",Summary:gap.Reason)
            {
                Chapters=[gap.Chapter], Evidence=[Citation(gap.Evidence,"Read the section",gap.Chapter)]
            }));
        var byActor=targets.ToLookup(t=>t.ActorId,StringComparer.Ordinal);
        var cast=draft.Cast.ToLookup(c=>c.Id,StringComparer.Ordinal);
        foreach (var (role,added) in rows)
        {
            token.ThrowIfCancellationRequested();
            var remaining=role.Missing.Except(added).ToArray();
            var previous=CharacterStudies.UsableFindings(cast[role.ActorId].FirstOrDefault()?.Study)
                .Where(f=>f.Basis is "source" or "inference" && role.Supported.Contains(f.Aspect))
                .DistinctBy(f=>f.Aspect).Select(f=>Citation(f.Evidence,Label(f.Aspect),f.Chapter));
            var moments=byActor[role.ActorId].SelectMany(t=>new[]
            {
                Citation(t.Earlier,"Earlier evidence",t.EarlierChapter),Citation(t.Evidence,"Later evidence",t.Chapter)
            }).Concat(previous).Distinct().ToArray();
            review.records.Add(("character",new(role.Name,"Character coverage",
                Summary:$"The initial study covered {role.Supported.Count} of five questions. " +
                (study==null ? "No current second reading is available." : $"The second reading adds {added.Length}."))
            {
                Chapters=moments.Select(m=>m.Chapter!.Value),Evidence=moments,
                Fields=[new("Sections with role evidence",role.Appearances.ToString()),
                    new("Before the second reading",List(role.Supported)),
                    new("Additional support",List(added)),
                    new("Still open",List(remaining))]
            }));
        }
        return review;
    }

    private static ReviewCitation Citation(StudioEvidence source,string label,int chapter) =>
        new(label,source.Quote,source.ParagraphId,chapter);
    private static string List(IEnumerable<string> names) =>
        string.Join(", ",names.Select(Label).DefaultIfEmpty("None"));
    private static string Label(string kind)=>kind switch
    {
        "character"=>"Character evidence","narrative"=>"Story development","consistency"=>"Consistency check",
        "turning-point"=>"Turning point","open-question"=>"Open question",
        _=>char.ToUpperInvariant(kind[0])+kind[1..]
    };

    private static ReviewEntry Reading(DirectionTarget target,DirectionFinding? finding)
    {
        var area=Label(target.Area);
        var caption=finding?.Decision switch
        {
            "supported"=>"Supported interpretation","ambiguous"=>"Ambiguous reading",
            "withheld"=>"Withheld interpretation",_=>"Open question"
        };
        return new($"{target.Name} · Sections {target.EarlierChapter}–{target.Chapter}",
            $"{area} · {caption}",Summary:finding==null ? "This pair has no retained judgement." :
                $"{Label(finding.Kind)} · {finding.Reason}")
        {
            Chapters=[target.EarlierChapter,target.Chapter],
            Evidence=[Citation(target.Earlier,"Earlier passage",target.EarlierChapter),
                Citation(target.Evidence,"Later passage",target.Chapter)],
            PlannedPaths=finding==null ? [] :
            [
                new("First reading",[new("Interpretation",finding.Interpretation)],"Proposal"),
                new("Another reading",[new("Alternative",finding.Alternative)],"Challenge")
            ],
            Fields=finding==null ? [] : [new("Earlier cue",finding.EarlierCue),new("Later cue",finding.LaterCue)]
        };
    }

    private void AddChoices(DecisionDevelopment choices,StudioDraft draft)
    {
        foreach (var probe in choices.Probes ?? [])
        {
            var origin=draft.Scenes.Find(s=>s.Viewpoint==probe.Viewpoint && s.Order==probe.Order);
            var later=draft.Scenes.Find(s=>s.Viewpoint==probe.Viewpoint && s.Order==probe.LaterOrder);
            if (origin==null || later==null) continue;
            var actor=draft.Cast.Find(c=>c.Id==probe.Viewpoint)?.Name ?? "Character";
            var earned=choices.Verified.FirstOrDefault(e=>e.Viewpoint==probe.Viewpoint && e.Order==probe.Order &&
                e.LaterOrder==probe.LaterOrder && e.Choice==probe.Choice && e.Alternative==probe.Alternative);
            var sources=earned==null ? origin.Evidence.Take(1).Concat(later.Evidence.Take(1)) :
                new[]{earned.Earlier,earned.Later};
            records.Add(("choices",new($"{actor} · Sections {origin.Chapter}–{later.Chapter}","Choice comparison",
                Summary:earned==null ? Result(probe.After) : $"New action verified after reload · {earned.Opportunity}")
            {
                Chapters=[origin.Chapter,later.Chapter],
                Evidence=sources.Select(e=>new ReviewCitation("Read the passage",e.Quote,e.ParagraphId)),
                Fields=[new("First choice",probe.Choice),new("Alternative",probe.Alternative),
                    new("Before",Result(probe.Before)),new("After",Result(probe.After)),
                    new("Why this matters",earned?.Motivation),new("Trade-off",earned?.Cost)]
            }));
        }
    }

    private static string Result(string status)=>status switch
    {
        "cosmetic"=>"The tested paths offered the same later choices.",
        "repaired"=>"Only one path earned the new action. Its result survived a reload.",
        "verified"=>"Only one path could use a later action.",
        "observed"=>"The playtest found a visible difference.",
        "unreached"=>"The playtest did not reach the decision.",
        "unavailable"=>"Both actions were not available together.",
        "separated"=>"The paths diverged before a common comparison.",
        "limited"=>"The comparison reached the playtest limit.",
        _=>"The playtest could not verify the comparison."
    };
}
