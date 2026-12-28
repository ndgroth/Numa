using Numa.Core;
using Numa.BookStudio;

namespace Numa.Checks;

internal static class NetworkRuntimeChecks
{
    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-network-play-");
        try
        {
            var (source,draft,reader)=await NetworkImportChecks.PrepareAsync(temp.FullName);
            var study=draft.Ambitions!;
            var plans=study.Plans;
            var package=EditionCompiler.Rehearse(draft,source,[reader]);
            var book=package.Book;
            var link=study.Segments![0].Circle!;
            var a=link.HelperId;
            var c=link.ListenerId;
            var start=package.StartReading($"as-{reader}");
            Reading Apply(Reading from,string id)=>StoryEngine.Apply(book,from,id);
            Reading Forward(Reading from,int chapter)
            {
                var state=from;
                for (int i=0;i<80;i++)
                {
                    if (book.FindScene(state.SceneId)!.Chapter==chapter) return EditionPlaytest.Restore(state);
                    state=Apply(state,StoryEngine.Available(book,state).Single(ReadingControls.Continue).Id);
                }
                throw new InvalidOperationException("The selected chapter was not reached.");
            }
            Reading Finish(Reading from)
            {
                Reading Tick(Reading state)=>Apply(state,StoryEngine.Available(book,state).Single(m=>m.Id=="clock:decision").Id);
                return EditionPlaytest.Restore(Tick(Tick(from)));
            }
            Reading Help(Reading from,AmbitionPlan plan)=>
                Finish(Apply(from,StoryEngine.ResolveCustom(book,from,plan.Second.Encourage.Aliases.Single())!));
            int Reputation(Reading state)=>SocialDynamics.Attitude(state,c,a).Reputation;
            var seen=Help(start,plans[0]);
            var after=Finish(Forward(seen,plans[1].Chapter));
            var later=Forward(after,plans[2].Chapter);
            Check.That(Reputation(seen)==0 && Reputation(after)==1 && Reputation(later)==1,
                "a first favour matters only after the distant testimony, then survives reload and intervening chapters");

            var supported=Forward(Help(later,plans[2]),plans[3].Chapter);
            var held=EditionPlaytest.Restore(PhysicalItems.Wait(book,supported,"wait 1 minute")!.Value.State);
            var repeated=Finish(held);
            var declined=Finish(Forward(Finish(later),plans[3].Chapter));
            var final=Forward(repeated,plans[3].LaterChapter);
            var reports=held.SocialHistory.Where(h=>h.Kind=="relay").ToArray();
            Check.That(held.Minute==supported.Minute+1 && Reputation(held)==2 && Reputation(repeated)==2 &&
                reports.Length==2 && reports.DistinctBy(h=>h.EvidenceSource).Count()==2 &&
                Reputation(declined)==1 && Reputation(later)==1 &&
                SocialDynamics.Attitude(held,a,c).Reputation==0,
                "two acts on separate occasions count once each for one listener, and branches remain independent");
            var move=plans[3].Second.Followup;
            Check.That(StoryEngine.ResolveCustom(book,final,move.Aliases.Single())!=null &&
                StoryEngine.ResolveCustom(book,final,plans[3].First.Followup.Label)==null &&
                StoryEngine.ResolveCustom(book,Forward(declined,plans[3].LaterChapter),move.Label)==null &&
                StoryEngine.Suggest(book,final).Count<=4,
                "the result in the last chapter opens only the action supported by that history");

            // Keep the immediate relationship identical, and vary only the
            // continued availability of the listener's first testimony.
            var wary=held with {SocialHistory=[..held.SocialHistory,
                new(held.Revision,held.SceneId,"attitude",c,a,"reaction")
                    { Minute=held.Minute,Attitude=new(Suspicion:2,Reputation:2) }]};
            var expired=wary with { CharacterMemories=wary.CharacterMemories.Select(m=>
                m.CharacterId==c && m.EvidenceSource==reports[0].EvidenceSource
                    ? m with {ValidUntil=wary.Minute}:m).ToList() };
            string Winner(Reading state)
            {
                var id=AmbitionReview.Competition(plans[3]);
                return book.EventRules.Single(r=>r.Initiative?.Ambition is {Method:"claim"} option &&
                    option.Competition==id && state.Events.Any(e=>e.RuleId==r.Id && e.Outcome==EventOutcome.Applied)).ActorId;
            }
            Check.That(Winner(Finish(wary))==a && Winner(Finish(expired))==c,
                "a second current and independent report can outweigh caution, an expired one cannot");
            Console.WriteLine("Passed continuing reputation, earlier evidence, independent branches, reload and later consequences.");
        }
        finally { temp.Delete(true); }
    }
}
