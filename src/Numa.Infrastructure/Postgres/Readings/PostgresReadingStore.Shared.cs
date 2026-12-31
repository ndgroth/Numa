using System.Text.Json;
using Npgsql;
using Numa.Core;

namespace Numa.Web.Services;

public sealed record SharedSummary(Guid Id, string BookId, string Edition, int Seat, bool Waiting, bool Finished,
    string Fingerprint, DateTimeOffset Updated);
public sealed record SharedRoom(Guid Id, string BookId, string Edition, string Fingerprint, int Seat,
    bool Waiting, bool Synchronized, long Revision, SharedReading? State, int[] OpenSeats, bool Host, bool Finished)
{
    public IReadOnlyDictionary<int, string> ReaderNames { get; init; } = new Dictionary<int, string>();
    public int[] AwaySeats { get; init; }=[];
}
public sealed record RoomStatus(long Revision, int[] OnlineSeats);

public sealed partial class PostgresReadingStore
{
    private static async Task EnsureSharedReadingsAsync(NpgsqlConnection connection, NpgsqlTransaction tx, CancellationToken token)
    {
        await using var sql = new NpgsqlCommand($$"""
            DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
                    WHERE n.nspname='numa_reader' AND c.relname IN ('shared_readings', 'shared_reading_seats')
                    AND (c.relkind <> 'r' OR c.relpersistence <> 'p' OR c.relowner <> (SELECT oid FROM pg_catalog.pg_roles WHERE rolname=current_user)))
                THEN RAISE EXCEPTION 'Unexpected shared reading table'; END IF;
            END $$;
            CREATE TABLE IF NOT EXISTS numa_reader.shared_readings (
                id uuid PRIMARY KEY, book_id text NOT NULL, edition text NOT NULL, fingerprint text NOT NULL,
                host text NOT NULL, guest text CHECK (guest <> host), host_seat integer NOT NULL CHECK(host_seat IN (0,1)),
                synchronized boolean NOT NULL, revision bigint NOT NULL DEFAULT 0, state bytea NOT NULL,
                finished boolean NOT NULL DEFAULT false, updated timestamptz NOT NULL DEFAULT now(),
                host_seen timestamptz DEFAULT now(), guest_seen timestamptz
            );
            CREATE INDEX IF NOT EXISTS shared_host ON numa_reader.shared_readings(host, updated DESC);
            CREATE INDEX IF NOT EXISTS shared_guest ON numa_reader.shared_readings(guest, updated DESC);
            ALTER TABLE numa_reader.shared_readings ADD COLUMN IF NOT EXISTS seat_count integer
                CHECK (seat_count BETWEEN 2 AND {{PairedStory.MaximumRoles}});
            ALTER TABLE numa_reader.shared_readings ADD COLUMN IF NOT EXISTS started boolean;
            CREATE TABLE IF NOT EXISTS numa_reader.shared_reading_seats (
                reading_id uuid NOT NULL REFERENCES numa_reader.shared_readings(id) ON DELETE CASCADE,
                seat integer NOT NULL CHECK (seat >= 0 AND seat < {{PairedStory.MaximumRoles}}),
                owner text NOT NULL, seen timestamptz NOT NULL DEFAULT now(),
                PRIMARY KEY (reading_id, seat), UNIQUE (reading_id, owner)
            );
            CREATE INDEX IF NOT EXISTS shared_seats_owner ON numa_reader.shared_reading_seats(owner, reading_id);
            INSERT INTO numa_reader.shared_reading_seats(reading_id, seat, owner, seen)
                SELECT id, host_seat, host, COALESCE(host_seen,updated) FROM numa_reader.shared_readings WHERE seat_count IS NULL
                UNION ALL
                SELECT id, 1-host_seat, guest, COALESCE(guest_seen,updated) FROM numa_reader.shared_readings WHERE seat_count IS NULL AND guest IS NOT NULL;
            UPDATE numa_reader.shared_readings SET seat_count=2, started=finished OR guest IS NOT NULL WHERE seat_count IS NULL;
            UPDATE numa_reader.shared_readings r SET started = r.finished OR
                (SELECT count(*) FROM numa_reader.shared_reading_seats WHERE reading_id=r.id) = r.seat_count
            WHERE r.started IS NULL;
            ALTER TABLE numa_reader.shared_readings ALTER COLUMN started SET DEFAULT false;
            ALTER TABLE numa_reader.shared_readings ALTER COLUMN started SET NOT NULL;
            """, connection, tx);
        await sql.ExecuteNonQueryAsync(token);
    }

