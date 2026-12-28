using Numa.Core;
using Numa.BookStudio;
using System.Text.Json;

namespace Numa.Checks;

internal static class AmbitionRuntimeChecks
{
    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-competition-");
        try
        {
            var (source,draft,reader)=await AmbitionImportChecks.PrepareAsync(temp.FullName);
            var p=draft.Ambitions!.Plans.Single();
            var package=EditionCompiler.Rehearse(draft,source,[reader]);
            var book=package.Book;
            var first=p.First;
            var second=p.Second;
            var entry=package.StartReading($"as-{reader}");
            var methods=book.EventRules.Where(r=>r.Initiative?.Ambition!=null).ToDictionary(r=>r.Id);
            var final=methods.Values.First(r=>r.ActorId==second.ActorId &&
                r.Initiative!.Ambition!.Method=="claim").Initiative!.Ambition!.Followup!;
            var follow=book.FindScene(final.SceneId)!.Actions.Single(a=>a.Id==final.ActionId);
            Reading Apply(Reading state,string id)=>EditionPlaytest.Restore(StoryEngine.Apply(book,state,id));
            Reading Choose(Reading state,string text)=>Apply(state,StoryEngine.ResolveCustom(book,state,text)!);
            Reading Tick(Reading state)=>Apply(state,StoryEngine.Available(book,state).Single(a=>a.Id=="clock:decision").Id);
            Reading Next(Reading state)=>Apply(state,StoryEngine.Available(book,state).Single(ReadingControls.Continue).Id);
            Reading Wait(Reading state)=>EditionPlaytest.Restore(PhysicalItems.Wait(book,state,"wait 10 minutes")!.Value.State);
            StoryEventRule[] Applied(Reading state) => state.Events.Where(e=>e.Outcome==EventOutcome.Applied &&
                methods.ContainsKey(e.RuleId)).Select(e=>methods[e.RuleId]).ToArray();
            string Winner(Reading state)=>Applied(state).Single(r=>r.Initiative!.Ambition!.Method=="claim").ActorId;
            var suggested=StoryEngine.Suggest(book,entry);
            Check.That(suggested.Count<=4 && suggested.Any(a=>a.Label==first.Encourage.Label) &&
                suggested.Any(a=>a.Label==second.Encourage.Label) && suggested.Any(a=>a.Id=="clock:decision"),
                "the reader can back either actor or wait without a forced choice");
            var signal=Choose(entry,second.Encourage.Aliases.Single());
            var helped=Tick(signal);
            Check.That(Applied(helped) is [{Initiative.Ambition.Method:"help"}] &&
                helped.SocialHistory.All(h=>h.Kind!="alliance") && helped.Minute==p.Delay,
                "one act of support cannot decide for the other person");
            var allied=Tick(helped);
            Check.That(Winner(allied)==second.ActorId && Applied(allied).Length==2 &&
                allied.SocialHistory.Count(h=>h.Kind=="alliance")==2 &&
                SocialDynamics.Attitude(allied,first.ActorId,second.ActorId).Loyalty==1 &&
                SocialDynamics.Attitude(allied,second.ActorId,first.ActorId).Loyalty==1 &&
                SocialDynamics.Attitude(allied,reader,second.ActorId).Loyalty==0 &&
                StoryEngine.ResolveCustom(book,allied,first.Encourage.Label)==null,
                "mutual acknowledgement changes just the participants' loyalties");
            var untouched=Tick(Tick(entry));
            Check.That(Winner(untouched)==first.ActorId && Applied(untouched).Single(r=>r.ActorId==second.ActorId)
                .Initiative!.Ambition!.Method=="withdraw" && untouched.SocialHistory.All(h=>h.Kind!="alliance"),
                "the ordinary lead is real, the later attempt is abandoned, and neither plan can win twice");
            var unseen=signal with { CharacterMemories=signal.CharacterMemories.Where(m=>
                m.CharacterId!=first.ActorId || m.Kind!="witnessed-action").ToList() };
            Check.That(Winner(Tick(Tick(unseen)))==first.ActorId,
                "an unseen signal cannot change a choice simply because the reader made it");
            static Reading Feeling(Reading state,string from,string to,SocialAttitude feeling) => state with
            {
                SocialHistory=[..state.SocialHistory,new(state.Revision,state.SceneId,"attitude",from,to,"reaction")
                    { Minute=state.Minute,Attitude=feeling }]
            };
            var reluctant=Feeling(signal,first.ActorId,reader,new(Suspicion:4));
            var committed=Feeling(entry,first.ActorId,second.ActorId,new(Loyalty:4));
            var suspicious=Feeling(signal,second.ActorId,first.ActorId,new(Suspicion:4));
            var refused=Tick(Tick(suspicious));
            Check.That(Winner(Tick(Tick(reluctant)))==first.ActorId &&
                Winner(Tick(Tick(committed)))==second.ActorId &&
                Winner(refused)==second.ActorId && refused.SocialHistory.All(h=>h.Kind!="alliance"),
                "independent commitments can defeat encouragement and a rival can accept the opportunity without allegiance");
            var began=Feeling(Tick(entry),second.ActorId,first.ActorId,new(Loyalty:3));
            var supported=Tick(began);
            var missed=Tick(began with { CharacterMemories=began.CharacterMemories
                .Where(m=>m.CharacterId!=second.ActorId || m.EventId==null).ToList() });
            Check.That(Winner(supported)==first.ActorId &&
                Applied(supported).Any(r=>r.ActorId==second.ActorId && r.Initiative!.Ambition!.Method=="help") &&
                Applied(missed).Any(r=>r.ActorId==second.ActorId && r.Initiative!.Ambition!.Method=="withdraw") &&
                supported.SocialHistory.All(r=>r.Kind!="alliance"),
                "an ally can help someone they saw start without forcing a fresh mutual commitment");
            var cancelled=JsonSerializer.Deserialize<BookEdition>(JsonSerializer.Serialize(book))!;
            var site=cancelled.Scenes.Single(s=>s.Id==entry.SceneId);
            cancelled.Scenes.Add(new() { Id="take-control",Title="The next turn",ViewpointId=first.ActorId,
                ViewpointName="Mara",Location=site.Location,Chapter=site.Chapter,Passage="I stand at the press.",Ending=true });
            site.Actions.Add(new() { Id="change-role",Label="Follow Mara",To="take-control",Passage="Mara steps up." });
            cancelled.Validate();
            var tookOver=StoryEngine.Apply(cancelled,entry,"change-role");
            Check.That(tookOver.Events.Any(e=>methods.TryGetValue(e.RuleId,out var r) &&
                r.ActorId==first.ActorId && e.Outcome==EventOutcome.Cancelled),
                "taking over a character prevents the independent plan from acting on the reader's behalf");
            var later=Next(allied);
            var menu=StoryEngine.Suggest(book,later);
            Check.That(menu.Count<=4 && menu.Any(a=>a.Id==follow.Id) &&
                StoryEngine.ResolveCustom(book,later,first.Followup.Aliases.Single())==null &&
                later.CharacterMemories.Any(m=>m.CharacterId==reader && m.Item==second.Trace) &&
                !later.CharacterMemories.Any(m=>m.CharacterId==reader && m.Item==first.Trace),
                "only the visible trace reaches the later menu and the other typed command stays closed");
            var used=Choose(later,second.Followup.Aliases.Single());
            Check.That(used.Turns[^1].Passage==second.Followup.Passage &&
                StoryEngine.ResolveCustom(book,used,second.Followup.Label)==null &&
                StoryEngine.Available(book,used).Any(ReadingControls.Continue),
                "the earned command survives a reload, runs once and leaves the original route open");
            var away=Next(Next(signal));
            var elapsed=Wait(away);
            Check.That(Winner(elapsed)==second.ActorId && elapsed.SocialHistory.Count(r=>r.Kind=="alliance")==2 &&
                !elapsed.CharacterMemories.Any(m=>m.CharacterId==reader && m.EventId!=null && methods.ContainsKey(m.EventId)),
                "both actors can finish during a long wait without a report reaching the absent reader");
            var hidden=later with { CharacterMemories=later.CharacterMemories.Where(m=>m.SceneId!=later.SceneId).ToList() };
            var absent=later with { Events=[] };
            var tampered=later with { CharacterMemories=later.CharacterMemories.Select(m=>
                m.Item==second.Trace ? m with { Item=first.Trace } : m).ToList() };
            foreach (var unavailable in new[]{Next(untouched),Next(signal),hidden,absent,tampered,used})
            {
                Check.That(StoryEngine.ResolveCustom(book,unavailable,follow.Label)==null &&
                    !StoryEngine.Suggest(book,unavailable).Any(a=>a.Id==follow.Id),"no shortcut to a different outcome");
                Check.Throws<InvalidOperationException>(()=>StoryEngine.Apply(book,unavailable,follow.Id),
                    "a direct choice cannot supply missing evidence");
                Check.Throws<InvalidOperationException>(()=>StoryEngine.ApplyResolved(book,unavailable,follow),
                    "an earlier resolved action is not a reusable ticket");
            }
            var json=JsonSerializer.Serialize(book);
            void Reject(Action<BookEdition> change)
            {
                var copy=JsonSerializer.Deserialize<BookEdition>(json)!;
                change(copy);
                Check.Throws<BookValidationException>(copy.Validate,"incorrect competition metadata is rejected");
            }
            Reject(b=>b.EventRules.RemoveAll(r=>r.Initiative?.Ambition?.Method=="withdraw"));
            Reject(b=>b.EventRules[0]=b.EventRules[0] with { Permanent=false });
            Reject(b=>b.EventRules[0]=b.EventRules[0] with { ActorId=reader });
            Reject(b=>b.EventRules[0]=b.EventRules[0] with { Delay=30 });
            var old=System.Text.Json.Nodes.JsonNode.Parse(json)!;
            old[nameof(BookEdition.FormatVersion)]=BookEdition.ResumptionFormat;
            Check.Throws<BookValidationException>(()=>old.Deserialize<BookEdition>()!.Validate(),
                "older formats cannot silently ignore the new conditions");
            var coverage=AmbitionReview.Measure(package,draft,default);
            Check.That(coverage is {Proposed:1,Reached:1,Verified:1,Contested:1,Alliances:1,Withdrawals:1,Consequences:2} &&
                !JsonSerializer.Serialize(coverage).Contains(first.Aim),"count actual alternative outcomes with no private motives");
            Check.Throws<OperationCanceledException>(()=>AmbitionReview.Measure(package,draft,new(true)),
                "cancellation before trying a decision");
            Console.WriteLine("Passed scarce opportunity, voluntary alliance, privacy, competing interests, clock, typed consequences and reload.");
        }
        finally { temp.Delete(true); }
    }
}
