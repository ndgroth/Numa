using Numa.Core;
using Numa.BookStudio;
using System.Text.Json;

namespace Numa.Checks;

internal static class DevelopmentRuntimeChecks
{
    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-development-play-");
        try
        {
            var (source,draft,reader)=await DevelopmentImportChecks.PrepareAsync(temp.FullName);
            var opening=draft.Ambitions!.Plans[0];
            var later=draft.Ambitions.Plans[1];
            var package=EditionCompiler.Rehearse(draft,source,[reader]);
            var book=package.Book;
            var earlierId=AmbitionReview.Competition(opening);
            var laterId=AmbitionReview.Competition(later);
            var first=opening.First.ActorId;
            var second=opening.Second.ActorId;
            var rules=book.EventRules.ToDictionary(r=>r.Id);
            var entry=package.StartReading($"as-{reader}");
            Reading Apply(Reading state,string id)=>EditionPlaytest.Restore(StoryEngine.Apply(book,state,id));
            Reading Choose(Reading state,string label)=>Apply(state,StoryEngine.ResolveCustom(book,state,label)!);
            Reading Tick(Reading state)=>Apply(state,StoryEngine.Available(book,state).Single(a=>a.Id=="clock:decision").Id);
            Reading Next(Reading state)=>Apply(state,StoryEngine.Available(book,state).Single(ReadingControls.Continue).Id);
            Reading Finish(Reading state)=>Tick(Tick(state));
            Reading Advance(Reading state)=>Next(Next(state));
            string Method(Reading state,string actor,string id)=>state.Events
                .Where(e=>e.Outcome==EventOutcome.Applied).Select(e=>rules[e.RuleId])
                .Single(r=>r.ActorId==actor && r.Initiative!.Ambition!.Competition==id).Initiative!.Ambition!.Method;
            AmbitionPreparation? Plan(Reading state,string actor)=>state.Events.Single(e=>
                rules[e.RuleId].ActorId==actor && rules[e.RuleId].Initiative!.Ambition!.Competition==earlierId).Preparation;

            var began=Tick(entry);
            var won=Tick(began);
            var helped=Finish(Choose(entry,opening.Second.Encourage.Aliases.Single()));
            Check.That(began.Events.All(e=>e.Preparation==null) && entry.Events.All(e=>e.Outcome==EventOutcome.Pending) &&
                Plan(won,first)?.Approach=="share" && Plan(won,second)?.Approach=="retry" &&
                Plan(helped,first)?.Approach=="take-turn" && Plan(helped,second)?.Approach=="share",
                "both actors prepare independently after completion, with no change to the original or intermediate save");
            var unseen=Tick(began with { CharacterMemories=began.CharacterMemories
                .Where(m=>m.CharacterId!=second || m.EventId==null).ToList() });
            Check.That(Plan(unseen,second)==null && Plan(unseen,first)?.Approach=="share",
                "someone who missed the result cannot learn from it");
            var a=Advance(won);
            var b=Advance(helped);
            var shared=Finish(a);
            var returned=Finish(b);
            Check.That(a.SceneId==b.SceneId && a.Minute==b.Minute &&
                Method(shared,first,laterId)=="help" && Method(shared,second,laterId)=="claim" &&
                Method(returned,first,laterId)=="claim" && Method(returned,second,laterId)=="help" &&
                SocialDynamics.Attitude(returned,first,second).Trust==1 &&
                SocialDynamics.Attitude(returned,second,first).Trust==0 &&
                SocialDynamics.Attitude(returned,first,second).Loyalty==1,
                "same later wait and opposite outcomes, with trust from the former helper who saw the favor returned");
            var pressed=Finish(Choose(a,later.First.Encourage.Label));
            Check.That(Method(pressed,first,laterId)=="claim" && Method(pressed,second,laterId)=="withdraw",
                "a fresh witnessed gesture can change a plan");

            var receipt=Plan(a,first)!;
            Reading Edit(Reading state,Func<StoryOccurrence,StoryOccurrence> edit)=>state with
            {
                Events=state.Events.Select(e=>e.Preparation==receipt ? edit(e) : e).ToList()
            };
            var wrongMemory=a with
            {
                CharacterMemories=a.CharacterMemories.Select((m,i)=>i==receipt.ObservationIndex
                    ? m with { CharacterId=second } : m).ToList()
            };
            foreach (var invalid in new[]{Edit(a,e=>e with {Preparation=null}),
                Edit(a,e=>e with {Preparation=receipt with {Approach="retry"}}),
                Edit(a,e=>e with {Preparation=receipt with {ObservationIndex=int.MaxValue}}),
                Edit(a,e=>e with {Outcome=EventOutcome.Cancelled}),
                Edit(a,e=>e with {ResolvedRevision=a.Revision}),wrongMemory})
            {
                Check.That(Method(Finish(invalid),first,laterId)=="claim",
                    "stale memories, mismatched decisions and late or cancelled outcomes cannot create an inclination");
            }
            var trace=Next(shared);
            var menu=StoryEngine.Suggest(book,trace);
            Check.That(menu.Count<=4 && menu.Any(m=>m.Label==later.Second.Followup.Label) &&
                StoryEngine.ResolveCustom(book,trace,later.First.Followup.Aliases.Single())==null &&
                StoryEngine.ResolveCustom(book,Next(returned),later.Second.Followup.Label)==null &&
                StoryEngine.ResolveCustom(book,Choose(trace,later.Second.Followup.Label),later.Second.Followup.Label)==null,
                "same location and wording cannot unlock the other experience or duplicate an optional action");
            var away=Next(Next(a));
            var elapsed=EditionPlaytest.Restore(PhysicalItems.Wait(book,away,"wait 10 minutes")!.Value.State);
            Check.That(Method(elapsed,first,laterId)=="help" && Method(elapsed,second,laterId)=="claim" &&
                !elapsed.CharacterMemories.Any(m=>m.CharacterId==reader && m.EventId!=null &&
                    rules.TryGetValue(m.EventId,out var r) && r.Initiative!.Ambition!.Competition==laterId),
                "plans also run away from the viewpoint without sending them an eyewitness account");

            var json=JsonSerializer.Serialize(book);
            BookEdition Copy()=>JsonSerializer.Deserialize<BookEdition>(json)!;
            var old=System.Text.Json.Nodes.JsonNode.Parse(json)!;
            old[nameof(BookEdition.FormatVersion)]=BookEdition.AmbitionFormat;
            Check.Throws<BookValidationException>(()=>old.Deserialize<BookEdition>()!.Validate(),
                "earlier editions cannot silently discard linked experience");
            foreach (var previous in new[]{null,"missing",laterId})
            {
                var invalid=Copy();
                for (int i=0;i<invalid.EventRules.Count;i++)
                {
                    var r=invalid.EventRules[i];
                    if (r.Initiative?.Ambition is not {} ambition || ambition.Competition!=laterId) continue;
                    invalid.EventRules[i]=r with { Initiative=r.Initiative with
                        { Ambition=ambition with { PreviousCompetition=previous } } };
                    if (previous==null) break;
                }
                Check.Throws<BookValidationException>(invalid.Validate,"all options need one valid earlier experience");
            }
            var report=AmbitionReview.Measure(package,draft,default);
            Check.That(report is { Version:2,Verified:2,Consequences:4,Development:
                { Readings:2,ChangedDecisions:2,ReturningFavors:1,NewOutcomes:2,Verified:true } },
                "both encounters and the two matched readings are measured independently");

            // Give the other character first choice in the second encounter.
            // A prior helper may be passed over after a fresh signal.
            book=Copy();
            for (int i=0;i<book.EventRules.Count;i++)
            {
                var r=book.EventRules[i];
                if (r.Initiative?.Ambition?.Competition==laterId)
                    book.EventRules[i]=r with { Delay=later.Delay+(r.ActorId==first ? 1 : 0) };
            }
            book.Validate();
            var laterTurn=Advance(Finish(Choose(entry,opening.Second.Encourage.Label)));
            var favor=Finish(laterTurn);
            var support=Choose(laterTurn,later.Second.Encourage.Label);
            var voluntary=Finish(support);
            var grabbed=Tick(support with { CharacterMemories=support.CharacterMemories
                .Where(m=>m.CharacterId!=first || m.SceneId!=laterTurn.SceneId || m.Kind!="witnessed-action").ToList() });
            var cooled=Tick(grabbed);
            var missed=Tick(grabbed with { CharacterMemories=grabbed.CharacterMemories
                .Where(m=>m.CharacterId!=first || m.SceneId!=laterTurn.SceneId || m.EventId==null).ToList() });
            Check.That(Method(favor,second,laterId)=="help" && Method(favor,first,laterId)=="claim" &&
                SocialDynamics.Attitude(favor,first,second).Loyalty==2 &&
                Method(voluntary,first,laterId)=="help" && SocialDynamics.Attitude(voluntary,first,second).Loyalty==1 &&
                Method(cooled,second,laterId)=="claim" && Method(cooled,first,laterId)=="withdraw" &&
                SocialDynamics.Attitude(cooled,first,second).Loyalty==0 &&
                SocialDynamics.Attitude(cooled,second,first).Loyalty==1 &&
                SocialDynamics.Attitude(missed,first,second).Loyalty==1,
                "loyalty can deepen or fade, only in the direction supported by actual experience");
            Console.WriteLine("Passed character development, private preparation, counterfactual play, returning favors, lost loyalty, reload and withdrawal.");
        }
        finally { temp.Delete(true); }
    }
}
