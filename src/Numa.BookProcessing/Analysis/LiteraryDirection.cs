using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// A second reading is an interpretation, never an assertion of a character's
// knowledge. Only the location of eligible evidence can guide a choice probe.
public sealed record DirectionStudy(int Version,string SourceHash,string Fingerprint,
    IReadOnlyList<DirectionTarget> Targets,IReadOnlyList<DirectionFinding> Findings,int Proposed,int Reviewed);
public sealed record DirectionFinding(int Number,string Kind,string Interpretation,string Alternative,
    string EarlierCue,string LaterCue,string Decision,string Reason);

internal static partial class LiteraryDirection
{
    private const int StudyVersion=1;
    private const int BatchSize=4;
    internal sealed record Interpretation(int Number,string Kind,string Reading,string Alternative);
    private sealed record Suggestions(List<Interpretation?> Findings);
    internal sealed record Verification(int Number,string Kind,string EarlierCue,string LaterCue,string Decision,string Reason);
    private sealed record Responses(List<Verification?> Reviews);

    internal static DirectionStudy Bind(ImportedBook source,IReadOnlyList<DirectionTarget> targets,
        IReadOnlyList<DirectionFinding> findings,int proposed)
    {
        var study=new DirectionStudy(StudyVersion,source.Sha256,"",targets.ToArray(),findings.ToArray(),
            proposed,findings.Count);
        return study with {Fingerprint=ManuscriptCast.Hash(study)};
    }

    internal static readonly Dictionary<string,string[]> Kinds=new(StringComparer.Ordinal)
    {
        ["character"]=["desire","fear","boundary","intention","conflict"],
        ["narrative"]=["tension","turning-point","foreshadowing","open-question"],
        ["consistency"]=["contradiction","change","consistent"]
    };

    private static bool ShortReading(string? text) => text is { Length:>=12 and <=320 } &&
        text.Trim()==text && text.Any(char.IsLetter) && !text.Any(char.IsControl);

    private static bool Relevant(DirectionTarget target,Interpretation idea) =>
        Kinds.TryGetValue(target.Area,out var kinds) && kinds.Contains(idea.Kind) &&
        ShortReading(idea.Reading) && ShortReading(idea.Alternative) &&
        StudioSource.Key(idea.Reading)!=StudioSource.Key(idea.Alternative);

    private static bool ConfirmedBySource(DirectionTarget target,DirectionFinding finding)
    {
        bool Citation(StudioEvidence source,string cue) => cue is {Length:>=8 and <=120} &&
            PerspectiveEvidence.UniqueCue(source.Quote,cue) &&
            !target.Name.Contains(cue,StringComparison.OrdinalIgnoreCase);
        return finding.Decision is "supported" or "ambiguous" or "withheld" &&
            ShortReading(finding.Reason) &&
            Relevant(target,new(finding.Number,finding.Kind,finding.Interpretation,finding.Alternative)) &&
            (finding.Decision=="withheld" && finding.EarlierCue=="" || Citation(target.Earlier,finding.EarlierCue)) &&
            (finding.Decision=="withheld" && finding.LaterCue=="" || Citation(target.Evidence,finding.LaterCue)) &&
            (finding.Decision!="supported" || StudioSource.Key(finding.EarlierCue)!=StudioSource.Key(finding.LaterCue));
    }

    internal static bool Valid(StudioDraft draft,ImportedBook source)
    {
        if (draft.Direction is not {} study) return true;
        if (study.Version!=StudyVersion || !draft.IncludesCompleteSource || study.SourceHash!=source.Sha256 ||
            draft.Literary?.SourceHash!=source.Sha256 ||
            study.Targets is not {Count:>=1 and <=ScanTargetLimit} || study.Findings==null ||
            study.Proposed<0 || study.Proposed>study.Targets.Count || study.Reviewed!=study.Findings.Count ||
            study.Reviewed>study.Proposed || study.Targets.Any(t=>t==null) || study.Findings.Any(f=>f==null) ||
            study.Targets.DistinctBy(t=>(t.ActorId,t.EarlierOrder,t.Order)).Count()!=study.Targets.Count ||
            study.Findings.DistinctBy(f=>f.Number).Count()!=study.Reviewed ||
            study.Fingerprint!=ManuscriptCast.Hash(study with {Fingerprint=""}) ||
            !CurrentTargets(draft,source,study.Targets)) return false;
        return study.Findings.All(f=>f.Number>0 && f.Number<=study.Targets.Count &&
            ConfirmedBySource(study.Targets[f.Number-1],f));
    }

