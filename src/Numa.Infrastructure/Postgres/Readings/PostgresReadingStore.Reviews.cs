using Npgsql;

namespace Numa.Web.Services;

// One local review per saved reading head. The parent row supplies ownership,
// authorisation and the only copy of the story. A model alias is a routing
// constraint. It cannot grant consent to a hosted model.
public sealed partial class PostgresReadingStore : IAtomicReviewStore
{
    private bool reviewTableReady;
    // Match the service registration for the lifetime of this store.
    private ReviewWorkers? ReviewMode { get; }
    private const int ReviewLimit=512, OwnerReviewLimit=8;
    private const string ReviewLayout="""
        SELECT CASE WHEN t.oid IS NULL AND i.oid IS NULL AND d.oid IS NULL THEN 0
                    WHEN t.relkind='r' AND t.relpersistence='p' AND t.relowner=role.oid
                     AND i.relkind='i' AND i.relpersistence='p' AND i.relowner=role.oid
                     AND x.indisvalid AND x.indisready AND x.indrelid=t.oid
                    THEN CASE WHEN d.oid IS NULL THEN 2
                              WHEN d.relkind='r' AND d.relpersistence='p' AND d.relowner=role.oid THEN 1
                              ELSE -1 END ELSE -1 END
        FROM pg_catalog.pg_roles role
        JOIN pg_catalog.pg_namespace n ON n.nspname='numa_reader'
        LEFT JOIN pg_catalog.pg_class t ON t.relnamespace=n.oid AND t.relname='reading_review_work'
        LEFT JOIN pg_catalog.pg_class i ON i.relnamespace=n.oid AND i.relname='reading_review_due'
        LEFT JOIN pg_catalog.pg_class d ON d.relnamespace=n.oid AND d.relname='reading_agent_deliveries'
        LEFT JOIN pg_catalog.pg_index x ON x.indexrelid=i.oid
        WHERE role.rolname=current_user
        """;
    private const string ReviewSchema="""
        CREATE TABLE numa_reader.reading_review_work (
            reading_id uuid PRIMARY KEY REFERENCES numa_reader.readings(id) ON DELETE CASCADE,
            reading_revision integer NOT NULL CHECK (reading_revision>=0),
            digest text NOT NULL CHECK (length(digest) BETWEEN 1 AND 128),
            operation uuid NOT NULL,
            account_version integer NOT NULL CHECK (account_version>=0),
            work integer NOT NULL CHECK (work BETWEEN 1 AND 15 AND (work & 6)<>6),
            model text NOT NULL CHECK (length(model) BETWEEN 1 AND 256),
            attempt integer NOT NULL DEFAULT 0 CHECK (attempt BETWEEN 0 AND 3),
            lease uuid, due timestamptz DEFAULT statement_timestamp(),
            expires timestamptz NOT NULL DEFAULT statement_timestamp()+interval '30 minutes',
            CHECK (lease IS NULL OR (attempt>0 AND due IS NOT NULL))
        );
        CREATE INDEX reading_review_due ON numa_reader.reading_review_work(model,due,reading_id)
            WHERE due IS NOT NULL;
        """;

    // Polling a fresh worker must never install the queue. Only a verified
    // offer on an explicitly enabled host can create these objects.
    private async Task<bool> ReviewReadyAsync(NpgsqlConnection connection,CancellationToken token,
        NpgsqlTransaction? transaction=null)
    {
        if (Volatile.Read(ref reviewTableReady)) return true;
        await using var check=new NpgsqlCommand(ReviewLayout,connection,transaction);
        var result=await check.ExecuteScalarAsync(token);
        if (result is 0) return false;
        if (result is 2)
        {
            // Upgrade an existing queue without touching pending operations.
            // A claim on a restarted host may arrive before the first new offer.
            await using var upgrade=transaction==null ? await connection.BeginTransactionAsync(token) : null;
            var tx=transaction??upgrade!;
            await LockReviewAdmissionAsync(connection,tx,token);
            await using var create=new NpgsqlCommand(DeliverySchema,connection,tx);
            await create.ExecuteNonQueryAsync(token);
            await using var verify=new NpgsqlCommand(ReviewLayout,connection,tx);
            result=await verify.ExecuteScalarAsync(token);
            if (upgrade!=null) await upgrade.CommitAsync(token);
        }
        if (result is not 1) throw new InvalidOperationException("Unexpected review queue table or index ownership.");
        if (transaction==null) Volatile.Write(ref reviewTableReady,true);
        return true;
    }

