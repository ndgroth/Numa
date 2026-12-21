using System.Buffers.Binary;
using System.Security.Cryptography;
using Npgsql;
using NpgsqlTypes;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IPaidImageCache
{
    private static async Task EnsureGeneratedImagesAsync(NpgsqlConnection connection,NpgsqlTransaction tx)
    {
        await using var command = new NpgsqlCommand("""
            CREATE TABLE IF NOT EXISTS numa_reader.generated_images (
                request_hash bytea PRIMARY KEY CHECK (octet_length(request_hash)=32),
                content_hash bytea NOT NULL CHECK (octet_length(content_hash)=32),
                extension text NOT NULL CHECK (extension IN ('.png','.jpg')),
                content bytea NOT NULL CHECK (octet_length(content) BETWEEN 1 AND 12582912),
                cost_usd numeric CHECK (cost_usd>=0),
                created timestamptz NOT NULL DEFAULT now()
            )
            """,connection,tx);
        await command.ExecuteNonQueryAsync();
    }

    public Task<CandidateImage> GetOrCreateImageAsync(byte[] requestHash,Func<CancellationToken,Task<CandidateImage>> create,
        CancellationToken token) => StoreImageAsync(requestHash,async ct => (await create(ct),null),token,paid:false);

    public Task<CandidateImage> GetOrCreatePaidImageAsync(byte[] requestHash,Func<CancellationToken,Task<PaidImage>> create,
        CancellationToken token) => StoreImageAsync(requestHash,async ct =>
        {
            var paid = await create(ct);
            return (paid.Image,paid);
        },token,paid:true);

    private async Task<CandidateImage> StoreImageAsync(byte[] requestHash,
        Func<CancellationToken,Task<(CandidateImage Image, PaidImage? Payment)>> create,CancellationToken token,bool paid)
    {
        if (requestHash.Length != 32) throw new ArgumentException("Expected a SHA-256 request hash.",nameof(requestHash));
        await using var operation = await OpenOperationAsync(token);
        var connection = operation.Connection;
        await EnsureAccountsAsync(connection);
        if (await FindImageAsync(connection,null,requestHash,token) is { } hit) return hit;

        await using var tx = await connection.BeginTransactionAsync(token);
        // A shared lock avoids spending twice when two processes miss the same image simultaneously.
        await using var guard = new NpgsqlCommand("SELECT pg_catalog.pg_advisory_xact_lock($1,$2)",connection,tx)
        { CommandTimeout = 420 };
        guard.Parameters.AddWithValue(BinaryPrimitives.ReadInt32BigEndian(requestHash));
        guard.Parameters.AddWithValue(BinaryPrimitives.ReadInt32BigEndian(requestHash.AsSpan(4)));
        await guard.ExecuteNonQueryAsync(token);
        // A paid render reserves credits on a separate connection. Keep its long-running
        // image transaction free of table locks until it can settle in accounts-first order.
        var completed = paid ? await GeneratedImageAsync(requestHash,token) : await FindImageAsync(connection,tx,requestHash,token);
        if (completed is not null)
        {
            await tx.CommitAsync(token);
            return completed;
        }

        var (image,payment) = await create(token);
        // Once the provider returns a complete image, keep it even if the original reader disconnects.
        using var settlement = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        if (payment is not null)
            await SettleAiCreditsAsync(connection,tx,payment.Owner,payment.Reservation,payment.ChargedCents,payment.GenerationId,
                image.CostUsd,settlement.Token);
        await using var insert = new NpgsqlCommand("""
            INSERT INTO numa_reader.generated_images(request_hash,content_hash,extension,content,cost_usd)
            VALUES($1,$2,$3,$4,$5)
            """,connection,tx);
        insert.Parameters.AddWithValue(requestHash);
        insert.Parameters.AddWithValue(SHA256.HashData(image.Bytes));
        insert.Parameters.AddWithValue(image.Extension);
        insert.Parameters.AddWithValue(image.Bytes);
        insert.Parameters.AddWithValue(NpgsqlDbType.Numeric,(object?)image.CostUsd ?? DBNull.Value);
        await insert.ExecuteNonQueryAsync(settlement.Token);
        await tx.CommitAsync(settlement.Token);
        return image;
    }

    public async Task<bool> HasGeneratedImageAsync(byte[] requestHash,CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection);
        await using var command = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM numa_reader.generated_images WHERE request_hash=$1)",connection);
        command.Parameters.AddWithValue(requestHash);
        return (bool)(await command.ExecuteScalarAsync(token))!;
    }

    public async Task<CandidateImage?> GeneratedImageAsync(byte[] requestHash,CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection);
        return await FindImageAsync(connection,null,requestHash,token);
    }

    // The ticket establishes which image belongs to this reading. Check the
    // current entitlement in the same statement that retrieves its bytes.
    public async Task<CandidateImage?> GeneratedReadingImageAsync(string owner, Guid reading, byte[] requestHash,
        CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var command = new NpgsqlCommand($"""
            SELECT extension,content,content_hash FROM numa_reader.generated_images
            WHERE request_hash=$3 AND EXISTS (SELECT 1 FROM numa_reader.readings r WHERE {OwnedReading})
            """, connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(reading);
        command.Parameters.AddWithValue(requestHash);
        return await ReadImageAsync(command, token);
    }

    private static async Task<CandidateImage?> FindImageAsync(NpgsqlConnection connection,NpgsqlTransaction? tx,byte[] requestHash,
        CancellationToken token)
    {
        await using var command = new NpgsqlCommand("""
            SELECT extension,content,content_hash FROM numa_reader.generated_images WHERE request_hash=$1
            """,connection,tx);
        command.Parameters.AddWithValue(requestHash);
        return await ReadImageAsync(command, token);
    }

    private static async Task<CandidateImage?> ReadImageAsync(NpgsqlCommand command, CancellationToken token)
    {
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) return null;
        var bytes = reader.GetFieldValue<byte[]>(1);
        if (!SHA256.HashData(bytes).AsSpan().SequenceEqual(reader.GetFieldValue<byte[]>(2)))
            throw new InvalidDataException("A stored image does not match its content hash.");
        return new(reader.GetString(0),bytes) { Reused = true };
    }
}
