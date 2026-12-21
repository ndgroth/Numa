using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ResolutionChecks
{
    internal static async Task RunAsync()
    {
        int direct=0,confirmed=0,prevented=0;
        foreach (var fr in new[]{false,true})
        {
            var book=IntentCorpus.Edition(fr);
            var state=StoryEngine.Start(book);
            var edition=new PublishedBook(book,new(),"example",new Dictionary<string,string>());
            var start=PreviewNavigation.Open(edition,state);
            foreach (var q in IntentCorpus.Prompts(fr))
            {
                var before=JsonSerializer.SerializeToUtf8Bytes(start);
                SavedRun? result=null;
                try
                {
                    result=await PreviewNavigation.AdvanceAsync(edition,start,null,q.Input,()=>null);
                    if (q.Expected!=null) direct++;
                }
                catch(ClarificationNeeded clarification)
                {
                    if (q.Expected==null) prevented++;
                    else
                    {
                        var exact=book.Scenes[0].Actions.Single(a=>a.Id==q.Expected).Label;
                        Check.That(clarification.Options.Contains(exact),"the confirmation must include the intended command: "+q.Input);
                        result=await PreviewNavigation.AdvanceAsync(edition,start,null,exact,()=>null);
                        confirmed++;
                    }
                }
                catch(InvalidOperationException) when(q.Expected==null) { prevented++; }
                if (q.Expected==null && result!=null)
                {
                    Check.That(q.Input.Contains(" then ") || q.Input.Contains(" puis "),"an unsupported single action cannot run");
                    Check.That(result.State.Turns.Single().ActionId=="inspect" &&
                        result.Moments[^1].Sequence?.Next!=null && result.State.SceneId==state.SceneId,
                        "only the first half of a sequence can run until the next decision");
                    prevented++;
                }
                if (q.Expected!=null)
                    Check.That(result?.State.Turns.Single().ActionId==q.Expected,"the command must resolve to the right effect: "+q.Input);
                Check.That(before.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(start)),"probing an action changed its parent");
            }
        }
        Check.That(direct+confirmed==12 && prevented==12,"both languages exercised every expected action and refusal");
        await TestConfirmation();
        await TestPreparation();
        Console.WriteLine($"Passed two-language labelled corpus · {direct} direct · {confirmed} confirmed · {prevented} unsafe single-choice matches prevented.");
    }

    private static async Task TestConfirmation()
    {
        var book=IntentCorpus.Edition(false);
        var state=StoryEngine.Start(book);
        var edition=new PublishedBook(book,new(),"example",new Dictionary<string,string>());
        var start=PreviewNavigation.Open(edition,state);
        var initial=JsonSerializer.SerializeToUtf8Bytes(start);
        using var provider=new ProviderStub { Reply=(_,_)=>"""{"action":"choice-1"}""" };
        using var http=new HttpClient(provider);
        var (writer,_)=ProviderStub.Services(http,true);
        async Task<ClarificationNeeded> Ask(string text,StoryWriter? active=null)
        {
            try { await PreviewNavigation.AdvanceAsync(edition,start,null,text,()=>active); }
            catch(ClarificationNeeded q)
            {
                Check.That(initial.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(start)),"confirmation changes no state");
                return q;
            }
            throw new InvalidDataException("A guess was silently performed: "+text);
        }
        var inferred=await Ask("Check the latch by the window",writer);
        Check.That(provider.Calls==1 && inferred.Options.SequenceEqual(["Open the blue box"]),"a wrong model suggestion is not a committed action");
        Check.That((await Ask("Open the blue box?")).Options.Single()=="Open the blue box",
            "a question mark on an imperative requires confirmation");
        foreach (var input in new[]{"I walk","walk","Please walk"})
            Check.That((await Ask(input)).Options.Single()=="Walk into the courtyard",
                "an internal identifier cannot supply the missing destination");
        Check.That((await Ask("Inspect")).Options.Single()=="Examine the map" &&
            StoryEngine.ResolveCustom(book,state,"Open red")==null && StoryEngine.ResolveCustom(book,state,"open-red")=="open-red",
            "only a literal compound identifier is a scripted selection");
        var sequence=await Ask("Open the box then examine the map");
        var response=sequence.Options.Single(t=>t.StartsWith("Open the red box"));
        var next=await PreviewNavigation.AdvanceAsync(edition,start,null,response,()=>null);
        Check.That(next.State.Turns.Single().ActionId=="open-red" &&
            next.Moments[^1].Sequence is { Completed:1,Next:"examine the map" } && provider.Calls==1,
            "clarification retains the unexecuted next step and needs no model");
    }

    private static async Task TestPreparation()
    {
        const string text="The parcel is addressed to the ferryman. A bell hangs above the counter.";
        var evidence=new StudioEvidence("office",text);
        var source=new ImportedBook("office.pdf","office",1,[new(1,"Office",[new("office",1,1,text)])],[]);
        SceneChoice Choice(string label)=>new(label,"One more moment passes.","",null,null,"",""){ Local=true };
        var first=new AdaptedScene(1,1,"ren","The office","Landing",text,[],[],[evidence],[],
            [Choice("Deliver the parcel to the ferryman"),Choice("Close the gate"),new("Leave","I depart.","",null,null,"","")]);
        var draft=new StudioDraft(new("A season","Landing",["Follow the source."],[],[evidence]),
            [new("ren","Ren",[],"A visitor.","","",[evidence])],[first]);
        var root=Directory.CreateTempSubdirectory("numa-phrasing-");
        try
        {
            var model=new Proposer();
            var prepared=await WorldPreparation.EnrichAsync(draft,source,model,root.CreateSubdirectory("cache").FullName);
            var folder=root.CreateSubdirectory("package").FullName;
            EditionCompiler.Write(folder,"office","1.0","Office","Writer",prepared,source,["ren"]);
            var package=StoryPackage.Load(folder);
            var state=package.StartReading("as-ren");
            var action=package.Book.FindScene(state.SceneId)!.Actions.Single(a=>a.Label=="Deliver the parcel to the ferryman");
            Check.That(model.Reviewed && action.Aliases.SequenceEqual(["Bring the package to the boatman"]) &&
                StoryEngine.ResolveCustom(package.Book,state,"Bring the package to the boatman")==action.Id,
                "only an independently approved unambiguous alternative is available offline");
            Check.That(StoryEngine.ResolveCustom(package.Book,state,"Give the parcel to a passerby")==null &&
                StoryEngine.ResolveCustom(package.Book,state,"Shut the gate")!=action.Id,
                "rejected phrases and conflicting synonym targets cannot bypass another choice");
        }
        finally {root.Delete(true);}
    }

    private sealed class Proposer : IStoryProvider
    {
        public bool Enabled=>true;
        public bool Reviewed {get;private set;}
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            if(instruction.Contains("NUMA_WORLD_REVIEW"))
            {
                Reviewed=instruction.Contains("phraseVerdicts") && JsonSerializer.Serialize(input,JsonSerializerOptions.Web).Contains("boatman");
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { accepted=true,reason="",phraseVerdicts=new[]{true,false,true} }));
            }
            Check.That(instruction.Contains("phrasings"),"new world preparation requests checked aliases");
            const string label="Deliver the parcel to the ferryman";
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { scenes=new[]{new { scene=0,elements=Array.Empty<object>(),
                phrasings=new ReaderPhrase[]{new(label,"Bring the package to the boatman"),new(label,"Give the parcel to a passerby"),new(label,"Shut the gate")} }}},
                JsonSerializerOptions.Web));
        }
    }
}
