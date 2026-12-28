using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class EditorialSpecialistChecks
{
    internal static Task RunAsync() => AdaptiveRoutingChecks.CheckEditorialSpecialistAsync();
}

internal static partial class AdaptiveRoutingChecks
{
    internal static async Task CheckEditorialSpecialistAsync()
    {
        const string model="models/specialist";
        const string tier=Root+"Reasoning:Specialist:";
        const StoryTask task=StoryTask.Reasoning;
        using var transport=new Transport();
        using var http=new HttpClient(transport);
        var config=Config();
        var client=new OpenRouterClient(http,config,Models,NullLogger<OpenRouterClient>.Instance);
        var prep=client.ForManuscriptPreparation();
        var estimates=new List<decimal>();
        bool approve=true;
        Task<bool> Reserve(decimal estimate,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            estimates.Add(estimate);
            return Task.FromResult(approve);
        }
        Check.That(prep.EditorialBudgetUsd==0 && prep.ForEditorialSpecialist(task,Reserve)==null,
            "existing adaptive settings alone do not add manuscript requests");
        config[Root+"LiteraryAnalysis"]="true";
        config[Root+"Editorial:MaximumUsd"]="0.12";
        config[tier+"Model"]=model;
        config[tier+"InputPerMillion"]="1";
        config[tier+"OutputPerMillion"]="5";
        config[tier+"ExpectedMs"]="500";
        config[tier+"ReasoningEffort"]="high";
        config[Root+"Reasoning:Deep:Model"]="models/critic";
        config[Root+"Reasoning:Fast:Model"]="models/first";
        Check.That(prep.EditorialBudgetUsd==.12m && prep.EditorialModel(task)==model &&
            prep.EditorialModel(StoryTask.Prose)==null && prep.ForEditorialSpecialist(StoryTask.Image,Reserve)==null &&
            client.ForEditorialSpecialist(task,Reserve)==null && prep.ForSceneReview().EditorialBudgetUsd==0,
            "only explicitly enabled preparation tasks can request the additional review");
        foreach (var (name,value) in new (string,string?)[]
        {
            (Root+"Enabled","false"),(Root+"LiteraryAnalysis","false"),(Root+"Editorial:MaximumUsd","0"),
            (Root+"TargetUsd","bad"),(tier+"Model","models/CRITIC"),(tier+"Model","models/first"),
            (tier+"Model","a model"),(tier+"ExpectedMs","5100"),(tier+"ExpectedMs",null),
            (tier+"InputPerMillion","8.01"),(tier+"OutputPerMillion","-1"),(tier+"ReasoningEffort","other")
        })
        {
            var original=config[name];
            config[name]=value;
            Check.That(prep.ForEditorialSpecialist(task,Reserve)==null,"reject malformed or unavailable specialist "+name);
            config[name]=original;
        }

        var reviewer=prep.ForEditorialSpecialist(task,Reserve)!;
        Check.That(await reviewer.AskStoryAsync(task,"Read.",new {},128)==null && await Ask(reviewer)==null,
            "a specialist is confined to the assigned import task");
        config[tier+"Model"]=Main;
        Check.That(await Ask(reviewer,task:task)==null &&
            await Ask(prep.ForEditorialSpecialist(task,Reserve)!,task:task)==null,
            "a changed setting cannot reuse the old cache identity or invoke the preferred model again");
        config[tier+"Model"]=model;
        config[Root+"TargetUsd"]="0.00001";
        Check.That(await Ask(prep.ForEditorialSpecialist(task,Reserve)!,task:task)==null,
            "an expensive second opinion stays within the task ceiling");
        config[Root+"TargetUsd"]="0.04";
        config[Root+"Editorial:MaximumUsd"]="0.00001";
        Check.That(await Ask(prep.ForEditorialSpecialist(task,Reserve)!,task:task)==null,
            "the per-manuscript maximum is also an absolute single request ceiling");
        config[Root+"Editorial:MaximumUsd"]="0.12";
        await Check.ThrowsAsync<OperationCanceledException>(()=>Ask(reviewer,new(true),task),
            "caller cancellation stops the request before reservation");
        Check.That(transport.Sent.Count==0 && estimates.Count==0,"unavailable routes consume no allocation");

        var schema=JsonSerializer.SerializeToElement(new { type="object",required=new[]{"ok"},
            properties=new {ok=new {type="boolean"}},additionalProperties=false });
        var input=new { model="models/spoofed",text="A lime tree." };
        transport.Respond=(_,_)=>Task.FromResult(Reply("""{"ok":true}"""));
        Check.That((await reviewer.AskStructuredAsync(task,"Check.",input,schema,200))?.GetProperty("ok").GetBoolean()==true,
            "the specialist can review source evidence against a strict schema");
        var request=transport.Sent.Single();
        var maxPrice=request.GetProperty("provider").GetProperty("max_price");
        Check.That(request.GetProperty("model").GetString()==model &&
            request.GetProperty("reasoning").GetProperty("effort").GetString()=="high" &&
            maxPrice.GetProperty("prompt").GetDecimal()==1m && maxPrice.GetProperty("completion").GetDecimal()==5m &&
            maxPrice.GetProperty("request").GetDecimal()==0m &&
            request.GetProperty("max_tokens").GetInt32()==200 && estimates.Count==1,
            "server model and price controls are enforced on the wire");
        approve=false;
        Check.That(await reviewer.AskAsync(task,"Check.",input,200)==null &&
            estimates.Count==2 && estimates[0]>estimates[1] && transport.Sent.Count==1,
            "schema cost is included and an exhausted ledger prevents dispatch");
        approve=true;
        foreach (var rejected in new Func<HttpResponseMessage>[]
        {
            ()=>Reply("""{"ok":true}""",cost:null),()=>Reply("""{"ok":true}""",cost:.07m),BadJson,
            ()=>Reply("not JSON"),()=>new(HttpStatusCode.OK) { Content=JsonContent.Create(new
            {
                usage=new {cost=.001m}, choices=new[]{new { finish_reason="content_filter",message=new {refusal="declined"} }}
            }) }
        })
        {
            var before=transport.Sent.Count;
            transport.Respond=(_,_)=>Task.FromResult(rejected());
            Check.That(await Ask(reviewer,task:task)==null && transport.Sent.Count==before+1,
                "missing usage, excessive prices, refusals and unusable replies never trigger another request");
        }
        transport.Respond=(_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.PaymentRequired)
        {
            Content=JsonContent.Create(new { error=new { message="You requested up to 128 tokens, but can only afford 64." } })
        });
        var sent=transport.Sent.Count;
        await Check.ThrowsAsync<ModelPaymentRequiredException>(()=>Ask(reviewer,task:task),
            "a specialist cannot issue a second payment attempt under the same reservation");
        Check.That(transport.Sent.Count==sent+1 && estimates.Count==transport.Sent.Count+1,
            "a single denied allocation accounts for the lone request that did not dispatch");

