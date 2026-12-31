using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed record InferenceDispatch(Guid Id,string Audience,string Model,string Priority,string Instruction,
    JsonElement Input,int Tokens,JsonElement? Schema);
public sealed record InferenceReply(Guid Id,JsonElement? Answer,int? InputTokens,int? OutputTokens)
{
    public bool Transient {get;init;}
    public int? RetentionSeconds {get;init;}
}

public static class InferenceEndpoint
{
    internal const string RetentionHeader="X-Numa-Retention-Seconds";
    public const string Prefix="Numa:Ai:Inference:";
    internal static int Slots(IConfiguration config,int managed) =>
        Math.Clamp(config.GetValue(Prefix+"Slots",managed),1,Math.Clamp(managed,1,8));
    public static (int Port,string Key) Settings(IConfiguration config)
    {
        var port=config.GetValue<int>(Prefix+"Port");
        var key=config[Prefix+"Key"];
        if (port is <1 or >65535 || key is not {Length:>=32 and <=256} || key.Any(c=>c<'!' || c>'~'))
            throw new InvalidOperationException("Set a numeric inference port and a 32–256 character server key.");
        return (port,key);
    }
}

internal sealed class InferenceGateway(IHttpClientFactory factory,IConfiguration config) : IInferenceCapacity
{
    internal const string ClientName="numa-inference";
    private readonly (int Port,string Key) endpoint=InferenceEndpoint.Settings(config);
    public int LocalSlots => InferenceEndpoint.Slots(config,LlamaServer.ManagedSlots(config,
        LlamaServer.Model(config,"Reader",config[LlamaTextClient.Section+"Reader"])));

    private HttpClient Open()
    {
        var client=factory.CreateClient(ClientName);
        client.BaseAddress=new Uri($"http://127.0.0.1:{endpoint.Port}/");
        client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",endpoint.Key);
        client.Timeout=TimeSpan.FromSeconds(LlamaTextClient.TimeoutSeconds);
        client.MaxResponseContentBufferSize=64*1024;
        return client;
    }

    internal async Task<ModelResidency?> ObserveAsync(string? model,CancellationToken token)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            using var client=Open();
            using var response=await client.GetAsync("health",limit.Token);
            if (!response.IsSuccessStatusCode) return null;
            var status=await response.Content.ReadFromJsonAsync<ModelResidency>(limit.Token);
            return status?.Model==model ? status : null;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
        catch (Exception e) when (e is IOException or HttpRequestException or JsonException) { return null; }
    }

    internal async Task<bool> PrepareClassifierAsync(string model,CancellationToken token)
    {
        using var client=Open();
        using var response=await client.PostAsync("prepare?model="+Uri.EscapeDataString(model),null,token);
        return response.StatusCode==System.Net.HttpStatusCode.NoContent;
    }

    internal async Task<JsonElement?> AskAsync(string model,string instruction,JsonElement data,int maxTokens,
        JsonElement? schema,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var context=LocalDispatchContext.Current;
        var id=Guid.NewGuid();
        var priority=context?.Priority ?? ReadingPriority.Foreground;
        var owner=context?.Job.Owner ?? "local-reader";
        string audience=Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(endpoint.Key),Encoding.UTF8.GetBytes(owner)));
        if (context?.Selection?.Selected==true) priority=ReadingPriority.Foreground;
        var dispatch=new InferenceDispatch(id,audience,model,priority.ToString(),instruction,data,
            Math.Clamp(maxTokens,1,768),schema);
        using var client=Open();
        client.DefaultRequestHeaders.Add("X-Numa-Audience",audience);
        if (AiExecutionUsage.Measurement.RequestedRetention is >=0 and <=300 and int retain)
            client.DefaultRequestHeaders.Add(InferenceEndpoint.RetentionHeader,retain.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var selected=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watch=priority==ReadingPriority.Speculative ?
            context?.Selection?.Observe(()=>selected.TrySetResult()) : null;
        using var promotionStop=CancellationTokenSource.CreateLinkedTokenSource(token);
        Task? promotion=null;
        try
        {
            var call=client.PostAsJsonAsync("generate",dispatch,token);
            if (watch!=null && await Task.WhenAny(call,selected.Task)==selected.Task)
            {
                promotionStop.CancelAfter(TimeSpan.FromMilliseconds(500));
                promotion=PromoteAsync();
            }
            using var response=await call;
            if (!response.IsSuccessStatusCode)
            {
                if ((int)response.StatusCode is 408 or 429 or >=500) AiExecutionUsage.Unavailable();
                return null;
            }
            var reply=await response.Content.ReadFromJsonAsync<InferenceReply>(token);
            if (reply?.Id!=id) return null;
            if (reply.Transient) AiExecutionUsage.Unavailable();
            if (reply.RetentionSeconds is int applied && applied==AiExecutionUsage.Measurement.RequestedRetention)
                AiExecutionUsage.Measurement.RecordRetention(applied);
            AiExecutionUsage.Record(reply.InputTokens,reply.OutputTokens,0);
            return reply.Answer is {ValueKind:JsonValueKind.Object} value && value.GetRawText().Length<=16384 ? value : null;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            AiExecutionUsage.Unavailable();
            return null;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or HttpRequestException)
        {
            token.ThrowIfCancellationRequested();
            AiExecutionUsage.Unavailable();
            return null;
        }
        finally
        {
            if (promotion!=null)
            {
                await promotionStop.CancelAsync();
                await promotion;
            }
        }

        // A promotion is advisory. Its timeout cannot cancel the original call.
        async Task PromoteAsync()
        {
            try
            {
                for (int i=0;i<3;i++)
                {
                    using var response=await client.PostAsync($"promote/{id:D}",null,promotionStop.Token);
                    if (response.IsSuccessStatusCode) return;
                    await Task.Delay(25,promotionStop.Token);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or TimeoutException) { }
        }
    }
}