    private static bool ValidReviewKey(ReviewKey key)=>key.ReadingId!=Guid.Empty && key.Revision>=0 &&
        !string.IsNullOrWhiteSpace(key.Owner) && key.Digest is {Length:>0 and <=128} &&
        key.Operation!=Guid.Empty;
    private static bool ValidReviewModel(string model)=>model is {Length:>0 and <=256} &&
        !string.IsNullOrWhiteSpace(model) && !model.Any(char.IsControl) && !model.Contains("://",StringComparison.Ordinal);
    private static bool ValidReview(ReviewRequest request)=>ValidReviewKey(request.Key) &&
        request.AccountVersion>=0 && request.Work is >0 and <=15 && (request.Work & 6)!=6 && ValidReviewModel(request.Model);

    private static void BindReviewKey(NpgsqlCommand command,ReviewKey key)
    {
        command.Parameters.AddWithValue(key.Owner);
        command.Parameters.AddWithValue(key.ReadingId);
        command.Parameters.AddWithValue(key.Revision);
        command.Parameters.AddWithValue(key.Digest);
        command.Parameters.AddWithValue(key.Operation);
    }

    private static void BindReview(NpgsqlCommand command,ReviewRequest request)
    {
        BindReviewKey(command,request.Key);
        command.Parameters.AddWithValue(request.AccountVersion);
        command.Parameters.AddWithValue(request.Work);
        command.Parameters.AddWithValue(request.Model);
    }

    private static void BindReviewLease(NpgsqlCommand command,ReviewLease lease)
    {
        BindReview(command,lease.Request);
        command.Parameters.AddWithValue(lease.LeaseId);
        command.Parameters.AddWithValue(lease.Attempt);
    }

    // Recheck the account version, publication and exact submission against
    // both supported journal formats. Only the local, fully dynamic settings
    // on that head can authorize each of the requested specialist bits.
    private const string ReviewAuthority="""
        JOIN numa_reader.readings r ON r.id=q.reading_id AND r.revision=q.reading_revision
        JOIN numa_reader.accounts a ON a.id=r.owner AND a.password_version=q.account_version
        CROSS JOIN LATERAL (VALUES (
            CASE WHEN jsonb_typeof(r.save_json)='object' THEN r.save_json
                 WHEN jsonb_typeof(r.save_json)='array' AND r.save_json->>0='2' THEN r.save_json->1 END
        )) AS h(head)
        WHERE numa_reader.can_read_upload(r.owner,r.book_id,true)
          AND h.head->>'editionDigest'=q.digest AND h.head->'lastSubmission'->>'id'=q.operation::text
          AND h.head->>'reviewedOperation' IS NULL
          AND h.head->'generation'->>'model'='local' AND h.head->'generation'->>'mode'='2'
          AND ((q.work & 1)=0 OR h.head->'generation'->>'reviewMemories'='true')
          AND ((q.work & 6)=0 OR h.head->'generation'->>'reviewProfiles'='true')
          AND ((q.work & 8)=0 OR h.head->'generation'->>'characterJournal'='true')
        """;
    private const string ReviewOfferHead=$"""
        SELECT 1 FROM (VALUES ($2::uuid,$3::int,$4::text,$5::uuid,$6::int,$7::int,$8::text))
            AS q(reading_id,reading_revision,digest,operation,account_version,work,model)
        {ReviewAuthority}
          AND r.owner=$1 FOR NO KEY UPDATE OF r FOR SHARE OF a
        """;
    private static readonly string ReviewOfferSql=$"""
        INSERT INTO numa_reader.reading_review_work
            (reading_id,reading_revision,digest,operation,account_version,work,model)
        SELECT $2,$3,$4,$5,$6,$7,$8
        FROM numa_reader.reading_review_work q JOIN numa_reader.readings r ON r.id=q.reading_id
        WHERE q.due IS NOT NULL AND q.expires>statement_timestamp()
            AND (q.attempt<3 OR q.lease IS NOT NULL AND q.due>statement_timestamp())
        HAVING count(*)<{ReviewLimit}
           AND count(*) FILTER (WHERE r.owner=$1 AND q.due IS NOT NULL)<{OwnerReviewLimit}
        ON CONFLICT (reading_id) DO NOTHING
        """;
    private static readonly string ReviewPrune=RetireDeliveries("""
        UPDATE numa_reader.reading_review_work q
        SET lease=NULL,due=NULL
        WHERE q.attempt=3 AND q.due<=statement_timestamp() AND q.lease IS NOT NULL
        ""","Failed")+";"+RetireDeliveries("""
        DELETE FROM numa_reader.reading_review_work q
        WHERE q.expires<=statement_timestamp() OR NOT EXISTS (
            SELECT 1 FROM numa_reader.readings r
            WHERE r.id=q.reading_id AND r.revision=q.reading_revision)
        ""","Expired");

