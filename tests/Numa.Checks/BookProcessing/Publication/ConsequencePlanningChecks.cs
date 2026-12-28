using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ConsequencePlanningChecks
{
    private const string First = "Sana examined the clock beside Jo with one card left for either the dial marks or the brass gear.";
    private const string Last = "Sana opened the repair manual at a diagram of the dial and a sizing table of gear sizes.";
    private const string Memory = "I was nervous about the repair.";
    private const string Motive = "Sana might want to preserve the numbering.";
    private const string Cost = "The teeth cannot be copied on the same card.";
    private const string Hidden = "The owner secretly wants a different clock.";
    private const string Opportunity = "Match the tracing to the diagram";
    private const string Alternative = "Check the teeth against the table";

    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-plan-");
        try
        {
            var a = new StudioEvidence("left",First);
            var b = new StudioEvidence("right",Last);
            var source = new ImportedBook("Repair.md","source-test",2,[
                new(1,"The clock",[new(a.ParagraphId,1,1,First)]),
                new(2,"The shop",[new(b.ParagraphId,2,2,Last)])],[]);
            var original = FullBookCompiler.CreateDraft(source,new("The clock","Writer","",["Sana"]));
            var actor = original.Cast.Single(c => c.Name=="Sana").Id;
            var witness = new CastProfile("lamp","Jo",[],"The assistant.",Hidden,"",[new("left","beside Jo")]);
            var whole = new WholeBookReview(2,source.Sha256,2,2,2,0,0,0,[]) { Evidence=[a,b] };
            var study = new LiteraryReading(1,source.Sha256,2,2,First.Length+Last.Length,[])
                { EmptyWindows=2,WholeBook=whole };
            var draft = original with { Literary=study,Cast=[..original.Cast.Where(c => c.Name!="Jo"),witness],
                Scenes=original.Scenes.Select(s => s.Viewpoint != actor ? s : s.Chapter==1 ?
                    s with { Passage=First,SourceContext=First,Present=[witness.Id],Participants=[],Evidence=[a] } :
                    s with { Passage=Last,SourceContext=Last,Present=[witness.Id],Participants=[],Evidence=[b] }).ToList() };
            var old = draft.Scenes.First(s => s.Viewpoint==actor && s.Chapter==1);
            var originalCount = old.Choices.Count;
            var planner = new Editor(false,"valid");
            var critic = new Editor(true,"valid");
            var dir = temp.CreateSubdirectory("read").FullName;
            var pair = new EditorialModels(planner,critic);
            var prepared = await FullRoleEnrichment.EnrichAsync(draft,pair,dir,concurrency:1,source:source);
            var report = prepared.ConsequencePlans;
            Check.That(planner.Calls==2 && critic.Calls==1 &&
                report is { Version:1,Considered:1,Proposed:1,Approved:1,Plans:[{ Steps:1 }] } &&
                report.Matches(prepared) && report.Plans.Single().First.WitnessId == witness.Id &&
                report.Plans.Single().Second.WitnessId == null && old.Choices.Count==originalCount,
                $"The normal import retains a complete pair and the original route. Writer {planner.Calls}, critic {critic.Calls}, report {JsonSerializer.Serialize(report)}");
            var cached = await FullRoleEnrichment.EnrichAsync(draft,StudioModelCalls.CacheOnly,dir,concurrency:1,source:source);
            Check.That(cached.ConsequencePlans!.Plans.Single()==report!.Plans.Single() &&
                cached.Scenes.Single(s => s.Viewpoint==actor && s.Chapter==1).Choices.Count==originalCount+2,
                "Rehearsal reuses checked model work without duplicating decisions.");
            var saved = JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.Serialize(prepared,StudioWorkspace.Json),StudioWorkspace.Json)!;
            Check.That(saved.ConsequencePlans!.Matches(saved) && !saved.ConsequencePlans.Matches(draft),
                "A saved plan has evidence only on its own draft.");
            var path = Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(path,"repair","1.0","The clock","Writer",saved,source,[actor]);
            var package=StoryPackage.Load(path);
            var play=await EditionPlaytest.RunAsync(package,saved,default,source);
            var text=await File.ReadAllTextAsync(Path.Combine(path,"book.json"));
            Check.That(play.PlannedChoices is { Planned:1,Verified:1,WitnessedActions:1 } &&
                !text.Contains(Motive) && !text.Contains(Cost) && !text.Contains(Hidden) &&
                !JsonSerializer.Serialize(play).Contains(Memory),"Private motives, tradeoffs and feelings stay out of public decisions and reports.");
            var start=package.StartReading("as-"+actor);
            var available=StoryEngine.Available(package.Book,start);
            Reading Branch(string label) => EditionPlaytest.Restore(StoryEngine.Apply(package.Book,start,
                available.Single(c => c.Label==label).Id));
            var one=Branch("Trace the dial marks");
            var two=Branch("Copy the brass gear");
            var skip=Branch(old.Choices.First(c => c.CallbackLabel.Length==0).Label);
            string? Resolve(Reading state,string label) => StoryEngine.ResolveCustom(package.Book,state,label);
            Check.That(Resolve(one,Opportunity) != null && Resolve(one,Alternative)==null &&
                Resolve(two,Alternative)!=null && Resolve(two,Opportunity)==null &&
                Resolve(skip,Alternative)==null && Resolve(skip,Opportunity)==null &&
                one.CharacterMemories.Any(m=>m.CharacterId==witness.Id && m.Item==Memory) &&
                !two.CharacterMemories.Concat(skip.CharacterMemories).Any(m=>m.Item==Memory),
                "After a real package reload each path earns exactly its own option and only direct contact leaves a memory.");
            var played=StoryEngine.Apply(package.Book,one,Resolve(one,Opportunity)!);
            Check.That(Resolve(EditionPlaytest.Restore(played),Opportunity)==null,
                "An earned option cannot be spent twice.");
            foreach(var mode in new[] {"null","veto","invented","same","leak","private","absent","wrong","incompatible","memory"})
            {
                var folder=temp.CreateSubdirectory(mode).FullName;
                var author = new Editor(false,mode);
                var judge = new Editor(true,mode);
                var result=await ConsequencePlanning.PrepareAsync(draft,source,new EditorialModels(author,judge),folder,null,default);
                Check.That(result.ConsequencePlans is { Plans.Count:0 } && result.Scenes.SequenceEqual(draft.Scenes),
                    $"A {mode} proposal cannot change either endpoint.");
                var next=await ConsequencePlanning.PrepareAsync(draft,source,StudioModelCalls.CacheOnly,folder,null,default);
                Check.That(next.ConsequencePlans is { Plans.Count:0 } && author.Calls<=2 && judge.Calls<=1,
                    "No refusal or malformed pair can be retried on resume.");
            }
            await Check.ThrowsAsync<OperationCanceledException>(() =>
                ConsequencePlanning.PrepareAsync(draft,source,pair,dir,null,new(true)),"Cancellation precedes cached work.");
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed consequence-first import, two exclusive outcomes, privacy, witness, skip, reload and refusal checks.");
    }

    private sealed class Editor(bool critic,string mode) : IStoryProvider
    {
        public int Calls { get; private set; }
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var json=JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            Check.That(!json.Contains(Hidden) && maxTokens<=1400,"No private biography reaches generation.");
            if (critic)
            {
                Check.That(prompt.StartsWith("NUMA_PLAN_JURY"),"Only the critic reviews the finished pair.");
                return Reply(new { inCharacter=true,realSacrifice=mode!="veto",distinctEffects=true,
                    firstEarned=true,secondEarned=true,socialEvidence=true,compatible=mode!="incompatible",noForeknowledge=true });
            }
            if (prompt.StartsWith("NUMA_PLAN_EFFECTS"))
            {
                Check.That(Calls==1 && json.Contains("repair manual"),"Plan both later actions before the opening text.");
                if (mode=="null") return Reply(new { plan=(object?)null });
                return Reply(new { plan=new { constraint="one card left",compatibility="Both comparisons leave the clock intact.",
                    first=new { cue="dial marks",method="record",requirement="The first tracing must exist.",
                        laterCue=mode=="invented" ? "crooked blade" : "diagram",label=Opportunity,outcome="Sana compared the marks to the diagram." },
                    second=new { cue="brass gear",method="record",requirement="The toothed outline must exist.",
                        laterCue="sizing table",label=mode=="same" ? Opportunity : Alternative,outcome="Sana compared the teeth with the sizing table." }
                } });
            }
            Check.That(prompt.StartsWith("NUMA_PLAN_OPENING") && Calls==2 && !json.Contains("diagram") &&
                !json.Contains("table") && !json.Contains("tracing") && !json.Contains("manual"),"No later wording or future requirement reaches the earlier writer.");
            var outcome = mode switch { "leak"=>"Sana read the diagram with Jo.", "private"=>Motive,
                _=>"Sana traced the dial marks and showed Jo the card." };
            return Reply(new { choices=new
            {
                first=new { label="Trace the dial marks",outcome,motivation=Motive,cost=Cost,
                    reaction=new { recipient=mode=="absent" ? 9 : 1,contact=mode=="wrong" ? "Jo went out" : "showed Jo the card",
                        evidence="beside Jo",emotion="Uneasy",memory=Memory,behavior=mode=="memory" ? "Jo said "+Memory : "Jo held back for a moment." } },
                second=new { label="Copy the brass gear",outcome="Sana drew the brass gear on the card.",
                    motivation="Sana may want to replace the gear.",cost="The dial remains unrecorded.",reaction=(object?)null }
            } });
        }
        private static Task<JsonElement?> Reply(object value) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }
}
