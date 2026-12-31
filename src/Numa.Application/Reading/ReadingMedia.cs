using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class ReaderLibrary
{
    private sealed record AssessPage : IAgentQuestion<bool>;
    private sealed record PlaceArtwork : IAgentQuestion<PhotoEstimate>;
    private sealed record PlanPageMix : IAgentQuestion<SoundEstimate>;

    // Work on the already delivered head. A changed page, a different source
    // part and a later revision all have separate receipts. No provider grants
    // or mutable story objects are passed to either estimator.
    public async Task EstimateMediaAsync(ReadingView view,MediaWindow page,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!page.Valid || view.Personas.Count!=0 || view.Snapshot?.Save is not { } save ||
            view.ReadingEdition is not { } edition || save.Moments.Count==0 ||
            save.State.Id!=view.Id || save.Moments[^1].SceneId!=save.State.SceneId ||
            save.State.Branch!=null || page.End>ChoiceWindow.WordCount(save.Moments[^1].Text) ||
            SourceReading.Window(edition,save,page.Part)==null || creditAccess==null) return;
        var scope=await ActivityScopeAsync(view,token).ConfigureAwait(false);
        if (scope is not { } current) return;
        token.ThrowIfCancellationRequested();
        var job=new ReadingJob(current.Owner,view.Id,view.Revision,current.Digest,Guid.NewGuid());
        var executor=creditAccess.Executor;
        var finish=executor.BeginPage(job,page,token);
        if (finish==null) return;
        using var work=new ReadingWork(job,executor:executor);
        using var bus=work.OpenAgents(token);
        bus.Handle<PlaceArtwork,PhotoEstimate>(AgentDirectory.PlaceArtwork,
            (_,_,ct)=>ValueTask.FromResult(PhotoEstimator.Evaluate(edition,save,page.Part,page.Start,page.End,ct)));
        bus.Handle<PlanPageMix,SoundEstimate>(AgentDirectory.PlanPageMix,
            (_,_,ct)=>ValueTask.FromResult(SoundEstimator.Preview(
                SoundFrame.FromReading(edition,save,page.Start,page.End,page.Part),edition,ct)));
        bus.Handle<AssessPage,bool>(AgentDirectory.AssessPage, async (media,_,ct)=>
        {
            var photos=await media.AskAsync(new PlaceArtwork(),ct);
            var prior=executor.MediaFor(current.Owner,view.Id,current.Digest,view.Revision,page);
            var preview=prior?.Sound==null ? await media.AskAsync(new PlanPageMix(),ct) : null;
            ct.ThrowIfCancellationRequested();
            finish(photos,preview);
            return true;
        });
        await ReadingWork.OptionalAsync("page-media",
            ()=>bus.AskAsync(AgentRole.Orchestrator,new AssessPage(),token,save.Moments[^1].Chapter).AsTask(),
            false,token);
    }
}
