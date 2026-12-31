using Npgsql;
using NpgsqlTypes;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IAiCreditStore, IHostedRequestStore
{
    public async Task<IAsyncDisposable?> TryLockAiOperationAsync(string owner, Guid operation)
    {
        OperationLease lease;
        try { lease = await OpenOperationAsync(default); }
        catch (TimeoutException) { return null; }
        try
        {
            var connection = lease.Connection;
            var transaction = await connection.BeginTransactionAsync();
            await using var command = new NpgsqlCommand(
                "SELECT pg_catalog.pg_try_advisory_xact_lock(pg_catalog.hashtextextended('numa.ai-operation:' || $1 || ':' || $2::uuid::text,0))",
                connection,transaction);
            command.Parameters.AddWithValue(owner);
            command.Parameters.AddWithValue(operation);
            if (await command.ExecuteScalarAsync() is true) return lease;
        }
        catch
        {
            await lease.DisposeAsync();
            throw;
        }
        await lease.DisposeAsync();
        return null;
    }

    private static async Task EnsureAiCreditTablesAsync(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        await using var command = new NpgsqlCommand("""
            ALTER TABLE numa_reader.accounts ADD COLUMN IF NOT EXISTS ai_credit_cents bigint NOT NULL DEFAULT 0;
            ALTER TABLE numa_reader.accounts ADD COLUMN IF NOT EXISTS ai_credit_blocked boolean NOT NULL DEFAULT false;
            CREATE TABLE IF NOT EXISTS numa_reader.ai_credit_calls (
                id uuid PRIMARY KEY,
                owner text NOT NULL REFERENCES numa_reader.accounts(id) ON DELETE CASCADE,
                operation uuid NOT NULL,
                reserved_cents integer NOT NULL CHECK (reserved_cents > 0),
                charged_cents integer CHECK (charged_cents BETWEEN 0 AND reserved_cents),
                expires timestamptz NOT NULL DEFAULT now() + interval '10 minutes'
            );
            CREATE INDEX IF NOT EXISTS ai_credit_calls_holds ON numa_reader.ai_credit_calls(owner,expires)
                WHERE charged_cents IS NULL;
            CREATE INDEX IF NOT EXISTS ai_credit_calls_operation ON numa_reader.ai_credit_calls(owner,operation);
            ALTER TABLE numa_reader.ai_credit_calls ADD COLUMN IF NOT EXISTS reading_id uuid;
            CREATE INDEX IF NOT EXISTS ai_credit_calls_reading ON numa_reader.ai_credit_calls(owner,reading_id)
                WHERE reading_id IS NOT NULL;
            ALTER TABLE numa_reader.ai_credit_calls ADD COLUMN IF NOT EXISTS generation_id text;
            ALTER TABLE numa_reader.ai_credit_calls ADD COLUMN IF NOT EXISTS provider_cost_usd numeric;
            CREATE INDEX IF NOT EXISTS ai_credit_calls_generation ON numa_reader.ai_credit_calls(generation_id)
                WHERE generation_id IS NOT NULL;
            CREATE TABLE IF NOT EXISTS numa_reader.ai_credit_payment_blocks (
                payment_intent text PRIMARY KEY
            );
            ALTER TABLE numa_reader.ai_credit_payment_blocks ADD COLUMN IF NOT EXISTS refunded_cents bigint NOT NULL DEFAULT 0;
            ALTER TABLE numa_reader.ai_credit_payment_blocks ADD COLUMN IF NOT EXISTS disputed boolean NOT NULL DEFAULT false;
            """, connection, transaction);
        await command.ExecuteNonQueryAsync();
    }

    // A provider can charge for a draft or review even if the story turn never commits.
    // Keep the display and the reservation check on the same ledger and include active holds.
    private const string ReadingSpendSql = """
        SELECT coalesce(sum(coalesce(charged_cents,reserved_cents)),0)
        FROM numa_reader.ai_credit_calls
        WHERE owner=$1 AND reading_id=$2 AND (charged_cents IS NOT NULL OR expires>statement_timestamp())
        """;

    public async Task<long> ReadingSpendAsync(string owner, Guid readingId, CancellationToken token = default)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var command = new NpgsqlCommand(ReadingSpendSql, connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(readingId);
        return (long)(await command.ExecuteScalarAsync(token))!;
    }

    public async Task<long> AvailableAiCreditsAsync(string owner, CancellationToken token = default)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection);
        await using var command = new NpgsqlCommand("""
            SELECT CASE WHEN a.ai_credit_blocked THEN 0 ELSE greatest(0,a.ai_credit_cents-coalesce((
                SELECT sum(c.reserved_cents) FROM numa_reader.ai_credit_calls c
                WHERE c.owner=a.id AND c.charged_cents IS NULL AND c.expires>now()),0)) END
            FROM numa_reader.accounts a WHERE a.id=$1
            """, connection);
        command.Parameters.AddWithValue(owner);
        return await command.ExecuteScalarAsync(token) is long cents ? cents : 0;
    }

    public async Task<CheckoutOrder?> PrepareCreditCheckoutAsync(string buyer, int cents, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var command = new NpgsqlCommand($"""
            INSERT INTO numa_reader.checkout_orders(id,buyer,book_id,title,amount_cents,currency,numa_cents,ai_credit_pack)
            SELECT $1,id,'ai-credit-' || $1::uuid::text,'Numa AI credits',$3,'EUR',$3,true FROM numa_reader.accounts
            WHERE id=$2 AND NOT ai_credit_blocked
            ON CONFLICT (buyer,amount_cents) WHERE ai_credit_pack AND status='pending' DO UPDATE SET buyer=excluded.buyer
            RETURNING {OrderColumns}
            """, connection);
        command.Parameters.AddWithValue(Guid.NewGuid());
        command.Parameters.AddWithValue(buyer);
        command.Parameters.AddWithValue(cents);
        return await ReadOrderAsync(command, token);
    }

    public async Task<string> RecordCreditCheckoutAsync(Guid order, string session, string status, string? paymentIntent, CancellationToken token)
    {
        if (status == "paid" && string.IsNullOrWhiteSpace(paymentIntent))
            throw new InvalidDataException("A paid credit pack must identify its payment.");
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        if (status == "paid") await LockCreditPaymentAsync(connection, transaction, paymentIntent!, token);
        await using var command = new NpgsqlCommand("""
            WITH recorded AS (
                UPDATE numa_reader.checkout_orders SET session_id=$2, status=$3,
                    confirmed=CASE WHEN $3='paid' THEN now() END, payment_intent=$4
                WHERE id=$1 AND ai_credit_pack AND status='pending' AND (session_id IS NULL OR session_id=$2)
                RETURNING buyer,status,amount_cents,payment_intent
            ), credited AS (
                UPDATE numa_reader.accounts a SET
                    ai_credit_cents=a.ai_credit_cents+r.amount_cents-least(r.amount_cents,coalesce(b.refunded_cents,0)),
                    ai_credit_blocked=a.ai_credit_blocked OR coalesce(b.disputed,false)
                FROM recorded r LEFT JOIN numa_reader.ai_credit_payment_blocks b ON b.payment_intent=r.payment_intent
                WHERE r.status='paid' AND r.buyer=a.id
            )
            SELECT status FROM recorded
            """, connection, transaction);
        command.Parameters.AddWithValue(order);
        command.Parameters.AddWithValue(session);
        command.Parameters.AddWithValue(status);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)paymentIntent ?? DBNull.Value);
        var result = await command.ExecuteScalarAsync(token) as string ??
            await ExistingCheckoutStatusAsync(connection, transaction, order, session, status, paymentIntent, true, token);
        await transaction.CommitAsync(token);
        return result;
    }

    public async Task RecordCreditReversalAsync(string paymentIntent, long refundedCents, bool disputed, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(refundedCents);
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await LockCreditPaymentAsync(connection, transaction, paymentIntent, token);
        await using var command = new NpgsqlCommand("""
            WITH reversal AS (
                INSERT INTO numa_reader.ai_credit_payment_blocks AS b(payment_intent,refunded_cents,disputed) VALUES($1,$2,$3)
                ON CONFLICT (payment_intent) DO UPDATE SET
                    refunded_cents=greatest(b.refunded_cents,excluded.refunded_cents), disputed=b.disputed OR excluded.disputed
                RETURNING refunded_cents,disputed
            )
            UPDATE numa_reader.accounts a SET
                ai_credit_cents=a.ai_credit_cents-least(o.amount_cents,r.refunded_cents)+
                    least(o.amount_cents,coalesce(b.refunded_cents,0)),
                ai_credit_blocked=a.ai_credit_blocked OR r.disputed
            FROM numa_reader.checkout_orders o CROSS JOIN reversal r
            LEFT JOIN numa_reader.ai_credit_payment_blocks b ON b.payment_intent=$1
            WHERE o.buyer=a.id AND o.ai_credit_pack AND o.payment_intent=$1 AND o.status='paid'
            """, connection, transaction);
        command.Parameters.AddWithValue(paymentIntent);
        command.Parameters.AddWithValue(refundedCents);
        command.Parameters.AddWithValue(disputed);
        await command.ExecuteNonQueryAsync(token);
        await transaction.CommitAsync(token);
    }

    private static async Task LockCreditPaymentAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string paymentIntent, CancellationToken token)
    {
        await using var command = new NpgsqlCommand(
            "SELECT pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('numa.ai-credit:' || $1,0))", connection, transaction);
        command.Parameters.AddWithValue(paymentIntent);
        await command.ExecuteNonQueryAsync(token);
    }

    public Task<Guid?> ReserveAiCreditsAsync(string owner, Guid operation, int maximumCents, int reservationCents,
        CancellationToken token) => ReserveAiCreditsAsync(new(owner, operation, maximumCents), reservationCents, token);

    public async Task<Guid?> ReserveAiCreditsAsync(AiCreditAccess.Authorization authorization, int reservationCents,
        CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(reservationCents);
        var id=Guid.NewGuid();
        return await ReserveCreditCallAsync(authorization,id,reservationCents,false,token)==HostedReservationStatus.Reserved
            ? id : null;
    }

    // The provider derives the ID inside its authorized reading operation.
    // A previous hold remains a dispatch fence even after expiry or a zero
    // settlement. The existing credit row is the only durable receipt.
    public Task<HostedReservationStatus> ReserveHostedOnceAsync(AiCreditAccess.Authorization authorization,
        Guid reservationId,int reservationCents,CancellationToken token) =>
        ReserveCreditCallAsync(authorization,reservationId,reservationCents,true,token);

    private const string CreditCallInsert=$"""
        INSERT INTO numa_reader.ai_credit_calls(id,owner,operation,reserved_cents,reading_id)
        SELECT $6,id,$3,$5,$2 FROM numa_reader.accounts a
        WHERE a.id=$1 AND NOT a.ai_credit_blocked AND a.ai_credit_cents >= $5 + coalesce((
            SELECT sum(c.reserved_cents) FROM numa_reader.ai_credit_calls c
            WHERE c.owner=a.id AND c.charged_cents IS NULL AND c.expires>statement_timestamp()),0)
          AND $4 >= $5 + coalesce((
            SELECT sum(coalesce(c.charged_cents,c.reserved_cents)) FROM numa_reader.ai_credit_calls c
            WHERE c.owner=a.id AND c.operation=$3 AND (c.charged_cents IS NOT NULL OR c.expires>statement_timestamp())),0)
          AND ($2 IS NULL OR $7 >= $5 + ({ReadingSpendSql}))
        """;
    private const string ReserveCreditCallSql=CreditCallInsert+"\nRETURNING id";
    private const string ReserveHostedCallSql=CreditCallInsert+"\n"+$"""
          AND ($2 IS NULL OR EXISTS (SELECT 1 FROM numa_reader.readings r WHERE {OwnedReading}))
        ON CONFLICT (id) DO NOTHING
        RETURNING id
        """;
    private const string ExistingHostedCallSql=$"""
        SELECT 1 FROM numa_reader.ai_credit_calls c
        WHERE c.owner=$1 AND c.reading_id IS NOT DISTINCT FROM $2::uuid AND c.operation=$3 AND c.id=$4
          AND ($2 IS NULL OR EXISTS (SELECT 1 FROM numa_reader.readings r WHERE {OwnedReading}))
        """;

    private async Task<HostedReservationStatus> ReserveCreditCallAsync(AiCreditAccess.Authorization authorization,
        Guid id,int reservationCents,bool once,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var (owner, operation, maximumCents, claim) = authorization;
        if (once && (id==Guid.Empty || operation==Guid.Empty || string.IsNullOrWhiteSpace(owner) ||
            claim.HasValue || reservationCents<=0)) return HostedReservationStatus.Declined;
        if (authorization.Model == ReadingModelOption.LocalId ||
            reservationCents > maximumCents || authorization.ReadingId == Guid.Empty ||
            authorization.ReadingId.HasValue != authorization.ReadingLimitCents.HasValue ||
            authorization.ReadingLimitCents is <= 0 || authorization.ReadingId.HasValue && claim.HasValue)
            return HostedReservationStatus.Declined;
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        if (!await LockAiCreditAccountAsync(connection, transaction, owner, token)) return HostedReservationStatus.Declined;
        if (claim is Guid key)
        {
            // Renew inside the reservation transaction. A competing claimant
            // that waited on this update must recheck the new expiration.
            await using var lease = new NpgsqlCommand($"""
                UPDATE numa_reader.personal_uploads SET worker_expires=statement_timestamp()+$4
                WHERE id=$1 AND {UploadClaimActive} AND owner=$3
                """, connection, transaction);
            lease.Parameters.AddWithValue(operation);
            lease.Parameters.AddWithValue(key);
            lease.Parameters.AddWithValue(owner);
            lease.Parameters.AddWithValue(UploadClaimDuration);
            if (await lease.ExecuteNonQueryAsync(token) != 1) throw new UploadClaimLostException();
        }

        // Check expiry at statement time after acquiring the account lock, as in settlement.
        await using var command = new NpgsqlCommand(once ? ReserveHostedCallSql : ReserveCreditCallSql, connection, transaction);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(NpgsqlDbType.Uuid, (object?)authorization.ReadingId ?? DBNull.Value);
        command.Parameters.AddWithValue(operation);
        command.Parameters.AddWithValue(maximumCents);
        command.Parameters.AddWithValue(reservationCents);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(NpgsqlDbType.Integer, (object?)authorization.ReadingLimitCents ?? DBNull.Value);
        var result = await command.ExecuteScalarAsync(token);
        var outcome=result is Guid inserted && inserted==id
            ? HostedReservationStatus.Reserved : HostedReservationStatus.Declined;
        if (once && outcome==HostedReservationStatus.Declined)
        {
            // Check the exact scope under the account lock. A reused ID from
            // another operation or owner reveals no receipt and cannot submit.
            await using var check=new NpgsqlCommand(ExistingHostedCallSql,connection,transaction);
            check.Parameters.AddWithValue(owner);
            check.Parameters.AddWithValue(NpgsqlDbType.Uuid,(object?)authorization.ReadingId ?? DBNull.Value);
            check.Parameters.AddWithValue(operation);
            check.Parameters.AddWithValue(id);
            if (await check.ExecuteScalarAsync(token) is 1) outcome=HostedReservationStatus.AlreadyRecorded;
        }
        await transaction.CommitAsync(token);
        return outcome;
    }

    // Reading totals include legacy reading-scoped calls. One-shot prompts
    // without a reading ID cannot be attributed and are deliberately absent.
    private const string ReconcileHostedSql=$"""
        SELECT (count(*) FILTER (WHERE c.charged_cents IS NOT NULL))::integer,
               (count(*) FILTER (WHERE c.charged_cents IS NULL AND c.expires>statement_timestamp()))::integer,
               (count(*) FILTER (WHERE c.charged_cents IS NULL AND c.expires<=statement_timestamp()))::integer,
               coalesce(sum(c.charged_cents),0)
        FROM numa_reader.ai_credit_calls c
        WHERE c.owner=$1 AND c.reading_id=$2
          AND EXISTS (SELECT 1 FROM numa_reader.readings r WHERE {OwnedReading})
        """;

    public async Task<HostedReconciliation> ReconcileHostedAsync(string owner,Guid readingId,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(owner) || readingId==Guid.Empty) return new(0,0,0,0);
        await using var connection=await OpenAsync(token);
        await EnsureAccountsAsync(connection,token);
        await using var command=new NpgsqlCommand(ReconcileHostedSql,connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(readingId);
        await using var reader=await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) throw new InvalidDataException("Unable to verify AI credit totals.");
        return new(reader.GetInt32(0),reader.GetInt32(1),reader.GetInt32(2),reader.GetInt64(3));
    }

    public async Task SettleAiCreditsAsync(Guid reservation, int chargedCents, string? generationId, decimal? providerCostUsd)
    {
        await using var connection = await OpenAsync();
        await EnsureAccountsAsync(connection);
        await using var find = new NpgsqlCommand("SELECT owner FROM numa_reader.ai_credit_calls WHERE id=$1",connection);
        find.Parameters.AddWithValue(reservation);
        if (await find.ExecuteScalarAsync() is not string owner)
            throw new AiCreditsException("The AI credit reservation is unavailable.");
        await using var transaction = await connection.BeginTransactionAsync();
        await SettleAiCreditsAsync(connection,transaction,owner,reservation,chargedCents,generationId,providerCostUsd,default);
        await transaction.CommitAsync();
    }

    private static async Task SettleAiCreditsAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string owner, Guid reservation, int chargedCents, string? generationId, decimal? providerCostUsd, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(chargedCents);
        if (!await LockAiCreditAccountAsync(connection,transaction,owner,token))
            throw new AiCreditsException("The AI credit reservation is unavailable.");

        await using var command = new NpgsqlCommand("""
            WITH settled AS (
                UPDATE numa_reader.ai_credit_calls SET charged_cents=$2,generation_id=$3,provider_cost_usd=$4
                WHERE id=$1 AND owner=$5 AND charged_cents IS NULL AND $2<=reserved_cents AND ($2=0 OR expires>statement_timestamp())
                RETURNING owner
            )
            UPDATE numa_reader.accounts SET ai_credit_cents=ai_credit_cents-$2
            WHERE id=(SELECT owner FROM settled);
            """, connection, transaction);
        command.Parameters.AddWithValue(reservation);
        command.Parameters.AddWithValue(chargedCents);
        command.Parameters.AddWithValue(NpgsqlDbType.Text,(object?)generationId ?? DBNull.Value);
        command.Parameters.AddWithValue(NpgsqlDbType.Numeric,(object?)providerCostUsd ?? DBNull.Value);
        command.Parameters.AddWithValue(owner);
        if (await command.ExecuteNonQueryAsync(token) == 0)
        {
            await using var existing = new NpgsqlCommand("SELECT charged_cents FROM numa_reader.ai_credit_calls WHERE id=$1 AND owner=$2", connection, transaction);
            existing.Parameters.AddWithValue(reservation);
            existing.Parameters.AddWithValue(owner);
            if (await existing.ExecuteScalarAsync(token) is not int previous || previous != chargedCents)
                throw new AiCreditsException("The AI credit reservation expired or could not be settled.");
        }
    }

    private static async Task<bool> LockAiCreditAccountAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string owner, CancellationToken token)
    {
        await using var command = new NpgsqlCommand("SELECT id FROM numa_reader.accounts WHERE id=$1 FOR UPDATE", connection, transaction);
        command.Parameters.AddWithValue(owner);
        return await command.ExecuteScalarAsync(token) is string;
    }
}
