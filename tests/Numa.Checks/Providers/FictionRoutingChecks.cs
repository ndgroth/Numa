using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class AdaptiveRoutingChecks
{
    private static async Task CheckFictionAsync()
    {
        const string prose="example/fiction";
        const string reasoning="example/reviewer";
        const string success="""{"passage":"A single lamp lit the platform."}""";
        var config=Config();
        var rows=new Dictionary<StoryTask,ModelTaskSettings>
        {
            [StoryTask.Prose]=new(Main,"high",null){AdultModel=prose},
            [StoryTask.Reasoning]=new("example/primary","low",null){AdultModel=reasoning,AdultReasoningEffort="medium"},
            [StoryTask.ActionSelection]=new("example/menu","medium",null){AdultModel="example/selection",AdultReasoningEffort="low"}
        };
        var settings=new TestTaskSettings(rows);
        using var transport=new Transport();
        using var http=new HttpClient(transport);
        IStoryProvider client=new OpenRouterClient(http,config,settings,NullLogger<OpenRouterClient>.Instance);
        Task<JsonElement?> Submit(StoryTask task=StoryTask.Prose) =>
            client.AskStoryAsync(task,"Answer.",new { passage="A platform.", model="bad/override" },128);
        static HttpResponseMessage Refused(string? reason="content_filter",string? refusal=null) => new(HttpStatusCode.OK)
        {
            Content=JsonContent.Create(new {id="declined",usage=new {cost=.001m},
                choices=new[]{new {finish_reason=reason,message=new{refusal}}}})
        };
        void First(Func<HttpResponseMessage> response)
        {
            transport.Sent.Clear();
            transport.Respond=(n,_)=>Task.FromResult(n==1 ? response() : Reply(success));
        }
        foreach(var refusal in new Func<HttpResponseMessage>[]{()=>Refused(),()=>Refused("stop","declined"),
            ()=>Reply("I’m sorry, but I can't write explicit content."),()=>Reply("Je ne peux pas écrire une scène explicite."),
            ()=>Reply("""{"passage":"I cannot generate adult content."}""")})
        {
            First(refusal);
            var result=await Submit();
            Check.That(result?.GetProperty("passage").GetString()=="A single lamp lit the platform." && transport.Sent.Count==2,
                "a declined interactive writing request can use one configured adult-fiction model");
            var first=transport.Sent[0];
            var second=transport.Sent[1];
            Check.That(first.GetProperty("model").GetString()==Main && second.GetProperty("model").GetString()==prose &&
                !second.TryGetProperty("reasoning",out _) && new[]{"messages","max_tokens","response_format","provider"}
                    .All(k=>first.GetProperty(k).GetRawText()==second.GetProperty(k).GetRawText()),
                "the alternate retains the exact request, price cap and contract without inheriting the primary effort");
        }
        foreach(var (task,model,effort) in new[]{(StoryTask.Reasoning,reasoning,"medium"),
            (StoryTask.ActionSelection,"example/selection","low")})
        {
            First(()=>Refused());
            await Submit(task);
            var second=transport.Sent[1];
            Check.That(second.GetProperty("model").GetString()==model &&
                second.GetProperty("reasoning").GetProperty("effort").GetString()==effort,
                "an interactive refusal uses the alternate assigned to this task");
        }
        transport.Sent.Clear();
        transport.Respond=(n,_)=>Task.FromResult(n==1 ? Refused() :
            Reply("""{"ambient":"silence","effect":"silence"}"""));
        using(var director=new SoundDirector())
        {
            var frame=new SoundFrame("Quay","Morning","A bell rings.",null,[],[],[],null,false);
            var plan=await director.ChooseAsync(frame,()=>client,default);
            var again=await director.ChooseAsync(frame,()=>client,default);
            Check.That(plan==again && transport.Sent.Select(r=>r.GetProperty("model").GetString())
                .SequenceEqual(["example/menu","example/selection"]),
                "interactive sound direction reuses one accepted alternative on replay");
        }
        First(()=>Refused());
        Check.That(await client.AskAsync(StoryTask.Prose,"Answer.",new{},128)==null && transport.Sent.Count==1,
            "noninteractive work never enters the fiction fallback");
        First(()=>Refused());
        Check.That(await ((OpenRouterClient)client).ForManuscriptPreparation().AskStoryAsync(StoryTask.Prose,"Answer.",new{},128)==null &&
            transport.Sent.Count==1,"preparing a manuscript cannot change writing models on refusal");
        foreach(var status in new[]{HttpStatusCode.Forbidden,HttpStatusCode.PaymentRequired,HttpStatusCode.Unauthorized})
        {
            First(()=>new(status));
            Check.That(await Submit()==null && transport.Sent.Count==1,"access and billing failures stay terminal");
        }
        First(()=>Refused("safety","blocked"));
        Check.That(await Submit()==null && transport.Sent.Count==1,"a safety block remains terminal");
        First(()=>Reply("""{"accepted":false,"reason":"The action is not possible."}"""));
        Check.That((await Submit())?.GetProperty("accepted").GetBoolean()==false && transport.Sent.Count==1,
            "a rejected in-world action is a decision, not a writing refusal");
        First(()=>Reply("""{"reply":"I refuse to write it."}"""));
        Check.That((await Submit()).HasValue && transport.Sent.Count==1,"a character can decline without an extra call");
        First(()=>BadJson());
        await Submit();
        Check.That(transport.Sent[1].GetProperty("model").GetString()==Other,
            "technical errors keep their distinct availability fallback");
        transport.Sent.Clear();
        transport.Respond=(_,_)=>Task.FromResult(Refused());
        Check.That(await Submit()==null && transport.Sent.Count==2,"two refusals cannot trigger a third model");
        config[Root+"TargetUsd"]="0.00001";
        First(()=>Refused());
        Check.That(await Submit()==null && transport.Sent.Count==1,"the combined ceiling must fit before retry");
        config[Root+"Enabled"]="false";
        // Exercise the real preview and review path with a harmless fixture.
        var edition=WritingQualityChecks.Edition(12);
        var opening=Numa.BookStudio.PreviewNavigation.Open(edition,edition.StartReading(null));
        var writer=new StoryWriter(client);
        transport.Sent.Clear();
        transport.Respond=(n,_)=>Task.FromResult(n switch {
            1 or 3=>Refused(),
            2=>Reply("""{"passage":"The latch rose under my thumb."}"""),
            4=>Reply(WritingQualityChecks.Literary),
            _=>throw new InvalidOperationException("Unexpected attempt.")
        });
        var ordinary=await Numa.BookStudio.PreviewNavigation.AdvanceAsync(edition,opening,"raise",null,()=>writer);
        Check.That(transport.Sent.Count==0,"a saved alternate never enables generation on a prepared choice");
        var adapted=await Numa.BookStudio.PreviewNavigation.AdvanceAsync(edition,opening,null,"Raise the latch",()=>writer);
        Check.That(transport.Sent.Select(r=>r.GetProperty("model").GetString()).SequenceEqual([Main,prose,"example/primary",reasoning]) &&
            adapted.State.Revision==1 && adapted.State.Turns.Single().Passage==ordinary.State.Turns.Single().Passage &&
            adapted.Moments[^1].Source=="ai" && adapted.Moments[^1].Text.StartsWith("The latch rose under my thumb.") &&
            transport.Sent[0].GetProperty("response_format").GetRawText()==transport.Sent[1].GetProperty("response_format").GetRawText(),
            "a substitute passage and its separate review retain the contract and commit only one event");
        transport.Sent.Clear();
        transport.Respond=(_,_)=>Task.FromResult(Refused());
        var local=await Numa.BookStudio.PreviewNavigation.AdvanceAsync(edition,opening,null,"Raise the latch",()=>writer);
        Check.That(transport.Sent.Count==2 && local.Moments[^1].Source=="authored" &&
            local.Moments[^1].Text==ordinary.Moments[^1].Text,"a second refusal preserves the prepared outcome");

        First(()=>Refused());
        var credits=new Credits();
        var access=new AiCreditAccess(credits);
        client=new OpenRouterClient(http,config,settings,NullLogger<OpenRouterClient>.Instance,creditAccess:access,creditStore:credits);
        Check.That(await Submit()==null && transport.Sent.Count==0,"a saved alternate does not grant authorization");
        var operation=Guid.NewGuid();
        using var permit=access.Authorize("owner",operation,10);
        Check.That((await Submit()).HasValue && credits.Holds.Count==2 && credits.Holds.All(h=>h.Operation==operation) &&
            credits.Settled.SequenceEqual([(1,"declined"),(1,"used")]),
            "the first call is settled before the alternate uses the same authorization");
        First(()=>Refused());
        credits.Total=0;
        using var small=access.Authorize("owner",Guid.NewGuid(),credits.Holds[0].Reserved);
        Check.That(await Submit()==null && transport.Sent.Count==1,"a smaller approved amount cannot fund another call");
        Console.WriteLine("Passed interactive fiction routing, independent settings, refusal classification and metered limits.");
    }
}
