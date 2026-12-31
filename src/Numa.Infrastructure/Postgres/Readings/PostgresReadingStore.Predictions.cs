using Npgsql;
using NpgsqlTypes;

namespace Numa.Web.Services;

// The global training window and published release have no links to people
// or readings. Private models use the separate reading-owned store.
public sealed partial class PostgresReadingStore : IPredictionStore, IFoleyExampleStore
{
    private volatile bool predictionsReady;
    internal const int PredictionVersions=8;
    private static readonly string PredictionSchemaSql=$"""
        CREATE TABLE numa_reader.prediction_models (
            id uuid PRIMARY KEY,
            previous uuid REFERENCES numa_reader.prediction_models(id) ON DELETE SET NULL,
            generation bigint UNIQUE NOT NULL CHECK (generation>0),
            package bytea NOT NULL CHECK (octet_length(package) BETWEEN 1 AND {IPredictionStore.MaxPackageBytes}),
            CHECK (id<>previous)
        );
        CREATE TABLE numa_reader.prediction_state (
            singleton boolean PRIMARY KEY CHECK (singleton),
            active uuid REFERENCES numa_reader.prediction_models(id),
            generation bigint NOT NULL DEFAULT 0 CHECK (generation>=0),
            latest bigint NOT NULL DEFAULT 0,
            trained_through bigint NOT NULL DEFAULT 0 CHECK (trained_through BETWEEN 0 AND latest),
            lease uuid, lease_through bigint, expires timestamptz,
            CHECK ((lease IS NULL AND lease_through IS NULL AND expires IS NULL) OR
                   (lease IS NOT NULL AND lease_through IS NOT NULL AND expires IS NOT NULL
                       AND lease_through>trained_through AND lease_through<=latest))
        );
        INSERT INTO numa_reader.prediction_state(singleton) VALUES (true);
        CREATE TABLE numa_reader.prediction_batches (
            position bigint PRIMARY KEY CHECK (position>0),
            payload bytea NOT NULL CHECK (octet_length(payload) BETWEEN 1 AND {IPredictionStore.MaxBatchBytes})
        )
        """;

