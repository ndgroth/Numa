using Numa.Core;

namespace Numa.BookStudio;

// A rehearsal precedes the remaining import stages. Check the same pair on
// the finished edition, against the exact action rather than any difference.
public sealed record DecisionRepairCoverage(int Version,int Tested,int Verified,int Suggested)
{
    internal bool Matches(DecisionDevelopment study) =>
        Version==1 && Tested==study.Verified.Count && Verified>=0 && Verified<=Tested &&
        Suggested>=0 && Suggested<=Verified;

    internal static DecisionRepairCoverage? Measure(StoryPackage edition,StudioDraft draft,ImportedBook? source,
        CancellationToken token)
    {
        if (source==null || draft.DecisionReview is not {Version:2,Verified.Count:>0} study ||
            source.Sha256!=study.SourceHash || !study.Matches(draft) || !LiteraryDirection.Valid(draft,source))
            return null;
        var probe=new AgencyPlaytest(edition);
        int verified=0,suggested=0;
        foreach (var row in study.Verified)
        {
            token.ThrowIfCancellationRequested();
            var route=draft.Scenes.Where(s=>s.Viewpoint==row.Viewpoint).OrderBy(s=>s.Order).ToArray();
            int origin=Array.FindIndex(route,s=>s.Order==row.Order);
            int later=Array.FindIndex(route,s=>s.Order==row.LaterOrder);
            if (origin<0 || later<=origin) continue;
            var site=EditionCompiler.RouteSceneId(row.Viewpoint,origin);
            var target=EditionCompiler.RouteSceneId(row.Viewpoint,later);
            string Choice(string label)=>EditionCompiler.RouteChoiceId(site,
                route[origin].Choices.FindIndex(c=>c.Label==label)+1);
            string selected=Choice(row.Choice),other=Choice(row.Alternative);
            var earned=EditionCompiler.CallbackId(selected);
            if (edition.Book.FindScene(site) is not {} start ||
                !start.Actions.Any(a=>a.Id==selected && a.Label==row.Choice) ||
                !start.Actions.Any(a=>a.Id==other && a.Label==row.Alternative) ||
                edition.Book.FindScene(target) is not {} end ||
                !end.Actions.Any(a=>a.Id==earned && a.Label==row.Opportunity)) continue;
            var result=probe.Probe(site,selected,other,token,earned,target);
            if (!result.Verified || !result.FirstEarned || result.LaterSceneId!=target || result.LaterActionId!=earned)
                continue;
            verified++;
            if (result.Suggested) suggested++;
        }
        return new(1,study.Verified.Count,verified,suggested);
    }
}
