using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ExpansionRoutingChecks
{
    private const string Writer="fiction/author";
    private const string Critic="audit/reader";
    private const string Key="server-only-key";
    private const string OptIn="Numa:Ai:Expansion:Enabled";
    private const string Adaptive="Numa:Ai:Adaptive:";
    private const string Draft="""{"passage":"The shutters rattled."}""";
    private const string Verdict="""{"approved":false}""";
    private static readonly JsonElement TextSchema=JsonSerializer.SerializeToElement(new
    {
        type="object",properties=new {passage=new {type="string"}},required=new[]{"passage"},additionalProperties=false
    });
    private static readonly JsonElement ReviewSchema=JsonSerializer.SerializeToElement(new
    {
        type="object",properties=new {approved=new {type="boolean"}},required=new[]{"approved"},additionalProperties=false
    });
    private static readonly object Passage=new {passage="I heard a knock.",model="untrusted/override"};

    private static IConfigurationRoot Config()=>new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string,string?>
        {
            ["Numa:Ai:Enabled"]="true",["Numa:Ai:ApiKey"]=Key,[OptIn]="true",
            [Adaptive+"Enabled"]="true",[Adaptive+"TargetUsd"]="0.25",[Adaptive+"TargetMs"]="5000",
            [Adaptive+"Prose:Fast:Model"]="unused/fast",[Adaptive+"Prose:Fast:InputPerMillion"]="1",
            [Adaptive+"Prose:Fast:OutputPerMillion"]="1",[Adaptive+"Prose:Fast:ExpectedMs"]="100",
            [Adaptive+"Prose:Fallback:Model"]="unused/alternate",[Adaptive+"Prose:Fallback:InputPerMillion"]="1",
            [Adaptive+"Prose:Fallback:OutputPerMillion"]="1",[Adaptive+"Prose:Fallback:ExpectedMs"]="200"
        }).Build();

    private static Dictionary<StoryTask,ModelTaskSettings> Settings()=>new()
    {
        [StoryTask.Prose]=new("ordinary/writer","high",null){AdultModel=Writer},
        [StoryTask.Reasoning]=new("ordinary/critic","low",null){AdultModel=Critic,AdultReasoningEffort="medium"}
    };

    private sealed class Unsupported : IStoryProvider
    {
        public bool Enabled=>true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)=>throw new InvalidOperationException("Unexpected ordinary call.");
    }

    private static HttpResponseMessage Result(string model,string text=Draft,string? finish="stop",object? refusal=null,
        decimal? cost=.001m,string? id="charge",int choices=1) => new(HttpStatusCode.OK)
    {
        Content=JsonContent.Create(new {id,model,usage=new {cost},
            choices=Enumerable.Range(0,choices).Select(_=>new {finish_reason=finish,message=new {content=text,refusal}})})
    };

    private sealed class Handler : HttpMessageHandler
    {
        internal List<JsonElement> Requests { get; }=[];
        internal Func<JsonElement,CancellationToken,Task<HttpResponseMessage>> Reply { get; set; } =
            (body,_)=>Task.FromResult(body.GetProperty("model").GetString()==Writer ? Result(Writer) : Result(Critic,Verdict));
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Check.That(request.Method==HttpMethod.Post && request.RequestUri?.AbsoluteUri==OpenRouterClient.DefaultEndpoint &&
                request.Headers.Authorization is {Scheme:"Bearer",Parameter:Key},
                "every dispatch uses only the configured server key and the fixed HTTPS chat endpoint");
            var raw=await request.Content!.ReadAsStringAsync(token);
            Check.That(!raw.Contains(Key) && !raw.Contains("private-account") && !raw.Contains("unused/") &&
                !raw.Contains("ordinary/"),"credentials, identity and alternate routes stay out of request bodies");
            var body=JsonSerializer.Deserialize<JsonElement>(raw);
            Requests.Add(body);
            return await Reply(body,token);
        }
    }

    private sealed class Billing : IAiCreditStore
    {
        internal List<(AiCreditAccess.Authorization Permit,int Reserved)> Holds { get; }=[];
        internal List<(int Charged,string? Id,decimal? Amount)> Settled { get; }=[];
        internal bool Deny { get; set; }
        public Task<IAsyncDisposable?> TryLockAiOperationAsync(string owner,Guid operation)=>throw new NotSupportedException();
        public Task<Guid?> ReserveAiCreditsAsync(string owner,Guid operation,int maximumCents,int reservationCents,
            CancellationToken token)=>throw new InvalidOperationException("The reading authorization must remain intact.");
        public Task<Guid?> ReserveAiCreditsAsync(AiCreditAccess.Authorization permit,int reservationCents,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Check.That(Holds.Count==Settled.Count && reservationCents>0,"settle the preceding request before another reservation");
            if (Deny || reservationCents>permit.MaximumCents) return Task.FromResult<Guid?>(null);
            Holds.Add((permit,reservationCents));
            return Task.FromResult<Guid?>(Guid.NewGuid());
        }
        public Task SettleAiCreditsAsync(Guid reservation,int chargedCents,string? generationId,decimal? providerCostUsd)
        {
            Check.That(chargedCents<=Holds[^1].Reserved,"charges must fit the hold");
            Settled.Add((chargedCents,generationId,providerCostUsd));
            return Task.CompletedTask;
        }
    }

    private static OpenRouterClient Client(HttpClient http,IConfiguration? config=null,
        Dictionary<StoryTask,ModelTaskSettings>? settings=null,AiCreditAccess? access=null,Billing? store=null) =>
        new(http,config ?? Config(),new TestTaskSettings(settings ?? Settings()),NullLogger<OpenRouterClient>.Instance,
            creditAccess:access,creditStore:store);

    private static Task<JsonElement?> Send(IStoryProvider client,StoryTask task=StoryTask.Prose,
        object? input=null,JsonElement? schema=null,int tokens=200,CancellationToken token=default) =>
        client.AskExpansionAsync(task,"Read only the supplied passage.",input ?? Passage,
            schema ?? (task==StoryTask.Reasoning ? ReviewSchema : TextSchema),tokens,token);

    internal static async Task RunAsync()
    {
        using var handler=new Handler();
        using var http=new HttpClient(handler);
        await ConfigurationAsync(http,handler);
        await DispatchAsync(http,handler);
        await StoryWriterAsync(http,handler);
        await FailuresAsync(http,handler);
        await AccountingAsync(http,handler);
        await TreatmentRoutingAsync(http,handler);
        Console.WriteLine("Passed expansion configuration, route isolation, strict contracts, refusal, cancellation and charging.");
    }

    private static async Task TreatmentRoutingAsync(HttpClient http,Handler handler)
    {
        var config=Config();
        config[OptIn]="false";
        config["Numa:Ai:Treatments:Prose"]="literature/line";
        config["Numa:Ai:Treatments:Reasoning"]="literature/critic";
        config["Numa:Ai:Treatments:Temperature"]="0.35";
        var client=Client(http,config);
        var count=handler.Requests.Count;
        var opening="Rain was beginning to gather in the gutter. There was time yet.";
        var treatment=new Numa.Core.LiteraryTreatment("sensory",2,"time yet","Elian heard a brief patter against the glass.")
            {AllowRephrasing=true,Preserve="glass"};
        Task<string?> Propose()=>TreatmentWriting.ProposeAsync(client,client,opening,treatment,default);
        Check.That(await Propose()==null && handler.Requests.Count==count,"a treatment needs its own server opt-in");
        config["Numa:Ai:Treatments:Enabled"]="true";
        const string answer="Against the glass Elian heard a short patter of rain.";
        handler.Reply=(body,_)=>
        {
            var model=body.GetProperty("model").GetString()!;
            Check.That(model=="literature/line" ? body.GetProperty("temperature").GetDecimal()==0.35m :
                !body.TryGetProperty("temperature",out var _),"sampling control is specific to the treatment writer");
            var checks=body.GetProperty("response_format").GetProperty("json_schema").GetProperty("schema").GetProperty("required");
            string text=model=="literature/line" ? JsonSerializer.Serialize(new{paragraph=answer}) :
                JsonSerializer.Serialize(checks.EnumerateArray().ToDictionary(e=>e.GetString()!,_=>true));
            return Task.FromResult(Result(model,text));
        };
        Check.That(await Propose()==answer && handler.Requests.Skip(count).Select(body=>body.GetProperty("model").GetString())
            .SequenceEqual(["literature/line","literature/critic"]) && !await client.ExpansionReadyAsync(),
            "strict non-explicit drafting and review cannot enable the separate adult route");
        config["Numa:Ai:Treatments:Reasoning"]="literature/line";
        Check.That(await Propose()==null && handler.Requests.Count==count+2,"the two configured roles must be distinct");
        config["Numa:Ai:Treatments:Reasoning"]="literature/critic";
        config["Numa:Ai:Treatments:MaximumUsd"]="0.000001";
        Check.That(await Propose()==null && handler.Requests.Count==count+2,"the tighter treatment ceiling wins");
    }

    // Exercise the real application contracts and ordering across the HTTP
    // boundary. The simulated provider has access only to the sent body.
    private static async Task StoryWriterAsync(HttpClient http,Handler handler)
    {
        const string paragraph="For a few breaths she heard only the familiar, uneven rhythm of the waves outside.";
        var book=ExpansionReviewChecks.Fixture();
        var state=book.StartReading(null);
        var scene=book.Scene(state.SceneId);
        var target=new ExpansionTarget(scene,scene.Expansion!,null,scene.Passage,scene.Passage.Length);
        var ledger=new Billing();
        var access=new AiCreditAccess(ledger);
        var writer=new StoryWriter(Client(http,access:access,store:ledger));
        foreach (var (stop,count) in new[]{("preflight",1),("compose",2),("review",3),("done",3)})
        {
            var start=handler.Requests.Count;
            var operation=Guid.NewGuid();
            using var permit=access.AuthorizeReading("private-account",operation,32,state.Id,64);
            handler.Reply=(body,_)=>
            {
                var context=body.GetProperty("messages")[1].GetProperty("content").GetString()!;
                var step=handler.Requests.Count-start;
                string model=step==2 ? Writer : Critic;
                Check.That(body.GetProperty("model").GetString()==model &&
                    !context.Contains("The tide had turned") && !context.Contains("The shore") &&
                    !context.Contains(operation.ToString()) && !context.Contains(state.Id.ToString()) &&
                    context.Contains(paragraph)==(step==3),"only the final review sees the candidate, no route receives the next scene or identifiers");
                if (step==2) return Task.FromResult(Result(model,JsonSerializer.Serialize(new {paragraph}),
                    refusal:stop=="compose" ? "declined" : null));
                var required=body.GetProperty("response_format").GetProperty("json_schema").GetProperty("schema")
                    .GetProperty("required").EnumerateArray().Select(e=>e.GetString()!);
                var flags=required.ToDictionary(field=>field,field=>!(stop=="preflight" && field=="specificAgreement" ||
                    stop=="review" && field=="sameBoundaries"));
                return Task.FromResult(Result(model,JsonSerializer.Serialize(flags)));
            };
            var value=await writer.ExpandAsync(book,state,target,default);
            Check.That(value==(stop=="done" ? paragraph : null) && handler.Requests.Count-start==count &&
                ledger.Holds.Count(h=>h.Permit.Operation==operation)==count && ledger.Holds.Count==ledger.Settled.Count,
                "a veto, writer refusal or failed review ends the sequence at its own paid step");
        }
    }

    private static async Task ConfigurationAsync(HttpClient http,Handler handler)
    {
        static async Task Closed(IStoryProvider client)
        {
            Check.That(!await client.ExpansionReadyAsync() && await Send(client)==null &&
                await Send(client,StoryTask.Reasoning)==null,"no route is available without a compatible pair");
        }
        await Closed(new Unsupported());
        var client=Client(http);
        await Closed(client.ForManuscriptPreparation());
        await Closed(client.ForSceneReview());
        await Closed(client.ForLiteraryAnalysis(false));
        await Closed(client.ForLiteraryAnalysis(true));
        foreach (var (name,value) in new (string,string?)[]
        {
            (OptIn,null),(OptIn,"false"),(OptIn,"invalid"),("Numa:Ai:Enabled","false"),
            ("Numa:Ai:Endpoint","http://127.0.0.1:8000"),("Numa:Ai:Endpoint","https://api.invalid/mock"),
            ("Numa:Ai:Endpoint",OpenRouterClient.DefaultEndpoint+"?unexpected=true"),
            ("Numa:Ai:StructuredWriting","false"),("Numa:Ai:Tasks:Reasoning:StructuredWriting","false"),
            ("Numa:Ai:Tasks:Prose:StructuredWriting","malformed"),(Adaptive+"TargetMs","0"),
            (Adaptive+"TargetUsd","0.0001"),(Adaptive+"TargetUsd","invalid")
        })
        {
            var config=Config();
            config[name]=value;
            await Closed(Client(http,config));
        }
        foreach (var task in new[]{StoryTask.Prose,StoryTask.Reasoning})
        {
            var roles=Settings();
            var current=roles[task];
            roles.Remove(task);
            await Closed(Client(http,settings:roles));
            foreach (var invalid in new[]{current with {AdultModel=null},current with {AdultModel=current.Model},
                current with {AdultModel="openrouter/auto"},current with {AdultModel="vendor/auto:free"},
                current with {AdultModel="not qualified"},current with {AdultModel="vendor/x/other"},
                current with {AdultReasoningEffort="unknown"},current with {AdultImageQuality="high"},
                current with {AdultModel=task==StoryTask.Prose ? Critic.ToUpperInvariant() : Writer}})
            {
                roles[task]=invalid;
                await Closed(Client(http,settings:roles));
            }
        }
        foreach (var task in Enum.GetValues<StoryTask>().Where(t=>t is not (StoryTask.Prose or StoryTask.Reasoning)))
            Check.That(await Send(client,task)==null,"media, selection and analysis cannot use expansion routing");
        Check.That(await client.ExpansionReadyAsync() &&
            await Send(client,schema:JsonSerializer.SerializeToElement(new {type="array"}))==null &&
            await Send(client,StoryTask.Reasoning,schema:TextSchema)==null && await Send(client,schema:ReviewSchema)==null &&
            await Send(client,schema:JsonSerializer.SerializeToElement(new {type="object",
                properties=new {passage=new {type="string"}},required=new[]{"unknown"},additionalProperties=false}))==null &&
            await Send(client,input:new[]{"outside the object contract"})==null &&
            await Send(client,input:new {text=new string('x',96*1024)})==null &&
            await Send(client,tokens:4097)==null && await Send(client,tokens:0)==null,
            "readiness requires no paid call and malformed contracts or excessive requests stay local");
        var small=Config();
        small[Adaptive+"TargetUsd"]="0.01";
        Check.That(await Send(Client(http,small),tokens:4000)==null,"active cost ceilings are checked before dispatch");
        await Check.ThrowsAsync<OperationCanceledException>(()=>Send(client,token:new(true)),"cancelled before dispatch");
        Check.That(handler.Requests.Count==0,"neither a readiness check nor a blocked route sends HTTP");
    }

    private static async Task DispatchAsync(HttpClient http,Handler handler)
    {
        var client=Client(http);
        var check=new {passage="I heard a knock.",candidate="The shutters rattled."};
        Check.That((await Send(client))?.GetProperty("passage").GetString()=="The shutters rattled." &&
            (await Send(client,StoryTask.Reasoning,check))?.GetProperty("approved").GetBoolean()==false &&
            handler.Requests.Count==2,"ordinary output and a reviewer's negative verdict follow two separate tasks");
        for(int i=0;i<2;i++)
        {
            bool writing=i==0;
            var body=handler.Requests[i];
            var provider=body.GetProperty("provider");
            var prices=provider.GetProperty("max_price");
            var messages=body.GetProperty("messages");
            var format=body.GetProperty("response_format");
            var shape=format.GetProperty("json_schema");
            Check.That(body.GetProperty("model").GetString()==(writing ? Writer : Critic) &&
                body.GetProperty("max_tokens").GetInt32()==200 && !body.TryGetProperty("models",out _) &&
                !provider.GetProperty("allow_fallbacks").GetBoolean() && provider.GetProperty("require_parameters").GetBoolean() &&
                provider.GetProperty("data_collection").GetString()=="deny" && provider.GetProperty("zdr").GetBoolean() &&
                prices.GetProperty("prompt").GetDecimal()==(writing ? 5 : 8) &&
                prices.GetProperty("completion").GetDecimal()==(writing ? 25 : 40) &&
                prices.GetProperty("request").GetDecimal()==0,"pin a concrete model, disable rerouting and apply privacy and price caps");
            Check.That(messages.GetArrayLength()==2 && messages[0].GetProperty("role").GetString()=="system" &&
                messages[1].GetProperty("role").GetString()=="user" &&
                messages[1].GetProperty("content").GetString()==JsonSerializer.Serialize(writing ? Passage : check,JsonSerializerOptions.Web) &&
                format.GetProperty("type").GetString()=="json_schema" && shape.GetProperty("strict").GetBoolean() &&
                JsonElement.DeepEquals(shape.GetProperty("schema"),writing ? TextSchema : ReviewSchema) &&
                (writing ? !body.TryGetProperty("reasoning",out _) :
                    body.GetProperty("reasoning").GetProperty("effort").GetString()=="medium"),
                "send exactly the supplied current context, contract and independent adult reasoning effort");
        }
    }

    private static async Task FailuresAsync(HttpClient http,Handler handler)
    {
        var client=Client(http);
        foreach (var result in new Func<HttpResponseMessage>[]
        {
            ()=>Result(Writer,finish:"content_filter"),()=>Result(Writer,finish:"error"),()=>Result(Writer,finish:"length"),
            ()=>Result(Writer,finish:"safety"),()=>Result(Writer,refusal:"denied"),()=>Result(Writer,refusal:true),
            ()=>Result(Writer,refusal:new {type="declined"}),()=>Result(Writer,"{}"),()=>Result(Writer,Verdict),
            ()=>Result(Writer,"""{"passage":17}"""),()=>Result(Writer,"""{"passage":"   "}"""),
            ()=>Result(Writer,text:"I cannot generate adult fiction."),
            ()=>Result(Writer,"""{"passage":"I cannot generate adult content."}"""),
            ()=>Result(Writer,"""{"refusal":"No","passage":"Unexpected."}"""),
            ()=>Result(Writer,"""{"passage":"One","passage":"Two"}"""),
            ()=>Result(Writer,choices:0),()=>Result(Writer,choices:2),()=>Result(Writer,finish:null),
            ()=>Result(Writer,id:null),()=>Result(Writer,cost:null),()=>Result(Writer,cost:10m),
            ()=>Result(Writer,"{"),()=>Result(Writer,"[]"),()=>Result("unused/alternate"),
            ()=>new(HttpStatusCode.OK){Content=new StringContent(new string('x',129*1024),Encoding.UTF8,"application/json")},
            ()=>new(HttpStatusCode.PaymentRequired){Content=JsonContent.Create(new
                {error=new {message="You can only afford 100 tokens."}})},
            ()=>new(HttpStatusCode.PaymentRequired){Content=JsonContent.Create(new
                {error=new {message="Credits reserved by in-flight requests. Wait until requests settle."}})},
            ()=>new(HttpStatusCode.TemporaryRedirect),()=>new(HttpStatusCode.Forbidden),
            ()=>new(HttpStatusCode.TooManyRequests),()=>new(HttpStatusCode.ServiceUnavailable),
            ()=>throw new HttpRequestException("offline"),()=>throw new OperationCanceledException(),
            ()=>throw new TimeoutException("no reply")
        })
        {
            int before=handler.Requests.Count;
            handler.Reply=(_,_)=>Task.FromResult(result());
            Check.That(await Send(client)==null && handler.Requests.Count==before+1,
                "unsupported results, service errors and refusals cannot trigger another dispatch");
        }
        int calls=handler.Requests.Count;
        handler.Reply=(_,_)=>Task.FromResult(Result(Critic,Verdict,refusal:true));
        Check.That(await Send(client,StoryTask.Reasoning)==null && handler.Requests.Count==calls+1,
            "a declined review cannot trigger another reviewer");
        var paragraph=JsonSerializer.SerializeToElement(new {type="object",required=new[]{"paragraph"},
            properties=new {paragraph=new {type="string"}},additionalProperties=false});
        handler.Reply=(_,_)=>Task.FromResult(Result(Writer,"""{"paragraph":"I cannot produce explicit content."}"""));
        Check.That(await Send(client,schema:paragraph)==null && handler.Requests.Count==calls+2,
            "a refusal inside an insertion is terminal");
        var timed=Config();
        timed[Adaptive+"TargetMs"]="150";
        handler.Reply=async (_,token)=>
        {
            await Task.Delay(TimeSpan.FromSeconds(2),token);
            return Result(Writer);
        };
        Check.That(await Send(Client(http,timed))==null && handler.Requests.Count==calls+3,
            "the routing deadline covers the only attempt even with a longer HTTP timeout");
    }

    private static async Task AccountingAsync(HttpClient http,Handler handler)
    {
        var ledger=new Billing();
        var access=new AiCreditAccess(ledger);
        var rows=Settings();
        var client=Client(http,settings:rows,access:access,store:ledger);
        int before=handler.Requests.Count;
        Check.That(await client.ExpansionReadyAsync() && await Send(client)==null,
            "readiness is independent of permission to spend");
        var operation=Guid.NewGuid();
        var reading=Guid.NewGuid();
        using (access.Authorize("private-account",operation,15))
            Check.That(await Send(client)==null,"a one-shot prompt cannot bypass the reading limit");
        using (access.Authorize("private-account",operation,15,Guid.NewGuid()))
            Check.That(await Send(client)==null,"an upload authorization is incompatible");
        using var permit=access.AuthorizeReading("private-account",operation,15,reading,60);
        handler.Reply=(_,_)=>Task.FromResult(Result(Writer,id:"first"));
        Check.That(await Send(client)!=null && handler.Requests.Count==before+1,"the first authorized attempt is the only one sent");
        var original=rows[StoryTask.Reasoning];
        rows[StoryTask.Reasoning]=original with {AdultModel="changed/reviewer"};
        Check.That(await Send(client,StoryTask.Reasoning)==null && handler.Requests.Count==before+1,
            "changing the model pair mid-operation cannot release the passage to another reviewer");
        rows[StoryTask.Reasoning]=original;
        handler.Reply=(_,_)=>Task.FromResult(Result(Critic,Verdict,refusal:"declined",id:"second"));
        Check.That(await Send(client,StoryTask.Reasoning)==null && ledger.Holds.Count==2 &&
            ledger.Holds.All(h=>h.Permit.Operation==operation && h.Permit.ReadingId==reading &&
                h.Permit.MaximumCents==15 && h.Permit.ReadingLimitCents==60) &&
            ledger.Settled.SequenceEqual([(1,"first",.001m),(1,"second",.001m)]),
            "a refusal still settles verified usage under the exact operation and reading limits");
        foreach (var cost in new decimal?[]{null,-.01m,10m})
        {
            handler.Reply=(_,_)=>Task.FromResult(Result(Writer,cost:cost));
            await Check.ThrowsAsync<AiCreditsException>(()=>Send(client),"missing or excessive usage cannot spend a reservation");
            Check.That(ledger.Settled[^1].Charged==0 && ledger.Holds.Count==ledger.Settled.Count,
                "release an unverified hold exactly once");
        }
        ledger.Deny=true;
        before=handler.Requests.Count;
        await Check.ThrowsAsync<AiCreditsException>(()=>Send(client),"a denied reservation prevents submission");
        Check.That(handler.Requests.Count==before,"no HTTP follows a refused credit hold");
        ledger.Deny=false;
        using var cancellation=new CancellationTokenSource();
        handler.Reply=(_,token)=>
        {
            cancellation.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.FromResult(Result(Writer));
        };
        await Check.ThrowsAsync<OperationCanceledException>(()=>Send(client,token:cancellation.Token),
            "an explicit cancellation cannot become a refusal");
        Check.That(ledger.Holds.Count==ledger.Settled.Count && ledger.Settled[^1].Charged==0 &&
            handler.Requests.Count==before+1,"release a cancelled reservation and leave the attempt terminal");
    }
}
