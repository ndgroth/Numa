using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.Web.Services;

// A durable review can reconstruct its three independent results on the
// approved revision. No live delegates, full journals, prompts, invoices or
// provider authorizations cross this boundary.
internal sealed class ReviewConversation(IAgentDeliveryStore store,ReviewLease lease,ReadingJob job,
    PublishedBook book,SavedRun save)
{
    private sealed record Receipt<T>(int Version,Guid Message,Guid Operation,Guid Reading,int Revision,
        string Digest,string Model,T? Result) where T:class;

    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web)
    {
        MaxDepth=24,PropertyNameCaseInsensitive=false,AllowDuplicateProperties=false,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        NumberHandling=JsonNumberHandling.Strict,RespectNullableAnnotations=true
    };
    private bool memoryFailed;

    private AgentEnvelope Envelope(AgentContext context,AgentRoute route)
    {
        context.Check();
        var key=lease.Request.Key;
        if (context.Identity!=job || key.Owner!=job.Owner || key.ReadingId!=job.ReadingId ||
            key.Revision!=job.Revision || key.Digest!=job.EditionDigest || key.Operation!=job.Operation ||
            save.Generation?.Model!=ReadingModelOption.LocalId || save.State.Id!=job.ReadingId ||
            save.EditionDigest!=job.EditionDigest || save.LastSubmission?.Id!=job.Operation ||
            route.Recipient!=context.Role || !route.Senders.Contains(context.Sender) ||
            context.Id!=ReadingOrchestrator.DeliveryId(job,context.Role))
            throw new AgentDeclinedException("The saved review no longer owns this delivery.");
        return new(context.Id,job.Operation,context.Parent?.Id,AgentNames.Display(context.Sender),
            AgentNames.Display(context.Role),route.Topic);
    }

    private async Task<T?> ExchangeAsync<T>(AgentRoute route,Func<Task<T?>> invoke) where T:class
    {
        var context=AgentBus.Current??throw new AgentDeclinedException("Delivery outside a review.");
        var envelope=Envelope(context,route);
        var token=context.Token;
        var delivery=await store.BeginDeliveryAsync(lease,envelope,token);
        if (delivery==null || delivery.Message!=envelope || delivery.Revision!=job.Revision ||
            delivery.Operation!=job.Operation || delivery.Attempt<1 || delivery.Attempt>lease.Attempt)
            throw new IOException("The delivery lease is unavailable.");
        context.Check();
        if (delivery.Status=="Completed")
        {
            if (delivery.Checkpoint is not {Length:>0 and <=IAgentDeliveryStore.MaxCheckpointBytes} bytes ||
                JsonSerializer.Deserialize<Receipt<T>>(bytes,Json) is not
                    {Version:1,Message:var message,Operation:var operation,Reading:var reading,Revision:var revision} receipt ||
                message!=envelope.Id || operation!=job.Operation || reading!=job.ReadingId || revision!=job.Revision ||
                receipt.Digest!=job.EditionDigest || receipt.Model!=lease.Request.Model)
                throw new InvalidDataException("This checkpoint belongs to a different delivery.");
            StoryMetrics.ReviewEvents.Add(1,new KeyValuePair<string,object?>("outcome","resumed"));
            return receipt.Result;
        }
        if (delivery.Status!="Pending" || delivery.Attempt!=lease.Attempt)
            throw new IOException("The delivery is no longer claimable.");
        T? result;
        using (var attempt=new AiExecutionUsage.Outcome())
        {
            result=await invoke();
            // The provider may already have converted an outage to a fallback.
            // A legitimate negative verdict, in contrast, is a completed result.
            if (attempt.Transient) throw new IOException("The local review was interrupted.");
        }
        context.Check();
        var payload=JsonSerializer.SerializeToUtf8Bytes(
            new Receipt<T>(1,envelope.Id,job.Operation,job.ReadingId,job.Revision,
                job.EditionDigest,lease.Request.Model,result),Json);
        if (payload.Length>IAgentDeliveryStore.MaxCheckpointBytes)
            throw new InvalidDataException("The review result exceeds its checkpoint limit.");
        if (!await store.CompleteDeliveryAsync(lease,envelope,payload,token))
            throw new IOException("Another worker now owns the review.");
        context.Check();
        return result;
    }

    internal async Task<Reading> AssessAsync(Func<Task<Reading>> assess)
    {
        var state=save.State;
        if (state.ProfileObservation!=null || state.Turns.Count==0) return state;
        var observation=await ExchangeAsync<CommittedObservation>(AgentDirectory.AssessInteraction,
            async ()=>(await assess()).ProfileObservation);
        if (observation==null) return state;
        // Apply the same edition, speaker, observation and evidence validation
        // as a new assessment before allowing it to influence the reading.
        var last=state.Turns[^1];
        if (!observation.Matches(last)) return state;
        var turn=last with { ObservedExchange=observation.Exchange,ObservedConduct=observation.Conduct,
            ObserverOutlooks=observation.Outlooks };
        var assessed=state with {Turns=[..state.Turns.SkipLast(1),turn]};
        return ProfileTimeline.WithCommittedObservation(book.Book,state,assessed);
    }

    internal async Task<SavedRun> RecallAsync(Func<Task<SavedRun>> recall)
    {
        memoryFailed=true;
        var route=AgentBus.Current?.Sender==AgentRole.Journal ? AgentDirectory.RecallInteraction :
            AgentDirectory.TurnCommittedMemory;
        var result=await ExchangeAsync<PassageConnection>(route,async ()=>
        {
            var recalled=await recall();
            return ReferenceEquals(recalled,save) ? null : recalled.Moments[^1].Connections?.SingleOrDefault();
        });
        var validated=result==null ? save : LiteraryArrival.RestoreConnection(book,save,result);
        memoryFailed=false;
        return validated;
    }

    internal async Task<CharacterEntry?> ReflectAsync(Func<Task<CharacterEntry?>> reflect)
    {
        // Keep a dependent journal entry pending while its memory lookup
        // can still recover. On the final attempt only witnessed facts remain.
        if (memoryFailed && lease.Attempt<3) throw new IOException("Memory review is pending.");
        var entry=await ExchangeAsync(AgentDirectory.TurnCommittedJournal,reflect);
        if (entry is not {Version:1,Text.Length:>=12 and <=480} ||
            ReadingIntelligence.Delivered(book,save) is not {} step ||
            CharacterJournal.Subject(book,save,step) is not {} subject ||
            entry.Revision!=step.Number || entry.Actor!=step.Origin.ViewpointId ||
            entry.Chapter!=step.Origin.Chapter || entry.Name!=subject.Name || entry.Minute!=save.State.Minute ||
            !CharacterJournal.Allowed(book,save,step,subject.Outcome,entry.Text)) return null;
        return entry;
    }
}
