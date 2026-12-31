using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.BookStudio;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Inference;

// Fair queues share an admission budget. IDs and owner pseudonyms exist only
// while the corresponding request is live. Replies return to that caller.
internal sealed class InferenceScheduler(LlamaTextClient client,int slots)
{
    private const int Capacity=512,PerOwner=8;
    private sealed record Entry(string Owner,DraftPriority? Selection);
    private readonly ReadingWorkQueue queue=new(slots,Capacity);
    private readonly ReadingWorkQueue classifier=new(1,Capacity);
    private readonly Lock gate=new();
    private readonly Dictionary<Guid,Entry> active=[];
    private readonly Dictionary<string,int> counts=new(StringComparer.Ordinal);
    private static readonly JsonSerializerOptions Strict=new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties=false,MaxDepth=28,RespectNullableAnnotations=true,
        RespectRequiredConstructorParameters=true,NumberHandling=JsonNumberHandling.Strict,
        PropertyNameCaseInsensitive=false,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow
    };

    internal int ActiveCount { get { lock (gate) return active.Count; } }

    internal IResult Promote(Guid id,string owner)
    {
        lock (gate)
        {
            if (!active.TryGetValue(id,out var entry) || entry.Owner!=owner || entry.Selection==null)
                return Results.NotFound();
            entry.Selection.Promote();
            return Results.NoContent();
        }
    }

    internal async Task<IResult> GenerateAsync(HttpRequest request,CancellationToken aborted,CancellationToken stopping)
    {
        if (!request.HasJsonContentType()) return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        if (request.ContentLength>InferenceHost.MaximumBody)
        {
            // This HTTP/1.1 body exceeds Kestrel's drain limit. Do not let a
            // pooled client reuse the connection while it is being closed.
            request.HttpContext.Response.Headers.Connection="close";
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(aborted,stopping);
        lifetime.CancelAfter(TimeSpan.FromSeconds(LlamaTextClient.TimeoutSeconds));
        var token=lifetime.Token;
        int? retention=null;
        if (request.Headers.TryGetValue(InferenceEndpoint.RetentionHeader,out var hint))
        {
            if (hint.Count!=1 || !int.TryParse(hint[0],System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,out var seconds) || seconds is <0 or >300)
                return Results.BadRequest();
            retention=seconds;
        }
        var job=await JsonSerializer.DeserializeAsync<InferenceDispatch>(request.Body,Strict,token);
        if (job==null || job.Id==Guid.Empty || job.Audience.Length!=64 ||
            job.Audience.Any(c=>!char.IsAsciiHexDigitUpper(c)) ||
            request.Headers[InferenceHost.AudienceHeader].ToString()!=job.Audience ||
            String.IsNullOrWhiteSpace(job.Instruction) || job.Instruction.Length>16*1024 ||
            job.Input.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array) ||
            job.Schema is not (null or {ValueKind:JsonValueKind.Object}) ||
            job.Tokens is <1 or >768 || !Enum.TryParse<ReadingPriority>(job.Priority,out var priority) ||
            Enum.GetName(priority)!=job.Priority || client.Model(LocalTextTask.Reader) is not {} reader)
            return Results.BadRequest();

        var classification=reader!=job.Model;
        if (classification && (priority is not (ReadingPriority.Committed or ReadingPriority.Continuity) ||
            job.Model!=client.Model(LocalTextTask.Predictive) ||
            !WritingContract.Classification(job.Instruction,job.Input,job.Tokens) ||
            WritingContract.Schema(StoryTask.Reasoning,job.Input) is not {} expected ||
            job.Schema is not {} schema || !JsonElement.DeepEquals(expected,schema)))
            return Results.BadRequest();

        var entry=new Entry(job.Audience,priority==ReadingPriority.Speculative ? new DraftPriority() : null);
        lock (gate)
        {
            if (active.ContainsKey(job.Id)) return Results.Conflict();
            var count=counts.GetValueOrDefault(job.Audience);
            if (active.Count>=Capacity || count>=PerOwner)
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            counts[job.Audience]=count+1;
            active.Add(job.Id,entry);
        }
        try
        {
            var lane=classification ? classifier : queue;
            var task=classification ? LocalTextTask.Predictive : LocalTextTask.Reader;
            var reply=await lane.RunAsync(priority,async ()=>
            {
                using var usage=AiExecutionUsage.Capture();
                usage.KeepWarmSeconds=retention;
                using var outcome=new AiExecutionUsage.Outcome();
                // A model assignment can change while the request waits. An
                // older submission may never dispatch onto a different model.
                var result=await client.AskAsync(task,job.Instruction,job.Input,
                    job.Tokens,token,job.Schema,expectedModel:job.Model);
                token.ThrowIfCancellationRequested();
                return new InferenceReply(job.Id,result,usage.InputTokens,usage.OutputTokens)
                    {Transient=outcome.Transient,RetentionSeconds=usage.AppliedKeepWarmSeconds};
            },token,job.Audience,entry.Selection);
            return Results.Json(reply);
        }
        finally
        {
            lock (gate)
            {
                active.Remove(job.Id);
                if (--counts[job.Audience]==0) counts.Remove(job.Audience);
            }
        }
    }
}
