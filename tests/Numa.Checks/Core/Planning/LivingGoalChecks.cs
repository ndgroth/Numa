using Numa.Core;
using Numa.BookStudio;
using System.Text.Json;

namespace Numa.Checks;

internal static class LivingGoalChecks
{
    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-living-goals-");
        try
        {
            var (source,draft,reader)=await GoalRevisitChecks.PrepareAsync(temp.FullName);
            var package=EditionCompiler.Rehearse(draft,source,[reader]);
            var goal=draft.Initiatives!.Goals.Single();
            var later=goal.Revisits!.Single();
            var book=package.Book;
            var options=book.EventRules.Where(r=>r.Initiative?.Resumption!=null).ToDictionary(r=>r.Id);
            var earlier=options.First().Value.Initiative!.Resumption!.EarlierRuleId;
            var contact=later.ContactId;
            var actor=goal.ActorId;
            var entry=package.StartReading($"as-{reader}");
            Reading Next(Reading state) => EditionPlaytest.Restore(StoryEngine.Apply(book,state,
                StoryEngine.Available(book,state).Single(ReadingControls.Continue).Id));
            Reading Wait(Reading state,int minutes) => EditionPlaytest.Restore(PhysicalItems.Wait(book,state,
                $"wait {minutes} minutes")!.Value.State);
            Reading Enter(Reading state)=>Next(Next(state));
            Reading Finish(Reading state)=>Wait(state,later.Delay);
            Initiative? Decision(Reading state) => state.Events.Where(e=>options.ContainsKey(e.RuleId) &&
                e.Outcome==EventOutcome.Applied).Select(e=>options[e.RuleId].Initiative).SingleOrDefault();
            var pending=Enter(Wait(entry,goal.Delay));
            var ready=Enter(Wait(entry,goal.Delay+goal.RetryAfter));
            var first=Finish(pending);
            var second=Finish(ready);
            Check.That(Decision(first)?.Inquiry?.SourceId==contact && Decision(second)?.Relay?.ToId==contact &&
                second.CharacterMemories.Any(m=>m.CharacterId==contact && m.ReportedBy==actor && m.Item==goal.Observation.Quote),
                "an unanswered question leads to a fresh inquiry, an answer to a report");
            Check.That(pending.Events.Any(e=>e.Outcome==EventOutcome.Cancelled && e.ParentOccurrence!=null &&
                book.EventsById[e.RuleId].SiteSceneId==book.EventsById[earlier].SiteSceneId) &&
                Wait(first,10).CharacterMemories.All(m=>m.CharacterId!=actor || m.Item!=goal.Observation.Quote) &&
                Decision(Wait(Enter(entry),10))==null,
                "the actor cannot inspect a clue back in a room they have left or reconstruct an unasked question");
            Reading WithAttitude(Reading state,int suspicion) => state with
            {
                SocialHistory=[..state.SocialHistory,new(state.Revision,state.SceneId,"opinion",actor,contact,"reaction")
                    { Minute=state.Minute,Attitude=new(Suspicion:suspicion) }]
            };
            Reading Promise(Reading state,string creditor,string status,int deadline,string? audience=null) => state with
            {
                SocialHistory=[..state.SocialHistory,new(state.Revision,state.SceneId,"agreement",actor,creditor,"promise")
                    { Minute=state.Minute,Promise=new(state.Revision,actor,creditor,goal.Topic,deadline,status)
                        { Created=state.Revision,Audience=[audience ?? actor,creditor] } }]
            };
            static bool Silent(Initiative? action)=>action is { Inquiry:null,Relay:null };
            var wary=WithAttitude(ready,2);
            Check.That(Decision(Finish(WithAttitude(pending,2)))?.Inquiry?.Observation==later.Observation.Quote &&
                Silent(Decision(Finish(wary))),"a wary character can inspect independently or keep their answer private");
            var obliged=Promise(wary,contact,"accepted",ready.Minute+later.Delay);
            var reported=Finish(obliged);
            Check.That(Decision(reported)?.Relay?.ToId==contact &&
                Negotiations.Known(reported,actor).Any(p=>p.Creditor==contact && p.Status=="accepted") &&
                Silent(Decision(Finish(Promise(wary,contact,"offered",100)))) &&
                Silent(Decision(Finish(Promise(wary,contact,"accepted",ready.Minute)))) &&
                Silent(Decision(Finish(Promise(wary,contact,"accepted",100,reader)))) &&
                Silent(Decision(Finish(Promise(ready,goal.SourceId,"accepted",100)))),
                "only live commitments known to the actor can tip the balance, without fulfilling them by implication");
            Reading Private(Reading state) => state with
            {
                CharacterMemories=state.CharacterMemories.Select(m=>m.CharacterId==actor && m.Topic==goal.Topic
                    ? m with { Confidential=true } :m).ToList()
            };
            var withheld=Finish(Private(obliged));
            Check.That(Silent(Decision(withheld)) &&
                !withheld.CharacterMemories.Any(m=>m.CharacterId==contact && m.Topic==goal.Topic) &&
                !withheld.SocialHistory.Any(s=>s.Kind=="relay" && s.ActorId==actor && s.SubjectId==contact),
                "a promise never authorizes a confidential disclosure");
            var mid=Wait(pending,1);
            var revised=mid with { CharacterMemories=[..mid.CharacterMemories,
                new(actor,actor,"account-observed","The latest verified answer.",mid.SceneId,mid.Revision)
                { Topic=goal.Topic,ObservedAt=mid.Minute }] };
            Check.That(Decision(Wait(EditionPlaytest.Restore(revised),1))?.Relay?.ToId==contact &&
                Decision(Wait(EditionPlaytest.Restore(mid),1))?.Inquiry?.SourceId==contact &&
                Silent(Decision(Wait(Private(revised),1))),
                "the decision is reconsidered at execution, including a new observation while waiting");
            var asked=Wait(entry,goal.Delay);
            var waiting=Next(asked);
            var limit=later.MaxAgeMinutes-later.Delay;
            Check.That(Decision(Finish(Next(Wait(waiting,limit))))!=null &&
                Decision(Finish(Next(Wait(waiting,limit+1))))==null,
                "the time limit is inclusive and starts at the real consultation");
            var at=pending.Events.FindIndex(e=>options.ContainsKey(e.RuleId));
            var evidence=pending.Events[at];
            Check.That(StoryEvents.Causes(first,at).Select(x=>x.RuleId).SequenceEqual([earlier,first.Events[at].RuleId]),
                "the later action retains its actual cause after a reload");
            foreach (var incorrect in new[] { evidence with { ParentOccurrence=null },
                         evidence with { ConsultationIndex=9999 }, evidence with { CauseMinute=0 },
                         evidence with { CauseRevision=1 } })
            {
                var altered=pending with { Events=pending.Events.Select((value,i)=>i==at?incorrect:value).ToList() };
                Check.That(Decision(Finish(altered))==null,"a damaged saved link cannot authorize action");
            }
            var invalid=pending with
            {
                SocialHistory=pending.SocialHistory.Select((r,i)=>i==evidence.ConsultationIndex?
                    r with { ActorId=contact } : r).ToList()
            };
            Check.That(Decision(Finish(invalid))==null,"a different character's experience cannot substitute for the encounter");
            var controlled=JsonSerializer.Deserialize<BookEdition>(JsonSerializer.SerializeToUtf8Bytes(book))!;
            var agenda=controlled.Scenes.Single(s=>s.Id==pending.SceneId);
            controlled.Scenes.Add(new()
            {
                Id="new-view",ViewpointId=actor,ViewpointName="Eren",Chapter=agenda.Chapter,
                Location=agenda.Location,Title="My turn",Passage="I stand by the dial.",Ending=true
            });
            agenda.Actions.Add(new() { Id="change-role",Label="Follow Eren",Passage="Eren takes over.",To="new-view" });
            controlled.Validate();
            var tookOver=StoryEngine.Apply(controlled,pending,"change-role");
            Check.That(tookOver.Events[at].Outcome==EventOutcome.Cancelled && Decision(tookOver)==null,
                "changing to the planning character before the deadline immediately returns control to the reader");
            var old=System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(book))!;
            old[nameof(BookEdition.FormatVersion)]=BookEdition.FutureFormat;
            Check.Throws<BookValidationException>(()=>old.Deserialize<BookEdition>()!.Validate(),
                "a continuing goal cannot be loaded with the older scheduling rules");
            void Invalid(Action<BookEdition> change)
            {
                var copy=JsonSerializer.Deserialize<BookEdition>(JsonSerializer.SerializeToUtf8Bytes(book))!;
                change(copy);
                Check.Throws<BookValidationException>(copy.Validate,"invalid cross-chapter plan must fail during package validation");
            }
            void Replace(BookEdition copy,Func<StoryEventRule,StoryEventRule> alter)
            {
                for (int i=0;i<copy.EventRules.Count;i++)
                    if (options.ContainsKey(copy.EventRules[i].Id)) copy.EventRules[i]=alter(copy.EventRules[i]);
            }
            Invalid(b=>Replace(b,r=>r with { Topic="another topic" }));
            Invalid(b=>Replace(b,r=>r with { Initiative=r.Initiative! with { Resumption=new("unknown",60) } }));
            Invalid(b=>Replace(b,r=>r with { Initiative=r.Initiative! with { Resumption=new(earlier,1) } }));
            Invalid(b=>Replace(b,r=>r with { Initiative=r.Initiative! with
                { Resumption=new(earlier,60) { LocalInquiryId=earlier } } }));
            Invalid(b=>b.EventRules.RemoveAll(r=>r.Initiative?.Relay!=null));
            Invalid(b=>Replace(b,r=>r with { Discoveries=[new(r.SiteSceneId,"A private inference.")] }));
            Console.WriteLine("Passed four live goal decisions, secrecy, promises, obsolescence, saved evidence and invalid editions.");
        }
        finally { temp.Delete(true); }
    }
}
