using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class AdaptiveRoutingChecks
{
    private const string Root = "Numa:Ai:Adaptive:";
    private const string Route = Root+"Prose:Fallback:";
    private const string Main = "models/preferred";
    private const string Other = "models/alternate";
    private const string Url = "https://numa.invalid/mock";

    private static IConfigurationRoot Config() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
    {
        ["Numa:Ai:Enabled"]="true", ["Numa:Ai:ApiKey"]="fixture", ["Numa:Ai:Endpoint"]=Url,
        [Root+"Enabled"]="true", [Root+"TargetMs"]="5000", [Root+"TargetUsd"]="0.04",
        [Route+"Model"]=Other, [Route+"ExpectedMs"]="750", [Route+"PrimaryMs"]="2100",
        [Route+"InputPerMillion"]="1", [Route+"OutputPerMillion"]="5", [Route+"ReasoningEffort"]="low"
    }).Build();

    private static readonly IModelTaskSettings Models = new TestTaskSettings(new Dictionary<StoryTask,ModelTaskSettings>
    {
        [StoryTask.Prose]=new(Main,"high",null), [StoryTask.ActionSelection]=new("models/action","low",null),
        [StoryTask.VoiceAnalysis]=new("models/cast",null,null), [StoryTask.Reasoning]=new(Main,"medium",null)
    });

    private static HttpResponseMessage Reply(string content,decimal? cost=.001m,string id="used") => new(HttpStatusCode.OK)
    {
        Content=JsonContent.Create(new { id, usage=new { cost }, choices=new[]{new { message=new { content } }} })
    };

    private static HttpResponseMessage BadJson() => new(HttpStatusCode.OK) { Content=new StringContent("{",Encoding.UTF8,"application/json") };

    private sealed class Transport : HttpMessageHandler
    {
        public readonly List<JsonElement> Sent=[];
        public Func<int,CancellationToken,Task<HttpResponseMessage>> Respond { get; set; } =
            (i,_)=>Task.FromResult(i==1 ? Reply("bad json",.003m,"first") : Reply("""{"result":"usable"}"""));
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Check.That(request.RequestUri!.AbsoluteUri==Url && request.Headers.Authorization?.Parameter=="fixture",
                "fallback preserves the endpoint and server credentials");
            Sent.Add(JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync(token)));
            return await Respond(Sent.Count,token);
        }
    }

    private sealed class Credits : IAiCreditStore
    {
        public int Total;
        public readonly List<(Guid Operation,int Maximum,int Reserved)> Holds=[];
        public readonly List<(int Charged,string? Generation)> Settled=[];
        public bool RefuseNext;
        public bool FailSettlement;
        public Task<IAsyncDisposable?> TryLockAiOperationAsync(string owner,Guid operation) => throw new NotSupportedException();
        public Task<Guid?> ReserveAiCreditsAsync(string owner,Guid operation,int maximum,int reserve,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (RefuseNext || Total+reserve>maximum) return Task.FromResult<Guid?>(null);
            Check.That(owner=="owner" && Settled.Count==Holds.Count,"the prior attempt is settled before authorizing another");
            Holds.Add((operation,maximum,reserve));
            return Task.FromResult<Guid?>(Guid.NewGuid());
        }
        public Task SettleAiCreditsAsync(Guid reservation,int charged,string? generation,decimal? cost)
        {
            Check.That(charged<=Holds[^1].Reserved,"the provider cannot exceed its reservation");
            if (FailSettlement) throw new AiCreditsException("Fixture settlement failed.");
            Settled.Add((charged,generation));
            Total+=charged;
            return Task.CompletedTask;
        }
    }

    private static Task<JsonElement?> Ask(OpenRouterClient client,CancellationToken token=default,StoryTask task=StoryTask.Prose) =>
        client.AskAsync(task,"Answer.",new { passage="A bell rang.",model="reader/untrusted" },128,token);

    internal static async Task ExecutionUsageAsync()
    {
        using var transport = new Transport();
        using var http = new HttpClient(transport);
        var credits = new Credits();
        var access = new AiCreditAccess(credits);
        var client = new OpenRouterClient(http,Config(),Models,NullLogger<OpenRouterClient>.Instance,
            creditAccess:access,creditStore:credits);
        using var grant = access.Authorize("owner",Guid.NewGuid(),10);
        transport.Respond = (attempt,_) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                usage = new { prompt_tokens = 20 + attempt, completion_tokens = 3, cost = .001m },
                choices = new[] { new { message = new { content = attempt == 1 ? "invalid" : "{}" } } }
            })
        });
        using (var usage = AiExecutionUsage.Capture())
        {
            Check.That((await Ask(client)).HasValue && transport.Sent.Count == 2 && credits.Total == 2 &&
                usage.InputTokens == 43 && usage.OutputTokens == 6 && usage.CostCents == credits.Total &&
                usage.CostCents < credits.Holds.Sum(hold => hold.Reserved),
                "The first answer and its fallback must each contribute their tokens and settled charge once.");
        }
        using (var usage = AiExecutionUsage.Capture())
        {
            credits.FailSettlement = true;
            await Check.ThrowsAsync<AiCreditsException>(() => Ask(client), "Settlement failure was hidden.");
            Check.That(usage.InputTokens == 23 && usage.OutputTokens == 3 && usage.CostCents == null && credits.Total == 2,
                "Unsettled credit was reported or the completed provider request was lost.");
        }
        using (var usage = AiExecutionUsage.Capture())
        {
            credits.RefuseNext = true;
            await Check.ThrowsAsync<AiCreditsException>(() => Ask(client), "A denied reservation allowed generation.");
            Check.That(transport.Sent.Count == 3 && usage.InputTokens == null && usage.OutputTokens == null &&
                usage.CostCents == null, "A rejected request acquired usage before dispatch.");
        }
        using (var usage = AiExecutionUsage.Capture())
        {
            var free = new OpenRouterClient(http,Config(),Models,NullLogger<OpenRouterClient>.Instance);
            transport.Respond = (_,_) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    usage = new { prompt_tokens = "50", completion_tokens = 0, cost = .001m },
                    choices = new[] { new { message = new { content = "{}" } } }
                })
            });
            Check.That((await Ask(free)).HasValue && usage.InputTokens == null && usage.OutputTokens == 0 &&
                usage.CostCents == null, "A vendor price became a credit charge or an unknown count became zero.");
        }
    }

    internal static async Task CheckJournalAsync()
    {
        var directory = Directory.CreateTempSubdirectory("numa-diagnostics-");
        var file = Path.Combine(directory.FullName, "reader.jsonl");
        try
        {
            const string privateText = "a private test passage";
            using (var journal = new ReadingJournalLog(directory.FullName))
            using (var transport = new Transport())
            using (var http = new HttpClient(transport))
            {
                var client = new OpenRouterClient(http, Config(), Models, NullLogger<OpenRouterClient>.Instance);
                transport.Respond = (attempt, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        usage = new { prompt_tokens = 20 + attempt, completion_tokens = 3, cost = attempt * .000123456m },
                        choices = new[] { new { message = new { content = attempt == 1 ? privateText : """{"ok":true}""" } } }
                    })
                });
                using var turn = StoryMetrics.Start("turn")!.SetTag("reading", Guid.Empty).SetTag("revision", 2);
                Check.That((await client.AskAsync(StoryTask.Prose, "Answer.", new { privateText }, 128))?.GetProperty("ok").GetBoolean() == true,
                    "the fallback recovers the first model response");
                transport.Respond = (_, _) => Task.FromResult(Reply("""{"ok":true}""", cost: null));
                Check.That((await Ask(client)).HasValue, "an unmetered response remains usable without a paid authorization");
            }

            var log = await File.ReadAllTextAsync(file);
            Check.That(!log.Contains(privateText, StringComparison.Ordinal) && !log.Contains("reader/untrusted", StringComparison.Ordinal),
                "provider telemetry excludes prompts and responses");
            var rows = log.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
            var models = rows.Where(row => row.GetProperty("kind").GetString() == "provider").ToArray();
            var tags = models.Select(row => row.GetProperty("data").GetProperty("tags")).ToArray();
            Check.That(tags.Length == 3 && tags[0].GetProperty("model").GetString() == Main &&
                tags[0].GetProperty("usd").GetDecimal() == .000123456m && tags[0].GetProperty("inputTokens").GetInt32() == 21 &&
                tags[0].GetProperty("outputTokens").GetInt32() == 3 && tags[0].GetProperty("outcome").GetString() == "unusable" &&
                tags[1].GetProperty("model").GetString() == Other && tags[1].GetProperty("fallback").GetBoolean() &&
                tags[1].GetProperty("usd").GetDecimal() == .000246912m && tags[1].GetProperty("inputTokens").GetInt32() == 22 &&
                !tags[2].TryGetProperty("usd", out _) && !tags[2].TryGetProperty("inputTokens", out _) &&
                models.All(row => row.GetProperty("context").GetProperty("revision").GetInt32() == 2),
                "the local journal records exact cost and tokens on each attempt and preserves missing usage");
            var metrics = rows.Where(row => row.GetProperty("kind").GetString() == "metric").Select(row => row.GetProperty("data")).ToArray();
            int Count(string name) => metrics.Count(metric => metric.GetProperty("name").GetString() == name);
            Check.That(Count(StoryMetrics.ProviderRequests.Name) == 3 && Count(StoryMetrics.ProviderRetries.Name) == 1 &&
                Count(StoryMetrics.ProviderAttempt.Name) == 3, "the journal counts provider requests and retries once");
            Console.WriteLine("Passed local journal checks for provider cost, tokens, missing usage, fallback and privacy.");
        }
        finally
        {
            File.Delete(file);
            directory.Delete();
        }
    }

    public static async Task RunAsync()
    {
        using var transport = new Transport();
        using var http = new HttpClient(transport);
        OpenRouterClient Client(IConfigurationRoot config) => new(http,config,Models,NullLogger<OpenRouterClient>.Instance);
        transport.Respond=(_,_)=>Task.FromResult(Reply("""{"ok":true}"""));
        var preparationConfig = Config();
        var preparation = Client(preparationConfig).ForManuscriptPreparation();
        var schema=JsonSerializer.SerializeToElement(new { type="object",properties=new { ok=new {type="boolean"} },
            required=new[]{"ok"},additionalProperties=false });
        await preparation.AskStructuredAsync(StoryTask.Reasoning,"Check.",new { chapter=2 },schema,256);
        var constrained=transport.Sent.Single().GetProperty("response_format");
        Check.That(constrained.GetProperty("type").GetString()=="json_schema" &&
            constrained.GetProperty("json_schema").GetProperty("strict").GetBoolean() &&
            constrained.GetProperty("json_schema").GetProperty("schema").GetProperty("required")[0].GetString()=="ok",
            "a structured authoring request carries the server's schema");
        preparationConfig["Numa:Ai:Tasks:Reasoning:StructuredWriting"]="false";
        await preparation.AskStructuredAsync(StoryTask.Reasoning,"Check.",new { chapter=2 },schema,256);
        Check.That(transport.Sent.Last().GetProperty("response_format").GetProperty("type").GetString()=="json_object",
            "schema support can be disabled for the task without disabling server validation");
        preparationConfig["Numa:Ai:Tasks:Reasoning:StructuredWriting"]=null;
        transport.Sent.Clear();
        var focused=preparation.ForSceneReview();
        Check.That(await focused.AskAsync(StoryTask.Prose,"Write.",new { passage=new string('x',16384) },512)==null &&
            await focused.AskAsync(StoryTask.Reasoning,"Check.",new {},OpenRouterClient.ReviewTokens+1)==null &&
            transport.Sent.Count==0,"scene improvement rejects input and output above the quoted budget before dispatch");
        await focused.AskAsync(StoryTask.Reasoning,"Check.",new { passage="A bell rang." },OpenRouterClient.ReviewTokens);
        Check.That(transport.Sent.Single().GetProperty("provider").GetProperty("max_price").GetProperty("completion").GetDecimal()==40 &&
            OpenRouterClient.SceneReviewEstimateUsd>0,"scene review applies the price ceiling used for the Studio estimate");
        transport.Sent.Clear();
        Check.That(preparation.ForWorldRepair() is null, "deep world repair requires explicit operator configuration");
        preparationConfig[Root+"WorldRepair"]="true";
        preparationConfig[Root+"Reasoning:Deep:Model"]=Other;
        preparationConfig[Root+"Reasoning:Deep:InputPerMillion"]="1";
        preparationConfig[Root+"Reasoning:Deep:OutputPerMillion"]="5";
        preparationConfig[Root+"Reasoning:Deep:ExpectedMs"]="1000";
        var repair = preparation.ForWorldRepair()!;
        await repair.AskAsync(StoryTask.Reasoning,"Repair.",new { proposed = "item" },128);
        Check.That(transport.Sent.Single().GetProperty("model").GetString()==Other &&
            transport.Sent.Single().GetProperty("provider").GetProperty("max_price").GetProperty("completion").GetDecimal()==5,
            "explicit world repair uses the deep model and price limit");
        preparationConfig[Root+"TargetUsd"]="0.00001";
        Check.That(await repair.AskAsync(StoryTask.Reasoning,"Repair.",new { proposed = "item" },128)==null &&
            transport.Sent.Count==1, "a repair exceeding the per-call budget is skipped");
        transport.Sent.Clear();
        preparationConfig[Root+"TargetUsd"]="0.04";
        preparationConfig[Root+"Reasoning:Fast:Model"]="models/extraction";
        preparationConfig[Root+"Reasoning:Fast:InputPerMillion"]="0.1";
        preparationConfig[Root+"Reasoning:Fast:OutputPerMillion"]="1";
        preparationConfig[Root+"Reasoning:Fast:ExpectedMs"]="500";
        var extraction = preparation.ForLiteraryAnalysis(critique:false);
        var critique = preparation.ForLiteraryAnalysis(critique:true);
        await Ask(extraction,task:StoryTask.Reasoning);
        preparationConfig[Root+"LiteraryAnalysis"]="true";
        await extraction.AskAsync(StoryTask.Reasoning,"Extract.",new { text = new string('x',16000) },2000);
        await Ask(critique,task:StoryTask.Reasoning);
        preparationConfig[Root+"Reasoning:Deep:OutputPerMillion"]="100";
        await Ask(critique,task:StoryTask.Reasoning);
        Check.That(transport.Sent.Select(r => r.GetProperty("model").GetString()).SequenceEqual([Main,"models/extraction",Other,Main]) &&
            transport.Sent[1].GetProperty("provider").GetProperty("max_price").GetProperty("completion").GetDecimal()==1,
            "only explicitly configured, price-bounded import tiers change models, independent of input length");
        transport.Sent.Clear();
        Check.That((await Ask(Client(Config())))?.GetProperty("ok").GetBoolean()==true && transport.Sent.Count==1,
            "a healthy first answer never calls an alternate");
        transport.Sent.Clear();
        transport.Respond=(_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content=JsonContent.Create(new { choices=new[] { new { finish_reason="content_filter", message=new { refusal="declined" } } } })
        });
        Check.That(await Ask(Client(Config()))==null && transport.Sent.Count==1,"a provider refusal cannot reroute the request");
        foreach (var failure in new Func<HttpResponseMessage>[]
        {
            ()=>new(HttpStatusCode.ServiceUnavailable), ()=>new(HttpStatusCode.TooManyRequests), BadJson,
            ()=>Reply("not JSON"), ()=>Reply("[1]"), ()=>Reply("""{"duplicate":1,"duplicate":2}"""),
            ()=>throw new HttpRequestException("offline")
        })
        {
            transport.Sent.Clear();
            transport.Respond=(i,_)=>Task.FromResult(i==1 ? failure() : Reply("""{"result":"usable"}"""));
            var answer = await Ask(Client(Config()));
            var first = transport.Sent[0];
            var second = transport.Sent[1];
            Check.That(answer?.GetProperty("result").GetString()=="usable" && transport.Sent.Count==2 &&
                first.GetProperty("model").GetString()==Main && second.GetProperty("model").GetString()==Other &&
                first.GetProperty("messages").GetRawText()==second.GetProperty("messages").GetRawText() &&
                first.GetProperty("max_tokens").GetInt32()==second.GetProperty("max_tokens").GetInt32() &&
                second.GetProperty("provider").GetProperty("max_price").GetProperty("completion").GetDecimal()==5 &&
                second.GetProperty("reasoning").GetProperty("effort").GetString()=="low",
                "one configured alternate recovers a transient or malformed response using the identical visible input");
        }
        transport.Sent.Clear();
        transport.Respond=(_,_)=>Task.FromResult(BadJson());
        Check.That(await Ask(Client(Config()))==null && transport.Sent.Count==2,"two invalid models stop at the local fallback");
        foreach (var (key,value) in new (string,string?)[]
        {
            (Root+"Enabled","false"),(Root+"TargetMs",null),(Root+"TargetUsd",null),(Root+"TargetUsd","0.001"),
            (Route+"Model",Main),(Route+"ExpectedMs","4000"),(Route+"ReasoningEffort","instruction"),
            (Route+"InputPerMillion","-1"),(Route+"OutputPerMillion","500")
        })
        {
            var config=Config(); config[key]=value;
            transport.Sent.Clear();
            Check.That(await Ask(Client(config))==null && transport.Sent.Count==1,"configuration and combined budgets constrain rerouting");
        }
        foreach (var status in new[]{ HttpStatusCode.BadRequest,HttpStatusCode.Unauthorized,HttpStatusCode.PaymentRequired,HttpStatusCode.Forbidden })
        {
            transport.Sent.Clear();
            transport.Respond=(_,_)=>Task.FromResult(new HttpResponseMessage(status));
            Check.That(await Ask(Client(Config()))==null && transport.Sent.Count==1,"authentication, billing and request errors are not retried on another model");
        }
        transport.Sent.Clear();
        transport.Respond=(_,_)=>Task.FromResult(BadJson());
        await Ask(Client(Config()).ForManuscriptPreparation());
        await Ask(Client(Config()),task:StoryTask.ActionSelection);
        await Ask(Client(Config()),task:StoryTask.VoiceAnalysis);
        Check.That(transport.Sent.Count==3,"preparation, casting and unrelated tasks keep their independent model");

        var latency=Config();
        latency[Route+"PrimaryMs"]="100";
        transport.Sent.Clear();
        transport.Respond=async (i,token)=>
        {
            if (i==1) await Task.Delay(Timeout.Infinite,token);
            return Reply("""{"recovered":true}""");
        };
        Check.That((await Ask(Client(latency)))?.GetProperty("recovered").GetBoolean()==true && transport.Sent.Count==2,
            "a slow first model releases the remaining time to the alternate");
        latency[Root+"TargetMs"]="600";
        latency[Route+"ExpectedMs"]="100";
        transport.Sent.Clear();
        transport.Respond=async (i,token)=>
        {
            if (i==2) await Task.Delay(Timeout.Infinite,token);
            return BadJson();
        };
        Check.That(await Ask(Client(latency))==null && transport.Sent.Count==2,
            "the alternate shares a bounded deadline and cannot queue another retry");
        transport.Sent.Clear();
        using var cancel = new CancellationTokenSource();
        transport.Respond=(_,_)=>{cancel.Cancel(); return Task.FromResult(Reply("bad json"));};
        await Check.ThrowsAsync<OperationCanceledException>(()=>Ask(Client(Config()),cancel.Token),
            "caller cancellation propagates immediately");
        Check.That(transport.Sent.Count==1,"cancelling never starts a duplicate");
        await CheckCredits();
        await CheckFictionAsync();
        Console.WriteLine("Passed bounded same-task model fallback, deadlines, cancellation and cumulative credit checks.");
    }

    private static async Task CheckCredits()
    {
        using var transport = new Transport();
        using var http = new HttpClient(transport);
        var credits = new Credits();
        var access = new AiCreditAccess(credits);
        var client = new OpenRouterClient(http,Config(),Models,NullLogger<OpenRouterClient>.Instance,creditAccess:access,creditStore:credits);
        Check.That(await Ask(client)==null && transport.Sent.Count==0,"neither model can run without authorization");
        var operation = Guid.NewGuid();
        using var grant=access.Authorize("owner",operation,10);
        var response=await Ask(client);
        Check.That(response.HasValue && credits.Holds.Count==2 && credits.Holds.All(h=>h.Operation==operation && h.Maximum==10) &&
            credits.Settled.SequenceEqual([(1,"first"),(1,"used")]) && credits.Total==2,
            "even invalid content with verified usage is settled once before reserving the alternate");
        transport.Sent.Clear();
        transport.Respond=(_,_)=>Task.FromResult(Reply("bad json",null));
        await Check.ThrowsAsync<AiCreditsException>(()=>Ask(client),"unverified cost stops recovery");
        Check.That(transport.Sent.Count==1 && credits.Settled[^1].Charged==0,"usage failure releases the reservation without rerouting");
        transport.Sent.Clear();
        transport.Respond=(_,_)=>{ credits.RefuseNext=true; return Task.FromResult(Reply("bad json")); };
        await Check.ThrowsAsync<AiCreditsException>(()=>Ask(client),"a denied second reservation prevents the second call");
        Check.That(transport.Sent.Count==1 && credits.Settled.Count==credits.Holds.Count,
            "a declined fallback leaves no open hold or unapproved call");
    }
}
