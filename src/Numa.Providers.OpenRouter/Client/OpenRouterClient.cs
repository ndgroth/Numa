using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Data.Common;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Numa.Web.Services;

public sealed class ModelPaymentRequiredException() : Exception("OpenRouter declined a generation request (HTTP 402). Check the model account’s billing or request allowance, then retry. Verified work has been saved.");

public sealed class OpenRouterClient(HttpClient http, IConfiguration config, IModelTaskSettings models, ILogger<OpenRouterClient> logger,
    OpenRouterRequestGate? requestGate = null, AiCreditAccess? creditAccess = null, IAiCreditStore? creditStore = null) : IStoryProvider
{
    private bool ReportPaymentFailure { get; init; }
    private bool WorldRepair { get; init; }
    private bool? LiteraryCritique { get; init; }
    private bool FocusedReview { get; init; }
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
    public bool Enabled => configured && apiKey is not null && (creditAccess is null || creditAccess.Current is not null && creditStore is not null);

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
        bool story,CancellationToken cancellationToken,JsonElement? authoringSchema=null)
    {
        if (task is StoryTask.TextToSpeech or StoryTask.SoundEffects || !Enabled || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https")) return null;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var taskTag = new KeyValuePair<string,object?>("task",task.ToString());
        using var operation = StoryMetrics.Start("provider-call")?.SetTag("task", task.ToString());
        try
        {
            if (task == StoryTask.Image) throw new InvalidOperationException("Image generation uses the image provider.");
            var settings = await models.GetAsync(task,timeout.Token);
            var inputJson = JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            var bytes = Encoding.UTF8.GetByteCount(inputJson);
            if (bytes > MaximumInputBytes) return null;
            var system = instruction + "\nRespond with one JSON object.";
            var useSchema = bool.TryParse(config[$"Numa:Ai:Tasks:{task}:StructuredWriting"],out var taskChoice)
                ? taskChoice : structuredWriting;
            var schema = useSchema ? authoringSchema ??
                (input is JsonElement payload ? WritingContract.Schema(task,payload) : null) : null;
            object format = schema.HasValue
                ? new { type="json_schema", json_schema = new { name=task==StoryTask.Prose ? "numa_passage" : "numa_review",
                    strict=true,schema=schema.Value } }
                : new { type="json_object" };
            var framing = schema.HasValue ? JsonSerializer.SerializeToUtf8Bytes(format,RequestOptions).Length : 0;
            var call = new Generation(task,uri,system,inputJson,format,bytes+Encoding.UTF8.GetByteCount(system)+framing,
                Math.Clamp(maxTokens,1,4096),creditAccess?.Current);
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
                StoryMetrics.ProviderRoutes.Add(1,taskTag,new("tier",route.Tier));
                alternate = AdaptiveRouting.Fallback(config,task,settings,call.Bytes,call.Tokens,timeoutSeconds);
                if(story)fiction=AdaptiveRouting.ForFiction(config,task,settings,call.Bytes,call.Tokens,timeoutSeconds);
                if (call.Authorization is { } auth)
                {
                    bool Fits(AdaptiveRouting.Alternate route) =>
                        Reservation(call,prices)+Reservation(call,route.Prices)<=auth.MaximumCents;
                    if(alternate!=null && !Fits(alternate))alternate=null;
                    if(fiction!=null && !Fits(fiction))fiction=null;
                }
            }
            else if (call.Authorization is null) timeout.CancelAfter(Timeout.InfiniteTimeSpan);

            if (alternate == null && fiction == null)
                return (await SendAsync(call,settings,prices,false,WorldRepair,timeout.Token,capPrice:literary.HasValue || FocusedReview)).Data;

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
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or DbException or
            KeyNotFoundException or InvalidOperationException or FormatException)
        {
            StoryMetrics.Fail(operation, ex);
            logger.LogWarning("The story provider returned no usable JSON object. Using local story data.");
            return null;
        }
        finally { StoryMetrics.ProviderDuration.Record(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds,taskTag); }
    }

    private sealed record Generation(StoryTask Task,Uri Endpoint,string System,string Input,object Format,int Bytes,int Tokens,
        AiCreditAccess.Authorization? Authorization);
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
        var provider = capped ? new { max_price = new { prompt=prices.Input, completion=prices.Output, request=0 } } : null;
        Guid? reservation = null;
        int charged = 0;
        decimal? reported = null;
        string? generation = null;
        if (call.Authorization is { } auth)
        {
            // The store enforces the cumulative maximum for this same operation
            // across both models and any earlier calls in the turn.
            reservation = await creditStore!.ReserveAiCreditsAsync(auth,reserved,token)
                ?? throw new AiCreditsException("This request exceeds your available AI credits or the approved spending limit.");
        }
        var dispatched=false;
        var paymentGate=false;
        try
        {
            using var response = await gate.SendAsync(async (limit,active) =>
            {
                active.ThrowIfCancellationRequested();
                dispatched = true;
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
                    reasoning = effort is null ? null : new { effort, exclude = true },
                    provider, max_tokens = limit
                },options:RequestOptions);
                var result = await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,active);
                if (result.StatusCode == System.Net.HttpStatusCode.PaymentRequired) paymentGate=true;
                return result;
            },call.Tokens,MaximumResponseBytes,token,ReportPaymentFailure ? TimeSpan.FromSeconds(timeoutSeconds) : null,
                call.Task,activity,retry);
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
            if (overBudget) return new(null);
            var invalid = new Attempt(null,paymentGate ? null : "invalid");
            if (root.TryGetProperty("error",out var failure) && failure.ValueKind!=JsonValueKind.Null) return new(null);
            if (!root.TryGetProperty("choices",out var choices) || choices.ValueKind!=JsonValueKind.Array ||
                choices.GetArrayLength()==0 || choices[0].ValueKind!=JsonValueKind.Object) return invalid;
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
            activity?.SetTag("outcome", "usable");
            return new(payload.RootElement.Clone());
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
                activity?.SetTag("chargedCents", charged);
            }
        }
    }

    private static AiCreditsException UnverifiedUsage() =>
        new("The AI provider did not return verifiable usage. No AI credits were charged for this call.");

    private int PriceCents(decimal costUsd) => AiCreditAccess.PriceCents(costUsd,loadedEuroPerUsd);
}
