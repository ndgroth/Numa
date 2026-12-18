using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class MaterialContinuityChecks
{
    private const string NoticeFront = "The fare side of the notice faced the path.";
    private const string NoticeLater = "The fare side of the same notice faced the path.";
    private const string FirstCitation = "The landing notice turned on a brass pin. One face bore the sailing times, the other the fares. " + NoticeFront;
    private const string LaterCitation = "At the landing Noel found the notice on its brass pin. " + NoticeLater;
    private static readonly VariationState[] States =
    [
        new("times","The sailing times face the path.","The sailing times were visible from the path.",
            "The sailing times faced the path.",
            new("Turn the times towards the path",["show the sailing times"],"Mara turned the board until the sailing times faced the path."),
            Followup:new("Leave the fares showing",["turn the fares outward"],"Noel read the sailing times, then turned the fare side towards the path."))
            {FollowupState="fares"},
        new("fares","The fares face the path.","The fares were visible from the path.",
            "The fares faced the path.",
            new("Turn the fares towards the path",["show the fares"],"Mara turned the board until the fares faced the path."),
            Followup:new("Check the return fare",["check the return fare"],"Noel read down to the return fare."))
    ];

    internal static (ImportedBook Source,StudioDraft Draft) Fixture()
    {
        var firstText = $"Mara stood alone in the porch. {FirstCitation}";
        var lastText = $"{LaterCitation} A few black letters filled the two painted lines.";
        var source = new ImportedBook("Landing.pdf",new string('d',64),2,[
            new(1,"The porch",[new("notice-1",1,1,firstText)]),
            new(2,"The path",[new("notice-2",2,2,lastText)])
        ],[]);
        var draft=FullBookCompiler.CreateDraft(source,new("The landing","A. Finch","A ferry landing in 1910",[]));
        var firstEvidence=new StudioEvidence("notice-1",FirstCitation);
        var laterEvidence=new StudioEvidence("notice-2",LaterCitation);
        var first=new AdaptedScene(101,1,"mara","Before the first boat","Ferry porch",firstText,[],[],[firstEvidence],[],
            [new("Walk down to the jetty","Mara walked down to the water.","",null,null,"","")]);
        var later=new AdaptedScene(201,2,"noel","The notice","Ferry porch",lastText,[],[],[laterEvidence],[],
            [new("Walk aboard","Noel walked down the jetty.","",null,null,"","")]);
        var cast=draft.Cast.Where(c=>c.Id==FullBookCompiler.BaselineId).ToList();
        cast.Add(new("mara","Mara",[],"A ferry clerk.","","",[firstEvidence]));
        cast.Add(new("noel","Noel",[],"A passenger.","","",[laterEvidence]));
        var scenes=draft.Scenes.Where(s=>s.Viewpoint==FullBookCompiler.BaselineId).ToList();
        scenes.Add(first);
        scenes.Add(later);
        return (source,draft with {Cast=cast,Scenes=scenes});
    }

    internal static async Task RunAsync()
    {
        var (source,draft)=Fixture();
        var temp=Directory.CreateTempSubdirectory("numa-material-");
        try
        {
            var provider=new ContinuityProvider();
            var cache=Path.Combine(temp.FullName,"analysis");
            var enriched=await MaterialContinuity.EnrichAsync(draft,source,provider,cache);
            Check.That(provider.Calls==2 && enriched.WorldVariations.Count==1,"a material variation is proposed, checked, and accepted");
            var again=await MaterialContinuity.EnrichAsync(draft,source,provider,cache);
            Check.That(provider.Calls==2 && again.WorldVariations.Count==1,"a resumed upload reuses accepted physical proposals and reviews");
            var variation=enriched.WorldVariations.Single();
            var output=Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(output,"the-landing","1.0.0","The landing","A. Finch",enriched,source,["mara","noel"]);
            await CheckReadings(new BookCatalog(output),variation);
            bool Rejected(WorldVariation change) => MaterialContinuity.Problems(draft with {WorldVariations=[change]},source).Count>0;
            Check.That(Rejected(variation with {FirstEvidence=new("notice-1","The ticket rack was empty.")}) &&
                Rejected(variation with {ReturnEvidence=new("notice-1",FirstCitation)}) &&
                Rejected(variation with {ReturnEvidence=new("notice-2","A few black letters filled the two painted lines.")}),
                "unknown, misplaced and unobserved evidence cannot support the supposedly shared fixture");
            var alternative=variation.States[0];
            var duplicate=variation.States[1] with {Description=alternative.Description,AtFirst=alternative.AtFirst,AtReturn=alternative.AtReturn};
            Check.That(Rejected(variation with {States=[]}) && Rejected(variation with {States=[alternative,duplicate]}) &&
                Rejected(variation with {ReplaceReturn="a sentence that does not occur here"}),
                "empty alternatives, identical observable outcomes and stale passage anchors are rejected");
            var ambiguous=variation.States[0] with {Followup=variation.States[0].Followup! with {Aliases=["walk aboard"]}};
            Check.That(Rejected(variation with {States=[ambiguous,variation.States[1]]}),
                "a state-specific follow-up cannot mask the existing way forward with the same prompt");

            var quiet=new ContinuityProvider(suitable:false);
            var plain=await MaterialContinuity.EnrichAsync(draft,source,quiet,Path.Combine(temp.FullName,"plain"));
            Check.That(quiet.Calls==1 && plain.WorldVariations.Count==0 && EditionCompiler.Check(plain,source,["mara","noel"]).Count==0,
                "an upload needs no material variation to produce playable routes");
            var stillLife=new ImportedBook("Stone.pdf",new string('e',64),1,[
                new(1,"A stone",[new("stone",1,1,"A small grey stone rests at the edge of the sand.")])],[]);
            var narration=FullBookCompiler.CreateDraft(stillLife,new("A stone","A. Finch","",[]));
            var unchanged=await MaterialContinuity.EnrichAsync(narration,stillLife,quiet,Path.Combine(temp.FullName,"stone"));
            Check.That(quiet.Calls==1 && unchanged.WorldVariations.Count==0 &&
                EditionCompiler.Check(unchanged,stillLife,[FullBookCompiler.BaselineId]).Count==0,
                "a one-paragraph still life remains playable without any generator call or material fixtures");
            var declined=await MaterialContinuity.EnrichAsync(draft,source,new ContinuityProvider(accept:false),Path.Combine(temp.FullName,"declined"));
            Check.That(declined.WorldVariations.Count==0,"a failed independent source review discards the proposal");

        }
        finally { temp.Delete(true); }
    }

    private static async Task CheckReadings(BookCatalog catalog, WorldVariation plan)
    {
        using var http=new HttpClient(new ProviderStub());
        var (writer,menus)=ProviderStub.Services(http,false);
        var store=new MemoryStore();
        var person=new TestIdentity("ferry-reader",registered:true);
        var reader=new ReaderLibrary(catalog,store,person,writer,menus);
        var opening=await reader.StartAsync("the-landing","as-mara");
        var edition=catalog.Current("the-landing");
        foreach (var choice in new string?[]{null,"times","fares"})
        {
            var reading=await reader.ForkAsync(opening.Id,0);
            if (choice!=null)
            {
                var variant=plan.States.Single(s=>s.Key==choice);
                reading=await reader.CustomAsync(reading.Id,reading.Revision,variant.Change!.Aliases[0]);
                Check.That(reading.Minute==opening.Minute && reading.History[^1].Text==variant.Change.Passage,
                    "a custom physical action changes the local world without advancing the section");
            }
            reader=new ReaderLibrary(catalog,store,person,writer,menus);
            reading=await reader.GetAsync(reading.Id);
            var first=edition.Scene("role.mara.1");
            var rejoin=first.Actions.Single(a=>a.Id.StartsWith("rejoin-",StringComparison.Ordinal));
            reading=await reader.CustomAsync(reading.Id,reading.Revision,rejoin.Label);
            Check.That(reading.Paragraphs.Any(p=>p.Contains(NoticeLater)),"return to the complete book preserves the original paragraphs");
            var chapter=edition.Scene("role.source-narrator.2");
            var enter=chapter.Actions.Single(a=>a.To=="role.noel.1");
            reading=await reader.ChoosePersonaAsync(reading.Id,reading.Revision,enter.Id);
            var expected=choice==null ? NoticeLater : plan.States.Single(s=>s.Key==choice).AtReturn;
            var later=reading.History[^1].Text;
            Check.That(later.Contains(expected) && (choice==null || !later.Contains(NoticeLater)) &&
                !later.Contains("Mara") && !reading.KnownFacts.Any(f=>f.Contains("Mara")),
                "a later viewpoint sees the actual condition without being told who changed it");
            var state=(await store.GetAsync("ferry-reader",reading.Id)).Save.State;
            if (choice!=null)
                Check.That(state.CharacterMemories.Any(m=>m.CharacterId=="noel" && m.SubjectId=="noel" &&
                    m.Kind=="fixture-observation" && !m.Item.Contains("Mara")) &&
                    !state.CharacterMemories.Any(m=>m.CharacterId=="noel" && m.SubjectId=="mara"),
                    "the visitor remembers the observed state separately from who changed it");
            foreach(var variant in plan.States)
                Check.That((StoryEngine.ResolveCustom(edition.Book,state,variant.Followup!.Aliases[0])!=null)==(choice==variant.Key),
                    "a later response is available only for the condition reached in this reading");
            if (choice!=null)
            {
                var variant=plan.States.Single(s=>s.Key==choice);
                var follow=variant.Followup!;
                reading=await reader.CustomAsync(reading.Id,reading.Revision,follow.Aliases[0]);
                Check.That(reading.History[^1].Text==follow.Passage,"the state-matched interaction uses prepared prose");
                if (variant.FollowupState is {} target)
                {
                    var changed=(await store.GetAsync("ferry-reader",reading.Id)).Save.State;
                    var actual=plan.States.Single(s=>s.Key==target);
                    Check.That(SceneContinuity.Passage(edition.Scene(changed.SceneId),changed).Contains(actual.AtReturn) &&
                        StoryEngine.ResolveCustom(edition.Book,changed,actual.Followup!.Aliases[0])!=null,
                        "the later visitor's own change persists and enables the response for the resulting condition");
                }
            }
            reading=await reader.CustomAsync(reading.Id,reading.Revision,"Walk aboard");
            Check.That(reading.Ended,"every variation preserves onward travel to the end of the route");
        }
    }

    private sealed class ContinuityProvider(bool suitable=true,bool accept=true) : IStoryProvider
    {
        public bool Enabled=>true;
        public int Calls {get;private set;}
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            if(task==StoryTask.Reasoning)
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new {accept,reason=accept?"":"The later visitor did not witness the earlier act."}));
            Check.That(task==StoryTask.Prose && instruction.Contains("NUMA_PHYSICAL_CONTINUITY"),"physical enrichment uses its authoring task");
            var result=new {variation=suitable?new {pair=1,subject="The ferry notice",firstEvidence=new StudioEvidence("notice-1",FirstCitation),
                returnEvidence=new StudioEvidence("notice-2",LaterCitation),replaceFirst=NoticeFront,replaceReturn=NoticeLater,states=States}:null};
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(result,JsonSerializerOptions.Web));
        }
    }
}