        var credits=new Credits();
        var access=new AiCreditAccess(credits);
        using var grant=access.Authorize("owner",Guid.NewGuid(),25);
        var payer=new OpenRouterClient(http,config,Models,NullLogger<OpenRouterClient>.Instance,
            creditAccess:access,creditStore:credits).ForManuscriptPreparation();
        foreach (var field in new[]{"Model","InputPerMillion","OutputPerMillion","ExpectedMs"})
            config[Root+"Prose:Specialist:"+field]=config[tier+field];
        var author=payer.ForEditorialSpecialist(StoryTask.Prose,Reserve)!;
        transport.Sent.Clear();
        estimates.Clear();
        credits.RefuseNext=true;
        await Check.ThrowsAsync<AiCreditsException>(()=>Ask(author),"the authorized operation always takes priority");
        Check.That(estimates.Count==0 && transport.Sent.Count==0,"no optional allocation after a credit denial");
        credits.RefuseNext=false;
        approve=false;
        Check.That(await Ask(author)==null && transport.Sent.Count==0 && credits.Settled.Single().Charged==0,
            "a denied editorial budget releases the operation's credit hold");
        approve=true;
        transport.Respond=(_,_)=>Task.FromResult(Reply("""{"ok":true}"""));
        Check.That(await Ask(author)!=null && credits.Settled.Count==2 && credits.Total==1 &&
            transport.Sent.Single().GetProperty("model").GetString()==model,
            "specialist writing uses the existing authorization and settlement");
        transport.Respond=(_,_)=>Task.FromResult(Reply("""{"ok":true}""",cost:null));
        await Check.ThrowsAsync<AiCreditsException>(()=>Ask(author),"unverified paid usage cannot be accepted");
        Check.That(credits.Holds.Count==credits.Settled.Count && credits.Settled[^1].Charged==0,
            "an unverified answer cannot debit a reader's balance");
        Console.WriteLine("Passed specialist model isolation, limits, usage, credit settlement and single dispatch.");
    }
}