    private async Task<NpgsqlConnection> OpenPredictionsAsync(CancellationToken token)
    {
        var connection=await OpenAsync(token);
        if (predictionsReady) return connection;
        try
        {
            await using var tx=await connection.BeginTransactionAsync(token);
            await using var guard=new NpgsqlCommand("""
                SELECT pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('numa_reader.predictions.v1',0))
                """,connection,tx);
            await guard.ExecuteNonQueryAsync(token);
            await using var check=new NpgsqlCommand("""
                SELECT CASE WHEN count(*)=0 THEN 0
                       WHEN count(*)=3 AND bool_and(c.relkind='r' AND c.relpersistence='p'
                            AND c.relowner=(SELECT oid FROM pg_catalog.pg_roles WHERE rolname=current_user))
                       THEN 1 ELSE -1 END
                FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
                WHERE n.nspname='numa_reader'
                  AND c.relname IN ('prediction_models','prediction_state','prediction_batches')
                """,connection,tx);
            switch (await check.ExecuteScalarAsync(token))
            {
                case 0:
                    await using (var create=new NpgsqlCommand(PredictionSchemaSql,connection,tx))
                        await create.ExecuteNonQueryAsync(token);
                    break;
                case 1: break;
                default: throw new InvalidOperationException("Unexpected prediction storage ownership or layout.");
            }
            // Version 2 installations already have three tables. Populate the
            // task column from the numeric observation envelope in place.
            await using var upgrade=new NpgsqlCommand($"""
                ALTER TABLE numa_reader.prediction_state ADD COLUMN IF NOT EXISTS validation bytea
                  CHECK (octet_length(validation) BETWEEN 1 AND {IPredictionStore.MaxValidationBytes});
                ALTER TABLE numa_reader.prediction_batches ADD COLUMN IF NOT EXISTS task text;
                UPDATE numa_reader.prediction_batches
                   SET task=convert_from(payload,'UTF8')::jsonb #>> ARRAY['batch','rows','0','task'] WHERE task IS NULL;
                CREATE INDEX IF NOT EXISTS prediction_task_window ON numa_reader.prediction_batches(task,position DESC);
                """,connection,tx);
            await upgrade.ExecuteNonQueryAsync(token);
            await tx.CommitAsync(token);
            predictionsReady=true;
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public async Task<StoredPredictions> PredictionsAsync(CancellationToken token)
    {
        await using var connection=await OpenPredictionsAsync(token);
        await using var command=new NpgsqlCommand($"""
            SELECT s.active,m.previous,m.package,s.trained_through,s.latest,s.validation
            FROM numa_reader.prediction_state s LEFT JOIN numa_reader.prediction_models m ON m.id=s.active
            WHERE s.singleton AND (s.active IS NULL OR
                octet_length(m.package) BETWEEN 1 AND {IPredictionStore.MaxPackageBytes})
            """,connection);
        await using var reader=await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) throw new InvalidDataException("Missing or invalid prediction state.");
        return new(reader.IsDBNull(0) ? null : reader.GetGuid(0),reader.IsDBNull(1) ? null : reader.GetGuid(1),
            reader.IsDBNull(2) ? null : reader.GetFieldValue<byte[]>(2),reader.GetInt64(3),reader.GetInt64(4))
            { Validation=reader.IsDBNull(5)?null:reader.GetFieldValue<byte[]>(5) };
    }

    public Task AppendPredictionsAsync(IReadOnlyList<byte[]> batches,CancellationToken token) =>
        AppendPredictionsAsync(batches,false,token);

    private const string HasFoleySql="""
        SELECT EXISTS(SELECT 1 FROM numa_reader.prediction_batches WHERE task='FoleyPreference')
        """;

    async Task<bool> IFoleyExampleStore.HasFoleyExamplesAsync(CancellationToken token)
    {
        await using var connection=await OpenPredictionsAsync(token);
        await using var query=new NpgsqlCommand(HasFoleySql,connection);
        return await query.ExecuteScalarAsync(token) is true;
    }

    Task IFoleyExampleStore.SeedFoleyExamplesAsync(IReadOnlyList<byte[]> batches,CancellationToken token) =>
        AppendPredictionsAsync(batches,true,token);

    private async Task AppendPredictionsAsync(IReadOnlyList<byte[]> batches,bool seedFoley,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (batches.Count==0) return;
        if (batches.Count>(seedFoley ? IPredictionStore.ReservedPerTask : IPredictionStore.MaxWriteBatches) ||
            batches.Any(b=>b is not {Length:>0 and <=IPredictionStore.MaxBatchBytes}))
            throw new ArgumentException("Invalid prediction batches.",nameof(batches));
        var data=batches.ToArray();
        await using var connection=await OpenPredictionsAsync(token);
        await using var tx=await connection.BeginTransactionAsync(token);
        if (seedFoley)
        {
            // Multiple reader hosts can start with the same approved sheet.
            // Recheck the task after locking the normal append watermark.
            await using var guard=new NpgsqlCommand(
                "SELECT latest FROM numa_reader.prediction_state WHERE singleton FOR UPDATE",connection,tx);
            await guard.ExecuteScalarAsync(token);
            await using var check=new NpgsqlCommand(HasFoleySql,connection,tx);
            if (await check.ExecuteScalarAsync(token) is true) return;
        }
        // Allocate positions in commit order. A sequence alone would allow
        // an earlier uncommitted append to appear behind a trained watermark.
        await using var allocate=new NpgsqlCommand("""
            UPDATE numa_reader.prediction_state SET latest=latest+$1 WHERE singleton RETURNING latest
            """,connection,tx);
        allocate.Parameters.AddWithValue(data.Length);
        if (await allocate.ExecuteScalarAsync(token) is not long latest)
            throw new InvalidDataException("Prediction state unavailable.");
        await using var append=new NpgsqlCommand("""
            INSERT INTO numa_reader.prediction_batches(position,payload,task)
            SELECT $1-cardinality($2)+n,payload,convert_from(payload,'UTF8')::jsonb #>> '{batch,rows,0,task}'
            FROM unnest($2::bytea[]) WITH ORDINALITY AS b(payload,n)
            """,connection,tx);
        append.Parameters.AddWithValue(latest);
        append.Parameters.AddWithValue(NpgsqlDbType.Array|NpgsqlDbType.Bytea,data);
        if (await append.ExecuteNonQueryAsync(token)!=data.Length)
            throw new InvalidDataException("Incomplete prediction batch write.");
        if (latest>IPredictionStore.MaxBatches)
        {
            await using var trim=new NpgsqlCommand($"""
                WITH ranked AS (
                    SELECT position,row_number() OVER (PARTITION BY task ORDER BY position DESC) AS recency
                    FROM numa_reader.prediction_batches
                )
                DELETE FROM numa_reader.prediction_batches WHERE position IN (
                    SELECT position FROM ranked ORDER BY (recency<={IPredictionStore.ReservedPerTask}) DESC,position DESC
                    OFFSET {IPredictionStore.MaxBatches})
                """,connection,tx);
            await trim.ExecuteNonQueryAsync(token);
        }
        await tx.CommitAsync(token);
    }

    public async Task<IReadOnlyList<RecordedPrediction>> PredictionWindowAsync(long through,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (through<=0) return [];
        await using var connection=await OpenPredictionsAsync(token);
        await using var command=new NpgsqlCommand($"""
            SELECT position,payload FROM numa_reader.prediction_batches
            WHERE position<=$1 AND octet_length(payload) BETWEEN 1 AND {IPredictionStore.MaxBatchBytes}
            ORDER BY position LIMIT {IPredictionStore.MaxBatches}
            """,connection);
        command.Parameters.AddWithValue(through);
        await using var reader=await command.ExecuteReaderAsync(token);
        var samples=new List<RecordedPrediction>();
        while (await reader.ReadAsync(token)) samples.Add(new(reader.GetInt64(0),reader.GetFieldValue<byte[]>(1)));
        return samples;
    }

    public async Task<bool> ClaimPredictionsAsync(Guid lease,long through,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (lease==Guid.Empty || through<=0) return false;
        await using var connection=await OpenPredictionsAsync(token);
        await using var claim=new NpgsqlCommand($"""
            UPDATE numa_reader.prediction_state
            SET lease=$1,lease_through=$2,expires=clock_timestamp()+interval '5 minutes'
            WHERE singleton AND trained_through<$2 AND $2<=latest AND $2>latest-{IPredictionStore.MaxBatches}
              AND (lease IS NULL OR (lease<>$1 AND expires<=clock_timestamp()))
            """,connection);
        claim.Parameters.AddWithValue(lease);
        claim.Parameters.AddWithValue(through);
        return await claim.ExecuteNonQueryAsync(token)==1;
    }

    public async Task<bool> FinishPredictionsAsync(Guid lease,long through,Guid? expected,Guid? id,
        byte[]? package,CancellationToken token,byte[]? validation=null,bool rollback=false)
    {
        token.ThrowIfCancellationRequested();
        if (lease==Guid.Empty || through<=0 || expected==Guid.Empty || id==Guid.Empty ||
            validation is {Length:0 or >IPredictionStore.MaxValidationBytes} || rollback && (id!=null || expected==null) ||
            (id==null ? package!=null : id==expected || package is not {Length:>0 and <=IPredictionStore.MaxPackageBytes}))
            return false;
        await using var connection=await OpenPredictionsAsync(token);
        await using var tx=await connection.BeginTransactionAsync(token);
        // A no-winner run settles its batch range without changing the model.
        // A losing lease cannot publish, even if a rollback restored its parent.
        await using var settle=new NpgsqlCommand("""
            UPDATE numa_reader.prediction_state SET trained_through=$2,lease=NULL,lease_through=NULL,
                expires=NULL,generation=generation+1,validation=$4,
                active=CASE WHEN $5 THEN (SELECT previous FROM numa_reader.prediction_models WHERE id=$3) ELSE active END
            WHERE singleton AND lease=$1 AND lease_through=$2 AND expires>clock_timestamp()
              AND active IS NOT DISTINCT FROM $3
            RETURNING generation
            """,connection,tx);
        settle.Parameters.AddWithValue(lease);
        settle.Parameters.AddWithValue(through);
        settle.Parameters.AddWithValue(NpgsqlDbType.Uuid,(object?)expected??DBNull.Value);
        settle.Parameters.AddWithValue(NpgsqlDbType.Bytea,(object?)validation??DBNull.Value);
        settle.Parameters.AddWithValue(rollback);
        if (await settle.ExecuteScalarAsync(token) is not long generation) return false;
        if (id is Guid next)
        {
            await using var save=new NpgsqlCommand("""
                INSERT INTO numa_reader.prediction_models(id,previous,generation,package)
                VALUES ($1,$2,$3,$4) ON CONFLICT(id) DO NOTHING
                """,connection,tx);
            save.Parameters.AddWithValue(next);
            save.Parameters.AddWithValue(NpgsqlDbType.Uuid,(object?)expected??DBNull.Value);
            save.Parameters.AddWithValue(generation);
            save.Parameters.AddWithValue(package!);
            if (await save.ExecuteNonQueryAsync(token)!=1) return false;
            // Protect the live ancestry after a rollback and retraining.
            // Older branches occupy only the remaining recent version slots.
            await using var promote=new NpgsqlCommand($"""
                WITH RECURSIVE ancestors(id,previous,depth) AS (
                    SELECT id,previous,1 FROM numa_reader.prediction_models WHERE id=$1
                    UNION ALL
                    SELECT m.id,m.previous,a.depth+1 FROM ancestors a
                    JOIN numa_reader.prediction_models m ON m.id=a.previous WHERE a.depth<3
                ), pruned AS (
                    DELETE FROM numa_reader.prediction_models WHERE id IN (
                        SELECT m.id FROM numa_reader.prediction_models m LEFT JOIN ancestors a ON a.id=m.id
                        ORDER BY a.depth NULLS LAST,m.generation DESC OFFSET {PredictionVersions}
                    )
                )
                UPDATE numa_reader.prediction_state SET active=$1 WHERE singleton AND generation=$2
                """,connection,tx);
            promote.Parameters.AddWithValue(next);
            promote.Parameters.AddWithValue(generation);
            if (await promote.ExecuteNonQueryAsync(token)!=1) return false;
        }
        await tx.CommitAsync(token);
        return true;
    }

    public async Task<bool> RollbackPredictionsAsync(Guid expected,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (expected==Guid.Empty) return false;
        await using var connection=await OpenPredictionsAsync(token);
        await using var rollback=new NpgsqlCommand("""
            UPDATE numa_reader.prediction_state s SET active=m.previous,generation=s.generation+1,
                lease=NULL,lease_through=NULL,expires=NULL
            FROM numa_reader.prediction_models m WHERE s.singleton AND s.active=$1 AND m.id=$1
            """,connection);
        rollback.Parameters.AddWithValue(expected);
        return await rollback.ExecuteNonQueryAsync(token)==1;
    }
}
