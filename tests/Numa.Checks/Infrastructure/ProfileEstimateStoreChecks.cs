using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ProfileEstimateStoreChecks
{
    private const string Version = "profile-test-v1";

    internal static async Task<ProfileEstimateBatch> WriteAsync(PostgresReadingStore store, PublishedBook book)
    {
        var scene = book.Book.Scenes.First(s => s.ViewpointId != "source-narrator");
        var other = book.Book.Scenes.First(s => s.ViewpointId != scene.ViewpointId && s.ViewpointId != "source-narrator");
        var point = new ProfilePoint(scene.ViewpointId, null, "confidence", scene.Chapter, 1, 23,
            true, "Ollama estimate · " + scene.Passage[..Math.Min(120, scene.Passage.Length)], scene.Id, scene.Chapter);
        var batch = new ProfileEstimateBatch(point.ActorId, null, point.Chapter, [point]);
        Task<ProfileEstimateBatch> Store(ProfileEstimateBatch value) =>
            store.StoreEstimatesAsync(book, Version, value, default);
        var results = await Task.WhenAll(Store(batch), Store(batch with { Points = [point with { Value = 71 }] }));
        Check.That(results[0].Points is [{ Value: 23 or 71 }] && results[0].Points.SequenceEqual(results[1].Points),
            "Concurrent analyses return the same immutable score.");
        var directed = batch with { TargetId = other.ViewpointId, Points = [] };
        await Store(directed);
        var retry = await Store(directed with { Points = [point with { TargetId = other.ViewpointId }] });
        var loaded = await store.LoadEstimatesAsync(book, Version, default);
        Check.That(retry.Points.Count == 0 && loaded.Count == 2 &&
            loaded.Single(b => b.TargetId == null).Points.SequenceEqual(results[0].Points) &&
            loaded.Single(b => b.TargetId == other.ViewpointId).Points.Count == 0 &&
            (await store.LoadEstimatesAsync(book, "profile-test-v2", default)).Count == 0,
            "Successful empty analyses, personal ratings and analysis versions stay separate.");
        var stale = book with { Digest = new string('0', 64) };
        Check.That((await store.LoadEstimatesAsync(stale, Version, default)).Count == 0,
            "A different edition digest cannot read previous proposals.");
        await Check.ThrowsAsync<InvalidOperationException>(() => store.StoreEstimatesAsync(stale, Version, batch, default),
            "A changed digest cannot win a concurrent analysis.");
        foreach (var invalid in new[]
        {
            point with { ActorId = other.ViewpointId }, point with { Chapter = point.Chapter + 1 },
            point with { ThroughChapter = point.Chapter + 1 }, point with { Value = 101 },
            point with { Minute = ProfileTimeline.MinutesPerChapter }, point with { Evidence = new string('x', 601) },
            point with { Duration = ProfileDuration.FromHere }, point with { Step = false }
        })
            await Check.ThrowsAsync<InvalidDataException>(() => Store(batch with { Points = [invalid] }),
                "Only bounded proposals for the specified edition scope enter the cache.");
        await Check.ThrowsAsync<InvalidDataException>(() => Store(batch with
        {
            Points = Enumerable.Range(0, 42).Select(i => point with { Minute = i }).ToArray()
        }), "A batch cannot exceed the analysis contract.");
        await AuthorAsync(store, book, point);
        return batch;
    }

    private static async Task AuthorAsync(IProfileAuthorStore store, PublishedBook book, ProfilePoint estimate)
    {
        var point = estimate with { Evidence = null, SceneId = null, ThroughChapter = null, Value = 0,
            Duration = ProfileDuration.ChapterOnly };
        Task<ProfileAuthorSettings> Save(long expected, params ProfilePoint[] points) =>
            store.SaveAuthorProfilesAsync(book, expected, points, default);
        Check.That(await store.LoadAuthorProfilesAsync(book, default) is { Revision: 0, Points.Count: 0 } &&
            await Save(0, point) is { Revision: 1 }, "The edition starts without author adjustments.");
        await Check.ThrowsAsync<InvalidOperationException>(() => Save(0), "Concurrent initial saves cannot overwrite an author.");
        await Check.ThrowsAsync<InvalidDataException>(() => Save(1, estimate), "A private estimate cannot be an author edit.");
        await Check.ThrowsAsync<InvalidDataException>(() => Save(1, point, point), "Duplicate author anchors are rejected.");
        await Check.ThrowsAsync<InvalidDataException>(() => Save(1, Enumerable.Repeat(point, 2049).ToArray()),
            "The author settings cannot exceed the point limit.");
        var loaded = await store.LoadAuthorProfilesAsync(book, default);
        Check.That(loaded.Revision == 1 && loaded.Points.SequenceEqual([point]) &&
            await Save(1) is { Revision: 2, Points.Count: 0 }, "Zero is a valid author score, and clearing advances the revision.");
        await Check.ThrowsAsync<InvalidOperationException>(() => Save(1, point),
            "A stale editor cannot reinstate cleared settings.");
        await Save(2, point with { Duration = ProfileDuration.FromHere });
    }

    internal static async Task RetiredAsync(PostgresReadingStore store, PublishedBook previous,
        PublishedBook current, ProfileEstimateBatch batch)
    {
        Check.That((await store.LoadEstimatesAsync(previous, Version, default)).Count == 0 &&
            (await store.LoadEstimatesAsync(current, Version, default)).Count == 0 &&
            await store.LoadAuthorProfilesAsync(current, default) is { Revision: 0, Points.Count: 0 },
            "A replacement edition starts with no inherited profile estimates or author adjustments.");
        await Check.ThrowsAsync<InvalidOperationException>(
            () => store.StoreEstimatesAsync(previous, Version, batch, default),
            "A delayed analysis cannot recreate retired edition data.");
        await Check.ThrowsAsync<InvalidOperationException>(() => store.SaveAuthorProfilesAsync(previous, 0, [], default),
            "A stale editor cannot recreate retired edition settings.");
    }
}
