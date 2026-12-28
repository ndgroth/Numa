using Numa.Core;

namespace Numa.BookStudio;

public sealed record CircleCoverage(int Readings,int Reports,int ReputationChanges,int NewAlliances,int NewOutcomes,bool Verified)
{
    internal static bool Confirmed(int readings,int reports,int reputationChanges,int newAlliances,int newOutcomes) =>
        readings==2 && reports==1 && reputationChanges==1 && newAlliances==1 && newOutcomes==2;
}

internal static partial class AmbitionReview
{
    private static CircleCoverage CompareCircle(AgencyPlaytest probe,BookEdition book,AmbitionPlan first,
        AmbitionPlan next,SocialCircle circle,CancellationToken token)
    {
        var best=new CircleCoverage(0,0,0,0,0,false);
        var later=Competition(next);
        var link=new CircleReport(Competition(first),later);
        if (book.EventRules.SingleOrDefault(r=>r.Initiative?.Relay?.Circle==link) is not {} report ||
            report.ActorId!=circle.WitnessId || report.Initiative!.Relay!.ToId!=circle.ListenerId)
            return best;
        foreach (var readings in MatchedReadings(probe,book,first,next,false,token))
        {
            int completed=0,reports=0,reputation=0,allies=0;
            var winners=new HashSet<string>();
            foreach (var (early,run) in readings)
            {
                var state=run.Return;
                bool told=state.Events.Any(e=>e.RuleId==report.Id && e.Outcome==EventOutcome.Applied);
                bool earned=early.Winner==circle.WitnessId && early.Decisions[circle.HelperId]=="help";
                if (told!=earned) continue;
                completed++;
                winners.Add(run.Winner);
                if (!told || !state.CharacterMemories.Any(m=>m.CharacterId==circle.ListenerId &&
                    m.SceneId==report.SiteSceneId && m.Item==first.First.Assist && m.Kind=="account-heard" &&
                    m.ReportedBy==circle.WitnessId)) continue;
                reports++;
                if (!state.SocialHistory.Any(h=>h.Key==report.Id && h.ActorId==circle.ListenerId &&
                    h.SubjectId==circle.HelperId && h.Reputation is {Applied:1} change &&
                    change.Statement==first.First.Assist)) continue;
                reputation++;
                if (run.Winner==circle.HelperId && run.Decisions[circle.ListenerId]=="help" &&
                    new[]{circle.HelperId,circle.ListenerId}.All(actor=>state.SocialHistory.Any(h=>
                        h.Kind=="alliance" && h.Key==later && h.ActorId==actor))) allies++;
            }
            var comparison=new CircleCoverage(completed,reports,reputation,allies,winners.Count,
                CircleCoverage.Confirmed(completed,reports,reputation,allies,winners.Count));
            if (comparison.Verified) return comparison;
            if (comparison.Readings>best.Readings) best=comparison;
        }
        return best;
    }
}
