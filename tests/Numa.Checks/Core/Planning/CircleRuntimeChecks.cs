using Numa.Core;
using Numa.BookStudio;
using System.Text.Json;

namespace Numa.Checks;

internal static class CircleRuntimeChecks
{
    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-circle-play-");
        try
        {
            var (source,draft,reader)=await CircleImportChecks.PrepareAsync(temp.FullName);
            var study=draft.Ambitions!;
            var first=study.Plans[0];
            var next=study.Plans[1];
            var circle=study.Circle!;
            var a=circle.HelperId;
            var b=circle.WitnessId;
            var c=circle.ListenerId;
            var package=EditionCompiler.Rehearse(draft,source,[reader]);
            var book=package.Book;
            var entry=package.StartReading($"as-{reader}");
            var earlier=AmbitionReview.Competition(first);
            var later=AmbitionReview.Competition(next);
            var report=book.EventRules.Single(r=>r.Initiative?.Relay?.Circle!=null);
            var assist=book.EventRules.Single(r=>r.Initiative?.Ambition is {Method:"help"} move &&
                move.Competition==earlier && r.ActorId==a);
            Reading Apply(Reading state,string id)=>EditionPlaytest.Restore(StoryEngine.Apply(book,state,id));
            Reading Choose(Reading state,string label)=>Apply(state,StoryEngine.ResolveCustom(book,state,label)!);
            Reading Tick(Reading state)=>Apply(state,StoryEngine.Available(book,state).Single(x=>x.Id=="clock:decision").Id);
            Reading Next(Reading state)=>Apply(state,StoryEngine.Available(book,state).Single(ReadingControls.Continue).Id);
            Reading Wait(Reading state,int minutes=1)=>EditionPlaytest.Restore(
                PhysicalItems.Wait(book,state,$"wait {minutes} minutes")!.Value.State);
            Reading Finish(Reading state)=>Tick(Tick(state));
            Reading Move(Reading state)=>Next(Next(state));
            string Winner(Reading state)=>state.Events.Where(e=>e.Outcome==EventOutcome.Applied)
                .Select(e=>book.EventRules.Single(r=>r.Id==e.RuleId)).Single(r=>r.Initiative?.Ambition is {Method:"claim"} act &&
                    act.Competition==later).ActorId;
            static Reading Feel(Reading state,string from,string to,SocialAttitude attitude)=>state with
            {
                SocialHistory=[..state.SocialHistory,new(state.Revision,state.SceneId,"attitude",from,to,"reaction")
                    { Minute=state.Minute,Attitude=attitude }]
            };
            static int Reports(Reading state)=>state.SocialHistory.Count(h=>h.Kind=="relay");
            int Standing(Reading state)=>SocialDynamics.Attitude(state,c,a).Reputation;
            var noHelp=Move(Finish(entry));
            var help=Finish(Choose(entry,first.Second.Encourage.Aliases.Single()));
            var supported=Move(help);
            var view=Wait(supported);
            var result=Finish(view);
            var untreated=Finish(noHelp);
            var hearing=KnowledgeHistory.Preferred(view,c,first.Resource);
            Check.That(Reports(noHelp)==0 && Reports(untreated)==0 && Standing(untreated)==0 &&
                Winner(untreated)==c && Winner(result)==a,"changing early assistance changes a third person's later decision");
            Check.That(Reports(supported)==0 && Standing(supported)==0 &&
                !help.CharacterMemories.Any(m=>m.CharacterId==c) && Reports(view)==1 &&
                hearing is {Kind:"account-heard",RelayPath:[var speaker]} && speaker==b &&
                hearing.ReportedBy==b && hearing.Item==first.First.Assist && hearing.ObservedAt==first.Delay &&
                hearing.ReceivedAt==supported.Minute+1 && hearing.EvidenceSource=="event/"+assist.Id &&
                Standing(view)==1 && SocialDynamics.Attitude(view,a,c).Reputation==0 &&
                SocialDynamics.Attitude(view,reader,a).Reputation==0,
                "the listener alone credits the precise original observation, with speaker and arrival time preserved");
            Check.That(result.SocialHistory.Count(h=>h.Kind=="alliance" && h.Key==earlier)==2 &&
                result.SocialHistory.Count(h=>h.Kind=="alliance" && h.Key==later)==2 &&
                SocialDynamics.Attitude(result,c,a).Loyalty==1 && SocialDynamics.Attitude(result,a,c).Loyalty==1 &&
                SocialDynamics.Attitude(result,b,c).Loyalty==0 && Standing(result)==1,
                "one act can lead to two bilateral alliances without creating a third or crediting a second opinion");
            var trace=Next(result);
            var menu=StoryEngine.Suggest(book,trace);
            var command=next.Second.Followup;
            Check.That(menu.Count<=4 && menu.Any(m=>m.Label==command.Label) &&
                StoryEngine.ResolveCustom(book,Next(untreated),command.Label)==null &&
                StoryEngine.ResolveCustom(book,trace,next.First.Followup.Label)==null &&
                StoryEngine.ResolveCustom(book,Choose(trace,command.Aliases.Single()),command.Label)==null,
                "the physical result determines the one-use action after reload");
            var ignored=Wait(Feel(supported,c,b,new(Suspicion:5)));
            Check.That(Reports(ignored)==1 && Standing(ignored)==0 && Winner(Finish(ignored))==c &&
                Winner(Finish(Feel(view,c,b,new(Suspicion:5))))==c &&
                Winner(Finish(Choose(view,next.First.Encourage.Label)))==c,
                "a listener can hear and doubt, change their mind, or favor fresh encouragement");
            var memory=supported.CharacterMemories.Single(m=>m.CharacterId==b && m.EventId==assist.Id &&
                m.Kind=="event-observation");
            Reading Replace(Reading state,CharacterMemory old,CharacterMemory changed)=>state with
            {
                CharacterMemories=state.CharacterMemories.Select(m=>m==old ? changed : m).ToList()
            };
            foreach (var invalid in new[]{memory with {Confidential=true},memory with {ValidUntil=supported.Minute+1},
                memory with {SubjectId=c},memory with {ReportedBy=c},memory with {Item=first.First.Claim},
                memory with {ObservedAt=first.Delay+1},memory with {RelayPath=[reader]}})
                Check.That(Reports(Wait(Replace(supported,memory,invalid)))==0,
                    "private, stale, misattributed and indirect observations cannot start the report");
            foreach (var invalid in new[]{Feel(supported,b,c,new(Suspicion:5)),Feel(supported,b,a,new()),
                supported with {SocialHistory=supported.SocialHistory.Where(h=>h.Kind!="alliance").ToList()},
                supported with {Events=supported.Events.Where(e=>e.RuleId!=assist.Id).ToList()}})
            {
                var quiet=Finish(invalid);
                Check.That(Reports(quiet)==0 && Standing(quiet)==0 && Winner(quiet)==c,
                    "a withheld account or missing earlier decision cannot help the rival by itself");
            }
            var heard=hearing!;
            foreach (var invalid in new[]{heard with {Item=first.First.Claim},heard with {Confidential=true},
                heard with {ReceivedAt=view.Minute+4},heard with {ValidUntil=view.Minute+1},
                heard with {ReportedBy=reader},heard with {RelayPath=[reader,b]}})
                Check.That(Winner(Finish(Replace(view,heard,invalid)))==c,
                    "timing, wording, origin and current belief remain necessary when the listener acts");
            var gone=Wait(Move(supported),10);
            Check.That(Reports(gone)==1 && Winner(gone)==a && Standing(gone)==1 &&
                !gone.CharacterMemories.Any(m=>m.CharacterId==reader && m.ReportedBy==b && m.Item==first.First.Assist) &&
                !gone.CharacterMemories.Any(m=>m.CharacterId==reader && m.SceneId==supported.SceneId &&
                    m.Item==first.First.Assist),
                "the local group can cooperate without sending the absent reader a transcript");

            var json=JsonSerializer.Serialize(book);
            var old=System.Text.Json.Nodes.JsonNode.Parse(json)!;
            old[nameof(BookEdition.FormatVersion)]=BookEdition.DevelopmentFormat;
            Check.Throws<BookValidationException>(()=>old.Deserialize<BookEdition>()!.Validate(),
                "earlier editions cannot silently discard the testimony requirement");
            void Reject(Func<StoryEventRule,StoryEventRule> alter)
            {
                var copy=JsonSerializer.Deserialize<BookEdition>(json)!;
                int index=copy.EventRules.FindIndex(r=>r.Id==report.Id);
                copy.EventRules[index]=alter(copy.EventRules[index]);
                Check.Throws<BookValidationException>(copy.Validate,"the circle's people, timing and source must agree");
            }
            Reject(r=>r with { Delay=next.Delay });
            Reject(r=>r with { Topic=next.Resource });
            Reject(r=>r with { Initiative=new(10) { Relay=new(c) {Circle=new(earlier,"missing")} } });
            Reject(r=>r with { Initiative=new(10) { Relay=new(a) {Circle=new(earlier,later)} } });
            Reject(r=>r with { Initiative=new(10) { Relay=new(c) {Circle=new(later,earlier)} } });
            Reject(r=>r with { Discoveries=[new(r.SiteSceneId,first.First.Assist)] });
            Reject(r=>r with { Initiative=new(10) { Relay=new(c) {Circle=new(earlier,later),Expected=first.First.Claim} } });

            var original=book;
            book=JsonSerializer.Deserialize<BookEdition>(json)!;
            const string mistaken="Tessa moved only to make room for a rack.";
            int position=book.EventRules.FindIndex(r=>r.Id==report.Id);
            book.EventRules[position]=report with { Initiative=new(10)
                { Relay=new(c) { Circle=new(earlier,later),Expected=first.First.Assist,MisunderstoodAs=mistaken } } };
            book.Validate();
            var confused=Wait(Move(Finish(Choose(entry,first.Second.Encourage.Label))));
            Check.That(Reports(confused)==1 && Standing(confused)==0 && Winner(Finish(confused))==c &&
                KnowledgeHistory.Preferred(confused,c,first.Resource)?.Item==mistaken &&
                confused.CharacterMemories.Any(m=>m.CharacterId==b && m.Kind=="said-to" &&
                    m.SubjectId==c && m.Item==first.First.Assist),
                "the recipient can misunderstand without rewriting the witness's words or earning ungrounded credit");
            foreach (var actor in new[]{b,c})
            {
                book=JsonSerializer.Deserialize<BookEdition>(json)!;
                var scene=book.Scenes.Single(s=>s.Id==supported.SceneId);
                var name=scene.People.Single(p=>p.Id==actor).Name;
                book.Scenes.Add(new() { Id="change-of-view",Title="The other side",ViewpointId=actor,
                    ViewpointName=name,Location=scene.Location,Chapter=scene.Chapter,Passage="I look around the loft.",Ending=true });
                scene.Actions.Add(new() { Id="control",Label=$"Follow {name}",To="change-of-view",Passage="The room falls quiet." });
                book.Validate();
                var takeover=Apply(supported,"control");
                Check.That(Reports(takeover)==0 && takeover.Events.Single(e=>e.RuleId==report.Id).Outcome==EventOutcome.Cancelled,
                    "taking either role cancels the autonomous conversation, even before its deadline");
            }
            book=original;

            Check.That(AmbitionReview.Measure(package,draft,default) is {Version:3,Consequences:4,Verified:2,
                Circle:{Readings:2,Reports:1,ReputationChanges:1,NewAlliances:1,NewOutcomes:2,Verified:true}},
                "two different histories produce one report and one additional alliance");
            Console.WriteLine("Passed social circle testimony, selective trust, confidentiality, reputation, alliances, discovery and reload.");
        }
        finally { temp.Delete(true); }
    }
}
