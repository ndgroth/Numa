using Numa.Core;

namespace Numa.BookStudio;

internal static partial class InitiativeReview
{
    internal static IReadOnlyList<StoryEventRule> Compile(StudioDraft draft,IReadOnlyList<string> playable)
    {
        if (draft.Initiatives is not { Goals.Count: > 0 } study) return [];
        var result = new List<StoryEventRule>();
        var scenes = draft.Scenes.GroupBy(s => s.Viewpoint).SelectMany(g => g.OrderBy(s => s.Order)
            .Select((s,i) => (Key:(s.Viewpoint,s.Order),Id:EditionCompiler.RouteSceneId(s.Viewpoint,i))))
            .ToDictionary(p => p.Key,p => p.Id);
        foreach (var goal in study.Goals)
        {
            if (!draft.IncludesCompleteSource && !playable.Contains(goal.Viewpoint)) continue;
            var site = scenes[(goal.Viewpoint,goal.Order)];
            var key = Key(site,goal);
            var ask = new StoryEventRule(key+".ask",null,goal.ActorId,site,goal.Question)
            {
                OnEntry=[site], Permanent=true, Delay=goal.Delay, Topic=goal.Topic,
                Evidence=goal.Evidence.Quote,
                Initiative=new(10) { Inquiry=new(goal.Topic,goal.Question) { SourceId=goal.SourceId } }
            };
            result.Add(ask);
            var outcomes = new List<StoryEventRule> { ask };

            // A second source and a physical check compete at the moment
            // of need. The usual scoring rules can prefer a reliable source,
            // or use the visible clue when that person is unavailable.
            var inspect = new StoryEventRule(key+".inspect",null,goal.ActorId,site,goal.Question)
            {
                AfterEvent=ask.Id, Permanent=true, Delay=goal.RetryAfter, Topic=goal.Topic,
                Evidence=goal.Observation.Quote,
                Initiative=new(10) { AfterResult="unanswered",
                    Inquiry=new(goal.Topic,goal.Question) { Sense="sight",Observation=goal.Observation.Quote } }
            };
            if (goal.AlternateId is { } alternate && goal.AlternateQuestion is { } question)
            {
                var compare = key+".compare";
                var consult = inspect with
                {
                    Id=key+".consult",PlanId=compare,Intention=question,Evidence=goal.Evidence.Quote,
                    Initiative=new(10) { AfterResult="unanswered",Inquiry=new(goal.Topic,question) { SourceId=alternate } }
                };
                result.Add(consult);
                outcomes.Add(consult);
                result.Add(inspect with { PlanId=compare });
                // A failed second conversation cannot start a cycle.
                var verify = inspect with { Id=key+".verify",AfterEvent=consult.Id };
                result.Add(verify);
                outcomes.Add(verify);
            }
            else result.Add(inspect);
            outcomes.Add(inspect);
            if (goal.Sharing is { } sharing)
                foreach (var parent in outcomes)
                    result.AddRange(SharingRules(parent,sharing));
            foreach (var later in goal.Revisits ?? [])
            {
                var destination=scenes[(goal.Viewpoint,later.Order)];
                var local=study.Goals.FirstOrDefault(g=>g.Viewpoint==goal.Viewpoint && g.Order==later.Order &&
                    g.ActorId==goal.ActorId && g.SourceId==later.ContactId && g.Topic==goal.Topic);
                result.AddRange(BuildRevisitRules(ask,later,destination,
                    local==null ? null : Key(destination,local)+".ask"));
            }
        }
        return result;
    }

    private static string Key(string site,IndependentGoal goal) =>
        "initiative."+ManuscriptCast.Hash(new {site,goal.ActorId,goal.Evidence})[..24];

    // Four methods compete once, at the later encounter. No private purpose,
    // invented answer or knowledge from the earlier site is copied here.
    private static IEnumerable<StoryEventRule> BuildRevisitRules(StoryEventRule earlier,GoalRevisit visit,string site,
        string? local)
    {
        var plan=earlier.Id+".revisit."+ManuscriptCast.Hash(site)[..16];
        var source=new GoalResumption(earlier.Id,visit.MaxAgeMinutes) { LocalInquiryId=local };
        var topic=earlier.Topic!;
        StoryEventRule Option(string key,Initiative action,string evidence) =>
            new(plan+"."+key,null,earlier.ActorId,site,action.Inquiry?.Question ?? topic)
            {
                PlanId=plan,Topic=topic,Permanent=true,OnEntry=[site],Delay=visit.Delay,
                Evidence=evidence,Initiative=action with { Resumption=source }
            };
        yield return Option("ask",new(10) { Inquiry=new(topic,visit.Question) { SourceId=visit.ContactId } },
            visit.Evidence.Quote);
        yield return Option("inspect",new(9) { Inquiry=new(topic,visit.Question)
            { Sense="sight",Observation=visit.Observation.Quote } },visit.Observation.Quote);
        yield return Option("report",new(10) { Relay=new(visit.ContactId) },visit.Evidence.Quote);
        yield return Option("withhold",new(9),visit.Evidence.Quote);
    }

    // Exactly one of these causes can supply an answer during play.
    // Each report reads its actual content from the actor's current memory.
    private static IEnumerable<StoryEventRule> SharingRules(StoryEventRule parent,SharingPlan sharing)
    {
        var outcome = parent.Initiative!.Inquiry!.SourceId != null ? "answered" : "completed";
        var plan = sharing.RivalId == null ? null : parent.Id+".decision";
        StoryEventRule Tell(string id,string recipient,string? rival,StudioEvidence evidence) =>
            new(id,null,parent.ActorId,parent.SiteSceneId,parent.Topic!)
            {
                Topic=parent.Topic, Evidence=evidence.Quote, Delay=sharing.Delay, Permanent=true,
                PlanId=plan, AfterEvent=parent.Id,
                Initiative=new(10) { AfterResult=outcome,Relay=new(recipient) { Support=rival != null },
                    Alignment=rival == null ? null : new(recipient,rival) }
            };
        var first = Tell(parent.Id+".share",sharing.RecipientId,sharing.RivalId,sharing.Evidence);
        yield return first;
        if (sharing.RivalId is { } rival)
            yield return Tell(parent.Id+".other",rival,sharing.RecipientId,sharing.RivalEvidence!);
        if (sharing.NextId is { } next)
            yield return new(first.Id+".pass",null,sharing.RecipientId,parent.SiteSceneId,parent.Topic!)
            {
                Topic=parent.Topic,Evidence=sharing.NextEvidence!.Quote,Delay=sharing.NextDelay!.Value,
                Permanent=true,AfterEvent=first.Id,Initiative=new(10) { AfterResult="received",Relay=new(next) }
            };
    }
}
