using Numa.Core;

namespace Numa.BookStudio;

internal sealed partial class EditorialReview
{
    internal SpecialistStudy? Specialists { get; private init; }
    internal SpecialistStudy? ThemeStudy { get; private init; }
    internal static IReadOnlyList<(string Id,string Label)> SpecialistAreas => LiterarySpecialists.Areas;

    internal static string Outcome(SpecialistAssignment? assignment) => assignment?.Outcome switch
    {
        "declined"=>"The specialist found insufficient evidence for a comparison.",
        "invalid"=>"The response failed validation.",
        "unsupported"=>"The reading failed the source checks.",
        "missing"=>"No matching source passage was available for reassessment.",
        "limit"=>"The allowance for further passages was exhausted.",
        "uncached"=>"This comparison was unavailable offline.",
        _=>"No finding"
    };

    private static IEnumerable<(string Id,string Label)> SpecialistFilters(SpecialistStudy? study)
    {
        if (study is not {Findings.Count:>0}) yield break;
        yield return study.Disciplines==null ? ("specialists","Specialist readings") : ("themes","Theme readings");
        foreach (var area in study.Disciplines==null ? SpecialistAreas : LiterarySpecialists.ThemeAreas)
            if (study.Findings.Any(f=>f.Area==area.Id)) yield return area;
    }

    private void AddSpecialists(SpecialistStudy study,StudioDraft draft,StoryPackage? edition,CancellationToken token)
    {
        var cast=draft.Cast.ToDictionary(c=>c.Id,c=>c.Name,StringComparer.Ordinal);
        foreach (var finding in study.Findings)
        {
            token.ThrowIfCancellationRequested();
            var topics=study.Disciplines==null ? SpecialistAreas : LiterarySpecialists.ThemeAreas;
            var area=topics.Single(a=>a.Id==finding.Area);
            var viewpoint=study.Disciplines!=null ? "Manuscript passages" :
                finding.Viewpoint==FullBookCompiler.BaselineId ? "First-person narration" : cast[finding.Viewpoint];
            var other=finding.Participant is {} id ? cast[id] : null;
            var people=other==null ? viewpoint : $"{viewpoint} and {other}";
            var status=finding.Decision switch
            {
                "supported"=>"Supported interpretation",
                "ambiguous"=>"Ambiguous reading",
                _=>"Withheld interpretation"
            };
            var result=finding.Resolution switch
            {
                "primary"=>"The independent reviewer favoured the first reading.",
                "alternative"=>"The independent reviewer favoured the alternative.",
                _=>"The disagreement remains open."
            };
            List<ReviewField> fields=[new(finding.SourceOnly ? "Source" : "Viewpoint",viewpoint)];
            if (other!=null) fields.Add(new(finding.SourceOnly ? "Also named" : "Other participant",other));
            if (finding.SourceOnly)
                fields.Add(new("Scope","This comparison uses manuscript passages alone. It cannot change a character or a choice."));
            var assignment=study.Assignments?.Single(a=>a.Area==finding.Area && a.EarlierChapter==finding.EarlierChapter &&
                a.Chapter==finding.Chapter);
            if (assignment?.Pair is {} pair)
            {
                if (pair.QuestionMatch)
                    fields.Add(new("Why these passages","A term in the editorial question led to two encounters involving the same name."));
                if (pair.SemanticMatch)
                    fields.Add(new("Why these passages","The local model found a resemblance to other encounters in this discipline."));
                if (pair.EarlierObserver!=null) fields.Add(new("Earlier observer",pair.EarlierObserver));
                if (pair.LaterObserver!=null) fields.Add(new("Later observer",pair.LaterObserver));
                if (finding.Assessment is {} test)
                {
                    fields.Add(new("Question tested",LiterarySpecialists.ThemeQuestion(finding.Area)));
                    static string Ballot(ThemeEvidence evidence)
                    {
                        var answer=evidence.Position switch
                        {
                            "supports"=>"Evidence for","counters"=>"Evidence against",
                            "open"=>"Insufficient evidence",_=>"Outside the question"
                        };
                        var basis=evidence.Basis switch
                        {
                            "direct"=>"Direct statement","implied"=>"Inferred from contrast",
                            "revised"=>"Later correction or change","uncertain"=>"Unresolved",_=>null
                        };
                        return string.Join(" · ",new[]{answer,evidence.Subject,basis,evidence.EarlierCue,evidence.Cue}
                            .Where(v=>!string.IsNullOrEmpty(v)));
                    }
                    fields.Add(new("First assessment",Ballot(test.Proposal)));
                    fields.Add(new("Independent assessment",Ballot(test.Review)));
                    if (test.Agrees && test.Proposal.Basis!=test.Review.Basis)
                        fields.Add(new("Review the reasoning","Both readers reached the same answer on different grounds."));
                    fields.Add(new("Review","The second reader saw the question and passages without the first reader’s answer."));
                }
                else fields.Add(new("Review","A second reading weighed both explanations without seeing the first reader’s preference."));
            }
            var otherEvidence=assignment?.Pair?.CrossCheck;
            var additional=assignment?.Context;
            if (otherEvidence!=null)
                fields.Add(new("Check for a change",otherEvidence.Chapter>finding.Chapter
                    ? "The readers also checked a later account for a correction or reversal."
                    : "The readers checked an intervening encounter before comparing the two passages."));
            if (additional!=null)
                fields.Add(new("Reassessment","The specialist requested another passage. This reading stays in editorial review."));
            if (finding.Disputed) fields.Add(new("Disagreement",result));
            if (finding.Recovered)
                fields.Add(new("Evidence recovery","A second request recovered this reading from the indexed passages."));
            if (other!=null && finding.Decision=="supported" && finding.Tendency is {} aim)
            {
                var response=aim switch
                {
                    "protect"=>"hold back sensitive information",
                    "distance"=>"keep the conversation at a distance",
                    "support"=>"offer support",
                    "probe"=>"ask a follow-up question",
                    "verify"=>"ask for evidence",
                    _=>"reconsider the response"
                };
                bool applied=edition!=null && SpecialistPlay.Applied(edition,draft,finding);
                fields.Add(new(applied ? "In the current build" : "Possible response",
                    $"In section {finding.Chapter}, {other} may {response} when speaking with {viewpoint}."));
                if (!applied)
                    fields.Add(new("Build status",edition==null
                        ? "No current playtest confirms the contents of the finished edition."
                        : "The current build does not include this response tendency."));
            }
            records.Add((finding.Area,new($"{people} · Sections {finding.EarlierChapter}–{finding.Chapter}",
                $"{area.Label} · {status}",Summary:finding.Reason)
            {
                Chapters=[finding.EarlierChapter,finding.Chapter,..additional==null ? Array.Empty<int>() : [additional.Chapter],
                    ..otherEvidence==null ? Array.Empty<int>() : [otherEvidence.Chapter]],
                Evidence=[Citation(finding.Earlier,"Earlier evidence",finding.EarlierChapter),
                    Citation(finding.Later,"Later evidence",finding.Chapter),
                    ..otherEvidence==null ? Array.Empty<ReviewCitation>() :
                        [Citation(otherEvidence.Evidence,"Related encounter",otherEvidence.Chapter)],
                    ..additional==null ? Array.Empty<ReviewCitation>() :
                        [Citation(additional.Evidence,"Additional context",additional.Chapter)]],
                PlannedPaths=[
                    new("First reading",[new("Interpretation",finding.Interpretation)],"Proposal"),
                    new("Alternative reading",[new("Interpretation",finding.Alternative)],"Challenge")],
                Fields=fields
            }));
        }
    }
}
