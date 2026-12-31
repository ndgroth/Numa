using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReaderInterpreterChecks
{
    private const string First="A blue box sits beside the map.";
    private const string Later="A red box waits across the room.";
    private const string Request="Oepn the blue box";
    private const string Observation="A brass clasp holds the lid.";
    private const string Private="The missing portrait is inside.";

    private static PublishedBook Workshop()
    {
        var book=IntentCorpus.Edition(false);
        var scene=book.Scenes[0];
        book.Scenes[0]=new Scene
        {
            Id=scene.Id,Chapter=4,Title=scene.Title,Location=scene.Location,ViewpointName=scene.ViewpointName,
            Passage=First+"\n\n"+Later,Actions=scene.Actions
        };
        book.Validate();
        WorldEntry Entry(string id,int chapter,string text)=>new()
        {
            Id=id,Kind="object",Name="Box",Source="fixture",Status="established",PublicFrom=chapter,
            Description=text,Tags=["scene:"+scene.Id]
        };
        var guide=new WorldGuide { Entries=[Entry("seen",4,Observation),Entry("later",5,Private)] };
        guide.Validate(book);
        return new(book,guide,"workshop",new Dictionary<string,string>()) { DatabaseBacked=true };
    }

    private sealed class Fixture : ILocalActionInterpreter,IStoryProvider,IWorldSearch
    {
        public bool Enabled=>true;
        internal int LocalCalls,Searches;
        internal readonly List<JsonElement> Prompts=[];

        public Task<int?> SuggestAsync(string request,string passage,IReadOnlyList<string> choices)
        {
            LocalCalls++;
            Check.That(AgentBus.Current?.Role==AgentRole.ReaderInterpreter && request=="Open the blue box" &&
                passage==First && choices is ["Open the blue box"],
                "The local interpreter lost the spelling repair or received unrelated or hidden choices.");
            return Task.FromResult<int?>(0);
        }

        public Task<IReadOnlyList<string>> SearchWorldAsync(string id,string edition,IReadOnlyList<string> visibleIds,string query)
        {
            Searches++;
            Check.That(AgentBus.Current is { Role:AgentRole.World,Sender:AgentRole.ReaderInterpreter } &&
                visibleIds is ["seen"] && query==Request,"The world consultation escaped visible facts.");
            return Task.FromResult<IReadOnlyList<string>>(["later","seen"]);
        }

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            var prompt=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Prompts.Add(prompt);
            Check.That(AgentBus.Current?.Role==AgentRole.ReaderInterpreter && task==StoryTask.Reasoning &&
                prompt.GetProperty("request").GetString()==Request &&
                prompt.GetProperty("choices").EnumerateArray().Select(c=>c.GetProperty("label").GetString())
                    .SequenceEqual(["Examine the map","Open the blue box"]) &&
                !prompt.ToString().Contains("open-blue") && !prompt.ToString().Contains(Private),
                "The writer received more than the authorized menu and visible context.");
            return Task.FromResult<JsonElement?>(Prompts.Count==1
                ? JsonSerializer.SerializeToElement(new { alternative="choice-2",reason="method" })
                : JsonSerializer.SerializeToElement(new { action="choice-3" }));
        }
    }

    internal static async Task RunAsync()
    {
        var book=Workshop();
        var state=book.StartReading(null);
        var all=StoryEngine.Available(book.Book,state);
        StoryAction[] visible=[all.Single(a=>a.Id=="inspect"),all.Single(a=>a.Id=="open-blue")];
        var fixture=new Fixture();
        var writer=new StoryWriter(fixture);
        var job=new ReadingJob("reader",state.Id,7,book.Digest,Guid.NewGuid());
        var executor=new AiExecutor();
        using var work=new ReadingWork(job,executor:executor);
        IReadOnlyList<AgentExchange> Trace()=>executor.Activity.Snapshot(job.Owner,state.Id,book.Digest);
        Task<(StoryAction Action,Reading State)?> Resolve(string words,bool local,bool cut)=>
            ReaderActions.ResolveAsync(book,state,all,words,()=>writer,fixture,visiblePassage:cut ? First : null,
                visibleChoices:visible,localInterpreter:local ? fixture : null);

        async Task Confirm(bool local,string specialist)
        {
            try
            {
                await Resolve(Request,local,cut:local);
                throw new InvalidOperationException("The interpreter should request confirmation.");
            }
            catch (ClarificationNeeded suggestion)
            {
                Check.That(suggestion.Options is ["Open the blue box"] &&
                    (local || suggestion.Message.Contains("alternative")) && state.Revision==0,
                    "A suggestion changed the reading or failed to preserve the alternative.");
            }
            var trace=Trace();
            var child=trace.Single(e=>e.Recipient==specialist);
            var parent=trace.Single(e=>e.Id==child.ParentId);
            var calls=executor.Snapshot(job.Owner,state.Id,book.Digest);
            Check.That(parent.Recipient=="Reader interpreter" && child.Sender==parent.Recipient &&
                trace.All(e=>e is { Status:AgentExchangeStatus.Answered,Chapter:4,Revision:7 }) &&
                calls.Count(j=>j.ExchangeId==parent.Id && j.Status==AiJobStatus.Completed)==1 &&
                !JsonSerializer.Serialize(trace).Contains(Request),"Interpretation lost its reply, scope or private trace.");
        }

        Check.That(await ReaderActions.ResolveAsync(book,state,all,Request,()=>writer,fixture,
            visibleChoices:[],localInterpreter:fixture)==null && Trace().Count==0 && fixture.Searches==0,
            "An empty visible menu triggered an interpretation or world lookup.");
        await Confirm(true,"Memory");
        Check.That(fixture.LocalCalls==1 && fixture.Prompts.Count==0 && fixture.Searches==0,
            "A local suggestion invoked the writer or requested world evidence.");
        var result=await Resolve("Open the blue box",true,true);
        Check.That(result?.Action.Id=="open-blue" && result?.State.Revision==1 && Trace().Count==2,
            "Exact confirmation should bypass inference and apply the original eligible choice.");
        await Confirm(false,"World simulation");
        Check.That(fixture.Searches==1 && fixture.Prompts.Single().GetProperty("context").ToString().Contains(Observation),
            "Verified visible conditions did not reach the interpreter.");
        Check.That(await Resolve(Request,false,true)==null && fixture.Searches==1 && fixture.Prompts.Count==2 &&
            fixture.Prompts[1].GetProperty("passage").GetString()==First && !fixture.Prompts[1].ToString().Contains(Observation) &&
            !fixture.Prompts[1].ToString().Contains(Later) && Trace().Count==5 && Trace().Count(e=>e.ParentId!=null)==2,
            "A cut consulted the full world, exposed a later passage or allowed an out-of-range choice.");
        using (new ReadingWork(job with { ReadingId=Guid.NewGuid() },executor:executor))
            await Check.ThrowsAsync<AgentDeclinedException>(()=>Resolve(Request,true,true),
                "A different reading could interpret this menu.");
        Check.That(fixture.LocalCalls==1 && fixture.Prompts.Count==2 && AgentBus.Current==null,
            "The interpretation made extra model calls or escaped the operation.");
        Console.WriteLine("Passed reader consultations, scoped evidence, confirmation and exact-match bypass.");
    }
}