    public async Task<bool> OfferAsync(ReviewRequest request,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (ReviewMode==null || !ValidReview(request)) return false;
        await using var connection=await OpenAsync(token);
        await EnsureAccountsAsync(connection,token);
        await using var tx=await connection.BeginTransactionAsync(token);
        await LockReviewAdmissionAsync(connection,tx,token);
        var accepted=await OfferInTransactionAsync(connection,tx,request,token);
        await tx.CommitAsync(token);
        if (accepted) Volatile.Write(ref reviewTableReady,true);
        return accepted;
    }

    private static async Task LockReviewAdmissionAsync(NpgsqlConnection connection,NpgsqlTransaction tx,
        CancellationToken token)
    {
        // Serialize the short admission check across hosts. No lock is held
        // during inference. Acquire reading locks before touching work rows.
        await using var guard=new NpgsqlCommand("""
            SELECT pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('numa_reader.reading_review_work.v1',0))
            """,connection,tx);
        await guard.ExecuteNonQueryAsync(token);
    }

    private async Task<bool> OfferInTransactionAsync(NpgsqlConnection connection,NpgsqlTransaction tx,
        ReviewRequest request,CancellationToken token)
    {
        await using var head=new NpgsqlCommand(ReviewOfferHead,connection,tx);
        BindReview(head,request);
        if (await head.ExecuteScalarAsync(token) is not 1) return false;
        if (!await ReviewReadyAsync(connection,token,tx))
        {
            await using var create=new NpgsqlCommand(ReviewSchema+DeliverySchema,connection,tx);
            await create.ExecuteNonQueryAsync(token);
        }
        await using var prune=new NpgsqlCommand(ReviewPrune,connection,tx);
        await prune.ExecuteNonQueryAsync(token);
        await using var enqueue=new NpgsqlCommand(ReviewOfferSql,connection,tx);
        BindReview(enqueue,request);
        return await enqueue.ExecuteNonQueryAsync(token)==1;
    }

    public Task<(StoredRun Row,bool Enqueued)> WriteWithReviewAsync(string owner,PublishedBook book,
        SavedRun save,int expected,ReviewRequest request,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        if (ReviewMode==null || !ValidReview(request) || request.Key.Owner!=owner ||
            request.Key.ReadingId!=save.State.Id || request.Key.Revision!=checked(expected+1) ||
            request.Key.Digest!=save.EditionDigest || save.LastSubmission?.Id!=request.Key.Operation ||
            save.ReviewFence!=null || save.ReviewedOperation!=null ||
            save.Generation is not {Model:ReadingModelOption.LocalId,Mode:GenerationMode.FullyDynamic})
            throw new InvalidOperationException("The local review does not match the new reading head.");
        return WriteHeadAsync(owner,book,save,expected,request,token);
    }

    private const string ClaimReviewSql=$"""
        WITH ready AS MATERIALIZED (
            SELECT q.reading_id,r.owner
            FROM numa_reader.reading_review_work q
            {ReviewAuthority}
              AND q.model=$1 AND q.due<=statement_timestamp() AND q.attempt<3
              AND q.expires>statement_timestamp()+interval '150 seconds'
        """;
    private const string ClaimOneReview="""
              AND r.owner=$3 AND q.reading_id=$4 AND q.reading_revision=$5 AND q.digest=$6 AND q.operation=$7
        """;
    private const string LeaseReviewSql="""
            ORDER BY q.due,q.reading_id LIMIT 1 FOR UPDATE OF q SKIP LOCKED
        )
        UPDATE numa_reader.reading_review_work q SET
            attempt=q.attempt+1,lease=$2,due=clock_timestamp()+interval '150 seconds'
        FROM ready WHERE q.reading_id=ready.reading_id
        RETURNING ready.owner,q.reading_id,q.reading_revision,q.digest,q.operation,q.account_version,q.work,q.attempt
        """;

