using Numa.Core;

namespace Numa.BookStudio;

internal sealed record LiteraryProbe(ExpansionSite Site,bool Reached,bool Played,bool ExplicitEligible,
    IReadOnlyList<LiteraryTreatment> Available);

internal sealed partial class AgencyPlaytest
{
    // Test a small selected set from real openings. A positive result here
    // proves eligibility on a restored path, never that a provider was used.
    internal IReadOnlyList<LiteraryProbe> ProbeLiterary(IEnumerable<LiteraryPassage> passages,CancellationToken token)
    {
        var probes=new List<LiteraryProbe>();
        foreach (var passage in passages.Where(p=>!p.Narration)
            .OrderByDescending(p=>p.IsApproved).ThenByDescending(p=>p.Treatments.Count).Take(8))
        {
            token.ThrowIfCancellationRequested();
            var scene=passage.Scene;
            var result=new LiteraryProbe(passage.Site,false,false,false,[]);
            foreach (var before in Visits(scene,token).Take(2))
            {
                var saved=EditionPlaytest.Restore(before);
                result=result with {Reached=true};
                if (passage.Action is {} action)
                {
                    if (VerifyParticipation(scene,saved,action,token) is not {} eligible) continue;
                    result=result with {Played=true,ExplicitEligible=eligible};
                    break;
                }
                var available=passage.Treatments.Where(t=>t.Available(book,scene,before) &&
                    t.Available(book,scene,saved)).ToList();
                foreach (var target in passage.Treatments.Where(t=>t.AfterAction!=null).GroupBy(t=>t.AfterAction))
                {
                    token.ThrowIfCancellationRequested();
                    var choice=scene.Actions.Single(a=>a.Id==target.Key);
                    if (ConfirmAction(book,scene,saved,choice,[],includeMenu:true) is {} after)
                        available.AddRange(target.Where(t=>t.CanFollow(book,scene,after)));
                }
                var approved=ExpansionRules.ForScene(book,scene,before) is {} mark &&
                    ExpansionRules.ForScene(book,scene,saved)==mark;
                var menu=ReadingControls.AfterInterventions(scene,StoryEngine.Available(book,saved));
                var played=menu.Where(a=>Decision(a) && scene.Actions.Any(b=>a.Id==b.Id && a.Label==b.Label)).Take(3)
                    .Any(a=>ConfirmAction(book,scene,saved,a,[],includeMenu:true)!=null);
                result=result with {Played=played,ExplicitEligible=approved,Available=available};
                break;
            }
            probes.Add(result);
        }
        return probes;
    }

    private bool? VerifyParticipation(Scene scene,Reading state,StoryAction target,CancellationToken token)
    {
        if (target.Participation is not {} step) return null;
        for (int i=0;i<9;i++)
        {
            token.ThrowIfCancellationRequested();
            var choices=ReadingControls.AfterInterventions(scene,StoryEngine.Available(book,state));
            var action=choices.FirstOrDefault(a=>a.Id==target.Id && a.Label==target.Label) ??
                choices.FirstOrDefault(a=>a.Participation is {} prerequisite && prerequisite.Scope==step.Scope &&
                    prerequisite.Kind==(i==0 ? "agreed" : "voluntary"));
            if (action==null || ConfirmAction(book,scene,state,action,[],includeMenu:true) is not {} after) return null;
            if (action.Id==target.Id)
                return ExpansionRules.ForAction(book,scene,state,target,after) is {} mark &&
                    ExpansionRules.ForAction(book,scene,EditionPlaytest.Restore(state),target,EditionPlaytest.Restore(after))==mark;
            if (after.SceneId!=scene.Id) return null;
            state=after;
        }
        return null;
    }
}
