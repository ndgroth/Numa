using Numa.BookStudio;
using Numa.Core;
using System.Text.Json;

namespace Numa.Checks;

internal static class GoalRevisitPlaytestChecks
{
    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-revisit-play-");
        try
        {
            var (source,draft,actor)=await GoalRevisitChecks.PrepareAsync(temp.FullName);
            var package=EditionCompiler.Rehearse(draft,source,[actor]);
            var goal=draft.Initiatives!.Goals.Single();
            var later=goal.Revisits!.Single();
            var book=package.Book;
            var options=book.EventRules.Where(r=>r.Initiative?.Resumption!=null).ToDictionary(r=>r.Id);
            var parent=options.Values.Select(o=>o.Initiative!.Resumption!.EarlierRuleId).Distinct().Single();
            var site=options.Values.Select(o=>o.SiteSceneId).Distinct().Single();
            var probe=new InitiativePlaytest(book);
            Check.That(probe.Report()?.Revisits is { Proposed:1,Reached:0,Applied:0 },
                "publishing four tactics counts one proposed decision, without assuming it was reached");
            Check.Throws<OperationCanceledException>(()=>InitiativePlaytest.RehearseRevisits(package,new(true)),
                "cancellation is observed before rehearsing a later intention");

            var report=(await EditionPlaytest.RunAsync(package,draft,source:source)).Requests;
            var coverage=report?.Revisits;
            Check.That(coverage is { Version:1,Proposed:1,Reached:1,Applied:1 } &&
                coverage.Inquiries+coverage.Observations==1 && coverage.Reports+coverage.Withheld==1 &&
                InitiativePlaytest.RehearseRevisits(package)==coverage,
                "staying for the first observation changes the later decision across saved readings");
            var json=JsonSerializer.Serialize(report);
            Check.That(JsonSerializer.Deserialize<InitiativeRequestReview>(json)?.Revisits==coverage &&
                JsonSerializer.SerializeToElement(coverage).EnumerateObject().All(p=>p.Value.ValueKind==JsonValueKind.Number) &&
                !JsonSerializer.Serialize(new InitiativeRequestReview(1,[])).Contains("Revisits",StringComparison.Ordinal) &&
                !json.Contains(later.Purpose) && !json.Contains(goal.Topic),
                "only aggregate counts survive in the report and legacy reports retain their original shape");

            var start=package.StartReading($"as-{actor}");
            Reading Next(Reading s) => EditionPlaytest.Restore(StoryEngine.Apply(book,s,
                StoryEngine.Available(book,s).Single(ReadingControls.Continue).Id));
            Reading Wait(Reading s,int minutes) => EditionPlaytest.Restore(
                PhysicalItems.Wait(book,s,$"wait {minutes} minutes")!.Value.State);
            var skipped=Next(Next(start));
            Check.That(skipped.SceneId==site && !Wait(skipped,later.Delay).Events.Any(e=>
                options.ContainsKey(e.RuleId) && e.Outcome==EventOutcome.Applied),
                "entering the later scene before the conversation cannot substitute for having experienced it");

            var asked=Wait(start,goal.Delay);
            var arrived=Next(Next(asked));
            var index=arrived.Events.FindIndex(e=>options.ContainsKey(e.RuleId) && e.Outcome==EventOutcome.Pending);
            var pending=arrived.Events[index];
            Check.That(pending.ParentOccurrence==arrived.Events.FindIndex(e=>e.RuleId==parent && e.Outcome==EventOutcome.Applied) &&
                pending.ConsultationIndex is int receipt && arrived.SocialHistory[receipt] is {Kind:"consultation"} first &&
                first.ActorId==goal.ActorId && first.SubjectId==goal.SourceId && first.Key==goal.Topic &&
                pending.CauseRevision==arrived.Revision && pending.DueMinute==arrived.Minute+later.Delay,
                "the saved later plan keeps the original actor's consultation and its own entry time");
            var waiting=Wait(arrived,later.Delay-1);
            var stayed=Wait(waiting,1);
            var departed=Wait(Next(waiting),1);
            Check.That(stayed.Events[index].Outcome==EventOutcome.Applied &&
                departed.Events[index].Outcome==EventOutcome.Applied &&
                departed.CharacterMemories.All(m=>m.CharacterId!=actor || m.Item!=later.Question) &&
                !departed.Turns.Any(t=>t.Passage.Contains(later.Purpose,StringComparison.Ordinal)),
                "the actor can act after departure without giving the absent reader the encounter or its private aim");
            Console.WriteLine("Passed cross-chapter initiative rehearsal, distinct decisions, private coverage, skipping, departure and reload.");
        }
        finally { temp.Delete(true); }
    }
}
