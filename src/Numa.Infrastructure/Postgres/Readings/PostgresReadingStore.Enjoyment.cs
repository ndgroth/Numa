using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IReadingEnjoymentStore
{
    // This opt-in product table contains no prompts, free text, identities or
    // inferred scores. Removing a reading also withdraws its feedback.
    private const string EnjoymentLayout="""
        SELECT CASE WHEN c.oid IS NULL THEN 0
                    WHEN c.relkind='r' AND c.relpersistence='p' AND c.relowner=u.oid THEN 1 ELSE -1 END
        FROM pg_catalog.pg_roles u
        LEFT JOIN pg_catalog.pg_class c ON c.oid=pg_catalog.to_regclass('numa_reader.reading_enjoyment')
        WHERE u.rolname=current_user
        """;
    private const string EnjoymentSchema="""
        CREATE TABLE numa_reader.reading_enjoyment (
            reading_id uuid NOT NULL REFERENCES numa_reader.readings(id) ON DELETE CASCADE,
            turn_index integer NOT NULL CHECK (turn_index>0),
            chapter integer NOT NULL CHECK (chapter>=0),
            version uuid NOT NULL UNIQUE,
            scope text NOT NULL CHECK (char_length(scope)=64),
            rating integer NOT NULL CHECK (rating BETWEEN 1 AND 5),
            wants_more boolean NOT NULL,
            PRIMARY KEY(reading_id,turn_index)
        )
        """;

    private static async Task<bool> EnjoymentReadyAsync(NpgsqlConnection connection,CancellationToken token,
        NpgsqlTransaction? transaction=null)
    {
        await using var check=new NpgsqlCommand(EnjoymentLayout,connection,transaction);
        return (await check.ExecuteScalarAsync(token)) switch
        {
            0=>false, 1=>true,
            _=>throw new InvalidOperationException("Unexpected reading feedback ownership or layout.")
        };
    }

    public async Task<IReadOnlyList<EnjoymentAnswer>> EnjoymentAsync(string owner,Guid reading,CancellationToken token)
    {
        await using var connection=await OpenAsync(token);
        if (!await EnjoymentReadyAsync(connection,token)) return [];
        await using var command=MarkCommand(connection,$"""
            SELECT f.version,f.turn_index,f.chapter,f.scope,f.rating,f.wants_more
            FROM numa_reader.reading_enjoyment f JOIN numa_reader.readings r ON r.id=f.reading_id
            WHERE {OwnedReading} ORDER BY f.turn_index DESC LIMIT $3
            """,owner,reading);
        command.Parameters.AddWithValue(ReaderLibrary.EnjoymentLimit);
        await using var rows=await command.ExecuteReaderAsync(token);
        var list=new List<EnjoymentAnswer>();
        while (await rows.ReadAsync(token))
            list.Add(new(rows.GetGuid(0),rows.GetInt32(1),rows.GetInt32(2),rows.GetString(3),rows.GetInt32(4),rows.GetBoolean(5)));
        return list;
    }

    public async Task SaveEnjoymentAsync(string owner,Guid reading,int revision,EnjoymentAnswer answer,Guid expected,
        CancellationToken token)
    {
        if (answer.Version==Guid.Empty || answer.Version==expected || answer.Rating is <1 or >5 ||
            answer.Turn<1 || answer.Scope is not {Length:64}) throw new ArgumentException("Invalid feedback.");
        await using var connection=await OpenAsync(token);
        await using var tx=await connection.BeginTransactionAsync(token);
        await LockPrivateReadingAsync(connection,tx,owner,reading,revision,token);
        if (!await EnjoymentReadyAsync(connection,token,tx))
        {
            await using var guard=new NpgsqlCommand("""
                SELECT pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('numa_reader.reading_enjoyment.v1',0))
                """,connection,tx);
            await guard.ExecuteNonQueryAsync(token);
            if (!await EnjoymentReadyAsync(connection,token,tx))
            {
                await using var create=new NpgsqlCommand(EnjoymentSchema,connection,tx);
                await create.ExecuteNonQueryAsync(token);
            }
        }
        const string insert="""
            INSERT INTO numa_reader.reading_enjoyment (reading_id,turn_index,chapter,scope,version,rating,wants_more)
            SELECT $1,$2,$3,$4,$5,$6,$7 WHERE
                (SELECT count(*) FROM numa_reader.reading_enjoyment WHERE reading_id=$1)<$8
            ON CONFLICT DO NOTHING
            """;
        const string update="""
            UPDATE numa_reader.reading_enjoyment SET version=$5,rating=$6,wants_more=$7
            WHERE reading_id=$1 AND turn_index=$2 AND chapter=$3 AND scope=$4 AND version=$8
            """;
        await using var command=new NpgsqlCommand(expected==Guid.Empty ? insert : update,connection,tx);
        command.Parameters.AddWithValue(reading);
        command.Parameters.AddWithValue(answer.Turn);
        command.Parameters.AddWithValue(answer.Chapter);
        command.Parameters.AddWithValue(answer.Scope);
        command.Parameters.AddWithValue(answer.Version);
        command.Parameters.AddWithValue(answer.Rating);
        command.Parameters.AddWithValue(answer.Continue);
        if (expected==Guid.Empty) command.Parameters.AddWithValue(ReaderLibrary.EnjoymentLimit);
        else command.Parameters.AddWithValue(expected);
        await RequireChangeAsync(command,token);
        await tx.CommitAsync(token);
    }

    public async Task WithdrawEnjoymentAsync(string owner,Guid reading,Guid version,CancellationToken token)
    {
        await using var connection=await OpenAsync(token);
        if (!await EnjoymentReadyAsync(connection,token)) return;
        await using var command=MarkCommand(connection,$"""
            DELETE FROM numa_reader.reading_enjoyment f USING numa_reader.readings r
            WHERE {OwnedReading} AND f.reading_id=r.id AND f.version=$3
            """,owner,reading);
        command.Parameters.AddWithValue(version);
        await RequireChangeAsync(command,token);
    }

    public async Task<EnjoymentSummary> EnjoymentSummaryAsync(CancellationToken token)
    {
        await using var connection=await OpenAsync(token);
        if (!await EnjoymentReadyAsync(connection,token)) return new(0,0,null,0);
        const string summary="""
            SELECT count(DISTINCT reading_id)::int,count(*)::int,round(avg(rating),2),
                (count(*) FILTER(WHERE wants_more))::int FROM numa_reader.reading_enjoyment
            """;
        await using var command=new NpgsqlCommand(summary,connection);
        await using var totals=await command.ExecuteReaderAsync(token);
        if (!await totals.ReadAsync(token)) throw new InvalidOperationException("Feedback aggregate unavailable.");
        return new(totals.GetInt32(0),totals.GetInt32(1),totals.IsDBNull(2)?null:totals.GetDecimal(2),totals.GetInt32(3));
    }
}