    public async Task<Guid> StartSharedAsync(string owner, PublishedBook book, PairedStory story, int seat, bool synchronized, CancellationToken token)
    {
        if (!book.SharedStories.Contains(story) || seat < 0 || seat >= story.Roles.Length)
            throw new InvalidOperationException("This edition has no such shared role.");
        var id = Guid.NewGuid();
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await CheckReadingEditionAsync(connection, tx, book, token);
        await using var sql = new NpgsqlCommand("""
            WITH reading AS (
                INSERT INTO numa_reader.shared_readings(id,book_id,edition,fingerprint,host,host_seat,synchronized,state,seat_count,revision)
                VALUES ($1,$2,$3,$4,$5,0,$6,$7,$8,0) RETURNING id
            )
            INSERT INTO numa_reader.shared_reading_seats(reading_id,seat,owner) SELECT id,$9,$5 FROM reading
            """, connection, tx);
        sql.Parameters.AddWithValue(id);
        sql.Parameters.AddWithValue(book.Book.Id);
        sql.Parameters.AddWithValue(book.Book.Edition);
        sql.Parameters.AddWithValue(story.Fingerprint);
        sql.Parameters.AddWithValue(owner);
        sql.Parameters.AddWithValue(synchronized);
        sql.Parameters.AddWithValue(JsonSerializer.SerializeToUtf8Bytes(SharedReading.Start(story, synchronized), Json));
        sql.Parameters.AddWithValue(story.Roles.Length);
        sql.Parameters.AddWithValue(seat);
        await sql.ExecuteNonQueryAsync(token);
        await tx.CommitAsync(token);
        return id;
    }

    public async Task<List<SharedSummary>> SharedShelfAsync(string owner, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var sql = new NpgsqlCommand("""
            SELECT r.id,r.book_id,r.edition,me.seat,NOT r.started,
                   r.finished,r.fingerprint,r.updated
            FROM numa_reader.shared_readings r JOIN numa_reader.shared_reading_seats me ON me.reading_id=r.id
            WHERE me.owner=$1 ORDER BY r.updated DESC
            """, connection);
        sql.Parameters.AddWithValue(owner);
        await using var rows = await sql.ExecuteReaderAsync(token);
        var result = new List<SharedSummary>();
        while (await rows.ReadAsync(token))
            result.Add(new(rows.GetGuid(0), rows.GetString(1), rows.GetString(2), rows.GetInt32(3), rows.GetBoolean(4),
                rows.GetBoolean(5), rows.GetString(6), rows.GetFieldValue<DateTimeOffset>(7)));
        return result;
    }

