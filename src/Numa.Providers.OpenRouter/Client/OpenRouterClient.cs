using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Data.Common;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Numa.Intelligence;

namespace Numa.Web.Services;

public sealed class ModelPaymentRequiredException() : Exception("OpenRouter declined a generation request (HTTP 402). Check the model account’s billing or request allowance, then retry. Verified work has been saved.");

public sealed partial class OpenRouterClient(HttpClient http, IConfiguration config, IModelTaskSettings models, ILogger<OpenRouterClient> logger,
    OpenRouterRequestGate? requestGate = null, AiCreditAccess? creditAccess = null, IAiCreditStore? creditStore = null) : IStoryProvider
{
    private bool ReportPaymentFailure { get; init; }
    private bool WorldRepair { get; init; }
    private bool? LiteraryCritique { get; init; }
    private bool FocusedReview { get; init; }
    private sealed record EditorialRequest(AdaptiveRouting.Specialist Route,Func<decimal,CancellationToken,Task<bool>> Reserve);
    private EditorialRequest? Editorial { get; init; }
    private const int ReviewBytes = 16 * 1024;
    public const int ReviewTokens = 1100;
    public static decimal SceneReviewEstimateUsd =>
        AdaptiveRouting.Prices.For(StoryTask.Prose).Estimate(ReviewBytes,ReviewTokens) +
        AdaptiveRouting.Prices.For(StoryTask.Reasoning).Estimate(ReviewBytes,ReviewTokens);
    public OpenRouterClient ForSceneReview() => new(http, config, models, logger, gate, creditAccess, creditStore)
        { ReportPaymentFailure = true, FocusedReview = true };
    public OpenRouterClient ForLiteraryAnalysis(bool critique) =>
        new(http, config, models, logger, gate, creditAccess, creditStore)
            { ReportPaymentFailure = true, LiteraryCritique = critique };
    private readonly OpenRouterRequestGate gate = requestGate ?? new();
    public OpenRouterClient ForManuscriptPreparation() => new(http, config, models, logger, gate, creditAccess, creditStore) { ReportPaymentFailure = true };
    public decimal EditorialBudgetUsd => ReportPaymentFailure && !WorldRepair && !FocusedReview &&
        LiteraryCritique==null && Editorial==null ? AdaptiveRouting.EditorialBudget(config) : 0m;

    public string? EditorialModel(StoryTask task) =>
        EditorialBudgetUsd>0 ? AdaptiveRouting.Editorial(config,task,timeoutSeconds)?.Model : null;

    public OpenRouterClient? ForEditorialSpecialist(StoryTask task,Func<decimal,CancellationToken,Task<bool>> reserve)
    {
        ArgumentNullException.ThrowIfNull(reserve);
        if (EditorialBudgetUsd<=0 || AdaptiveRouting.Editorial(config,task,timeoutSeconds) is not {} route) return null;
        return new(http,config,models,logger,gate,creditAccess,creditStore)
            { ReportPaymentFailure=true,Editorial=new(route,reserve) };
    }

    public OpenRouterClient? ForWorldRepair()
    {
        var adaptive = config.GetSection("Numa:Ai:Adaptive");
        if (!ReportPaymentFailure || !adaptive.GetValue("Enabled", false) ||
            !adaptive.GetValue("WorldRepair", false) || adaptive.GetValue<decimal?>("TargetUsd") is not > 0 ||
            string.IsNullOrWhiteSpace(adaptive["Reasoning:Deep:Model"])) return null;
        return new(http, config, models, logger, gate, creditAccess, creditStore)
            { ReportPaymentFailure = true, WorldRepair = true };
    }
    public const string DefaultModel = "moonshotai/kimi-k3";
    public const string DefaultEndpoint = "https://openrouter.ai/api/v1/chat/completions";
    private const int MaximumInputBytes = 96 * 1024;
    private const int MaximumResponseBytes = 128 * 1024;
    private static readonly JsonDocumentOptions JsonOptions = new() { AllowDuplicateProperties = false };
    private static readonly JsonSerializerOptions RequestOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static string? Value(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private readonly string endpoint = Value(config["Numa:Ai:Endpoint"]) ?? DefaultEndpoint;
    private readonly string? apiKey = Value(config["Numa:Ai:ApiKey"]) ?? Value(Environment.GetEnvironmentVariable("OPENROUTER_API_KEY"));
    private readonly bool configured = bool.TryParse(config["Numa:Ai:Enabled"], out var enabled) && enabled;
    private readonly bool structuredWriting = !bool.TryParse(config["Numa:Ai:StructuredWriting"], out var schemas) || schemas;
    private readonly int timeoutSeconds = int.TryParse(config["Numa:Ai:TimeoutSeconds"], out var seconds)
        ? Math.Clamp(seconds, 5, 120) : 45;
    private readonly decimal loadedEuroPerUsd = AiCreditAccess.LoadedEuroPerUsd(config);
    public bool Enabled => configured && apiKey is not null &&
        (creditAccess is null || creditAccess.Current is { Model: not ReadingModelOption.LocalId } && creditStore is not null);

    public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
        CancellationToken cancellationToken = default) =>
        AskCoreAsync(task,instruction,input,maxTokens,false,cancellationToken);

    public Task<JsonElement?> AskStoryAsync(StoryTask task, string instruction, object input, int maxTokens,
        CancellationToken cancellationToken = default) =>
        AskCoreAsync(task,instruction,input,maxTokens,true,cancellationToken);

    public Task<JsonElement?> AskStructuredAsync(StoryTask task,string instruction,object input,JsonElement schema,
        int maxTokens,CancellationToken cancellationToken=default) =>
        AskCoreAsync(task,instruction,input,maxTokens,false,cancellationToken,schema);

    private async Task<JsonElement?> AskCoreAsync(StoryTask task,string instruction,object input,int maxTokens,
        bool story,CancellationToken cancellationToken,JsonElement? authoringSchema=null,bool expansion=false,bool treatment=false)
    {
        if (Editorial!=null && (story || task!=Editorial.Route.Task) ||
            task is StoryTask.TextToSpeech or StoryTask.SoundEffects || !Enabled || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https")) return null;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var taskTag = new KeyValuePair<string,object?>("task",task.ToString());
        using var operation = StoryMetrics.Start("provider-call")?.SetTag("task", task.ToString());
        try
        {
            if (task == StoryTask.Image) throw new InvalidOperationException("Image generation uses the image provider.");
            var pair=expansion ? await GetExpansionRoutesAsync(timeout.Token,treatment) : null;
            if (expansion && pair==null) return null;
            var readingModel = creditAccess?.Current?.Model;
            ModelTaskSettings settings;
            if (pair != null) settings = task == StoryTask.Prose ? pair.Writer : pair.Reviewer;
            else if (readingModel != null)
            {
                // A passage study uses the general reasoning method. It shares
                // the same reading scope and model as narration and review.
                if (creditAccess?.Current?.ReadingId == null ||
                    task is not (StoryTask.Prose or StoryTask.Reasoning or StoryTask.ActionSelection) ||
                    (await ReadingRoutesAsync(timeout.Token)).FirstOrDefault(route => route.Model == readingModel) is not { } route)
                    return null;
                settings = route;
            }
            else settings = await models.GetAsync(task, timeout.Token);
            var inputJson = JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            var bytes = Encoding.UTF8.GetByteCount(inputJson);
            if (bytes > MaximumInputBytes || expansion && !inputJson.StartsWith('{')) return null;
            var system = instruction + "\nRespond with one JSON object.";
            var useSchema = bool.TryParse(config[$"Numa:Ai:Tasks:{task}:StructuredWriting"],out var taskChoice)
                ? taskChoice : structuredWriting;
            var schema = expansion || useSchema ? authoringSchema ??
                (input is JsonElement payload ? WritingContract.Schema(task,payload) : null) : null;
            object format = schema.HasValue
                ? new { type="json_schema", json_schema = new { name=task==StoryTask.Prose ? "numa_passage" : "numa_review",
                    strict=true,schema=schema.Value } }
                : new { type="json_object" };
            var framing = schema.HasValue ? JsonSerializer.SerializeToUtf8Bytes(format,RequestOptions).Length : 0;
            var call = new Generation(task,uri,system,inputJson,format,bytes+Encoding.UTF8.GetByteCount(system)+framing,
                Math.Clamp(maxTokens,1,4096),creditAccess?.Current,expansion ? schema : null,
                task==StoryTask.Prose ? pair?.Temperature : null,story && WritingContract.ReplySelection(task,input));
            if (pair!=null)
            {
                var ceiling=AdaptiveRouting.Prices.For(task);
                if (call.Bytes>MaximumInputBytes || ceiling.Estimate(call.Bytes,call.Tokens)>pair.MaximumUsd ||
                    call.Authorization is {} permit && expansionRoutes.GetValue(permit,_=>pair)!=pair) return null;
                var left=TimeSpan.FromMilliseconds(pair.DeadlineMs)-System.Diagnostics.Stopwatch.GetElapsedTime(started);
                if (left<=TimeSpan.Zero) return null;
                timeout.CancelAfter(left);
                StoryMetrics.ProviderRoutes.Add(1,taskTag,new("tier",treatment ? "LiteraryTreatment" : "Expansion"));
                return (await SendAsync(call,settings,ceiling,false,false,timeout.Token,capPrice:true)).Data;
            }
            if (readingModel != null)
            {
                // A selected model is fixed for this reading. Keep the task price
                // ceiling and both spending limits without trying a substitute.
                StoryMetrics.ProviderRoutes.Add(1,taskTag,new("tier","Reading"));
                return (await SendAsync(call, settings, AdaptiveRouting.Prices.For(task), false, false,
                    timeout.Token, capPrice: true)).Data;
            }
            if (Editorial is { Route:var specialist })
            {
                if (specialist!=AdaptiveRouting.Editorial(config,task,timeoutSeconds) ||
                    specialist.Model.Equals(settings.Model.Trim(),StringComparison.OrdinalIgnoreCase) ||
                    call.Bytes>MaximumInputBytes ||
                    specialist.Prices.Estimate(call.Bytes,call.Tokens)>specialist.MaximumUsd) return null;
                var available=TimeSpan.FromMilliseconds(specialist.DeadlineMs)-System.Diagnostics.Stopwatch.GetElapsedTime(started);
                if (available<=TimeSpan.Zero) return null;
                timeout.CancelAfter(available);
                var selected=new ModelTaskSettings(specialist.Model,specialist.Effort ?? settings.ReasoningEffort,null);
                return (await SendAsync(call,selected,specialist.Prices,false,false,timeout.Token,capPrice:true)).Data;
            }
            if (FocusedReview && (call.Bytes > ReviewBytes || call.Tokens > ReviewTokens ||
                task is not (StoryTask.Prose or StoryTask.Reasoning))) return null;
            var prices = AdaptiveRouting.Prices.For(task);
            AdaptiveRouting.Alternate? alternate = null, fiction = null;
            var literary = LiteraryCritique is bool critique && task == StoryTask.Reasoning
                ? AdaptiveRouting.Literary(config,settings,critique,call.Bytes,call.Tokens,timeoutSeconds) : null;
            if (literary is { } stage)
            {
                (settings, prices) = (stage.Route.Settings, stage.Prices);
                StoryMetrics.ProviderRoutes.Add(1,taskTag,new("tier","Literary" + stage.Route.Tier));
                if (call.Authorization is null) timeout.CancelAfter(Timeout.InfiniteTimeSpan);
            }
            else if (WorldRepair)
            {
                if (task != StoryTask.Reasoning) return null;
                var route = AdaptiveRouting.Choose(config, task, settings, inputJson, call.Bytes, call.Tokens, timeoutSeconds);
                if (route.Tier != "Deep" || route.Settings.Model == settings.Model) return null;
                var rates = config.GetSection("Numa:Ai:Adaptive:Reasoning:Deep");
                prices = new(rates.GetValue<decimal>("InputPerMillion"), rates.GetValue<decimal>("OutputPerMillion"));
                settings = route.Settings;
                StoryMetrics.ProviderRoutes.Add(1,taskTag,new("tier","WorldRepair"));
            }
            else if (!ReportPaymentFailure)
            {
                var route = AdaptiveRouting.Choose(config,task,settings,inputJson,call.Bytes,call.Tokens,timeoutSeconds);
                settings = route.Settings;
                // A fixed response is already available. Keep selection and
                // review within two transport attempts for this exchange.
                if (!call.BoundedReply)
                {
                    alternate = AdaptiveRouting.Fallback(config,task,settings,call.Bytes,call.Tokens,timeoutSeconds);
                    if(story)fiction=AdaptiveRouting.ForFiction(config,task,settings,call.Bytes,call.Tokens,timeoutSeconds);
                }
                if (call.Authorization is { } auth)
                {
                    bool Fits(AdaptiveRouting.Alternate route) =>
                        Reservation(call,prices)+Reservation(call,route.Prices)<=auth.MaximumCents;
                    if(alternate!=null && !Fits(alternate))alternate=null;
                    if(fiction!=null && !Fits(fiction))fiction=null;
                }
                var tier=route.Tier;
                if (story && !call.BoundedReply && alternate==null && fiction==null &&
                    call.Authorization is {Model:null,UploadClaimToken:null} && FixedTextModel(settings) &&
                    AdaptiveRouting.Competitor(config,task,route,call.Bytes,call.Tokens,timeoutSeconds) is {} option &&
                    FixedTextModel(option.Route.Settings))
                {
                    var candidate=option.Route;
                    int reduction=Reservation(call,option.Original)-Reservation(call,candidate.Prices);
                    var left=TimeSpan.FromMilliseconds(candidate.DeadlineMs)-System.Diagnostics.Stopwatch.GetElapsedTime(started);
                    if (left>TimeSpan.FromMilliseconds(candidate.ExpectedMs) &&
                        AiExecutionUsage.PreferAutomatic(settings.Model,candidate.Settings.Model,option.Fast,reduction))
                    {
                        call=call with {AutomaticBase=settings};
                        AiExecutionUsage.RateDifference(option.Original.Input-candidate.Prices.Input,
                            option.Original.Output-candidate.Prices.Output);
                        settings=candidate.Settings;
                        prices=candidate.Prices;
                        tier=option.Fast ? "Efficient" : "Quality";
                        timeout.CancelAfter(left);
                    }
                }
                StoryMetrics.ProviderRoutes.Add(1,taskTag,new("tier",tier));
            }
            else if (call.Authorization is null) timeout.CancelAfter(Timeout.InfiniteTimeSpan);

            if (alternate == null && fiction == null)
                return (await SendAsync(call,settings,prices,false,WorldRepair,timeout.Token,
                    capPrice:literary.HasValue || FocusedReview || call.AutomaticBase!=null)).Data;

            var deadline = TimeSpan.FromMilliseconds((alternate ?? fiction!).DeadlineMs);
            var remaining = deadline - System.Diagnostics.Stopwatch.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero) return null;
            timeout.CancelAfter(remaining);
            using var primary = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            if(alternate!=null)primary.CancelAfter(TimeSpan.FromMilliseconds(alternate.PrimaryMs));
            var first = await SendAsync(call,settings,prices,true,false,primary.Token);
            cancellationToken.ThrowIfCancellationRequested();
            if(first.Failure is null)return first.Data;
            var fallback=first.Failure==FictionRefusal.Reason ? fiction : alternate;
            if (fallback==null || timeout.IsCancellationRequested ||
                deadline-System.Diagnostics.Stopwatch.GetElapsedTime(started)<=TimeSpan.FromMilliseconds(fallback.ExpectedMs))
                return null;

            // Sequential only. Settlement has completed. Neither a provider
            // message nor a late cancellation can schedule a third model.
            timeout.Token.ThrowIfCancellationRequested();
            StoryMetrics.ProviderRoutes.Add(1,taskTag,new("tier",fallback==fiction ? "AdultFiction" : "Fallback"),new("reason",first.Failure));
            var second = await SendAsync(call,fallback.Settings,fallback.Prices,false,true,timeout.Token);
            cancellationToken.ThrowIfCancellationRequested();
            return second.Data;
        }
        catch (ModelReservationException ex) when (!ReportPaymentFailure)
        {
            StoryMetrics.Fail(operation, ex);
            logger.LogWarning("The story provider still has credits reserved. Using local story data.");
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            operation?.SetTag("error", "Timeout");
            if (ReportPaymentFailure) throw new TimeoutException($"OpenRouter timed out during {task} preparation. Retry to resume this stage.");
            logger.LogWarning("The story provider timed out. Using local story data.");
            return null;
        }
        catch (HttpRequestException ex) when (ReportPaymentFailure)
        {
            var failure = ex.StatusCode is {} code ? $"HTTP {(int)code}" : "a connection error";
            throw new HttpRequestException($"OpenRouter returned {failure} during {task} preparation. Retry to resume this stage.", ex, ex.StatusCode);
        }
        catch (Exception ex) when (expansion && ex is TimeoutException || ex is HttpRequestException or IOException or JsonException or DbException or
            KeyNotFoundException or InvalidOperationException or FormatException)
        {
            StoryMetrics.Fail(operation, ex);
            logger.LogWarning("The story provider returned no usable JSON object. Using local story data.");
            return null;
        }
        finally { StoryMetrics.ProviderDuration.Record(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds,taskTag); }
    }

    private sealed record Generation(StoryTask Task,Uri Endpoint,string System,string Input,object Format,int Bytes,int Tokens,
        AiCreditAccess.Authorization? Authorization,JsonElement? ExpansionSchema=null,decimal? Temperature=null,
        bool BoundedReply=false)
    {
        public bool Expansion => ExpansionSchema.HasValue;
        public ModelTaskSettings? AutomaticBase { get; init; }
    }
    private sealed record Attempt(JsonElement? Data,string? Failure=null);
    private int Reservation(Generation call,AdaptiveRouting.Prices prices) =>
        Math.Max(1,PriceCents(prices.Estimate(call.Bytes,call.Tokens)));

    private async Task<Attempt> SendAsync(Generation call,ModelTaskSettings settings,AdaptiveRouting.Prices prices,
        bool allowFallback,bool retry,CancellationToken token,bool capPrice = false)
    {
        token.ThrowIfCancellationRequested();
        var model = Value(settings.Model) ?? throw new FormatException("Model is required.");
        var effort = Value(settings.ReasoningEffort);
        if (effort is not null and not ("none" or "minimal" or "low" or "medium" or "high" or "xhigh"))
            throw new FormatException($"Invalid reasoning effort for {call.Task}.");
        using var activity = StoryMetrics.Provider(call.Task, model)?.SetTag("outcome", "unusable");
        var reserved = Reservation(call,prices);
        var capped = call.Authorization != null || allowFallback || retry || capPrice;
        var max_price=new { prompt=prices.Input,completion=prices.Output,request=0 };
        object? provider=call.Expansion
            ? new { max_price,allow_fallbacks=false,require_parameters=true,data_collection="deny",zdr=true }
            : capped ? new {max_price} : null;
        Guid? reservation = null;
        Guid? requestKey=null;
        JsonElement? reusable=null;
        int charged = 0;
        decimal? reported = null;
        string? generation = null;
        if (call.Authorization is { } auth)
        {
            // The store enforces the cumulative maximum for this same operation
            // across both models and any earlier calls in the turn.
            // A learned promotion must not create another billable operation
            // when the same automatic request is retried after a model update.
            if (creditStore is IHostedRequestStore durable && creditAccess?.HostedIdentity(auth,new
                {call.Task,call.Endpoint,model=call.AutomaticBase?.Model ?? model,
                 effort=call.AutomaticBase==null ? effort : Value(call.AutomaticBase.ReasoningEffort),
                 call.System,call.Input,call.Tokens,call.Format,call.Temperature}) is Guid key)
            {
                var decision=await durable.ReserveHostedOnceAsync(auth,key,reserved,token);
                StoryMetrics.ReceiptEvents.Add(1,new KeyValuePair<string,object?>("outcome",decision.ToString()));
                if (decision==HostedReservationStatus.AlreadyRecorded)
                {
                    if (creditAccess.ReplayHosted(key) is {} prior)
                    {
                        activity?.SetTag("outcome","replayed");
                        AiExecutionUsage.Replayed();
                        AiExecutionUsage.Record(null,null,0);
                        return new(prior);
                    }
                    throw new AiCreditsException("This model request has already been recorded. No second request was sent.");
                }
                if (decision!=HostedReservationStatus.Reserved)
                    throw new AiCreditsException("This request exceeds your available AI credits or the approved spending limit.");
                reservation=requestKey=key;
            }
            else reservation = await creditStore!.ReserveAiCreditsAsync(auth,reserved,token)
                ?? throw new AiCreditsException("This request exceeds your available AI credits or the approved spending limit.");
        }
        var dispatched=false;
        var paymentGate=false;
        try
        {
            if (Editorial!=null)
            {
                // Reserve once after authorizing any personal credit hold. A
                // declined book budget releases that hold through finally.
                token.ThrowIfCancellationRequested();
                if (!await Editorial.Reserve(prices.Estimate(call.Bytes,call.Tokens),token)) return new(null);
                StoryMetrics.ProviderRoutes.Add(1,new("task",call.Task.ToString()),new("tier","EditorialSpecialist"));
            }
            using var response = await gate.SendAsync(async (limit,active) =>
            {
                active.ThrowIfCancellationRequested();
                dispatched = true;
                if (FixedTextModel(settings)) AiExecutionUsage.Dispatched(model);
                using var request = new HttpRequestMessage(HttpMethod.Post,call.Endpoint);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",apiKey);
                request.Content = JsonContent.Create(new
                {
                    model,
                    messages = new[]
                    {
                        new { role = "system", content = call.System },
                        new { role = "user", content = call.Input }
                    },
                    response_format = call.Format,
                    temperature=call.Temperature,
                    reasoning = effort is null ? null : new { effort, exclude = true },
                    provider, max_tokens = limit
                },options:RequestOptions);
                var result = await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,active);
                if (result.StatusCode == System.Net.HttpStatusCode.PaymentRequired) paymentGate=true;
                return result;
            },call.Tokens,MaximumResponseBytes,token,ReportPaymentFailure ? TimeSpan.FromSeconds(timeoutSeconds) : null,
                call.Task,activity,retry,retryPayment:Editorial==null && !call.Expansion && !call.BoundedReply);
            if (ReportPaymentFailure && response.StatusCode == System.Net.HttpStatusCode.PaymentRequired)
                throw new ModelPaymentRequiredException();
            response.EnsureSuccessStatusCode();
            // The gate already buffered the bounded response. Account for usage
            // even if the caller cancels while we parse it.
            var bytes = await response.Content.ReadAsByteArrayAsync(CancellationToken.None);
            using var envelope = JsonDocument.Parse(bytes,JsonOptions);
            var root = envelope.RootElement;
            if (root.ValueKind!=JsonValueKind.Object) throw new JsonException();
            if (root.TryGetProperty("id",out var id) && id.ValueKind == JsonValueKind.String &&
                id.GetString() is { Length: >0 and <=200 } key) generation=key;
            reported = ProviderUsage.Record(root, call.Task, activity);
            var overBudget = (allowFallback || retry || capPrice) && reported>prices.Estimate(call.Bytes,call.Tokens);
            if (reservation is not null)
            {
                if (reported is null) throw UnverifiedUsage();
                if (reported > 100m || PriceCents(reported.Value)>reserved || overBudget)
                {
                    logger.LogError("Provider cost exceeded the credit reservation for {Task}.",call.Task);
                    throw new AiCreditsException("The provider exceeded the permitted price. No AI credits were charged for this call.");
                }
                charged = PriceCents(reported.Value);
            }
            token.ThrowIfCancellationRequested();
            if (overBudget || (Editorial!=null || call.Expansion) && reported==null) return new(null);
            var invalid = new Attempt(null,paymentGate ? null : "invalid");
            if (root.TryGetProperty("error",out var failure) && failure.ValueKind!=JsonValueKind.Null) return new(null);
            if (!root.TryGetProperty("choices",out var choices) || choices.ValueKind!=JsonValueKind.Array ||
                choices.GetArrayLength()==0 || choices[0].ValueKind!=JsonValueKind.Object) return invalid;
            if (call.BoundedReply && (choices.GetArrayLength()!=1 || choices[0].TryGetProperty("finish_reason",out var reason) &&
                (reason.ValueKind!=JsonValueKind.String || reason.GetString()!="stop"))) return invalid;
            if (call.Expansion && (string.IsNullOrWhiteSpace(generation) || choices.GetArrayLength()!=1 ||
                !root.TryGetProperty("model",out var returned) || returned.ValueKind!=JsonValueKind.String ||
                !model.Equals(returned.GetString(),StringComparison.OrdinalIgnoreCase) ||
                !choices[0].TryGetProperty("finish_reason",out var stop) || stop.ValueKind!=JsonValueKind.String ||
                stop.GetString()!="stop")) return invalid;
            Attempt Declined()
            {
                activity?.SetTag("outcome", "refused");
                return new(null,paymentGate ? null : FictionRefusal.Reason);
            }
            if (choices[0].TryGetProperty("finish_reason",out var finish) && finish.ValueKind==JsonValueKind.String)
            {
                if (finish.GetString() is "safety" or "error" or "guardrail")return new(null);
                if (finish.GetString() is "content_filter" or "refusal")return Declined();
            }
            if (!choices[0].TryGetProperty("message",out var message) || message.ValueKind!=JsonValueKind.Object) return invalid;
            if ((call.Expansion || call.BoundedReply) && (message.TryGetProperty("role",out var role) &&
                (role.ValueKind!=JsonValueKind.String || role.GetString()!="assistant") ||
                message.TryGetProperty("tool_calls",out var tools) && tools.ValueKind!=JsonValueKind.Null &&
                    (tools.ValueKind!=JsonValueKind.Array || tools.GetArrayLength()!=0) ||
                message.TryGetProperty("refusal",out var rejected) &&
                    rejected.ValueKind is not (JsonValueKind.False or JsonValueKind.Null or JsonValueKind.String))) return invalid;
            if (message.TryGetProperty("refusal",out var refusal) && (refusal.ValueKind==JsonValueKind.True ||
                refusal.ValueKind==JsonValueKind.String && !string.IsNullOrWhiteSpace(refusal.GetString())))return Declined();
            if (!message.TryGetProperty("content",out var content) || content.ValueKind!=JsonValueKind.String ||
                string.IsNullOrWhiteSpace(content.GetString())) return invalid;
            var text=content.GetString()!;
            if (FictionRefusal.IsProviderMessage(text)) return Declined();
            using var payload = JsonDocument.Parse(text,JsonOptions);
            if (call.Task is StoryTask.Prose or StoryTask.Reasoning or StoryTask.ActionSelection &&
                FictionRefusal.IsEnvelope(payload.RootElement)) return Declined();
            if (payload.RootElement.ValueKind != JsonValueKind.Object) return invalid;
            if (call.ExpansionSchema is {} expected && !ExpansionShape(call.Task,expected,payload.RootElement)) return invalid;
            activity?.SetTag("outcome", "usable");
            reusable=payload.RootElement.Clone();
            return new(reusable);
        }
        catch (Exception ex)
        {
            StoryMetrics.Fail(activity, ex);
            if (ex is JsonException && reservation != null && reported == null) throw UnverifiedUsage();
            if (allowFallback && !paymentGate)
            {
                if (ex is OperationCanceledException && dispatched) return new(null,"latency");
                if (ex is IOException || ex is HttpRequestException httpError &&
                    (httpError.StatusCode is null or System.Net.HttpStatusCode.RequestTimeout or
                        System.Net.HttpStatusCode.TooManyRequests || (int)httpError.StatusCode >= 500)) return new(null,"provider");
                if (ex is JsonException) return new(null,"invalid");
            }
            throw;
        }
        finally
        {
            if (reservation is Guid held)
            {
                await creditStore!.SettleAiCreditsAsync(held,charged,generation,reported);
                if (requestKey==held && reusable is {} result) creditAccess!.RememberHosted(held,result);
                if (dispatched) AiExecutionUsage.Record(null, null, charged);
                activity?.SetTag("chargedCents", charged);
            }
        }
    }

    private static AiCreditsException UnverifiedUsage() =>
        new("The AI provider did not return verifiable usage. No AI credits were charged for this call.");

    private int PriceCents(decimal costUsd) => AiCreditAccess.PriceCents(costUsd,loadedEuroPerUsd);
}
