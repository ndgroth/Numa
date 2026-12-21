using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    // The local Studio catalogue covers every pack. Only verified CC0 sources
    // can also enter the reader's generated_sounds and playback catalogue.
    public async Task<int> ImportFoleyPacksAsync(FoleyPackIndex index, CancellationToken token)
    {
        RequireLocalFoleyDatabase();
        if (index.Error is not null) throw new InvalidDataException(index.Error);
        var clips = index.Clips.Where(c => c.SharedEligible).ToArray();
        if (index.Clips.Count == 0) return 0;
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await using var setup = new NpgsqlCommand("""
            SELECT pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('numa_reader.foley_packs.v1', 0));
            CREATE TABLE IF NOT EXISTS numa_reader.foley_pack_sources (
                recording_id bytea PRIMARY KEY REFERENCES numa_reader.generated_sounds(recording_id) ON DELETE CASCADE,
                pack text NOT NULL, archive_name text NOT NULL, member_name text NOT NULL,
                licence text NOT NULL CHECK (licence='CC0'), ucs_version text NOT NULL,
                cat_id text NOT NULL, category text NOT NULL, subcategory text NOT NULL,
                classification_method text NOT NULL, needs_review boolean NOT NULL,
                start_ms integer NOT NULL CHECK (start_ms >= 0),
                duration_ms integer NOT NULL CHECK (duration_ms > 0),
                is_take boolean NOT NULL
            );
            DO $$ BEGIN
                IF NOT EXISTS (SELECT FROM pg_catalog.pg_attribute
                    WHERE attrelid='numa_reader.foley_pack_sources'::regclass
                    AND attname='metadata_hash' AND NOT attisdropped) THEN
                    ALTER TABLE numa_reader.foley_pack_sources
                        ADD COLUMN provider_keywords text,
                        ADD COLUMN manual_keywords boolean NOT NULL DEFAULT false,
                        ADD COLUMN source_fingerprint text,
                        ADD COLUMN metadata_hash bytea CHECK (octet_length(metadata_hash)=32);
                END IF;
            END $$;
            CREATE TABLE IF NOT EXISTS numa_reader.local_foley_recordings (
                recording_id bytea PRIMARY KEY CHECK (octet_length(recording_id)=32),
                shared_id bytea REFERENCES numa_reader.foley_pack_sources(recording_id) ON DELETE CASCADE,
                content_hash bytea NOT NULL CHECK (octet_length(content_hash)=32),
                private_audio bytea,
                ucs_version text NOT NULL,
                clip jsonb NOT NULL,
                CHECK ((shared_id IS NOT NULL AND recording_id=shared_id AND private_audio IS NULL)
                    OR (shared_id IS NULL AND private_audio IS NOT NULL AND
                        octet_length(private_audio) BETWEEN 12 AND 25165824 AND sha256(private_audio)=content_hash)),
                CHECK (clip->>'id'=encode(recording_id,'hex') AND clip->>'hash'=encode(content_hash,'hex'))
            );
            """, connection, tx);
        await setup.ExecuteNonQueryAsync(token);

        // Check a projection first. Reopening Studio should neither decode every
        // MP3 again nor reset a user's approvals or edited search keywords.
        var existing = new Dictionary<string, (string Audio, byte[]? Metadata)>(StringComparer.OrdinalIgnoreCase);
        await using (var lookup = new NpgsqlCommand("""
            SELECT encode(recording_id,'hex'), encode(content_hash,'hex'), metadata_hash
            FROM numa_reader.generated_sounds JOIN numa_reader.foley_pack_sources USING (recording_id)
            WHERE recording_id = ANY($1)
            """, connection, tx))
        {
            lookup.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Bytea,
                clips.Select(c => Convert.FromHexString(c.Id)).ToArray());
            await using var reader = await lookup.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token))
                existing.Add(reader.GetString(0), (reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetFieldValue<byte[]>(2)));
        }

        foreach (var clip in clips)
        {
            token.ThrowIfCancellationRequested();
            var metadata = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                index.UcsVersion, clip.CatId, clip.Category, clip.Subcategory, clip.Method, clip.Review,
                clip.Title, clip.Keywords, clip.SourceFingerprint, clip.Loop
            }));
            if (existing.TryGetValue(clip.Id, out var hash))
            {
                if (!hash.Audio.Equals(clip.Hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("A Foley recording changed without a new identifier.");
                if (!metadata.AsSpan().SequenceEqual(hash.Metadata))
                    await RefreshFoleyMetadataAsync(connection, tx, index.UcsVersion, clip, metadata, token);
                continue;
            }
            await InsertFoleyClipAsync(connection, tx, index.UcsVersion, clip, metadata, await index.ReadAudioAsync(clip, token), token);
        }
        var privateAdded = await SyncLocalRecordingsAsync(connection, tx, index, token);
        await tx.CommitAsync(token);
        return clips.Length - existing.Count + privateAdded;
    }

    private static async Task RefreshFoleyMetadataAsync(NpgsqlConnection connection, NpgsqlTransaction tx,
        string ucsVersion, FoleyPackClip clip, byte[] metadata, CancellationToken token)
    {
        // A user may edit tags while sync runs. Decide under the recording lock,
        // preserving legacy tags if we don't know the previous imported value.
        await using var update = new NpgsqlCommand("""
            WITH prior AS (
                SELECT g.context_hash, g.prompt_revision, s.manual_keywords OR
                    g.keywords <> COALESCE(s.provider_keywords, $3) AS keep_tags
                FROM numa_reader.generated_sounds g JOIN numa_reader.foley_pack_sources s USING (recording_id)
                WHERE recording_id=$1 FOR UPDATE OF g
            ), refreshed AS (
                UPDATE numa_reader.generated_sound_prompts p SET prompt=$2
                FROM prior WHERE p.context_hash=prior.context_hash AND p.revision=prior.prompt_revision
                RETURNING p.revision, prior.keep_tags
            ), recording AS (
                UPDATE numa_reader.generated_sounds g SET prompt=$2, prompt_revision=r.revision,
                    keywords=CASE WHEN r.keep_tags THEN g.keywords ELSE $3 END, loop=$4, match_hash=$5
                FROM refreshed r WHERE g.recording_id=$1 RETURNING r.keep_tags
            )
            UPDATE numa_reader.foley_pack_sources SET provider_keywords=$3, manual_keywords=recording.keep_tags,
                ucs_version=$6, cat_id=$7, category=$8, subcategory=$9, classification_method=$10,
                needs_review=$11, source_fingerprint=$12, metadata_hash=$13
            FROM recording WHERE recording_id=$1
            """, connection, tx);
        var p = update.Parameters;
        p.AddWithValue(Convert.FromHexString(clip.Id));
        p.AddWithValue(clip.Title);
        p.AddWithValue(clip.Keywords);
        p.AddWithValue(clip.Loop);
        p.AddWithValue(new SoundFormat((clip.DurationMs + 999) / 1000, clip.Loop).MatchHash(clip.Title));
        p.AddWithValue(ucsVersion);
        p.AddWithValue(clip.CatId);
        p.AddWithValue(clip.Category);
        p.AddWithValue(clip.Subcategory);
        p.AddWithValue(clip.Method);
        p.AddWithValue(clip.Review);
        p.AddWithValue(clip.SourceFingerprint);
        p.AddWithValue(metadata);
        if (await update.ExecuteNonQueryAsync(token) != 1)
            throw new InvalidDataException("The saved Foley recording changed during catalogue refresh.");
    }

    private static async Task InsertFoleyClipAsync(NpgsqlConnection connection, NpgsqlTransaction tx,
        string ucsVersion, FoleyPackClip clip, byte[] metadata, byte[] audio, CancellationToken token)
    {
        if (audio.LongLength is < 12 or > StoryRecording.MaximumBytes ||
            clip.DurationMs is < 1 or > StoryRecording.MaximumCatalogueSeconds * 1000)
            throw new InvalidDataException("The recording exceeds the Foley catalogue limits.");
        var format = new SoundFormat((clip.DurationMs + 999) / 1000, clip.Loop);
        await using var insert = new NpgsqlCommand("""
            WITH seeded AS (
                INSERT INTO numa_reader.generated_sound_prompts(context_hash, prompt)
                VALUES ($1, $2) RETURNING context_hash, revision, prompt
            ), recording AS (
                INSERT INTO numa_reader.generated_sounds
                    (recording_id,context_hash,prompt_revision,prompt,model,content_hash,content,
                     duration_seconds,loop,match_hash,approved,keywords)
                SELECT $3,context_hash,revision,prompt,$4,$5,$6,$7,$8,$9,$10,$11 FROM seeded
                RETURNING recording_id
            )
            INSERT INTO numa_reader.foley_pack_sources
                (recording_id,pack,member_name,licence,cat_id,category,subcategory,start_ms,duration_ms,is_take,
                 archive_name,ucs_version,classification_method,needs_review,provider_keywords,source_fingerprint,metadata_hash)
            SELECT recording_id,$12,$13,$14,$15,$16,$17,$18,$19,$20,$21,$22,$23,$24,$11,$25,$26 FROM recording
            """, connection, tx);
        var p = insert.Parameters;
        p.AddWithValue(SHA256.HashData(Encoding.UTF8.GetBytes($"numa.foley-pack.v1\n{clip.Id}")));
        p.AddWithValue(clip.Title);
        p.AddWithValue(Convert.FromHexString(clip.Id));
        p.AddWithValue($"{clip.Licence} · {clip.Pack}");
        p.AddWithValue(Convert.FromHexString(clip.Hash));
        p.AddWithValue(audio);
        p.AddWithValue(checked((short)format.Seconds));
        p.AddWithValue(format.Loop);
        p.AddWithValue(format.MatchHash(clip.Title));
        p.AddWithValue(!clip.IsTake);
        p.AddWithValue(clip.Keywords);
        p.AddWithValue(clip.Pack);
        p.AddWithValue(clip.Member);
        p.AddWithValue(clip.Licence);
        p.AddWithValue(clip.CatId);
        p.AddWithValue(clip.Category);
        p.AddWithValue(clip.Subcategory);
        p.AddWithValue(clip.StartMs);
        p.AddWithValue(clip.DurationMs);
        p.AddWithValue(clip.IsTake);
        p.AddWithValue(clip.Archive);
        p.AddWithValue(ucsVersion);
        p.AddWithValue(clip.Method);
        p.AddWithValue(clip.Review);
        p.AddWithValue(clip.SourceFingerprint);
        p.AddWithValue(metadata);
        await insert.ExecuteNonQueryAsync(token);
    }
}