    public async Task<SharedRoom> SharedRoomAsync(Guid id, string owner, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var sql = new NpgsqlCommand("""
            SELECT r.book_id,r.edition,r.fingerprint,COALESCE(me.seat,-1),
                   r.seat_count,r.synchronized,r.revision,CASE WHEN me.seat IS NOT NULL THEN r.state END,
                   ARRAY(SELECT s.seat FROM numa_reader.shared_reading_seats s WHERE s.reading_id=r.id ORDER BY s.seat),
                   r.host=$2,NOT r.started,r.finished,
                   CASE WHEN me.seat IS NOT NULL AND r.started THEN ARRAY(
                       SELECT COALESCE(a.name,'') FROM numa_reader.shared_reading_seats s
                       LEFT JOIN numa_reader.accounts a ON a.id=s.owner
                       WHERE s.reading_id=r.id ORDER BY s.seat) END,
                   CASE WHEN me.seat IS NOT NULL AND r.started THEN ARRAY(
                       SELECT seat FROM numa_reader.shared_reading_seats
                       WHERE reading_id=r.id AND seen<=now()-interval '35 seconds') END
            FROM numa_reader.shared_readings r LEFT JOIN numa_reader.shared_reading_seats me ON me.reading_id=r.id AND me.owner=$2
            WHERE r.id=$1 AND (me.seat IS NOT NULL OR NOT r.finished AND
                (SELECT count(*) FROM numa_reader.shared_reading_seats WHERE reading_id=r.id) < r.seat_count)
            """, connection);
        sql.Parameters.AddWithValue(id);
        sql.Parameters.AddWithValue(owner);
        await using var row = await sql.ExecuteReaderAsync(token);
        if (!await row.ReadAsync(token)) throw new KeyNotFoundException();
        var state = row.IsDBNull(7) ? null : JsonSerializer.Deserialize<SharedReading>(row.GetFieldValue<byte[]>(7), Json);
        var claimed = row.GetFieldValue<int[]>(8);
        var openSeats = Enumerable.Range(0, row.GetInt32(4)).Except(claimed).ToArray();
        var names = row.IsDBNull(12) ? [] : row.GetFieldValue<string[]>(12);
        return new(id, row.GetString(0), row.GetString(1), row.GetString(2), row.GetInt32(3), row.GetBoolean(10),
            row.GetBoolean(5), row.GetInt64(6), state, openSeats, row.GetBoolean(9), row.GetBoolean(11))
        {
            AwaySeats=row.IsDBNull(13) ? [] : row.GetFieldValue<int[]>(13),
            ReaderNames = claimed.Zip(names).Where(person => !string.IsNullOrWhiteSpace(person.Second))
                .ToDictionary(person => person.First, person => person.Second)
        };
    }

    public async Task ClaimSeatAsync(Guid id, string owner, int seat, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await using var locked = new NpgsqlCommand("SELECT seat_count FROM numa_reader.shared_readings WHERE id=$1 AND NOT finished FOR UPDATE", connection, tx);
        locked.Parameters.AddWithValue(id);
        if (await locked.ExecuteScalarAsync(token) is not int count || seat < 0 || seat >= count)
            throw new InvalidOperationException("That shared role is unavailable.");
        await using var sql = new NpgsqlCommand("""
            WITH claimed AS (
                INSERT INTO numa_reader.shared_reading_seats(reading_id,seat,owner) VALUES ($1,$3,$2)
                ON CONFLICT DO NOTHING RETURNING reading_id
            )
            UPDATE numa_reader.shared_readings r SET revision=revision+1, updated=now(), started=r.started OR
                (SELECT count(*) FROM numa_reader.shared_reading_seats WHERE reading_id=r.id) + 1 = r.seat_count
            WHERE r.id IN (SELECT reading_id FROM claimed)
            """, connection, tx);
        sql.Parameters.AddWithValue(id);
        sql.Parameters.AddWithValue(owner);
        sql.Parameters.AddWithValue(seat);
        if (await sql.ExecuteNonQueryAsync(token) != 1)
        {
            await using var existing = new NpgsqlCommand("SELECT seat FROM numa_reader.shared_reading_seats WHERE reading_id=$1 AND owner=$2", connection, tx);
            existing.Parameters.AddWithValue(id);
            existing.Parameters.AddWithValue(owner);
            if (await existing.ExecuteScalarAsync(token) is not int claimed || claimed != seat)
                throw new InvalidOperationException("That role has already been taken. Choose an available role.");
        }
        await tx.CommitAsync(token);
    }

    public async Task BeginSharedAsync(Guid id, string owner, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var sql = new NpgsqlCommand("""
            UPDATE numa_reader.shared_readings SET started=true,
                revision=CASE WHEN started THEN revision ELSE revision+1 END, updated=now()
            WHERE id=$1 AND host=$2 AND NOT finished
            """, connection);
        sql.Parameters.AddWithValue(id);
        sql.Parameters.AddWithValue(owner);
        if (await sql.ExecuteNonQueryAsync(token) != 1)
            throw new InvalidOperationException("Only the host can start this reading.");
    }

    public async Task CancelInvitationAsync(Guid id, string owner, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var sql = new NpgsqlCommand("DELETE FROM numa_reader.shared_readings WHERE id=$1 AND host=$2 AND NOT started", connection);
        sql.Parameters.AddWithValue(id);
        sql.Parameters.AddWithValue(owner);
        if (await sql.ExecuteNonQueryAsync(token) != 1) throw new InvalidOperationException("This invitation has closed.");
    }

