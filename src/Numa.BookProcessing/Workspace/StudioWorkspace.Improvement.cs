namespace Numa.BookStudio;

public sealed partial class StudioWorkspace
{
    internal static ImprovementPlan? ImprovementFor(StudioProject project, StudioDraft? draft, EditionPlaytestReport? report)
    {
        if (project.Build == null || project.Draft != project.Build || project.Review?.Build != project.Build ||
            draft?.Literary==null || report?.Intelligence == null) return null;
        return SceneImprovement.Plan(draft,report);
    }

    // Only the explicit operation below may spend on a saved build. The local
    // compile must reuse its validated checkpoints and complete before switching
    // the project manifest. A failure leaves the reviewed edition available.
    internal async Task ImproveAnalysisAsync(Guid id,string expected,int maximum,CancellationToken token)
    {
        if (personal || maximum is <1 or >SceneImprovement.Maximum)
            throw new InvalidOperationException("Choose a valid Book Studio review size.");
        var gate = Gate(id);
        await gate.WaitAsync(token);
        try
        {
            RequireIdle(id);
            var project = Project(id);
            if (project.Draft!=expected || project.Build!=expected || string.IsNullOrEmpty(expected))
                throw new InvalidOperationException("The draft has changed. Check the latest assessment before improving it.");
            var draft = Draft(project);
            var plan = ImprovementFor(project,draft,PlaytestReport(project));
            if (plan==null || maximum>plan.Targets.Count)
                throw new InvalidOperationException("The selected review is no longer available.");
            PublicationReadiness.VerifyReviewedBuild(BuildPath(project),project);
            var source = Source(id);
            if (draft.Literary?.SourceHash!=source.Sha256 || LiteraryAnalysis.Problems(draft.Literary,source).Count!=0)
                throw new InvalidDataException("Rebuild the complete manuscript before requesting an improvement.");
            await modelSlot.WaitAsync(token);
            try
            {
                using var scope = services.CreateScope();
                var provider = PreparationWriter(Writer(scope));
                if (!provider.Enabled) throw new InvalidOperationException("Configure the authoring provider before improving a draft.");
                var selected = new ImprovementPlan(plan.Targets.Take(maximum).ToArray());
                var updated = await SceneImprovement.ImproveAsync(draft,selected,provider,AnalysisCache(project,"role-cache"),
                    new ProgressSink(p=>progress[id]=new(p.Stage,p.Detail,p.Completed,p.Total,true)),token);
                var count = selected.Targets.Count(t=>updated.Scenes[t.Index]!=draft.Scenes[t.Index]);
                var status = count==0
                    ? new StudioStatus("Review complete","No additional choice passed all checks. The draft is unchanged.")
                    : await CompileDraftAsync(project,source,updated,token,reviewEdit:true,localBuild:true);
                if (count>0) status = status with { Detail = $"Added {count} reviewed explorations. {status.Detail}" };
                progress[id] = status;
                Save(FileIn(id,"status.json"),status);
            }
            finally
            {
                if (progress.TryGetValue(id,out var status) && status.Busy) progress.TryRemove(id,out _);
                modelSlot.Release();
            }
        }
        finally { gate.Release(); }
    }
}
