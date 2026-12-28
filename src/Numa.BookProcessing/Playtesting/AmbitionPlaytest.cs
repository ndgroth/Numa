using Numa.Core;

namespace Numa.BookStudio;

public sealed record AmbitionCoverage(int Version,int Proposed,int Reached,int Verified,
    int Contested,int Alliances,int Withdrawals,int Consequences)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DevelopmentCoverage? Development { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CircleCoverage? Circle { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AmbitionCoverage>? Segments { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NetworkCoverage? Network { get; init; }
}

public sealed record DevelopmentCoverage(int Readings,int ChangedDecisions,int ReturningFavors,int NewOutcomes,bool Verified)
{
    internal static bool Confirmed(int readings,int changed,int winners) =>
        readings==2 && changed>0 && winners==2;
}

internal static partial class AmbitionReview
{
    internal static AmbitionCoverage? Measure(StoryPackage package,StudioDraft draft,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (draft.Ambitions is not {Plans.Count:>0} study) return null;
        var probe=new AgencyPlaytest(package);
        if (study.Segments==null) return MeasurePart(package.Book,probe,study,token);
        var segments=study.Segments.Select(s=>MeasurePart(package.Book,probe,s,token)).ToArray();
        return Totals(segments) with { Segments=segments,Network=Continuous(package.Book,probe,study,token) };
    }

    private static AmbitionCoverage MeasurePart(BookEdition book,AgencyPlaytest probe,AmbitionStudy study,CancellationToken token)
    {
        int reached=0,verified=0,contested=0,alliances=0,withdrawals=0,consequences=0;
        foreach (var plan in study.Plans)
        {
            token.ThrowIfCancellationRequested();
            var id=Competition(plan);
            var rules=book.EventRules.Where(r=>r.Initiative?.Ambition?.Competition==id).ToDictionary(r=>r.Id);
            if (rules.Count!=RulesPerPlan || book.FindScene(rules.First().Value.SiteSceneId) is not {} site ||
                site.Chapter!=plan.Chapter || site.ViewpointId!=plan.Viewpoint) continue;
            var wins=new HashSet<string>();
            bool offered=false,alliance=false,withdrawn=false,contest=false;
            foreach (var entry in probe.HistoryVisits(site,token).Take(3))
            {
                var moves=StoryEngine.Available(book,entry);
                if (!new[]{plan.First,plan.Second}.All(s=>moves.Any(m=>m.Label==s.Encourage.Label))) continue;
                offered=true;
                try
                {
                    bool original=Play(entry,null);
                    bool a=Play(entry,plan.First);
                    bool b=Play(entry,plan.Second);
                    if (original && a && b && wins.Count==2 && alliance && withdrawn)
                    {
                        verified++;
                        break;
                    }
                }
                catch (InvalidOperationException) { /* Unavailable moves cannot verify an outcome. */ }
            }
            if (offered) reached++;
            if (alliance) alliances++;
            if (withdrawn) withdrawals++;
            if (contest) contested++;
            consequences+=wins.Count;

            bool Play(Reading before,AmbitionSide? preference)
            {
                if (Encounter(book,plan,rules,before,preference,token) is not {} run) return false;
                wins.Add(run.Winner);
                if (run.Decisions.Values.Contains("withdraw")) contest=withdrawn=true;
                if (run.Decisions.Values.Contains("help") &&
                    new[]{plan.First,plan.Second}.All(s=>run.Return.SocialHistory.Any(h=>h.Kind=="alliance" &&
                        h.Key==id && h.ActorId==s.ActorId && h.Minute==before.Minute+plan.Delay+1))) alliance=true;
                return true;
            }
        }
        return new(study.Version,study.Plans.Count,reached,verified,contested,alliances,withdrawals,consequences)
        {
            Development=study.Development==null ? null : Compare(probe,book,study.Plans[0],study.Plans[1],token),
            Circle=study.Circle==null ? null : CompareCircle(probe,book,study.Plans[0],study.Plans[1],study.Circle,token)
        };
    }

    private sealed record EncounterResult(Reading Return,string Winner,IReadOnlyDictionary<string,string> Decisions);

    private static EncounterResult? Encounter(BookEdition book,AmbitionPlan plan,
        IReadOnlyDictionary<string,StoryEventRule> rules,Reading before,AmbitionSide? preference,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var current=before;
        if (preference!=null)
        {
            var signal=StoryEngine.ResolveCustom(book,current,preference.Encourage.Label);
            if (signal==null) return null;
            current=EditionPlaytest.Restore(StoryEngine.Apply(book,current,signal));
            if (current.Turns[^1].Passage!=preference.Encourage.Passage ||
                StoryEngine.Available(book,current).Any(a=>a.Label==plan.First.Encourage.Label ||
                    a.Label==plan.Second.Encourage.Label)) return null;
        }
        var until=before.Minute+plan.Delay+1;
        for (int step=0;step<4 && current.Minute<until;step++)
        {
            var next=PhysicalItems.Wait(book,current,$"wait {until-current.Minute} minutes")?.State;
            if (next==null || next.SceneId!=before.SceneId || next.Minute<=current.Minute) return null;
            current=EditionPlaytest.Restore(next);
        }
        var decisions=current.Events.Where(e=>rules.ContainsKey(e.RuleId) && e.Outcome==EventOutcome.Applied &&
            e.CauseRevision==before.Revision && e.ResolvedMinute==before.Minute+rules[e.RuleId].Delay)
            .Select(e=>rules[e.RuleId]).ToArray();
        if (decisions.Length!=2 || decisions.Count(r=>r.Initiative!.Ambition!.Method=="claim")!=1) return null;
        var winner=decisions.Single(r=>r.Initiative!.Ambition!.Method=="claim");
        var aim=winner.Initiative!.Ambition!;
        var won=winner.ActorId==plan.First.ActorId ? plan.First : plan.Second;
        var lost=won==plan.First ? plan.Second : plan.First;
        if (won.ActorId!=winner.ActorId || preference!=null && preference!=won) return null;
        if (aim.Followup==null || book.FindScene(aim.Followup.SceneId) is not {} destination ||
            destination.Chapter!=plan.LaterChapter ||
            AgencyPlaytest.FollowTo(book,current,destination,token) is not {} arrived) return null;
        var after=EditionPlaytest.Restore(arrived);
        if (!after.CharacterMemories.Any(m=>m.CharacterId==plan.Viewpoint && m.EventId==winner.Id &&
            m.SceneId==destination.Id && m.Item==won.Trace) ||
            StoryEngine.ResolveCustom(book,after,lost.Followup.Label)!=null ||
            StoryEngine.ResolveCustom(book,after,won.Followup.Label)!=aim.Followup.ActionId) return null;
        var result=EditionPlaytest.Restore(StoryEngine.Apply(book,after,aim.Followup.ActionId));
        if (result.SceneId!=destination.Id || result.Turns[^1].Passage!=won.Followup.Passage ||
            StoryEngine.Available(book,result).Any(m=>m.Id==aim.Followup.ActionId) ||
            !StoryEngine.Available(book,result).Any(m=>m.To!=null && m.To!=destination.Id)) return null;
        // Verify the optional action on a fork. Keep the unaltered return
        // so the comparison can leave both later reading decisions alone.
        return new(after,winner.ActorId,decisions.ToDictionary(r=>r.ActorId,r=>r.Initiative!.Ambition!.Method));
    }

    private sealed record EncounterPair(EncounterResult Early,EncounterResult Later);

    private static IEnumerable<List<EncounterPair>> MatchedReadings(AgencyPlaytest probe,BookEdition book,AmbitionPlan first,
        AmbitionPlan next,bool development,CancellationToken token)
    {
        Dictionary<string,StoryEventRule> Rules(AmbitionPlan plan)
        {
            var id=Competition(plan);
            return book.EventRules.Where(r=>r.Initiative?.Ambition?.Competition==id).ToDictionary(r=>r.Id);
        }
        var opening=Rules(first);
        var later=Rules(next);
        if (opening.Count!=RulesPerPlan || later.Count!=RulesPerPlan ||
            book.FindScene(opening.First().Value.SiteSceneId) is not {} start ||
            book.FindScene(later.First().Value.SiteSceneId) is not {} finish) yield break;
        var link=Competition(first);
        if (development && later.Values.Any(r=>r.Initiative!.Ambition!.PreviousCompetition!=link)) yield break;
        foreach (var entry in probe.HistoryVisits(start,token).Take(3))
        {
            var runs=new List<EncounterPair>(2);
            foreach (var choice in new[]{first.First,first.Second})
            {
                try
                {
                    if (Encounter(book,first,opening,entry,choice,token) is not {} early ||
                        development && early.Return.Events.Count(e=>opening.ContainsKey(e.RuleId) && e.Preparation!=null)!=2 ||
                        AgencyPlaytest.FollowTo(book,early.Return,finish,token) is not {} visit ||
                        Encounter(book,next,later,EditionPlaytest.Restore(visit),null,token) is not {} run) continue;
                    runs.Add(new(early,run));
                }
                catch (InvalidOperationException) { /* A missing route cannot verify a change. */ }
            }
            yield return runs;
        }
    }

    private static DevelopmentCoverage Compare(AgencyPlaytest probe,BookEdition book,AmbitionPlan first,
        AmbitionPlan next,CancellationToken token)
    {
        var best=new DevelopmentCoverage(0,0,0,0,false);
        var competition=Competition(next);
        foreach (var readings in MatchedReadings(probe,book,first,next,true,token))
        {
            var runs=readings.Select(p=>p.Later).ToList();
            int favors=readings.Count(p=>p.Early.Decisions[p.Later.Winner]=="help" &&
                p.Later.Decisions[p.Early.Winner]=="help" &&
                p.Later.Return.SocialHistory.Any(h=>h.Kind=="reaction" && h.Key==competition &&
                    h.ActorId==p.Later.Winner && h.SubjectId==p.Early.Winner));
            int changed=runs.Count==2 ? runs[0].Decisions.Count(p=>runs[1].Decisions[p.Key]!=p.Value) : 0;
            int winners=runs.DistinctBy(r=>r.Winner).Count();
            var comparison=new DevelopmentCoverage(runs.Count,changed,favors,winners,
                DevelopmentCoverage.Confirmed(runs.Count,changed,winners));
            if (comparison.Verified) return comparison;
            if (comparison.Readings>best.Readings) best=comparison;
        }
        return best;
    }
}
