using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class AgencyChecks
{
    internal static async Task RunAsync()
    {
        await GuidanceAsync();
        await WitnessAsync();
        await RepairAsync();
        await ConsequencesAsync();
        Console.WriteLine("Passed semantic alternatives, consent, prior dialogue, discoveries, selective revision and delayed branch comparison.");
    }

    private static async Task GuidanceAsync()
    {
        var book=IntentCorpus.Edition(false);
        var edition=new PublishedBook(book,new(),"example",new Dictionary<string,string>());
        var run=PreviewNavigation.Open(edition,StoryEngine.Start(book));
        using var provider=new ProviderStub{Reply=(prompt,input)=>"""{"alternative":"choice-2","reason":"method"}"""};
        using var http=new HttpClient(provider);
        var (writer,_)=ProviderStub.Services(http,true);
        async Task<ClarificationNeeded> Ask(SavedRun original,string text,bool live=false)
        {
            var bytes=JsonSerializer.SerializeToUtf8Bytes(original);
            try { await PreviewNavigation.AdvanceAsync(edition,original,null,text,()=>live?writer:null); }
            catch(ClarificationNeeded ex)
            {
                Check.That(bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(original)) &&
                    ex.Options.Count is >=1 and <=4,"suggestions preserve the parent");
                return ex;
            }
            throw new InvalidDataException("A clarification was executed: "+text);
        }
        var method=await Ask(run,"How can I open the red box using a rope?",true);
        Check.That(provider.Calls==0 && method.Options.SequenceEqual(["Open the red box"]),
            "an exact achievable goal can be offered without paying for a method guess");
        Check.That((await Ask(run,"The second one")).Options.Single()==run.Moments[^1].Menu![1].Label,
            "numbered references use the displayed order and still require consent");
        var revised=await Ask(run,"Open the blue box, no, I meant open the red box");
        Check.That(revised.Options.SequenceEqual(["Open the red box"]),"a correction does not carry out the earlier clause");
        Check.That((await Ask(run,"The blue one")).Options.Single()=="Open the blue box","a fragment requires confirmation");
        var decision=await Ask(run,"Could I unfasten the red lid by tugging the loop?",true);
        Check.That(provider.Calls==1 && decision.Options.SequenceEqual(["Open the red box"]) && decision.Message.Contains("method"),
            "a live proposal names its reason and only the eligible label");
        var chosen=await PreviewNavigation.AdvanceAsync(edition,run,null,decision.Options[0],()=>null);
        Check.That(chosen.State.Turns.Single().ActionId=="open-red","explicitly accepting checks the offered choice");
        Check.That((await Ask(chosen,"The other one")).Options.All(o=>o!="Open the red box"),"other refers to an offered sibling");
        var plan=await PreviewNavigation.AdvanceAsync(edition,run,null,"goal: Learn the route",()=>null);
        Check.That((await Ask(plan,"Cancel my last plan")).Options.Single()=="cancel intention 1","withdrawals require confirmation");
        Check.That(ReaderIntentions.Alternative(book.Scenes[0].Actions,"Open the green box with a tool")==null &&
            ReaderIntentions.Alternative(book.Scenes[0].Actions,"Don't open the blue box")==null,
            "a changed target and a negative cannot propose a substituted action");
        var french=IntentCorpus.Edition(true);
        var alternate=ReaderIntentions.Alternative(french.Scenes[0].Actions,"Comment puis-je ouvrir le coffret bleu avec une corde ?");
        Check.That(alternate?.Options.Single()=="Ouvrir le coffret bleu" && alternate.Message.Contains("détails"),
            "a French method request has a French explanation");

        var temp=Directory.CreateTempSubdirectory("numa-question-");
        try
        {
            var catalog=CommunicationChecks.WriteCatalog(temp.FullName);
            var landing=catalog.Current("landing");
            var start=PreviewNavigation.Open(landing,landing.StartReading(null));
            var spoken=await PreviewNavigation.AdvanceAsync(landing,start,null,"Ask Echo in Lume, Is it morning?",()=>null);
            var after=await PreviewNavigation.AdvanceAsync(landing,spoken,null,"Tell Echo in Lume: I can wait.",()=>null);
            try {await PreviewNavigation.AdvanceAsync(landing,after,null,"Ask Echo my last question",()=>null);
                throw new InvalidDataException("A prior question needs confirmation.");}
            catch(ClarificationNeeded q)
            {
                var choice=q.Options.Single();
                Check.That(choice.Contains("Is it morning?") && choice.Contains("Lume") && !choice.Contains("I can wait"),
                    "repeat the earlier, actually spoken question in its own language");
                var again=await PreviewNavigation.AdvanceAsync(landing,after,null,choice,()=>null);
                Check.That(again.State.Revision==3,"the accepted question follows the original dialogue path");
            }
            await Check.ThrowsAsync<InvalidOperationException>(()=>PreviewNavigation.AdvanceAsync(landing,after,null,
                "Ask Rei my last question",()=>null),"a different listener cannot inherit the exchange");
        }
        finally {temp.Delete(true);}
    }

    private static async Task WitnessAsync()
    {
        const string passage="Two taps turn the pale tile black. Two further taps restore its colour.";
        var book=new BookEdition
        {
            Id="tile",Edition="1.0",FormatVersion=12,Title="Window",Description="A cabin.",Author="Test",
            Cover="cover.png",StartScene="room",IncidentalPolicy=new(),NarrativeStyle=new(){Tense="Present",Perspective="First person",Tone="Quiet"},
            Scenes=[new(){Id="room",Title="Cabin",Location="Cabin",ViewpointName="Alix",Passage=passage,
                Actions=[new(){Id="watch",Label="Watch the tile",Passage="I watch the pale tile."},
                    new(){Id="count",Label="Count the marks",Passage="I count the marks."},
                    new(){Id="go",Label="Leave the room",Passage="I leave.",To="out"}]},
                new(){Id="out",Title="Outside",Location="Road",Passage="A clear morning.",Ending=true}]
        };
        var edition=new PublishedBook(book,new(),"example",new Dictionary<string,string>());
        var run=PreviewNavigation.Open(edition,StoryEngine.Start(book));
        var one=await PreviewNavigation.AdvanceAsync(edition,run,null,"Watch the tile",()=>null);
        var rule=new ConceptRule("Tile colour",passage,"Pale",[new("Pale"),new("Black")],
            [new("Pale","Tap twice","Black","The tile turns black."),new("Black","Tap twice more","Pale","The colour returns.")]);
        bool approve=false;
        using var stub=new ProviderStub();
        using var http=new HttpClient(stub);
        var (writer,_)=ProviderStub.Services(http,true);
        stub.Reply=(prompt,data)=>
        {
            if(data.TryGetProperty("observeRule",out var flag) && flag.GetBoolean())
                return JsonSerializer.Serialize(new{concept=rule},JsonSerializerOptions.Web);
            if(data.TryGetProperty("proposed",out _))
                return JsonSerializer.Serialize(new{grounded=approve,safe=true,consistent=true});
            return "{}";
        };
        Task<SavedRun> Next()=>PreviewNavigation.AdvanceAsync(edition,one,null,"Count the marks",()=>writer);
        var rejected=await Next();
        Check.That(rejected.State.Revision==2 && rejected.State.Concepts.Count==0,"a failed observation cannot roll back the reader's turn");
        approve=true;
        var seen=await Next();
        Check.That(seen.State.Revision==2 && seen.State.Concepts.Single().Value=="Pale" && one.State.Concepts.Count==0 &&
            seen.Moments[^1].Menu!.Any(c=>c.Label=="Tap twice"),"a passive inference creates no unchosen transition");
        var restored=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(seen))!;
        var result=await PreviewNavigation.AdvanceAsync(edition,restored,null,"Tap twice",()=>null);
        Check.That(result.State.Concepts.Last().Value=="Black" && result.State.Revision==3 && seen.State.Concepts.Count==1,
            "an inferred option becomes a separate verified offline turn");
        rule=rule with {States=[new("Pale"){Blocked=["Watch the tile"]},new("Black")]};
        Check.That((await Next()).State.Concepts.Count==0,"unsolicited rules cannot remove existing actions");
    }

    private static async Task RepairAsync()
    {
        var book=IntentCorpus.Edition(false);
        var scene=book.Scenes[0];
        const string approved="I count 3 marks. I leave the paper untouched.";
        scene.Actions.Add(new(){Id="count",Label="Count the marks",Passage=approved});
        scene.Actions.Add(new(){Id="pause",Label="Take a breath",Passage="I pause.",Quiet=true});
        scene.Actions.Add(new(){Id="listen",Label="Listen carefully",Passage="There are footsteps behind the screen."});
        scene.Actions.Add(new(){Id="wait",Label="Stay by the screen",Passage="The silence lasts until the light fades."});
        var edition=new PublishedBook(book,new(),"example",new Dictionary<string,string>());
        var state=StoryEngine.Start(book);
        using var stub=new ProviderStub();
        using var http=new HttpClient(stub);
        var (writer,_)=ProviderStub.Services(http,true);
        int drafts=0,reviews=0;
        var rejected="There are 6 marks.";
        stub.Reply=(prompt,data)=>
        {
            if(data.TryGetProperty("candidatePassage",out var candidate))
            {
                reviews++;
                if(reviews==2)Check.That(candidate.GetString()=="Three marks, 3 in all. My hands stay clear of the paper.",
                    "the full assembled result receives a second review");
                return reviews==1?WritingQualityChecks.Literary.Replace("\"outcome\":true","\"outcome\":false"):WritingQualityChecks.Literary;
            }
            drafts++;
            if(drafts==2)Check.That(prompt.Contains("sentence 1") && !data.ToString().Contains(rejected) && !prompt.Contains(rejected),
                "only approved evidence and the defective sentence number go to the composer");
            return JsonSerializer.Serialize(new{passage=drafts==1?rejected+" My hands stay clear of the paper.":"Three marks, 3 in all."});
        };
        var result=await writer.NarrateAsync(edition,state,scene.Actions.Single(a=>a.Id=="count"),null,scene.Passage);
        Check.That(result=="Three marks, 3 in all. My hands stay clear of the paper." && reviews==2,"local selective repair is bounded");
        var calls=stub.Calls;
        stub.Reply=(prompt,data)=>
        {
            Check.That(data.GetProperty("narration").GetProperty("weight").GetString()=="brief" && stub.LastMaxTokens<700,
                "minor actions receive a proportionate budget");
            return """{"passage":"I pause."}""";
        };
        Check.That(await writer.NarrateAsync(edition,state,scene.Actions.Single(a=>a.Id=="pause"),null,scene.Passage)==null &&
            stub.Calls==calls+1,"a tiny copied outcome stays prepared with no second call");
        stub.Reply=(prompt,data)=>
        {
            Check.That(data.GetProperty("narration").GetProperty("weight").GetString()=="consequential" &&
                data.GetProperty("narration").GetProperty("voice").GetProperty("mode").GetString()=="description",
                "a departure gets additional room and the current style");
            return "{}";
        };
        await writer.NarrateAsync(edition,state,scene.Actions.Single(a=>a.Id=="walk"),null,scene.Passage);
        var heard=StoryEngine.Apply(book,state,"listen");
        var mixed=NarrationPatterns.Context(book,scene,state,"She whispered a tender greeting.",
            "I fear the footsteps in the hall.","ordinary");
        var single=NarrationPatterns.Context(book,scene,state,"A tender hand.","She whispered a greeting.","ordinary");
        Check.That(mixed is {Mode:"suspense",Contrasts:["suspense","intimacy"]} &&
            single is {Mode:"intimacy",Contrasts:null},"a tender voice does not suppress tension or prove intent");
        int callsBefore=stub.Calls;
        stub.Reply=(prompt,data)=>
        {
            if(data.TryGetProperty("candidatePassage",out _))
                return WritingQualityChecks.Literary.Replace("\"outcome\":true","\"outcome\":false");
            var voice=data.GetProperty("narration").GetProperty("voice");
            Check.That(voice.GetProperty("mode").GetString()=="suspense" && voice.GetProperty("samples").GetInt32()==1 &&
                !voice.GetRawText().Contains("footsteps"),"only the pattern of earlier matching passages is reused");
            return """{"passage":"The room grows louder."}""";
        };
        var unchanged=await writer.NarrateAsync(edition,heard,scene.Actions.Single(a=>a.Id=="wait"),null,scene.Passage);
        Check.That(unchanged==null && stub.Calls==callsBefore+3,"an unchanged rejected outcome cannot earn a second verdict");
    }

    private static async Task ConsequencesAsync()
    {
        var edition=AutonomousStory.Edition(false);
        var book=edition.Book;
        var opening=PreviewNavigation.Open(edition,StoryEngine.Start(book));
        var start=await PreviewNavigation.AdvanceAsync(edition,opening,null,"Read the route chart",()=>null);
        var a=new BranchTimeline(book);
        var b=new BranchTimeline(book);
        foreach(var (path,colour) in new[]{(a,"blue"),(b,"yellow")})
        {
            var run=await PreviewNavigation.AdvanceAsync(edition,start,null,$"Attach the {colour} label",()=>null);
            for(int i=1;i<=100;i++)
            {
                run=await PreviewNavigation.AdvanceAsync(edition,run,null,i==6?"Walk to the quay":i==7?"Accept the receipt":"wait 1 minute",()=>null);
                path.Observe(run,StoryEngine.Available(book,run.State));
            }
        }
        var comparison=a.Compare(b);
        Check.That(comparison.Length==3 && comparison.All(p=>p.Alignment=="same visit" && p.StateDifferences.Contains("facts")) &&
            !comparison[0].VisibleDifferences.Contains("choices") && comparison.Skip(1).All(p=>p.VisibleDifferences.Contains("choices")),
            "a latent choice changes which route is available twenty and one hundred turns later");
        Check.That(!JsonSerializer.Serialize(comparison).Contains("yellow") && start.State.Revision==1,"reports contain no story text");
    }
}
