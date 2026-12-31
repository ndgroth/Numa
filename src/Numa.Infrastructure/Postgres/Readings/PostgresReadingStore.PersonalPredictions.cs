using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IPersonalPredictionStore
{
    private volatile bool personalPredictionsReady;

    private async Task EnsurePersonalPredictionsAsync(NpgsqlConnection connection,CancellationToken token)
    {
        await EnsureAccountsAsync(connection,token);
        if (personalPredictionsReady) return;
        await using var tx=await connection.BeginTransactionAsync(token);
        await using var guard=new NpgsqlCommand("""
            SELECT pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('numa_reader.reading_prediction_models.v1',0))
            """,connection,tx);
        await guard.ExecuteNonQueryAsync(token);
        await using var schema=new NpgsqlCommand($"""
            DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM pg_catalog.pg_class c
                    WHERE c.oid=pg_catalog.to_regclass('numa_reader.reading_prediction_models')
                      AND (c.relkind<>'r' OR c.relpersistence<>'p' OR
                           c.relowner<>(SELECT oid FROM pg_catalog.pg_roles WHERE rolname=current_user)))
                THEN RAISE EXCEPTION 'Unexpected reading prediction table ownership or type'; END IF;
            END $$;
            CREATE TABLE IF NOT EXISTS numa_reader.reading_prediction_models (
                reading_id uuid PRIMARY KEY REFERENCES numa_reader.readings(id) ON DELETE CASCADE,
                revision integer NOT NULL CHECK (revision>=0),
                model bytea NOT NULL CHECK (octet_length(model) BETWEEN 1 AND {IPersonalPredictionStore.MaxModelBytes})
            )
            """,connection,tx);
        await schema.ExecuteNonQueryAsync(token);
        await tx.CommitAsync(token);
        personalPredictionsReady=true;
    }

    // Both layers come from one snapshot. Deriving ownership from the parent
    // handles guest conversion, revocation and deletion without another copy.
    public async Task<StoredPersonalPredictions?> PersonalPredictionsAsync(string owner,Guid readingId,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(owner) || readingId==Guid.Empty) return null;
        await using var connection=await OpenAsync(token);
        await EnsurePersonalPredictionsAsync(connection,token);
        await using var command=new NpgsqlCommand($"""
            SELECT coalesce(current_model.revision,-1),current_model.model,
                   ARRAY(SELECT m.model FROM numa_reader.readings other
                         JOIN numa_reader.reading_prediction_models m ON m.reading_id=other.id
                         WHERE other.owner=r.owner AND other.id<>r.id
                           AND numa_reader.can_read_upload(other.owner,other.book_id,true)
                         ORDER BY other.updated DESC,other.id LIMIT {IPersonalPredictionStore.MaxOtherReadings})
            FROM numa_reader.readings r
            LEFT JOIN numa_reader.reading_prediction_models current_model ON current_model.reading_id=r.id
            WHERE {OwnedReading}
            """,connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(readingId);
        await using var reader=await command.ExecuteReaderAsync(token);
        return await reader.ReadAsync(token)
            ? new(reader.GetInt32(0),reader.IsDBNull(1) ? null : reader.GetFieldValue<byte[]>(1),
                reader.GetFieldValue<byte[][]>(2))
            : null;
    }

    // Learning can lag a committed turn. Hold the parent through this statement
    // so ownership cannot change between authorization and compare-and-set.
    private const string PredictionTarget=$"""
        WITH target AS (
            SELECT r.id FROM numa_reader.readings r
            WHERE {OwnedReading} AND r.revision>=$3 FOR SHARE
        )

        """;
    private const string InsertPrediction=PredictionTarget+"""
        INSERT INTO numa_reader.reading_prediction_models(reading_id,revision,model)
        SELECT id,$3,$4 FROM target ON CONFLICT (reading_id) DO NOTHING
        """;
    private const string UpdatePrediction=PredictionTarget+"""
        UPDATE numa_reader.reading_prediction_models m SET revision=$3,model=$4
        FROM target t WHERE m.reading_id=t.id AND m.revision=$5
        """;

    public async Task<bool> SavePersonalPredictionsAsync(string owner,Guid readingId,int revision,
        int expectedRevision,byte[] model,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(owner) || readingId==Guid.Empty || expectedRevision < -1 ||
            revision<=expectedRevision || model is not {Length:>0 and <=IPersonalPredictionStore.MaxModelBytes})
            return false;
        await using var connection=await OpenAsync(token);
        await EnsurePersonalPredictionsAsync(connection,token);
        await using var command=new NpgsqlCommand(expectedRevision<0 ? InsertPrediction : UpdatePrediction,connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(readingId);
        command.Parameters.AddWithValue(revision);
        command.Parameters.AddWithValue(model);
        if (expectedRevision>=0) command.Parameters.AddWithValue(expectedRevision);
        return await command.ExecuteNonQueryAsync(token)==1;
    }
}
