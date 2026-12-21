using Npgsql;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IFoleyPreparationStore
{
    private const int PreparationClipLimit = 4096;

    public async Task<FoleyInventory> InventoryAsync(ISoundEdition edition, CancellationToken token)
    {
        // The catalogue projection includes format, keywords and prompt, never
        // audio. One extra row distinguishes a full library from a partial one.
        var clips = await ListClipsAsync("", true, 0, PreparationClipLimit + 1, token);
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await LockBookPublicationAsync(connection, tx, edition.Book.Id, token, exclusive: false);
        var (existing, pending) = await PreparationStateAsync(connection, tx, edition, allowDraft: true, token);
        await tx.CommitAsync(token);
        var truncated = clips.Count > PreparationClipLimit;
        return new(truncated ? clips.Take(PreparationClipLimit).ToArray() : clips, existing, pending, truncated);
    }

    public async Task<int> AppendAsync(ISoundEdition edition, IReadOnlyList<SoundPerformance> additions, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (additions.Count == 0) return 0;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(additions.Count, SoundPerformanceSheet.MaximumEvents);
        var book = edition.Book;
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await LockBookPublicationAsync(connection, tx, book.Id, token);
        // Recheck after preparation. A publisher, reviewer or competing worker
        // may have claimed a cue since the original inventory was read.
        var (existing, blocked) = await PreparationStateAsync(connection, tx, edition, allowDraft: false, token);
        var counts = existing.GroupBy(e => e.SceneId).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var accepted = new List<SoundPerformance>();
        foreach (var item in additions)
        {
            token.ThrowIfCancellationRequested();
            if (existing.Count + accepted.Count >= SoundPerformanceSheet.MaximumEvents) break;
            if (blocked.Contains((item.SceneId, item.Key)) ||
                counts.GetValueOrDefault(item.SceneId) >= StorySound.MaximumPassageSounds) continue;
            var scene = book.FindScene(item.SceneId) ?? throw new InvalidDataException("Unknown sound scene.");
            if (book.SoundFile(item.Key.Split(':', 2)[0], scene.Chapter) is not null) continue;
            accepted.Add(item);
            counts[item.SceneId] = counts.GetValueOrDefault(item.SceneId) + 1;
            ReserveSoundEvent(book, blocked, item.SceneId, item.Key);
        }
        if (accepted.Count > 0)
        {
            var sheet = new SoundPerformanceSheet(1, book.Id, book.Edition, edition.Digest, [.. accepted]);
            await WriteSoundPerformancesAsync(connection, tx, edition, sheet, replace: false, token);
        }
        await tx.CommitAsync(token);
        return accepted.Count;
    }

    private static async Task<(IReadOnlyList<SoundPerformance> Existing, HashSet<(string SceneId, string Key)> Pending)>
        PreparationStateAsync(NpgsqlConnection connection, NpgsqlTransaction tx, ISoundEdition edition,
            bool allowDraft, CancellationToken token)
    {
        var book = edition.Book;
        var pending = new HashSet<(string SceneId, string Key)>();
        await using var current = new NpgsqlCommand("""
            SELECT edition, digest FROM numa_reader.book_editions WHERE book_id=$1
            ORDER BY string_to_array(edition,'.')::integer[] DESC, edition LIMIT 1
            """, connection, tx);
        current.Parameters.AddWithValue(book.Id);
        string version;
        bool exact;
        await using (var rows = await current.ExecuteReaderAsync(token))
        {
            if (!await rows.ReadAsync(token))
            {
                if (allowDraft) return ([], pending);
                throw new InvalidOperationException("The selected book is no longer published.");
            }
            version = rows.GetString(0);
            exact = version == book.Edition && rows.GetString(1) == edition.Digest;
            if (!exact && (!allowDraft || Version.Parse(version) > Version.Parse(book.Edition)))
                throw new InvalidOperationException("The published edition changed during sound preparation.");
        }

        var existing = await ReadPublishedPerformancesAsync(connection, tx, book.Id, version, token);
        if (!exact && existing.Count > 0)
        {
            // Simulate publication for Studio without saving the draft or
            // carrying unresolved events forward as automatic matches.
            var previous = await ReadSoundEditionAsync(connection, tx, book.Id, version, token);
            var migration = SoundCarryover.Match(previous.Book, book, existing, token);
            existing = migration.Matched;
            foreach (var review in migration.Unresolved)
                ReserveSoundEvent(book, pending, review.Event.SceneId, review.Event.Key, review.Evidence);
        }
        await using var reviews = new NpgsqlCommand("""
            SELECT scene_id, event_key, evidence FROM numa_reader.pending_sound_placements
            WHERE book_id=$1 AND target_edition=$2
            """, connection, tx);
        reviews.Parameters.AddWithValue(book.Id);
        reviews.Parameters.AddWithValue(version);
        await using var reader = await reviews.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
            ReserveSoundEvent(book, pending, reader.GetString(0), reader.GetString(1), reader.GetString(2));
        foreach (var item in existing) ReserveSoundEvent(book, pending, item.SceneId, item.Key);
        return (existing, pending);
    }

    // Keep an ambiguous, relocated quote available for editorial review.
    // One physical movement may also have a shorter nested scrape or tap.
    private static void ReserveSoundEvent(BookEdition book, HashSet<(string SceneId, string Key)> blocked,
        string sceneId, string key, string? evidence = null)
    {
        blocked.Add((sceneId, key));
        if (book.FindScene(sceneId) is not { PassageSounds.Count: > 0 } scene) return;
        var fields = key.Split(':');
        if (fields.Length < 2 || !int.TryParse(fields[1], out var start)) return;
        var cue = fields[0];
        var movement = SoundPerformance.IsMovement(cue);
        if (!movement && evidence is null) return;
        var length = evidence?.Length ?? (fields.Length == 3 && int.TryParse(fields[2], out var size)
            ? size : scene.PassageSounds.FirstOrDefault(s => s.Cue == cue && s.Start == start)?.Length ?? 0);
        foreach (var sibling in scene.PassageSounds)
        {
            if (sibling.Cue != cue && !(movement && SoundPerformance.IsMovement(sibling.Cue))) continue;
            if (start < sibling.Start + sibling.Length && sibling.Start < start + length ||
                evidence is not null && scene.Passage.AsSpan(sibling.Start, sibling.Length).SequenceEqual(evidence))
                blocked.Add((sceneId, $"{sibling.Cue}:{sibling.Start}"));
        }
    }
}