    public async Task<RoomStatus> SharedStatusAsync(Guid id, string owner, bool heartbeat, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        const string query = """
            WITH pulse AS (
                UPDATE numa_reader.shared_reading_seats SET seen=now() WHERE reading_id=$1 AND owner=$2 AND $3
            )
            SELECT r.revision, ARRAY(SELECT s.seat FROM numa_reader.shared_reading_seats s
                WHERE s.reading_id=r.id AND s.owner<>$2 AND s.seen > now()-interval '35 seconds' ORDER BY s.seat)
            FROM numa_reader.shared_readings r JOIN numa_reader.shared_reading_seats me ON me.reading_id=r.id
            WHERE r.id=$1 AND me.owner=$2
            """;
        await using var sql = new NpgsqlCommand(query, connection);
        sql.Parameters.AddWithValue(id);
        sql.Parameters.AddWithValue(owner);
        sql.Parameters.AddWithValue(heartbeat);
        await using var row = await sql.ExecuteReaderAsync(token);
        if (!await row.ReadAsync(token)) throw new KeyNotFoundException();
        return new(row.GetInt64(0), row.GetFieldValue<int[]>(1));
    }

    public async Task SwitchSharedRoleAsync(SharedRoom room, string owner, int target, SharedReading next, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(token);
        // ClaimSeatAsync locks this same row. The revision check serializes
        // changes against joins, simultaneous switches and page turns.
        await using var update = new NpgsqlCommand("""
            UPDATE numa_reader.shared_readings SET state=$3, revision=revision+1, updated=now()
            WHERE id=$1 AND revision=$2 AND started AND NOT finished AND $4 >= 0 AND $4 < seat_count
            """, connection, tx);
        update.Parameters.AddWithValue(room.Id);
        update.Parameters.AddWithValue(room.Revision);
        update.Parameters.AddWithValue(JsonSerializer.SerializeToUtf8Bytes(next, Json));
        update.Parameters.AddWithValue(target);
        if (await update.ExecuteNonQueryAsync(token) != 1)
            throw new InvalidOperationException("The group has changed. Check the current cast.");
        await using var claim = new NpgsqlCommand("""
            UPDATE numa_reader.shared_reading_seats SET seat=$4, seen=now()
            WHERE reading_id=$1 AND owner=$2 AND seat=$3 AND NOT EXISTS
                (SELECT 1 FROM numa_reader.shared_reading_seats WHERE reading_id=$1 AND seat=$4)
            """, connection, tx);
        claim.Parameters.AddWithValue(room.Id);
        claim.Parameters.AddWithValue(owner);
        claim.Parameters.AddWithValue(room.Seat);
        claim.Parameters.AddWithValue(target);
        if (await claim.ExecuteNonQueryAsync(token) != 1)
            throw new InvalidOperationException("That character is already taken.");
        await tx.CommitAsync(token);
    }

    public async Task<bool> TrySaveSharedAsync(SharedRoom room, string owner, SharedReading next, bool finished, CancellationToken token,
        int? requireAway=null)
    {
        await using var connection = await OpenAsync(token);
        await using var sql = new NpgsqlCommand("""
            UPDATE numa_reader.shared_readings r SET state=$4, finished=$5, revision=revision+1, updated=now()
            WHERE r.id=$1 AND r.revision=$2 AND r.started AND
                EXISTS (SELECT 1 FROM numa_reader.shared_reading_seats WHERE reading_id=r.id AND owner=$3 AND seat=$6)
                AND ($7::int IS NULL OR EXISTS (SELECT 1 FROM numa_reader.shared_reading_seats
                    WHERE reading_id=r.id AND seat=$7 AND owner<>$3 AND seen<=statement_timestamp()-interval '35 seconds'
                    FOR UPDATE))
            """, connection);
        sql.Parameters.AddWithValue(room.Id);
        sql.Parameters.AddWithValue(room.Revision);
        sql.Parameters.AddWithValue(owner);
        sql.Parameters.AddWithValue(JsonSerializer.SerializeToUtf8Bytes(next, Json));
        sql.Parameters.AddWithValue(finished);
        sql.Parameters.AddWithValue(room.Seat);
        sql.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Integer,(object?)requireAway ?? DBNull.Value);
        return await sql.ExecuteNonQueryAsync(token) == 1;
    }
}