    internal static HashSet<(string ActorId,int Order)> ChallengedScenes(StudioDraft draft,ImportedBook source) =>
        draft.Direction is {} study && Valid(draft,source) ? Challenges(study) : [];

    private static HashSet<(string ActorId,int Order)> Challenges(DirectionStudy study) =>
        study.Findings.Where(f=>f.Kind=="contradiction" || f.Decision!="supported" &&
            study.Targets[f.Number-1].Area=="consistency")
        .SelectMany(f=>
        {
            var t=study.Targets[f.Number-1];
            return new[]{(t.ActorId,t.EarlierOrder),(t.ActorId,t.Order)};
        }).ToHashSet();

    internal static IReadOnlyList<DirectionTarget> ApprovedTargets(StudioDraft draft,ImportedBook source)
    {
        if (draft.Direction is not {} study || !Valid(draft,source)) return [];
        var blocked=Challenges(study);
        return study.Findings.Where(f=>f.Decision=="supported")
            .Select(f=>study.Targets[f.Number-1])
            .Where(t=>!blocked.Contains((t.ActorId,t.Order)) && !blocked.Contains((t.ActorId,t.EarlierOrder)))
            .ToArray();
    }

    internal static async Task<StudioDraft> PrepareAsync(StudioDraft draft,ImportedBook source,IStoryProvider provider,
        string cache,IProgress<StudioProgress>? progress,CancellationToken token,IReadOnlyList<string>? priorities=null)
    {
        token.ThrowIfCancellationRequested();
        if (!draft.IncludesCompleteSource || draft.Literary?.SourceHash!=source.Sha256 ||
            draft.Direction!=null && Valid(draft,source)) return draft;
        var clean=draft with {Direction=null};
        var scan=Scan(clean,source,token,priorities);
        var targets=scan.Targets;
        if (targets.Count==0 || !CurrentTargets(clean,source,targets)) return clean;
        var folder=Directory.CreateDirectory(Path.Combine(cache,"direction-v1")).FullName;
        var author=new StudioModelCalls(StudioWorkspace.PreparationWriter(provider),folder);
        var critic=new StudioModelCalls(LiteraryAnalysis.Critic(provider),folder);
        var roles=scan.Roles.ToDictionary(r=>r.ActorId,StringComparer.Ordinal);
        List<DirectionFinding> findings=[];
        int proposed=0;
        foreach (var batch in targets.Index().Chunk(BatchSize))
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Checking the reading",batch[0].Index,targets.Count,
                "Comparing earlier and later evidence and testing alternative interpretations."));
            // Only a role's visible passages and neutral questions go out.
            // Keep the personal dossier, prior findings and other scenes here.
            var questions=batch.Select(row=>new
            {
                number=row.Index+1,actor=row.Item.Name,area=row.Item.Area,
                consider=row.Item.Area=="character" ? roles.GetValueOrDefault(row.Item.ActorId)?.Missing ?? [] : [],
                earlier=row.Item.Earlier.Quote,later=row.Item.Evidence.Quote
            }).ToArray();
            try
            {
                var input=new {questions};
                var prompt=await PromptAsync(author,"focused literary reading",StoryTask.Prose,ReadPrompt,
                    ReadShape,input,token);
                var reply=await author.ReadAsync<Suggestions>("focused literary reading",StoryTask.Prose,
                    prompt,input,value=>StudioSource.Require(value.Findings is {Count:<=BatchSize},
                        "Provide at most one interpretation per pair."),token,maxTokens:1600,singleAttempt:true,structured:true);
                var ideas=reply.Findings.OfType<Interpretation>().GroupBy(r=>r.Number)
                    .Where(g=>g.Count()==1 && questions.Any(q=>q.number==g.Key))
                    .Select(g=>g.Single()).Where(r=>Relevant(targets[r.Number-1],r)).ToArray();
                proposed+=ideas.Length;
                if (ideas.Length==0) continue;
                var evidence=questions.Where(q=>ideas.Any(i=>i.Number==q.number)).ToArray();
                var checkInput=new {questions=evidence,ideas};
                var instruction=await PromptAsync(critic,"focused literary check",StoryTask.Reasoning,ReviewPrompt,
                    ReviewShape,checkInput,token);
                var review=await critic.ReadAsync<Responses>("focused literary check",StoryTask.Reasoning,
                    instruction,checkInput,value=>StudioSource.Require(value.Reviews is {Count:<=BatchSize},
                        "Use only the supplied interpretation numbers."),token,maxTokens:1400,singleAttempt:true,structured:true);
                var reviews=review.Reviews.OfType<Verification>().ToLookup(v=>v.Number);
                foreach (var idea in ideas)
                {
                    if (reviews[idea.Number].ToArray() is not [var check] || check.Kind!=idea.Kind) continue;
                    var finding=new DirectionFinding(idea.Number,idea.Kind,idea.Reading,idea.Alternative,
                        check.EarlierCue,check.LaterCue,check.Decision,check.Reason);
                    if (ConfirmedBySource(targets[idea.Number-1],finding)) findings.Add(finding);
                }
            }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex,true) ||
                author.CacheOnlyMode || critic.CacheOnlyMode)
            {
                // Invalid optional responses leave their comparisons unverified.
                // Cancellation, transport and payment failures propagate normally.
            }
        }
        token.ThrowIfCancellationRequested();
        var result=clean with {Direction=Bind(source,targets,findings.OrderBy(f=>f.Number).ToArray(),proposed)};
        return Valid(result,source) ? result : clean;
    }

    // Keep an existing answer or refusal when resuming an earlier assessment.
    private static async Task<string> PromptAsync(StudioModelCalls calls,string stage,StoryTask task,string original,
        string shape,object input,CancellationToken token) =>
        calls.HasCheckpoint(stage,task,original,input) ||
        await calls.ReadRejectionAsync(stage,task,original,input,token)!=null ? original : original+"\n"+shape;

    private const string ReadShape="""
        Always use the findings array even for one item. The complete JSON shape is
        {"findings":[{"number":1,"kind":"intention","reading":"...","alternative":"..."}]}.
        Substitute the actual number and allowed kind for each question. For no findings use {"findings":[]}.
        """;
    private const string ReviewShape="""
        Always use the reviews array even for one item. The complete JSON shape is
        {"reviews":[{"number":1,"kind":"intention","earlierCue":"...","laterCue":"...","decision":"ambiguous","reason":"..."}]}.
        Substitute the supplied number and kind, exact quotations and your own judgement for each item.
        Copy only a short phrase of about five to ten words for each cue. Preserve negation and attribution.
        Never copy a long sentence. Use a single sentence under 200 characters for the reason.
        """;
    private const string ReadPrompt="""
        NUMA_DIRECTION. Compare each numbered pair independently in the language and point of view of the book.
        The earlier passage precedes the later one. Do not give the actor later knowledge at the earlier moment.
        Return findings, one row at most per question. Copy number. Choose exactly one kind for the requested area.
        For character consider a desire, fear, boundary, intention or conflict. Prefer a dimension listed in
        consider when warranted. Missing evidence is never a reason to invent a trait.
        For narrative choose tension, turning-point, foreshadowing or open-question. Identify a specific shift,
        detail that acquires meaning, uncertainty that remains or opposing pressures. A later resemblance alone
        is insufficient to establish foreshadowing. Do not presume a question is resolved outside these passages.
        For consistency choose contradiction, change or consistent. Treat a person's statement as testimony.
        Check whether there is new evidence, altered circumstances, a difference in viewpoint or a deliberate
        reversal before suggesting an inconsistency. Do not diagnose people or silently rewrite events.
        Give reading and alternative as two different, plausible interpretations with different implications.
        Each must address both passages and contain 12 to 320 characters on one line. Avoid generic summaries,
        invented events and instructions to the reader. Omit comparisons lacking adequate source support.
        """;
    private const string ReviewPrompt="""
        NUMA_DIRECTION_REVIEW. Check the original earlier and later excerpts independently before judging each idea.
        Return reviews with number and kind copied from the idea. For earlierCue and laterCue copy different
        short verbatim phrases from their own excerpt, unique and continuous, 8 to 120 characters each.
        A name alone is insufficient. Preserve negation, speaker attribution and chronology. Never infer that
        an observer knew the outcome in advance. Consider whether the alternative is materially different.
        Use decision supported only if the reading has specific evidence in both excerpts and better explains
        them. A genuine contradiction requires irreconcilable evidence under the same conditions. A change of
        mind, an unreliable account, a gap in time or a missing motive alone is not a contradiction.
        Use ambiguous when both readings remain credible and withheld for unsupported claims, false detail,
        ungrounded psychology or paraphrases offered as alternatives. If a cue is missing leave it empty and
        withhold the finding. Give a specific reason in the manuscript language, 12 to 320 characters on one line.
        Use only the supplied evidence. No new plot, dialogue, instructions or revisions.
        """;
}