    public async Task<ReviewLease?> ClaimAsync(string model,ReviewKey? key,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (ReviewMode is not {SubmitOnly:false} || !ValidReviewModel(model) ||
            key!=null && !ValidReviewKey(key)) return null;
        await using var connection=await OpenAsync(token);
        if (!await ReviewReadyAsync(connection,token)) return null;
        if (key==null)
        {
            // Idle polling also retires stale heads and completed markers.
            await using var prune=new NpgsqlCommand(ReviewPrune,connection);
            await prune.ExecuteNonQueryAsync(token);
        }
        var sql=ClaimReviewSql+"\n"+(key!=null ? ClaimOneReview : "")+"\n"+LeaseReviewSql;
        await using var command=new NpgsqlCommand(sql,connection);
        var id=Guid.NewGuid();
        command.Parameters.AddWithValue(model);
        command.Parameters.AddWithValue(id);
        if (key!=null) BindReviewKey(command,key);
        await using var reader=await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) return null;
        var actual=new ReviewKey(reader.GetString(0),reader.GetGuid(1),reader.GetInt32(2),reader.GetString(3),reader.GetGuid(4));
        return new(new(actual,reader.GetInt32(5),reader.GetInt32(6),model),id,reader.GetInt32(7));
    }

    private const string MatchingReview="""
        r.owner=$1 AND q.reading_id=$2 AND q.reading_revision=$3 AND q.digest=$4 AND q.operation=$5
        AND q.account_version=$6 AND q.work=$7 AND q.model=$8 AND q.lease=$9 AND q.attempt=$10
        AND q.due>clock_timestamp() AND q.expires>clock_timestamp()
        """;
    private const string ActiveReviewHead=$"""
        SELECT q.reading_id FROM numa_reader.reading_review_work q
        {ReviewAuthority}
          AND {MatchingReview}
        """;
    // The initial lease covers a legacy worker. The new worker's existing
    // one-second authority check switches to renewable liveness, without
    // rewriting the row on every check. No heartbeat revives an expired claim.
    private const string ActiveReviewSql=$"""
        WITH active AS MATERIALIZED ({ActiveReviewHead} FOR UPDATE OF q), renewed AS (
            UPDATE numa_reader.reading_review_work q SET due=least(q.expires,clock_timestamp()+interval '30 seconds')
            FROM active WHERE q.reading_id=active.reading_id AND q.lease=$9 AND q.due>clock_timestamp()
            AND (q.due>statement_timestamp()+interval '30 seconds' OR q.due<statement_timestamp()+interval '20 seconds')
        )
        SELECT 1 FROM active
        """;
    private static bool ValidLease(ReviewLease lease)=>ValidReview(lease.Request) &&
        lease.LeaseId!=Guid.Empty && lease.Attempt is >=1 and <=3;

    public async Task<bool> ActiveAsync(ReviewLease lease,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (ReviewMode is not {SubmitOnly:false} || !ValidLease(lease)) return false;
        await using var connection=await OpenAsync(token);
        if (!await ReviewReadyAsync(connection,token)) return false;
        await using var command=new NpgsqlCommand(ActiveReviewSql,connection);
        BindReviewLease(command,lease);
        return await command.ExecuteScalarAsync(token) is 1;
    }

    public async Task FinishAsync(ReviewLease lease,bool retry,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (ReviewMode is not {SubmitOnly:false} || !ValidLease(lease)) return;
        await using var connection=await OpenAsync(token);
        if (!await ReviewReadyAsync(connection,token)) return;
        // A terminal marker blocks another offer on the same head until
        // expiry. An old worker can never finish or extend a newer lease.
        var sql=RetireDeliveries($"""
            UPDATE numa_reader.reading_review_work q
            SET lease=NULL,due=CASE WHEN $11 AND q.attempt<3
                THEN clock_timestamp()+q.attempt*interval '5 seconds' END
            FROM numa_reader.readings r
            WHERE r.id=q.reading_id AND r.revision=q.reading_revision AND {MatchingReview}
            ""","Failed",onlyTerminal:true);
        await using var command=new NpgsqlCommand(sql,connection);
        BindReviewLease(command,lease);
        command.Parameters.AddWithValue(retry);
        await command.ExecuteNonQueryAsync(token);
    }

    public async Task WithdrawAsync(string owner,Guid readingId,int revision,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (ReviewMode==null) return;
        await using var connection=await OpenAsync(token);
        if (!await ReviewReadyAsync(connection,token)) return;
        var sql=RetireDeliveries("""
            UPDATE numa_reader.reading_review_work q SET lease=NULL,due=NULL
            FROM numa_reader.readings r WHERE q.reading_id=r.id AND r.owner=$1
                AND q.reading_id=$2 AND q.reading_revision<=$3 AND q.due IS NOT NULL
            ""","Cancelled");
        await using var command=new NpgsqlCommand(sql,connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(readingId);
        command.Parameters.AddWithValue(revision);
        await command.ExecuteNonQueryAsync(token);
    }

    public async Task<string?> StatusAsync(string owner,Guid readingId,int revision,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (ReviewMode==null) return null;
        await using var connection=await OpenAsync(token);
        if (!await ReviewReadyAsync(connection,token)) return null;
        const string sql=$"""
            SELECT CASE WHEN q.lease IS NOT NULL AND q.due>statement_timestamp() THEN 'Running'
                        WHEN q.attempt>0 THEN 'Retrying' ELSE 'Queued' END
            FROM numa_reader.reading_review_work q
            {ReviewAuthority}
              AND r.owner=$1 AND q.reading_id=$2 AND q.reading_revision=$3 AND q.due IS NOT NULL
              AND q.expires>statement_timestamp() AND (
                q.lease IS NOT NULL AND q.due>statement_timestamp() OR
                q.attempt<3 AND q.expires>statement_timestamp()+interval '150 seconds')
            """;
        await using var command=new NpgsqlCommand(sql,connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(readingId);
        command.Parameters.AddWithValue(revision);
        return await command.ExecuteScalarAsync(token) as string;
    }

    private static InvalidOperationException LostReview() =>
        new("The background review no longer owns this reading revision.");

    private void CheckReviewWrite(ReviewLease lease,string owner,SavedRun save,int? expected)
    {
        var key=lease.Request.Key;
        if (ReviewMode is not {SubmitOnly:false} || !ValidLease(lease) || owner!=key.Owner ||
            expected!=key.Revision || save.State.Id!=key.ReadingId || save.EditionDigest!=key.Digest ||
            save.LastSubmission?.Id!=key.Operation ||
            save.Generation is not {Model:ReadingModelOption.LocalId,Mode:GenerationMode.FullyDynamic})
            throw LostReview();
    }

    private async Task LockReviewAsync(NpgsqlConnection connection,NpgsqlTransaction tx,ReviewLease lease,
        CancellationToken token)
    {
        if (!await TryLockReviewAsync(connection,tx,lease,token)) throw LostReview();
    }

    private async Task<bool> TryLockReviewAsync(NpgsqlConnection connection,NpgsqlTransaction tx,ReviewLease lease,
        CancellationToken token)
    {
        if (!await ReviewReadyAsync(connection,token,tx)) return false;
        // The normal optimistic head write still performs all of its checks.
        // Lock the account and reading before the lease to match admission.
        const string sql=ActiveReviewHead+" FOR NO KEY UPDATE OF r FOR SHARE OF a FOR UPDATE OF q";
        await using var command=new NpgsqlCommand(sql,connection,tx);
        BindReviewLease(command,lease);
        return await command.ExecuteScalarAsync(token) is Guid;
    }

    private static async Task ConsumeReviewAsync(NpgsqlConnection connection,NpgsqlTransaction tx,ReviewLease lease,
        CancellationToken token)
    {
        // Verify the live clock again after the update. If waiting for a row
        // took us past expiry, the entire reading and journal write rolls back.
        var sql=RetireDeliveries($"""
            DELETE FROM numa_reader.reading_review_work q
            USING numa_reader.readings r WHERE r.id=q.reading_id AND r.revision=q.reading_revision+1
              AND {MatchingReview}
            ""","Failed");
        await using var command=new NpgsqlCommand(sql,connection,tx);
        BindReviewLease(command,lease);
        if (await command.ExecuteScalarAsync(token) is not 1) throw LostReview();
    }
}
