using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Numa.Core;
using Microsoft.Extensions.Configuration;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    // At turn n, moments 0 through n-1 are final. Moment n can still be cut
    // short at a source decision, so only the earlier moments are sealed.
    private const int JournalThreshold = 16;
    private const int JournalVersion = 2;
    private sealed record JournalEntry(Moment Origin,Turn Transition);
    // Copy one statement snapshot, then release the pooled connection before
    // decoding the compressed journal. The two projections share columns 0–5.
    private sealed record JournalPayload(int Revision, DateTimeOffset Updated, string BookId, int Version,
        string Head, byte[][] Entries, int FirstTurn)
    {
        internal static JournalPayload From(NpgsqlDataReader reader, bool window) =>
            new(reader.GetInt32(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetString(2),
                reader.GetInt32(3), reader.GetString(4), reader.GetFieldValue<byte[][]>(5), window ? reader.GetInt32(6) : 0);
    }

    private const string AuthorizedReading = $"""
        SELECT r.id, r.revision, r.updated, r.book_id,
               CASE WHEN jsonb_typeof(r.save_json)='array' THEN (r.save_json->>0)::int ELSE 1 END AS version,
               CASE WHEN jsonb_typeof(r.save_json)='array' THEN r.save_json->1 ELSE r.save_json END AS head
        FROM numa_reader.readings r
        WHERE {OwnedReading}
        """;

    // Normal engine updates retain the completed records by reference. A weak
    // attachment lets those updates skip serializing or re-reading the prefix.
    // The database revision check is always authoritative, even on a cache hit.
    private sealed record Prefix(Guid Id,int Revision,Turn[] Turns,Moment[] Moments,JournalDelta History,
        IReadOnlyList<ReadingEnvironmentChange>? MediaChanges)
    {
        public bool Matches(SavedRun next,int expected)
        {
            if(Id!=next.State.Id || Revision!=expected || Turns.Length>next.State.Turns.Count) return false;
            for(int i=0;i<Turns.Length;i++)
                if(!ReferenceEquals(Turns[i],next.State.Turns[i]) || !ReferenceEquals(Moments[i],next.Moments[i]))
                    return false;
            return true;
        }
    }

    private readonly ConditionalWeakTable<Turn,Prefix> prefixes=new();

    private void Attach(SavedRun save,int revision,JournalDelta history)
    {
        var turns=save.State.Turns;
        var sealedMoments=new Moment[turns.Count];
        save.Moments.CopyTo(0,sealedMoments,0,turns.Count);
        prefixes.AddOrUpdate(turns[0],new(save.State.Id,revision,[..turns],sealedMoments,history,save.JournalMediaChanges));
    }

    public Task<StoredRun> GetAsync(string owner, Guid id) => GetAsync(owner, id, null);

    public async Task<StoredRun> GetAsync(string owner, Guid id, StoredRun? known, CancellationToken token = default)
    {
        // A tab can reuse the exact snapshot it is displaying. Only this
        // store's validated snapshots participate. PostgreSQL still authorizes
        // the owner and checks the current revision in the same statement.
        var candidate = known?.Save.State.Id == id && known.Save.State.Turns.FirstOrDefault() is { } first &&
            prefixes.TryGetValue(first, out var prefix) && prefix.Matches(known.Save, known.Revision) ? known : null;
        var payload = await FetchJournalAsync(owner, id, candidate, null, null, token);
        if (payload == null) return candidate!;
        var decode = Stopwatch.GetTimestamp();
        token.ThrowIfCancellationRequested();
        var row = ReadHead(payload, id);
        if (payload.Version == JournalVersion)
            Attach(row.Save, row.Revision, Restore(row.Save, payload.Entries, token));
        else if (payload.Entries.Length != 0)
            throw new InvalidDataException("Unexpected journal for an inline reading.");
        RecordReadStage("full", "decode", decode);
        return row;
    }

    private async Task<JournalPayload?> FetchJournalAsync(string owner, Guid id, StoredRun? candidate,
        int? firstTurn, int? count, CancellationToken token)
    {
        try
        {
            return await ReadSnapshotAsync(owner, id, candidate, firstTurn, count, token);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.DeadlockDetected && !token.IsCancellationRequested)
        {
            // Another host can migrate an older schema during playback. Reopen
            // the read-only snapshot once, including its access and revision checks.
            return await ReadSnapshotAsync(owner, id, candidate, firstTurn, count, token);
        }
    }

    private async Task<JournalPayload?> ReadSnapshotAsync(string owner, Guid id, StoredRun? candidate,
        int? firstTurn, int? count, CancellationToken token)
    {
        var started = Stopwatch.GetTimestamp();
        var mode = count.HasValue ? "window" : "full";
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        var query = RecordReadStage(mode, "connection", started);
        // Use one statement snapshot. An append or deletion on another
        // connection cannot combine a previous head with a later journal.
        await using var command = new NpgsqlCommand(count.HasValue ? WindowQuery : FullQuery, connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(id);
        if (count.HasValue)
        {
            command.Parameters.AddWithValue(NpgsqlDbType.Integer, (object?)firstTurn ?? DBNull.Value);
            command.Parameters.AddWithValue(count.Value);
        }
        else
        {
            command.Parameters.AddWithValue(NpgsqlDbType.Integer, (object?)candidate?.Revision ?? DBNull.Value);
            command.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, (object?)candidate?.Updated ?? DBNull.Value);
        }
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) throw new KeyNotFoundException("This reading is unavailable.");
        var payload = reader.IsDBNull(4) && candidate != null ? null : JournalPayload.From(reader, count.HasValue);
        RecordReadStage(mode, "query-and-transfer", query);
        if (payload != null) RecordReadPayload(mode, payload.Head, payload.Entries);
        return payload;
    }

    private static readonly string FullQuery = $"""
            SELECT r.revision,r.updated,r.book_id,r.version,CASE WHEN NOT r.reusable THEN r.head END,
                   ARRAY(SELECT j.entry FROM numa_reader.reading_journal j
                         WHERE NOT r.reusable AND j.reading_id=r.id ORDER BY j.turn_no)
            FROM (SELECT r.*, COALESCE(r.revision=$3 AND r.updated=$4 AND r.version={JournalVersion},false) AS reusable
                  FROM ({AuthorizedReading}) r) r
            """;

    public async Task<ReadingEdition> ReadEditionAsync(string owner, Guid id, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var command = new NpgsqlCommand($$"""
            SELECT book_id, version, head#>>'{state,id}', head#>>'{state,bookId}',
                   head#>>'{state,edition}', head->>'editionDigest'
            FROM ({{AuthorizedReading}}) r
            """, connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(id);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) throw new KeyNotFoundException("This reading is unavailable.");
        CheckStorageVersion(reader.GetInt32(1));
        if (reader.IsDBNull(2) || !Guid.TryParse(reader.GetString(2), out var savedId) || savedId != id ||
            reader.IsDBNull(3) || reader.GetString(3) != reader.GetString(0) || reader.IsDBNull(4) || reader.IsDBNull(5))
            throw new InvalidDataException("The saved reading belongs to a different edition.");
        return new(reader.GetString(0), reader.GetString(4), reader.GetString(5));
    }

    public async Task<JournalWindow> ReadWindowAsync(string owner, Guid id, int? firstTurn, int count, CancellationToken token)
    {
        JournalWindow.Validate(firstTurn, count);
        var payload = await FetchJournalAsync(owner, id, null, firstTurn, count, token);
        var decode = Stopwatch.GetTimestamp();
        token.ThrowIfCancellationRequested();
        var result = DecodeWindow(payload!, id, firstTurn, count, token);
        RecordReadStage("window", "decode", decode);
        return result;
    }

    // A window needs the incoming transition and the beginning of its
    // delta block. The head and this interval share one statement snapshot.
    private static readonly string WindowQuery = $$"""
            WITH authorized AS MATERIALIZED ({{AuthorizedReading}}),
            positioned AS (
                SELECT r.*, (head#>>'{state,revision}')::int AS current_turn FROM authorized r
            ),
            bounds AS (
                SELECT r.*, COALESCE($3, GREATEST(0, current_turn-$4+1)) AS first_turn
                FROM positioned r
            )
            SELECT revision, updated, book_id, version, head,
                   CASE
                     WHEN version<>{{JournalVersion}} OR first_turn>current_turn THEN ARRAY[]::bytea[]
                     WHEN jsonb_typeof(head->'journalMediaChanges')='array'
                     THEN ARRAY(SELECT j.entry FROM numa_reader.reading_journal j
                                WHERE j.reading_id=r.id
                                  AND j.turn_no BETWEEN GREATEST(0,first_turn-1)/{{JournalDelta.BlockSize}}*{{JournalDelta.BlockSize}}+1
                                                    AND LEAST(current_turn,first_turn::bigint+$4)
                                ORDER BY j.turn_no)
                     ELSE ARRAY(SELECT j.entry FROM numa_reader.reading_journal j WHERE j.reading_id=r.id ORDER BY j.turn_no)
                   END, first_turn
            FROM bounds r
            """;

    private static JournalWindow DecodeWindow(JournalPayload payload, Guid id, int? firstTurn, int count, CancellationToken token)
    {
        var row = ReadHead(payload, id);
        if (payload.Version == 1) return JournalWindow.From(row, firstTurn, count);

        var save = row.Save;
        var entries = payload.Entries;
        CheckJournalHead(save);
        int first = payload.FirstTurn;
        int current = save.State.Revision;
        if (first > current) throw new KeyNotFoundException("That turn is unavailable.");
        if (save.JournalMediaChanges is not { } media)
        {
            // Older segmented saves did not carry sensory changes in the head.
            Restore(save, entries, token);
            return JournalWindow.From(row, firstTurn, count);
        }
        int last = first + Math.Min(count - 1, current - first);
        int block = Math.Max(0, first - 1) / JournalDelta.BlockSize * JournalDelta.BlockSize;
        if (entries.Length != Math.Min(current, last + 1) - block)
            throw new InvalidDataException("The reading has an incomplete journal.");

        var history = new JournalDelta();
        var moments = new List<Moment>(last - first + 1);
        var turns = new List<Turn>(moments.Capacity);
        Turn? previous = null;
        for (int i = 0; i < entries.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            int index = block + i;
            var entry = DecodeEntry(history, entries[i], index, previous);
            if (index >= first) moments.Add(entry.Origin);
            if (index + 1 >= first && index < last) turns.Add(entry.Transition);
            previous = entry.Transition;
        }
        if (last == current)
        {
            if (previous?.SceneId != save.State.SceneId)
                throw new InvalidDataException("The saved reading does not match the journal.");
            moments.Add(save.Moments[0]);
        }
        return new(row with { Save = save with { Moments = moments, State = save.State with { Turns = turns, MediaChanges = media } } }, first);
    }

    private static void CheckStorageVersion(int version)
    {
        if (version is not (1 or JournalVersion)) throw new InvalidDataException("Unknown reading storage version.");
    }

    private static long RecordReadStage(string mode, string stage, long start)
    {
        var now = Stopwatch.GetTimestamp();
        StoryMetrics.ReadingReadStage.Record(Stopwatch.GetElapsedTime(start, now).TotalMilliseconds, new("mode", mode), new("stage", stage));
        return now;
    }

    private static void RecordReadPayload(string mode, string head, byte[][] entries)
    {
        if (StoryMetrics.ReadingReadBytes.Enabled)
        {
            StoryMetrics.ReadingReadBytes.Record(Encoding.UTF8.GetByteCount(head), new("mode", mode), new("part", "head"));
            StoryMetrics.ReadingReadBytes.Record(entries.Sum(entry => entry.Length), new("mode", mode), new("part", "journal"));
        }
        StoryMetrics.JournalEntriesRead.Record(entries.Length, new KeyValuePair<string, object?>("mode", mode));
    }

    private static StoredRun ReadHead(JournalPayload payload, Guid id)
    {
        CheckStorageVersion(payload.Version);
        var save = JsonSerializer.Deserialize<SavedRun>(payload.Head, Json)
            ?? throw new InvalidDataException("The saved reading could not be decoded.");
        if (save.State.Id != id || save.State.BookId != payload.BookId)
            throw new InvalidDataException("The saved reading belongs to a different edition.");
        return new(save, payload.Revision, payload.Updated);
    }

    private static JournalDelta Restore(SavedRun save, byte[][] entries, CancellationToken token)
    {
        CheckJournalHead(save);
        if(entries.Length!=save.State.Revision)
            throw new InvalidDataException("The reading has an incomplete journal.");
        var current=save.Moments[0];
        save.Moments.Clear();
        save.Moments.EnsureCapacity(entries.Length+1);
        save.State.Turns.EnsureCapacity(entries.Length);
        var history=new JournalDelta();
        foreach(var bytes in entries)
        {
            token.ThrowIfCancellationRequested();
            var entry = DecodeEntry(history, bytes, save.State.Turns.Count, save.State.Turns.LastOrDefault());
            save.Moments.Add(entry.Origin);
            save.State.Turns.Add(entry.Transition);
        }
        if(save.State.SceneId!=current.SceneId || save.State.Turns[^1].SceneId!=current.SceneId)
            throw new InvalidDataException("The saved reading does not match the journal.");
        save.Moments.Add(current);
        return history;
    }

    private static void CheckJournalHead(SavedRun save)
    {
        if (save.State.Revision < JournalThreshold || save.State.Turns.Count != 0 ||
            save.Moments.Count != 1 || save.State.SceneId != save.Moments[0].SceneId)
            throw new InvalidDataException("The reading has an incomplete journal.");
    }

    private static JournalEntry DecodeEntry(JournalDelta history, byte[] bytes, int index, Turn? previous)
    {
        JournalEntry? entry;
        try { entry = JsonSerializer.Deserialize<JournalEntry>(history.Decode(bytes, index), Json); }
        catch (JsonException ex) { throw new InvalidDataException("A journal entry could not be decoded.", ex); }
        if (entry is not { Origin: { } origin, Transition: { } turn })
            throw new InvalidDataException("A journal entry is missing its moment or transition.");
        if (turn.Revision != index + 1 || turn.FromSceneId != origin.SceneId ||
            previous is not null && previous.SceneId != origin.SceneId)
            throw new InvalidDataException("Journal entries are out of sequence.");
        return entry;
    }

    private static byte[] EncodeEntry(SavedRun run,int index)
    {
        var turn=run.State.Turns[index];
        if(turn.Revision!=index+1 || turn.FromSceneId!=run.Moments[index].SceneId ||
            turn.SceneId!=run.Moments[index+1].SceneId)
            throw new InvalidDataException("A journal transition does not match the saved moments.");
        return JsonSerializer.SerializeToUtf8Bytes(new JournalEntry(run.Moments[index],turn),Json);
    }

    private async Task<Prefix?> SealedPrefixAsync(string owner,SavedRun save,int expected)
    {
        if(prefixes.TryGetValue(save.State.Turns[0],out var prefix) && prefix.Matches(save,expected))
            return prefix;

        // A first migration, independently deserialized snapshot, or update
        // from another store instance must still preserve the committed prefix.
        var prior=await GetAsync(owner,save.State.Id);
        if(prior.Revision!=expected || prior.Save.State.Revision>save.State.Revision ||
            prior.Save.EditionDigest!=save.EditionDigest)
            throw new InvalidOperationException("The saved reading changed. Reload before continuing.");
        for(int i=0;i<prior.Save.State.Turns.Count;i++)
            if(!EncodeEntry(prior.Save,i).AsSpan().SequenceEqual(EncodeEntry(save,i)))
                throw new InvalidOperationException("Previously recorded turns cannot be replaced. Fork the reading first.");
        return prior.Save.State.Turns.Count>0 && prefixes.TryGetValue(prior.Save.State.Turns[0],out var attached)
            ? attached : null;
    }

    public async Task<StoredRun> WriteAsync(string owner,PublishedBook book,SavedRun save,int? expected,
        CancellationToken token=default) =>
        (await WriteHeadAsync(owner,book,save,expected,null,token)).Row;

    private async Task<(StoredRun Row,bool Enqueued)> WriteHeadAsync(string owner,PublishedBook book,SavedRun save,
        int? expected,ReviewRequest? offer,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var fence=save.ReviewFence;
        if (fence!=null)
        {
            CheckReviewWrite(fence,owner,save,expected);
            save=save with {ReviewFence=null,ReviewedOperation=fence.Request.Key.Operation};
        }
        else if (save.ReviewedOperation!=null) save=save with {ReviewedOperation=null};
        var state=save.State;
        var scene=book.Scene(state.SceneId);
        if(state.BookId!=book.Book.Id || state.Edition!=book.Book.Edition || save.EditionDigest!=book.Digest ||
            state.Revision!=state.Turns.Count || save.Moments.Count!=state.Revision+1 ||
            save.Moments[^1].SceneId!=state.SceneId)
            throw new InvalidDataException("The reading does not match its edition or turn count.");
        var revision=expected.HasValue ? checked(expected.Value+1) : 0;
        var segmented=state.Revision>=JournalThreshold;
        var prefix=segmented && expected is int prior ? await SealedPrefixAsync(owner,save,prior) : null;
        int sealedCount=prefix?.Turns.Length ?? 0;
        var history=prefix?.History.Copy() ?? new JournalDelta();
        var entries=new byte[segmented ? state.Revision-sealedCount : 0][];
        for(int i=0;i<entries.Length;i++)
        {
            token.ThrowIfCancellationRequested();
            var current=EncodeEntry(save,sealedCount+i);
            entries[i]=history.Encode(current,sealedCount+i);
        }
        string payload;
        if(segmented)
        {
            // Reuse the validated prefix of sensory changes and add just the
            // newly sealed transitions, even for long readings.
            var media = prefix?.MediaChanges;
            var newChanges = ReadingEnvironmentChange.FromTurns(state.Turns.Skip(media is null ? 0 : sealedCount)).ToArray();
            save = save with { JournalMediaChanges = media is null ? newChanges :
                newChanges.Length == 0 ? media : [.. media, .. newChanges] };
            var head=save with { State=state with { Turns=[] },Moments=[save.Moments[^1]],
                JournalArrivalMinute=book.Metadata.WeatherByScene?.ContainsKey(scene.Id)==true ? save.SceneArrivalMinute() : null };
            payload=JsonSerializer.Serialize(new object[]{JournalVersion,head},Json);
        }
        else payload=JsonSerializer.Serialize(save,Json);
        if(StoryMetrics.SaveBytes.Enabled)
            StoryMetrics.SaveBytes.Record(checked(Encoding.UTF8.GetByteCount(payload)+entries.Sum(e=>e.Length)));

        const string insert="""
            INSERT INTO numa_reader.readings(id,owner,revision,updated,scene_title,ended,save_json,book_id,title)
            SELECT $1,$2,$3,statement_timestamp(),$4,$5,$6,$7,$8
            WHERE numa_reader.can_read_upload($2,$7,true)
            ON CONFLICT (id) DO NOTHING RETURNING id,updated
            """;
        const string update="""
            UPDATE numa_reader.readings
            SET revision=$3,updated=statement_timestamp(),scene_title=$4,ended=$5,save_json=$6
            WHERE id=$1 AND owner=$2 AND book_id=$7 AND revision=$8
              AND numa_reader.can_read_upload(owner,book_id,true)
              AND CASE WHEN jsonb_typeof(save_json)='array'
                  THEN save_json->>0='2' AND (save_json#>>'{1,state,revision}')::int=$9
                       AND save_json#>>'{1,editionDigest}'=$11
                  ELSE $9=0 AND save_json->>'editionDigest'=$11 END
            RETURNING id,updated
            """;
        // An optimistic update that lost the race produces no rows for the
        // append or recovery marker. Both changes roll back with the head.
        var chapterWork = ChapterPlanning.Eligible(book.Book,save)
            ? QueueChapterWork(modelConfig?.GetValue<bool>(ChapterExecutionOptions.ExternalKey)==true)
            : ClearChapterWork;
        var sql=$"""
            WITH saved AS ({(expected.HasValue ? update : insert)}),
            appended AS (
                INSERT INTO numa_reader.reading_journal(reading_id,turn_no,entry)
                SELECT saved.id,$9+part.ordinal::int,part.value
                FROM saved CROSS JOIN unnest($10::bytea[]) WITH ORDINALITY AS part(value,ordinal)
            ),
            chapter_work AS ({chapterWork})
            SELECT updated FROM saved
            """;
        await using var connection=await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        if (!expected.HasValue) await EnsureCatalogAsync(connection, token);
        await using var transaction = expected.HasValue && fence==null && offer==null ? null :
            await connection.BeginTransactionAsync(token);
        if (fence!=null) await LockReviewAsync(connection,transaction!,fence,token);
        else if (offer!=null) await LockReviewAdmissionAsync(connection,transaction!,token);
        else if (transaction is not null) await CheckReadingEditionAsync(connection, transaction, book, token);
        await using var command=new NpgsqlCommand(sql,connection,transaction);
        var detour=save.Moments[^1].Detour;
        command.Parameters.AddWithValue(state.Id);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(revision);
        command.Parameters.AddWithValue(detour?.Title ?? scene.Title);
        command.Parameters.AddWithValue(scene.Ending || detour?.Ending==true);
        command.Parameters.Add(new NpgsqlParameter{NpgsqlDbType=NpgsqlDbType.Jsonb,Value=payload});
        command.Parameters.AddWithValue(book.Book.Id);
        if(expected is int previous) command.Parameters.AddWithValue(previous);
        else command.Parameters.AddWithValue(book.Book.Title);
        command.Parameters.AddWithValue(sealedCount);
        command.Parameters.Add(new NpgsqlParameter{NpgsqlDbType=NpgsqlDbType.Array|NpgsqlDbType.Bytea,Value=entries});
        if(expected.HasValue) command.Parameters.AddWithValue(save.EditionDigest);
        DateTimeOffset updated;
        await using(var result=await command.ExecuteReaderAsync(token))
        {
            if(!await result.ReadAsync(token))
                throw new InvalidOperationException("This reading changed in another tab. Refresh it before choosing again.");
            updated=result.GetFieldValue<DateTimeOffset>(0);
        }
        if (fence!=null) await ConsumeReviewAsync(connection,transaction!,fence,token);
        // The row above passed the existing optimistic update, including the
        // sealed journal prefix. The admission query now sees the new head in
        // this transaction. Either both records commit or neither is visible.
        // A full queue is an explicit decline, not a failed reading turn.
        bool enqueued=offer!=null && await OfferInTransactionAsync(connection,transaction!,offer,token);
        if (transaction is not null) await transaction.CommitAsync(token);
        if (enqueued) Volatile.Write(ref reviewTableReady,true);
        if(segmented) Attach(save,revision,history);
        return (new StoredRun(save,revision,updated),enqueued);
    }
}
