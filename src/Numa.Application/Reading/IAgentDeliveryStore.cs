namespace Numa.Web.Services;

// Durable delivery is restricted to authorised, local, committed reviews.
// Identity and authorisation come from the current work lease. The envelope
// itself contains no model prompt, message text, account details or secrets.
public sealed record AgentEnvelope(Guid Id,Guid ConversationId,Guid? ParentId,string Sender,string Recipient,string Topic);
public sealed record AgentDelivery(AgentEnvelope Message,int Revision,Guid Operation,string Status,int Attempt,
    DateTimeOffset Started,DateTimeOffset? Completed,DateTimeOffset Expires,byte[]? Checkpoint);

public interface IAgentDeliveryStore
{
    const int MaxCheckpointBytes=262144;
    Task<AgentDelivery?> BeginDeliveryAsync(ReviewLease lease,AgentEnvelope message,CancellationToken token);
    Task<bool> CompleteDeliveryAsync(ReviewLease lease,AgentEnvelope message,byte[] checkpoint,CancellationToken token);
    Task<IReadOnlyList<AgentDelivery>> DeliveriesAsync(string owner,Guid readingId,string digest,CancellationToken token);
}
