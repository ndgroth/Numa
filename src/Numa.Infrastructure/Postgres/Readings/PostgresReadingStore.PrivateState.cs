using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IPersonalTheoryStore
{
    // One side record per saved theory and at most one position per reading.
    // The parent reading owns both. A deleted note also retires its evidence
    // and version history. Neither path mutates the head or chapter queue.
    private const string PrivateStateLayout="""
        SELECT CASE WHEN c.oid IS NULL THEN 0
                    WHEN c.relkind='r' AND c.relpersistence='p' AND c.relowner=u.oid THEN 1 ELSE -1 END
        FROM pg_catalog.pg_roles u
        LEFT JOIN pg_catalog.pg_class c ON c.oid=pg_catalog.to_regclass('numa_reader.reading_private_state')
        WHERE u.rolname=current_user
        """;
    private const string PrivateStateSchema="""
        CREATE TABLE numa_reader.reading_private_state (
            reading_id uuid NOT NULL REFERENCES numa_reader.readings(id) ON DELETE CASCADE,
            id uuid NOT NULL, note_id uuid, version uuid NOT NULL,
            payload jsonb NOT NULL CHECK (jsonb_typeof(payload)='object' AND octet_length(payload::text)<=131072),
            changed timestamptz NOT NULL DEFAULT clock_timestamp(),
            PRIMARY KEY (reading_id,id),
            FOREIGN KEY (reading_id,note_id) REFERENCES numa_reader.personal_notes(reading_id,id) ON DELETE CASCADE,
            CHECK ((id='00000000-0000-0000-0000-000000000000' AND note_id IS NULL) OR
                   (id<>'00000000-0000-0000-0000-000000000000' AND note_id IS NOT NULL AND id=note_id))
        )
        """;

    private static async Task<bool> PrivateStateReadyAsync(NpgsqlConnection connection,CancellationToken token,
        NpgsqlTransaction? transaction=null)
    {
        await using var check=new NpgsqlCommand(PrivateStateLayout,connection,transaction);
        return (await check.ExecuteScalarAsync(token)) switch
        {
            0=>false, 1=>true,
            _=>throw new InvalidOperationException("Unexpected private reading storage ownership or layout.")
        };
    }

    private static async Task EnsurePrivateStateAsync(NpgsqlConnection connection,NpgsqlTransaction transaction,
        CancellationToken token)
    {
        if (await PrivateStateReadyAsync(connection,token,transaction)) return;
        await using var guard=new NpgsqlCommand("""
            SELECT pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('numa_reader.reading_private_state.v1',0))
            """,connection,transaction);
        await guard.ExecuteNonQueryAsync(token);
        if (await PrivateStateReadyAsync(connection,token,transaction)) return;
        await using var create=new NpgsqlCommand(PrivateStateSchema,connection,transaction);
        await create.ExecuteNonQueryAsync(token);
    }

    private static async Task LockPrivateReadingAsync(NpgsqlConnection connection,NpgsqlTransaction transaction,
        string owner,Guid reading,int revision,CancellationToken token)
    {
        await using var command=new NpgsqlCommand(
            $"SELECT 1 FROM numa_reader.readings r WHERE {OwnedReading} AND r.revision=$3 FOR NO KEY UPDATE OF r",
            connection,transaction);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(reading);
        command.Parameters.AddWithValue(revision);
        if (await command.ExecuteScalarAsync(token) is not 1)
            throw new InvalidOperationException("The saved reading has changed. Reopen it and try again.");
    }

    private static async Task<DateTimeOffset> WritePrivateStateAsync(NpgsqlConnection connection,NpgsqlTransaction tx,
        Guid reading,Guid id,Guid expected,Guid version,object value,CancellationToken token)
    {
        if (version==Guid.Empty || version==expected) throw new ArgumentException("Supply a new private revision.");
        const string insert="""
            INSERT INTO numa_reader.reading_private_state(reading_id,id,version,payload,note_id)
            VALUES ($1,$2,$3,$4,nullif($2,'00000000-0000-0000-0000-000000000000'::uuid))
            ON CONFLICT DO NOTHING RETURNING changed
            """;
        const string update="""
            UPDATE numa_reader.reading_private_state SET version=$3,payload=$4,changed=clock_timestamp()
            WHERE reading_id=$1 AND id=$2 AND version=$5 RETURNING changed
            """;
        await using var command=new NpgsqlCommand(expected==Guid.Empty ? insert : update,connection,tx);
        command.Parameters.AddWithValue(reading);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(version);
        command.Parameters.AddWithValue(NpgsqlDbType.Jsonb,JsonSerializer.Serialize(value,Json));
        if (expected!=Guid.Empty) command.Parameters.AddWithValue(expected);
        await using var result=await command.ExecuteReaderAsync(token);
        if (!await result.ReadAsync(token))
            throw new InvalidOperationException("This item changed on another screen. Reopen it before making a change.");
        return result.GetFieldValue<DateTimeOffset>(0);
    }

    public async Task<StoredTheory?> GetTheoryAsync(string owner,Guid reading,Guid id,CancellationToken token)
    {
        if (id==Guid.Empty) return null;
        await using var connection=await OpenMarksAsync(token);
        bool hasState=await PrivateStateReadyAsync(connection,token);
        var join=hasState ? "LEFT JOIN numa_reader.reading_private_state p ON p.reading_id=n.reading_id AND p.note_id=n.id AND p.id=n.id" : "";
        var fields=hasState ? "p.version,p.payload" : "NULL::uuid,NULL::jsonb";
        await using var command=MarkCommand(connection,$"""
            SELECT n.turn_index,n.first_word,n.end_word,n.subject,n.body,{fields}
            FROM numa_reader.personal_notes n JOIN numa_reader.readings r ON n.reading_id=r.id
            {join}
            WHERE {OwnedReading} AND n.id=$3 AND n.kind='Theory'
            """,owner,reading);
        command.Parameters.AddWithValue(id);
        await using var result=await command.ExecuteReaderAsync(token);
        if (!await result.ReadAsync(token)) return null;
        return new(new(id,result.GetInt32(0),result.GetInt32(1),result.GetInt32(2),PersonalMarkKind.Theory,
            result.GetString(3),result.GetString(4)),result.IsDBNull(5)?Guid.Empty:result.GetGuid(5),
            result.IsDBNull(6) ? null : JsonSerializer.Deserialize<TheoryState>(result.GetString(6),Json));
    }

    public async Task<IReadOnlyList<StoredTheory>> RemindersAsync(string owner,Guid reading,CancellationToken token)
    {
        await using var connection=await OpenMarksAsync(token);
        if (!await PrivateStateReadyAsync(connection,token)) return [];
        await using var command=MarkCommand(connection,$"""
            SELECT n.id,n.turn_index,n.first_word,n.end_word,n.subject,n.body,p.version,p.payload
            FROM numa_reader.personal_notes n JOIN numa_reader.readings r ON n.reading_id=r.id
            JOIN numa_reader.reading_private_state p ON p.reading_id=n.reading_id AND p.note_id=n.id
            WHERE {OwnedReading} AND n.kind='Theory' AND p.payload->>'remind'='true'
            ORDER BY p.changed DESC,p.id LIMIT 24
            """,owner,reading);
        await using var result=await command.ExecuteReaderAsync(token);
        var list=new List<StoredTheory>();
        while (await result.ReadAsync(token))
            list.Add(new(new(result.GetGuid(0),result.GetInt32(1),result.GetInt32(2),result.GetInt32(3),PersonalMarkKind.Theory,
                result.GetString(4),result.GetString(5)),result.GetGuid(6),JsonSerializer.Deserialize<TheoryState>(result.GetString(7),Json)));
        return list;
    }

    public async Task SaveTheoryAsync(string owner,Guid reading,int revision,StoredTheory next,StoredTheory? expected,
        CancellationToken token)
    {
        var mark=next.Note;
        if (mark.Kind!=PersonalMarkKind.Theory || mark.Id==Guid.Empty || next.State==null ||
            expected!=null && expected.Note.Id!=mark.Id || next.State.Links.Count>ReaderLibrary.MaximumTheoryLinks)
            throw new ArgumentException("Invalid theory or passage reference.");
        await using var connection=await OpenMarksAsync(token);
        await using var tx=await connection.BeginTransactionAsync(token);
        await LockPrivateReadingAsync(connection,tx,owner,reading,revision,token);
        await EnsurePrivateStateAsync(connection,tx,token);
        const string insert="""
            INSERT INTO numa_reader.personal_notes(reading_id,id,turn_index,first_word,end_word,kind,subject,body)
            VALUES ($1,$2,$3,$4,$5,'Theory',$6,$7) ON CONFLICT DO NOTHING
            """;
        const string update="""
            UPDATE numa_reader.personal_notes SET body=$7,changed=clock_timestamp()
            WHERE reading_id=$1 AND id=$2 AND kind='Theory' AND turn_index=$3 AND first_word=$4
              AND end_word=$5 AND subject=$6 AND body=$8
            """;
        await using var command=new NpgsqlCommand(expected==null ? insert : update,connection,tx);
        command.Parameters.AddWithValue(reading);
        command.Parameters.AddWithValue(mark.Id);
        command.Parameters.AddWithValue(mark.Turn);
        command.Parameters.AddWithValue(mark.Start);
        command.Parameters.AddWithValue(mark.End);
        command.Parameters.AddWithValue(mark.Subject);
        command.Parameters.AddWithValue(mark.Body);
        if (expected!=null) command.Parameters.AddWithValue(expected.Note.Body);
        await RequireChangeAsync(command,token);
        await WritePrivateStateAsync(connection,tx,reading,mark.Id,expected?.Version ?? Guid.Empty,next.Version,next.State,token);
        await tx.CommitAsync(token);
    }
}
