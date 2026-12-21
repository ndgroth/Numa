using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : ISoundCatalogueStore
{
    // Keep the index expression identical to the first, selective query predicate.
    // No embedding server or database extension is required.
    private const string SoundDocument = "pg_catalog.to_tsvector('pg_catalog.simple', keywords || ' ' || prompt)";
    // A negative list such as "no voices, traffic or thunder" runs through
    // the end of the clause, including its commas.
    private const string AudibleDocument = $"""
        (pg_catalog.setweight(pg_catalog.to_tsvector('pg_catalog.simple',
            pg_catalog.regexp_replace(keywords, $7, ' ', 'gi')), 'A') ||
         pg_catalog.setweight(pg_catalog.to_tsvector('pg_catalog.simple',
            pg_catalog.regexp_replace(prompt, $7, ' ', 'gi')), 'B'))
        """;

    private static async Task EnsureSoundSearchAsync(NpgsqlConnection connection, NpgsqlTransaction tx)
    {
        await using var command = new NpgsqlCommand($"""
            DO $$ BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_attribute
                    WHERE attrelid='numa_reader.generated_sounds'::regclass
                      AND attname='keywords' AND NOT attisdropped) THEN
                    ALTER TABLE numa_reader.generated_sounds ADD COLUMN keywords text NOT NULL DEFAULT ''
                        CHECK (length(keywords) <= 240);
                END IF;
            END $$;
            CREATE INDEX IF NOT EXISTS generated_sounds_words
                ON numa_reader.generated_sounds USING gin ({SoundDocument});
            """,connection,tx);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<bool> SetKeywordsAsync(byte[] id, string keywords, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection,token);
        await using var command = new NpgsqlCommand(
            "UPDATE numa_reader.generated_sounds SET keywords=$2 WHERE recording_id=$1", connection);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(keywords);
        return await command.ExecuteNonQueryAsync(token) == 1;
    }

    public async Task<IReadOnlyList<SoundClip>> ListClipsAsync(string search, bool approvedOnly, int offset,
        int take, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection,token);
        // After generation Studio links directly to the returned recording,
        // including a take that was already on an older page.
        var exact = SoundSearch.IsRecordingId(search);
        var predicate = exact ? "recording_id=$1" : "$1::text=''";
        var rank = "";
        var indexed = "";
        string? audible = null, direct = null;
        if (!exact && search.Length > 0)
        {
            var terms = SoundSearch.Terms(search);
            if (terms.Count == 0) return [];
            var required = terms.Where(term => !term.Excluded).ToArray();
            // A purely negative query must find an explicit exclusion. It must
            // never scan the entire library for everything missing that sound.
            indexed = string.Join(" & ", (required.Length > 0 ? required : terms).Select(Alternatives).Distinct());
            audible = string.Join(" & ", terms.Select(term => (term.Excluded ? "!" : "") + Alternatives(term)).Distinct());
            direct = string.Join(" & ", terms.Select(term => (term.Excluded ? "!" : "") + term.Word));
            predicate = $"""
                {SoundDocument} @@ pg_catalog.to_tsquery('pg_catalog.simple', $1)
                AND {AudibleDocument} @@ pg_catalog.to_tsquery('pg_catalog.simple', $5)
                """;
            rank = $"""
                ({AudibleDocument} @@ pg_catalog.to_tsquery('pg_catalog.simple', $6)) DESC,
                pg_catalog.ts_rank_cd({AudibleDocument}, pg_catalog.to_tsquery('pg_catalog.simple', $5)) DESC,
                """;
        }
        await using var command = new NpgsqlCommand($"""
            SELECT recording_id,prompt,duration_seconds,loop,model,approved,created,keywords
            FROM numa_reader.generated_sounds
            WHERE {predicate} AND (NOT $2 OR approved)
            ORDER BY {rank} created DESC,recording_id DESC LIMIT $3 OFFSET $4
            """,connection);
        command.Parameters.AddWithValue(exact ? Convert.FromHexString(search) : indexed);
        command.Parameters.AddWithValue(approvedOnly);
        command.Parameters.AddWithValue(take);
        command.Parameters.AddWithValue(offset);
        if (audible != null)
        {
            command.Parameters.AddWithValue(audible);
            command.Parameters.AddWithValue(direct!);
            command.Parameters.AddWithValue(SoundSearch.PostgresExclusions);
        }
        await using var reader = await command.ExecuteReaderAsync(token);
        var clips = new List<SoundClip>();
        while (await reader.ReadAsync(token))
        {
            clips.Add(new(Convert.ToHexStringLower(reader.GetFieldValue<byte[]>(0)),reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetInt16(2),reader.IsDBNull(3) ? null : reader.GetBoolean(3),
                reader.GetString(4),reader.GetBoolean(5),reader.GetDateTime(6)) { Keywords = reader.GetString(7) });
        }
        return clips;
    }

    private static string Alternatives(SoundSearchTerm term) => term.Alternatives.Count == 1 && term.Word.Length >= 4
        ? $"{term.Word}:*" : $"({string.Join(" | ", term.Alternatives)})";

    public async Task<bool> ApproveClipAsync(byte[] id, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection,token);
        await using var command = new NpgsqlCommand(
            "UPDATE numa_reader.generated_sounds SET approved=true WHERE recording_id=$1",connection);
        command.Parameters.AddWithValue(id);
        return await command.ExecuteNonQueryAsync(token) == 1;
    }
}
