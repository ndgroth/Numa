using Numa.Core;

namespace Numa.BookStudio;

public sealed record NetworkCoverage(int Readings,int Encounters,int ChapterSpan,int Reports,
    int ReputationGains,int PeakReputation,bool Verified);

internal static partial class AmbitionReview
{
    private static AmbitionCoverage Totals(IReadOnlyList<AmbitionCoverage> rows) =>
        new(NetworkVersion,rows.Sum(s=>s.Proposed),rows.Sum(s=>s.Reached),rows.Sum(s=>s.Verified),
            rows.Sum(s=>s.Contested),rows.Sum(s=>s.Alliances),rows.Sum(s=>s.Withdrawals),rows.Sum(s=>s.Consequences));

    private static int Span(AmbitionStudy study) =>
        study.Plans.Max(p=>p.LaterChapter)-study.Plans.Min(p=>p.Chapter);

    private static bool Confirmed(AmbitionStudy study,NetworkCoverage run) =>
        run.Readings==study.Plans.DistinctBy(p=>p.Viewpoint).Count() && run.Encounters==study.Plans.Count &&
        run.Reports==Segments(study).Count(s=>s.Circle!=null) && run.ReputationGains==run.Reports;

    internal static bool ValidNetworkCoverage(AmbitionStudy study,AmbitionCoverage report)
    {
        if (study.Version!=NetworkVersion || study.Segments is not {Count:>=2 and <=SegmentLimit} parts ||
            report is not {Version:NetworkVersion,Segments:{} rows,Network:{} run,Development:null,Circle:null} ||
            rows.Count!=parts.Count || rows.Any(r=>r==null || r.Network!=null || r.Segments!=null ||
                r.Proposed is <0 or >Limit || r.Reached is <0 or >Limit || r.Verified is <0 or >Limit ||
                r.Contested is <0 or >Limit || r.Alliances is <0 or >Limit || r.Withdrawals is <0 or >Limit ||
                r.Consequences is <0 or >2*Limit) ||
            (report with {Segments=null,Network=null})!=Totals(rows)) return false;
        int routes=study.Plans.DistinctBy(p=>p.Viewpoint).Count();
        int reports=parts.Count(p=>p.Circle!=null);
        return run.Readings>=0 && run.Readings<=routes && run.Encounters>=run.Readings &&
            run.Encounters<=study.Plans.Count && run.ChapterSpan==Span(study) &&
            run.Reports>=0 && run.Reports<=reports && run.Reports*2<=run.Encounters &&
            run.ReputationGains>=0 && run.ReputationGains<=run.Reports &&
            run.PeakReputation is >=0 and <=10 && (run.ReputationGains>0 || run.PeakReputation==0) &&
            run.Verified==Confirmed(study,run);
    }

    // Follow the same history through every encounter for a viewpoint. The
    // earlier optional investigation stays on a separate fork. A second pair
    // must not get a clean slate or a second copy of the first person's report.
    private static NetworkCoverage Continuous(BookEdition book,AgencyPlaytest probe,AmbitionStudy study,
        CancellationToken token)
    {
        int readings=0,encounters=0,reports=0,gains=0,peak=0;
        var circles=Segments(study).Where(s=>s.Circle!=null).ToArray();
        var witnesses=circles.Select(p=>Competition(p.Plans[0])).ToHashSet();
        var later=circles.ToDictionary(p=>Competition(p.Plans[1]),p=>p.Circle!);
        var rulesById=book.EventRules.Where(r=>r.Initiative?.Ambition!=null)
            .GroupBy(r=>r.Initiative!.Ambition!.Competition)
            .ToDictionary(g=>g.Key,g=>g.ToDictionary(r=>r.Id));
        foreach (var group in study.Plans.GroupBy(p=>p.Viewpoint))
        {
            Reading? current=null;
            int visited=0;
            foreach (var plan in group.OrderBy(p=>p.Order))
            {
                token.ThrowIfCancellationRequested();
                var id=Competition(plan);
                if (!rulesById.TryGetValue(id,out var rules) || rules.Count!=RulesPerPlan ||
                    book.FindScene(rules.First().Value.SiteSceneId) is not {} site) break;
                try
                {
                    current=current==null ? probe.HistoryVisits(site,token).FirstOrDefault() :
                        AgencyPlaytest.FollowTo(book,current,site,token);
                    var gesture=witnesses.Contains(id) ? plan.Second : null;
                    if (current==null || Encounter(book,plan,rules,EditionPlaytest.Restore(current),
                        gesture,token) is not {} run) break;
                    current=run.Return;
                    encounters++;
                    if (!later.TryGetValue(id,out var circle)) { visited++; continue; }
                    var report=book.EventRules.SingleOrDefault(r=>r.Initiative?.Relay?.Circle?.LaterCompetition==id);
                    if (report==null || !current.Events.Any(e=>e.RuleId==report.Id && e.Outcome==EventOutcome.Applied)) break;
                    reports++;
                    if (!current.SocialHistory.Any(h=>h.Key==report.Id && h.ActorId==circle.ListenerId &&
                        h.SubjectId==circle.HelperId && h.Reputation?.Applied==1)) break;
                    gains++;
                    peak=Math.Max(peak,SocialDynamics.Attitude(current,circle.ListenerId,circle.HelperId).Reputation);
                    if (run.Winner!=circle.HelperId || run.Decisions[circle.ListenerId]!="help" ||
                        !current.SocialHistory.Any(h=>h.Key==id && h.Kind=="alliance" &&
                            h.ActorId==circle.ListenerId && h.SubjectId==circle.HelperId)) break;
                    visited++;
                }
                catch (InvalidOperationException) { break; }
            }
            if (visited==group.Count()) readings++;
        }
        var result=new NetworkCoverage(readings,encounters,Span(study),reports,gains,peak,false);
        return result with { Verified=Confirmed(study,result) };
    }
}
