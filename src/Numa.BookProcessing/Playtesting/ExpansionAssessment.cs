using Numa.Core;

namespace Numa.BookStudio;

internal enum ExpansionStatus { Approved, Candidate, Incomplete, Authored, Unmarked }
internal sealed record ExpansionSite(Scene Scene,StoryAction? Action,ExpansionStatus Status,string Reason,int? DraftIndex);

internal static class ExpansionAssessment
{
    internal static bool HasExchange(Scene scene) =>
        scene.Speech.Any(s=>s.CharacterId==scene.ViewpointId) &&
        scene.People.Any(p=>p.Id!=scene.ViewpointId && p.CanConverse && !string.IsNullOrWhiteSpace(p.Name) &&
            scene.Speech.Any(s=>s.CharacterId==p.Id));

    // Attributed words identify material an editor can inspect. Neither
    // conversation nor an adult catalogue rating establishes agreement.
    internal static IReadOnlyList<ExpansionSite> Inspect(BookEdition book,StudioDraft? draft,CancellationToken token)
    {
        var index = (draft?.Scenes ?? []).Index().GroupBy(p=>p.Item.Viewpoint)
            .SelectMany(g=>g.OrderBy(p=>p.Item.Order).Select((p,i)=>(Id:EditionCompiler.RouteSceneId(g.Key,i),p.Index,p.Item)))
            .ToDictionary(p=>p.Id,StringComparer.Ordinal);
        var sites=new List<ExpansionSite>();
        foreach (var scene in book.Scenes)
        {
            token.ThrowIfCancellationRequested();
            if (scene.Ending || scene.ViewpointId==FullBookCompiler.BaselineId || PovChoices.IsPicker(book,scene)) continue;
            int? edit=index.TryGetValue(scene.Id,out var located) && located.Item.Passage==scene.Passage &&
                located.Item.Viewpoint==scene.ViewpointId && located.Item.Chapter==scene.Chapter ? located.Index : null;
            bool reviewable=ExpansionRules.Reviewable(scene);
            var marked=scene.ContentNotice?.SexualContent>0 ||
                scene.Direction?.Techniques.GetValueOrDefault("tradition") is "adult romance" or "erotic fiction" or "consensual power exchange";
            var paired=HasExchange(scene);
            void Add(ExpansionStatus status,string reason,StoryAction? action=null) =>
                sites.Add(new(scene,action,status,reason,edit));
            if (scene.Expansion!=null) Add(ExpansionStatus.Approved,"Opening approved. Live eligibility depends on this reading.");
            else if (!reviewable) Add(ExpansionStatus.Authored,"Conditional, cut, alternate or locked passage.");
            else if (marked && paired) Add(ExpansionStatus.Candidate,"Marked opening with two attributed speakers. Verify ages, meaning and boundaries.");
            else if (marked) Add(ExpansionStatus.Incomplete,"Marked opening lacks two attributed participants who can converse.");
            else if (paired) Add(ExpansionStatus.Incomplete,"Two attributed speakers, no scene-level designation. Dialogue alone establishes no consent.");
            else Add(ExpansionStatus.Unmarked,"No structured evidence for review.");
            foreach (var action in scene.Actions)
            {
                if (action.Participation is not { } step) continue;
                if (action.Expansion!=null) Add(ExpansionStatus.Approved,"Stage approved. A matching voluntary turn is still required.",action);
                else if (reviewable && step is { Kind:"voluntary",Stage:not null } &&
                    scene.Actions.Any(a=>a.Participation is { Kind:"agreed",Roles.Intimate:true } agreement &&
                        agreement.Scope==step.Scope)) Add(ExpansionStatus.Candidate,"Adult agreement and voluntary stage. Verify the outcome cue.",action);
                else Add(ExpansionStatus.Authored,"Keep this decision as authored. Only a verified voluntary adult stage can qualify.",action);
            }
        }
        return sites;
    }
}

internal sealed partial class AgencyPlaytest
{
    internal (int Visited,int Eligible,int Replayed) ProbeExpansions(IReadOnlyList<ExpansionSite> sites,CancellationToken token)
    {
        int visited=0, eligible=0, replayed=0;
        var targets=sites.OrderBy(s=>s.Status).ThenBy(s=>s.Scene.Chapter).DistinctBy(s=>s.Scene.Id).Take(12);
        foreach (var target in targets)
        {
            var scene=target.Scene;
            if (Visits(scene,token).FirstOrDefault() is not { } state) continue;
            visited++;
            var approval=ExpansionRules.ForScene(book,scene,state);
            if (approval!=null) eligible++;
            if (approval==ExpansionRules.ForScene(book,scene,EditionPlaytest.Restore(state))) replayed++;
            if (target.Action?.Expansion!=null && VerifyParticipation(scene,state,target.Action,token)==true) eligible++;
        }
        return (visited,eligible,replayed);
    }
}
