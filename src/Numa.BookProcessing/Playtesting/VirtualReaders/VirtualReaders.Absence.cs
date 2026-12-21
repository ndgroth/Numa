using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public static partial class VirtualReaders
{
    // Keep an unavailable positive case visibly skipped. Probe the corresponding
    // boundary on a real scene, then take an offered step to verify recovery.
    private static async Task<VirtualPath?> ProbeAbsenceAsync(StoryPackage package,PublishedBook edition,Planner plan,
        string strategy,CancellationToken token)
    {
        if (strategy==Events && edition.Book.EventRules.Count!=0 ||
            strategy==Markers && edition.Book.Scenes.Any(s=>s.Interventions.Count!=0)) return null;
        var (id,label)=strategy switch
        {
            Markers=>("unmarked-passage","Reject an unscheduled source intervention"),
            Events=>("idle-clock","Wait one minute without any scheduled events"),
            _=>("missing-object","Reject retrieval when the object is absent")
        };
        var scenario=plan.Start(Explore);
        var run=new Run(edition,plan,scenario,id) { Probed=true };
        run.Open(package);
        while (!run.Finished && run.Steps.Count<ProbeLimit-1)
        {
            token.ThrowIfCancellationRequested();
            var scene=run.Scene;
            var state=run.Save.State;
            var forward=plan.Onward(run);
            VirtualStep? test=null;
            if (scene.Id!="choose-viewpoint" && scene.ViewpointId!="source-narrator")
            {
                const string retrieve="retrieve the unlisted parcel";
                const string wait="wait 1 minute";
                test=strategy switch
                {
                    Markers when run.Save.Moments[^1].Menu?.FirstOrDefault() is { } menu &&
                        !GuidInCommand(menu.Id) => new(scene.Id,"reject-intervention",menu.Id,Offset:1),
                    Events when state.Minute<int.MaxValue && scene.Interventions.Count==0 &&
                        !StoryEngine.NamesPreparedAction(edition.Book,state,wait) &&
                        StoryEngine.MatchAction(run.Options,wait)==null => new(scene.Id,"idle-clock",wait),
                    Objects when IncidentalActions.ParsePickup(retrieve) is { ExistingOnly:true } intent &&
                        !IncidentalActions.CanAttempt(edition.Book,scene,state,intent) &&
                        StoryEngine.MatchAction(run.Options,retrieve)==null => new(scene.Id,"reject",retrieve),
                    _=>null
                };
            }
            if (test!=null)
            {
                await run.ExecuteAsync(test,token);
                if (!run.Finished && plan.Onward(run) is { } recovery)
                    await run.ExecuteAsync(recovery,token);
                return run.Report(ProbeLimit) with { Strategy=label };
            }
            if (forward==null) break;
            await run.ExecuteAsync(forward,token);
        }
        return run.Failure==null ? null : run.Report(ProbeLimit) with { Strategy=label };
    }
}
