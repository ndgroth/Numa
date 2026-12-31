using System.Text.Json;
using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IReadingPositionStore
{
    public async Task<SavedPlace?> ReadPlaceAsync(string owner,Guid reading,CancellationToken token)
    {
        await using var connection=await OpenAsync(token);
        if (!await PrivateStateReadyAsync(connection,token)) return null;
        await using var command=MarkCommand(connection,$"""
            SELECT p.version,p.changed,p.payload FROM numa_reader.reading_private_state p
            JOIN numa_reader.readings r ON r.id=p.reading_id
            WHERE {OwnedReading} AND p.id=$3 AND p.note_id IS NULL
            """,owner,reading);
        command.Parameters.AddWithValue(Guid.Empty);
        await using var result=await command.ExecuteReaderAsync(token);
        if (!await result.ReadAsync(token)) return null;
        return new(result.GetGuid(0),result.GetFieldValue<DateTimeOffset>(1),
            JsonSerializer.Deserialize<ReaderPoint>(result.GetString(2),Json));
    }

    public async Task<SavedPlace> WritePlaceAsync(string owner,Guid reading,int revision,Guid expected,ReaderPoint point,
        CancellationToken token)
    {
        if (point.Turn<0 || point.Segment is <0 or >64 || point.Word<0 || point.Scope is not {Length:64})
            throw new ArgumentException("Invalid reading place.");
        await using var connection=await OpenMarksAsync(token);
        await using var tx=await connection.BeginTransactionAsync(token);
        await LockPrivateReadingAsync(connection,tx,owner,reading,revision,token);
        await EnsurePrivateStateAsync(connection,tx,token);
        var version=Guid.NewGuid();
        var changed=await WritePrivateStateAsync(connection,tx,reading,Guid.Empty,expected,version,point,token);
        await tx.CommitAsync(token);
        return new(version,changed,point);
    }

    public async Task ClearPlaceAsync(string owner,Guid reading,Guid expected,CancellationToken token)
    {
        await using var connection=await OpenAsync(token);
        if (!await PrivateStateReadyAsync(connection,token)) return;
        await using var command=MarkCommand(connection,$"""
            DELETE FROM numa_reader.reading_private_state p USING numa_reader.readings r
            WHERE {OwnedReading} AND p.reading_id=r.id AND p.id=$3 AND p.note_id IS NULL AND p.version=$4
            """,owner,reading);
        command.Parameters.AddWithValue(Guid.Empty);
        command.Parameters.AddWithValue(expected);
        await RequireChangeAsync(command,token);
    }
}
