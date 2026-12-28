using Numa.Core;

namespace Numa.BookStudio;

public sealed record PlanCoverage(int Version,int Planned,int Verified,int BothSuggested,int WitnessedActions);

internal static partial class ConsequencePlanning
{
    // Recheck the final package. Later preparation may have added controls,
    // extra conditions or a competing use of the same words.
    internal static PlanCoverage? Measure(StoryPackage package,StudioDraft draft,CancellationToken token)
    {
        if (draft.ConsequencePlans is not { Plans.Count:>0 and <=MaxPlans } report) return null;
        token.ThrowIfCancellationRequested();
        if (!report.Matches(draft)) return new(1,report.Plans.Count,0,0,0);
        var probe = new AgencyPlaytest(package);
        int verified=0, suggested=0, witnessed=0;
        var routes = draft.Scenes.ToLookup(s => s.Viewpoint);
        foreach (var plan in report.Plans)
        {
            token.ThrowIfCancellationRequested();
            var route = routes[plan.Viewpoint].OrderBy(s => s.Order).ToArray();
            int here = Array.FindIndex(route,s => s.Order == plan.Order);
            int next = Array.FindIndex(route,s => s.Order == plan.LaterOrder);
            if (here < 0 || next <= here || plan.SkipLabel == null) continue;
            var sceneId = EditionCompiler.RouteSceneId(plan.Viewpoint,here);
            var targetId = EditionCompiler.RouteSceneId(plan.Viewpoint,next);
            var scene = package.Book.FindScene(sceneId);
            var target = package.Book.FindScene(targetId);
            if (scene == null || target == null) continue;
            string Action(string label) => EditionCompiler.RouteChoiceId(sceneId,
                route[here].Choices.FindIndex(c => c.Label == label)+1);
            bool Matches(PlannedPath path,string id) =>
                scene.Actions.Any(a => a.Id == id && a.Label == path.Label && a.Passage == path.Outcome &&
                    a.EmotionalEffect?.CharacterId == path.WitnessId && a.EmotionalEffect?.LaterBehavior == path.Reaction) &&
                target.Actions.Any(a => a.Id == EditionCompiler.CallbackId(id) && a.Label == path.LaterLabel &&
                    a.Passage == path.LaterOutcome);
            var first = Action(plan.First.Label);
            var second = Action(plan.Second.Label);
            var skip = Action(plan.SkipLabel);
            if (!Matches(plan.First,first) || !Matches(plan.Second,second) ||
                !scene.Actions.Any(a => a.Id == skip && a.Label == plan.SkipLabel)) continue;
            var proof = probe.ProvePlan(sceneId,first,second,skip,targetId,EditionCompiler.CallbackId(first),
                EditionCompiler.CallbackId(second),token);
            if (!proof.Verified) continue;
            verified++;
            if (proof.FirstSuggested && proof.SecondSuggested) suggested++;
            if (proof.FirstWitnessed) witnessed++;
            if (proof.SecondWitnessed) witnessed++;
        }
        return new(1,report.Plans.Count,verified,suggested,witnessed);
    }
}
