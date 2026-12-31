using Npgsql;
using NpgsqlTypes;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IAgentDeliveryStore
{
    // One result per logical message. The operation is also the conversation
    // id. Only local review stages can own checkpoints. The reading supplies
    // the owner and expires all receipts on deletion or edition replacement.
    private const int DeliveryHistory=96, StagesPerReview=16;
    private static readonly string DeliverySchema=$"""
        CREATE TABLE IF NOT EXISTS numa_reader.reading_agent_deliveries (
            reading_id uuid NOT NULL REFERENCES numa_reader.readings(id) ON DELETE CASCADE,
            message_id uuid NOT NULL,
            reading_revision integer NOT NULL CHECK (reading_revision>=0),
            digest text NOT NULL CHECK (length(digest) BETWEEN 1 AND 128),
            operation uuid NOT NULL,
            parent_id uuid CHECK (parent_id<>message_id),
            sender text NOT NULL CHECK (length(sender) BETWEEN 1 AND 96),
            recipient text NOT NULL CHECK (length(recipient) BETWEEN 1 AND 96),
            topic text NOT NULL CHECK (length(topic) BETWEEN 1 AND 96),
            attempt integer NOT NULL CHECK (attempt BETWEEN 1 AND 3),
            lease uuid NOT NULL,
            status text NOT NULL CHECK (status IN ('Pending','Completed','Cancelled','Expired','Failed')),
            started timestamptz NOT NULL DEFAULT clock_timestamp(),
            completed timestamptz,
            expires timestamptz NOT NULL,
            result_id uuid,
            checkpoint bytea CHECK (octet_length(checkpoint) BETWEEN 1 AND {IAgentDeliveryStore.MaxCheckpointBytes}),
            PRIMARY KEY (reading_id,message_id),
            CHECK ((status='Completed')=(result_id IS NOT NULL)),
            CHECK ((status='Pending')=(completed IS NULL)),
            CHECK (checkpoint IS NULL OR status='Completed')
        );
        """;

    // Finalize receipts and erase recovery data in the same statement as a
    // revoke, completion or terminal failure. A retry leaves prior work intact.
    private static string RetireDeliveries(string mutation,string status,bool onlyTerminal=false) => $"""
        WITH retired AS (
            {mutation}
            RETURNING q.reading_id,q.reading_revision,q.operation,q.due
        ), closed AS (
            UPDATE numa_reader.reading_agent_deliveries d
            SET checkpoint=NULL, completed=coalesce(d.completed,clock_timestamp()),
                status=CASE WHEN d.status='Pending' THEN '{status}' ELSE d.status END
            FROM retired t WHERE d.reading_id=t.reading_id AND d.reading_revision=t.reading_revision
              AND d.operation=t.operation AND (d.status='Pending' OR d.checkpoint IS NOT NULL)
              {(onlyTerminal ? "AND t.due IS NULL" : "")}
        )
        SELECT 1 FROM retired LIMIT 1
        """;

    private bool CanDeliver(ReviewLease lease,AgentEnvelope message)
    {
        static bool Label(string? text)=>text is {Length:>0 and <=96} && !string.IsNullOrWhiteSpace(text)
            && !text.Any(char.IsControl) && !text.Contains("://",StringComparison.Ordinal);
        return ReviewMode is {SubmitOnly:false} && ValidLease(lease) && message.Id!=Guid.Empty &&
            message.ConversationId==lease.Request.Key.Operation && message.Id!=message.ParentId &&
            message.ParentId!=Guid.Empty && Label(message.Sender) && Label(message.Recipient) && Label(message.Topic);
    }

    private static void BindDelivery(NpgsqlCommand command,ReviewLease lease,AgentEnvelope message)
    {
        BindReviewLease(command,lease);
        command.Parameters.AddWithValue(message.Id);
        command.Parameters.AddWithValue(NpgsqlDbType.Uuid,(object?)message.ParentId??DBNull.Value);
        command.Parameters.AddWithValue(message.Sender);
        command.Parameters.AddWithValue(message.Recipient);
        command.Parameters.AddWithValue(message.Topic);
    }

    private const string SameDelivery="""
        d.reading_id=$2 AND d.reading_revision=$3 AND d.digest=$4 AND d.operation=$5
        AND d.message_id=$11 AND d.parent_id IS NOT DISTINCT FROM $12
        AND d.sender=$13 AND d.recipient=$14 AND d.topic=$15 AND d.expires>clock_timestamp()
        """;

    private const string DeliveryColumns="""
        d.message_id,d.operation,d.parent_id,d.sender,d.recipient,d.topic,d.reading_revision,
        d.status,d.attempt,d.started,d.completed,d.expires
        """;

    // The short head lock serializes the per-review admission cap and protects
    // consent from changes during delivery. Keep the final clock predicates in
    // SQL too, since the worker might have waited to acquire this lock.
    private static readonly string BeginDeliverySql=$"""
        WITH active AS MATERIALIZED (
            SELECT q.expires FROM numa_reader.reading_review_work q
            {ReviewAuthority}
              AND {MatchingReview}
        ), claimed AS (
            INSERT INTO numa_reader.reading_agent_deliveries AS d
                (reading_id,reading_revision,digest,operation,message_id,parent_id,sender,recipient,topic,
                 attempt,lease,status,expires)
            SELECT $2,$3,$4,$5,$11,$12,$13,$14,$15,$10,$9,'Pending',expires FROM active
            WHERE EXISTS (SELECT 1 FROM numa_reader.reading_agent_deliveries
                          WHERE reading_id=$2 AND message_id=$11)
               OR (SELECT count(*) FROM numa_reader.reading_agent_deliveries
                   WHERE reading_id=$2 AND reading_revision=$3 AND operation=$5)<{StagesPerReview}
            ON CONFLICT (reading_id,message_id) DO UPDATE SET lease=$9,attempt=$10
            WHERE {SameDelivery} AND d.status='Pending' AND d.attempt<$10 AND d.lease<>$9
            RETURNING {DeliveryColumns},d.checkpoint
        ), trimmed AS (
            DELETE FROM numa_reader.reading_agent_deliveries d
            WHERE d.reading_id=$2 AND d.message_id IN (
                SELECT message_id FROM numa_reader.reading_agent_deliveries
                WHERE reading_id=$2 ORDER BY reading_revision DESC,started DESC,message_id
                OFFSET {DeliveryHistory-1}
            ) AND EXISTS (SELECT 1 FROM claimed)
        )
        SELECT * FROM claimed
        UNION ALL
        SELECT {DeliveryColumns},d.checkpoint
        FROM numa_reader.reading_agent_deliveries d CROSS JOIN active
        WHERE {SameDelivery} AND d.status='Completed' AND d.checkpoint IS NOT NULL
        """;

    private const string CompleteDeliverySql=$"""
        UPDATE numa_reader.reading_agent_deliveries d SET status='Completed',completed=clock_timestamp(),
            checkpoint=$16,result_id=$17
        WHERE {SameDelivery} AND d.lease=$9 AND d.attempt=$10 AND d.status='Pending'
          AND EXISTS ({ActiveReviewHead})
        """;

    private static AgentDelivery ReadDelivery(NpgsqlDataReader reader,bool includeCheckpoint)
    {
        Guid operation=reader.GetGuid(1);
        var message=new AgentEnvelope(reader.GetGuid(0),operation,reader.IsDBNull(2)?null:reader.GetGuid(2),
            reader.GetString(3),reader.GetString(4),reader.GetString(5));
        return new(message,reader.GetInt32(6),operation,reader.GetString(7),reader.GetInt32(8),
            reader.GetFieldValue<DateTimeOffset>(9),reader.IsDBNull(10)?null:reader.GetFieldValue<DateTimeOffset>(10),
            reader.GetFieldValue<DateTimeOffset>(11),includeCheckpoint && !reader.IsDBNull(12)
                ? reader.GetFieldValue<byte[]>(12) : null);
    }

    public async Task<AgentDelivery?> BeginDeliveryAsync(ReviewLease lease,AgentEnvelope message,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!CanDeliver(lease,message)) return null;
        await using var connection=await OpenAsync(token);
        await using var tx=await connection.BeginTransactionAsync(token);
        if (!await TryLockReviewAsync(connection,tx,lease,token)) return null;
        await using var command=new NpgsqlCommand(BeginDeliverySql,connection,tx);
        BindDelivery(command,lease,message);
        AgentDelivery? delivery;
        await using (var reader=await command.ExecuteReaderAsync(token))
            delivery=await reader.ReadAsync(token) ? ReadDelivery(reader,true) : null;
        await tx.CommitAsync(token);
        return delivery;
    }

    public async Task<bool> CompleteDeliveryAsync(ReviewLease lease,AgentEnvelope message,byte[] checkpoint,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!CanDeliver(lease,message) || checkpoint is not {Length:>0 and <=IAgentDeliveryStore.MaxCheckpointBytes})
            return false;
        await using var connection=await OpenAsync(token);
        await using var tx=await connection.BeginTransactionAsync(token);
        if (!await TryLockReviewAsync(connection,tx,lease,token)) return false;
        await using var command=new NpgsqlCommand(CompleteDeliverySql,connection,tx);
        BindDelivery(command,lease,message);
        command.Parameters.AddWithValue(checkpoint);
        command.Parameters.AddWithValue(Guid.NewGuid());
        bool recorded=await command.ExecuteNonQueryAsync(token)==1;
        await tx.CommitAsync(token);
        return recorded;
    }

    public async Task<IReadOnlyList<AgentDelivery>> DeliveriesAsync(string owner,Guid readingId,string digest,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (ReviewMode==null || string.IsNullOrWhiteSpace(owner) || readingId==Guid.Empty ||
            digest is not {Length:>0 and <=128}) return [];
        await using var connection=await OpenAsync(token);
        if (!await ReviewReadyAsync(connection,token)) return [];
        // Inspect only the bounded receipt projection, never the serialized
        // reply. Access follows the current owner's reading and edition.
        var sql=$"""
            SELECT d.message_id,d.operation,d.parent_id,d.sender,d.recipient,d.topic,d.reading_revision,
                CASE WHEN d.status<>'Pending' THEN d.status
                     WHEN d.expires<=statement_timestamp() THEN 'Expired'
                     WHEN d.reading_revision<>r.revision THEN 'Cancelled'
                     WHEN q.attempt=3 AND q.due<=statement_timestamp() THEN 'Failed'
                     ELSE d.status END,
                d.attempt,d.started,d.completed,d.expires
            FROM numa_reader.readings r JOIN numa_reader.reading_agent_deliveries d ON d.reading_id=r.id
            LEFT JOIN numa_reader.reading_review_work q ON q.reading_id=d.reading_id
              AND q.reading_revision=d.reading_revision AND q.operation=d.operation
            WHERE {OwnedReading} AND d.digest=$3 AND $3=CASE
                WHEN jsonb_typeof(r.save_json)='object' THEN r.save_json->>'editionDigest'
                WHEN r.save_json->>0='2' THEN r.save_json->1->>'editionDigest' END
            ORDER BY d.reading_revision DESC,d.started DESC,d.message_id LIMIT {DeliveryHistory}
            """;
        await using var command=new NpgsqlCommand(sql,connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(readingId);
        command.Parameters.AddWithValue(digest);
        var results=new List<AgentDelivery>();
        await using var reader=await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) results.Add(ReadDelivery(reader,false));
        return results;
    }
}
