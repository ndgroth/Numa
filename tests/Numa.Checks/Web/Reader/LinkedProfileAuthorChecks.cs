using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static class LinkedProfileAuthorChecks
{
    internal sealed class Host(string root) : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ContentRootPath { get; set; } = root;
        public string WebRootPath { get; set; } = root;
        public string ApplicationName { get; set; } = "Reader";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class Fallback : IProfileAuthorStore, IProfileEstimateStore
    {
        internal int Calls { get; private set; }
        public Task<ProfileAuthorSettings> LoadAuthorProfilesAsync(PublishedBook book, CancellationToken token)
        {
            Calls++;
            return Task.FromResult(new ProfileAuthorSettings(7, []));
        }
        public Task<ProfileAuthorSettings> SaveAuthorProfilesAsync(PublishedBook book, long expected,
            IReadOnlyList<ProfilePoint> points, CancellationToken token) =>
            throw new InvalidOperationException("Unexpected fallback save.");
        public Task<IReadOnlyList<ProfileEstimateBatch>> LoadEstimatesAsync(PublishedBook book, string version,
            CancellationToken token)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<ProfileEstimateBatch>>([]);
        }
        public Task<ProfileEstimateBatch> StoreEstimatesAsync(PublishedBook book, string version,
            ProfileEstimateBatch batch, CancellationToken token)
        {
            Calls++;
            return Task.FromResult(batch);
        }
    }

    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-linked-profile-");
        try
        {
            var host = new Host(root.CreateSubdirectory("reader").FullName);
            var directory = root.CreateSubdirectory("book/world-details/continuity");
            string path = Path.Combine(directory.FullName, "profiles.json");
            var fallback = new Fallback();
            LinkedProfileAuthors Store(string file) => new(fallback, new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["Numa:Studio:ProfileSources:harbour"] = file }).Build(), host);
            var store = Store("../book/world-details/continuity/profiles.json");
            var book = new PublishedBook(new() { Id = "harbour", Edition = "1.0",
                Scenes = [new() { Id = "quay", Chapter = 1, ViewpointId = "pilot",
                    People = [new() { Id = "mate", Name = "Robin" }] }] },
                new(), new string('A', 64), new Dictionary<string, string>()) { DatabaseBacked = true };
            var point = new ProfilePoint("pilot", null, "caution", 1, 23, 0, true, Duration: ProfileDuration.FromHere);
            Check.That(await store.LoadAuthorProfilesAsync(book, default) is { Revision: 0, Points.Count: 0 } &&
                !File.Exists(path), "A new linked profile can be inspected without creating a source file.");
            var estimate = point with { Duration = ProfileDuration.UntilNextPoint, Value = 68,
                Evidence = "Llama estimate · The pilot checks the tide.", ThroughChapter = 1 };
            var batch = new ProfileEstimateBatch("pilot", null, 1, [estimate]);
            var winners = await Task.WhenAll(store.StoreEstimatesAsync(book, "first", batch, default),
                Store(path).StoreEstimatesAsync(book, "later", batch with { Points = [estimate with { Value = 24 }] }, default));
            Check.That(winners[0].Points.SequenceEqual(winners[1].Points) &&
                await store.LoadAuthorProfilesAsync(book, default) is { Revision: 0, Points.Count: 0 },
                "Concurrent approvals keep a single winner without consuming a manual revision.");
            var other = book with { Book = new() { Id = "port", Edition = book.Book.Edition, Scenes = book.Book.Scenes } };
            var otherStore = new LinkedProfileAuthors(fallback, new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["Numa:Studio:ProfileSources:port"] = path }).Build(), host);
            var prior = await File.ReadAllTextAsync(path);
            Check.That((await otherStore.LoadEstimatesAsync(other, "first", default)).Count == 0 &&
                (await store.LoadEstimatesAsync(book with { Digest = new string('B', 64) }, "first", default)).Count == 0 &&
                await File.ReadAllTextAsync(path) == prior, "Linked approvals require the exact book ID and digest.");
            var saved = await store.SaveAuthorProfilesAsync(book, 0, [point], default);
            var directed = new ProfileEstimateBatch("pilot", "mate", 1, [estimate with { TargetId = "mate" }]);
            await Store(path).StoreEstimatesAsync(book, "new-model", directed, default);
            var approved = await Store(path).LoadEstimatesAsync(book, "unrelated-model", default);
            Check.That(approved.Count == 2 && approved.Single(b => b.TargetId == null).Points.SequenceEqual(winners[0].Points) &&
                approved.Single(b => b.TargetId == "mate").Points.SequenceEqual(directed.Points),
                "Manual edits and model changes preserve both the personal and directed evidence.");
            var reloaded = await Store(path).LoadAuthorProfilesAsync(book, default);
            Check.That(saved.Revision == 1 && reloaded.Revision == 1 && reloaded.Points.SequenceEqual([point]),
                "The single linked source retains an explicit zero and its duration.");
            host.EnvironmentName = HomeReader.EnvironmentName;
            Check.That(await store.LoadAuthorProfilesAsync(book, default) is { Revision: -1, Points.Count: 1 } &&
                (await store.LoadEstimatesAsync(book, "first", default)).Count == 2,
                "The local Home reader can consult the same approved scores without editing access.");
            await Check.ThrowsAsync<InvalidOperationException>(() => store.SaveAuthorProfilesAsync(book, 1, [], default),
                "A Home session cannot write an author profile.");
            await Check.ThrowsAsync<InvalidOperationException>(() => store.StoreEstimatesAsync(book, "first", batch, default),
                "A Home session cannot start an editorial update.");
            host.EnvironmentName = Environments.Development;
            await Check.ThrowsAsync<InvalidOperationException>(() => Store(path).SaveAuthorProfilesAsync(book, 0, [], default),
                "A second editor cannot replace a newer file.");
            var changed = book with { Digest = new string('B', 64) };
            Check.That(await store.LoadAuthorProfilesAsync(changed, default) is { Revision: -1, Points.Count: 0 } &&
                (await store.LoadEstimatesAsync(changed, "first", default)).Count == 0,
                "An outdated linked source is read-only and cannot influence the current edition.");
            await Check.ThrowsAsync<InvalidOperationException>(() => store.StoreEstimatesAsync(changed, "first", batch, default),
                "A delayed analysis cannot overwrite another edition.");
            await Check.ThrowsAsync<InvalidOperationException>(() => store.SaveAuthorProfilesAsync(changed, 1, [], default),
                "A different edition digest cannot overwrite the linked author source.");
            Check.That(await store.SaveAuthorProfilesAsync(book, 1, [], default) is { Revision: 2, Points.Count: 0 } &&
                (await store.LoadEstimatesAsync(book, "first", default)).Count == 2 &&
                directory.GetFiles().Length == 1, "An atomic clear leaves one source and retains the revision.");
            var legacy = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
            legacy["version"] = 1;
            legacy.Remove("approved");
            legacy["points"] = JsonSerializer.SerializeToNode(new[] { point with { Duration = ProfileDuration.UntilNextPoint } },
                JsonSerializerOptions.Web);
            await File.WriteAllTextAsync(path, legacy.ToJsonString());
            await store.StoreEstimatesAsync(book, "new-model", batch, default);
            Check.That(await store.LoadAuthorProfilesAsync(book, default) is { Revision: 2, Points: [{ Value: 0 }] } &&
                (await store.LoadEstimatesAsync(book, "second-model", default)).Single().Points.SequenceEqual(batch.Points),
                "Approving a batch upgrades a manual-only source while retaining its revision and scores.");
            await File.WriteAllTextAsync(path, "{");
            Check.That(await store.LoadAuthorProfilesAsync(book, default) is { Revision: -1, Points.Count: 0 },
                "A malformed source leaves regular reading available.");
            await Check.ThrowsAsync<InvalidOperationException>(() => store.SaveAuthorProfilesAsync(book, 2, [], default),
                "An invalid source cannot be silently replaced.");
            await Check.ThrowsAsync<InvalidOperationException>(() => store.StoreEstimatesAsync(book, "first", batch, default),
                "Automatic approval cannot overwrite an unreadable author file.");
            Check.That(await File.ReadAllTextAsync(path) == "{" &&
                (await Store("../book/other.json").LoadAuthorProfilesAsync(book, default)).Revision == -1,
                "Existing material stays intact and unrelated paths are unavailable.");
            var bulkPath = Path.Combine(directory.FullName, "bulk.json");
            await BulkAsync(Store(bulkPath), Store(bulkPath), book);
            host.EnvironmentName = Environments.Production;
            var unrelated = book with { Book = new() { Id = "pier" } };
            Check.That((await store.LoadAuthorProfilesAsync(book, default)).Revision == -1 && fallback.Calls == 0 &&
                (await store.LoadAuthorProfilesAsync(unrelated, default)).Revision == 7 &&
                (await store.LoadEstimatesAsync(unrelated, "first", default)).Count == 0 &&
                await store.StoreEstimatesAsync(unrelated, "first", batch, default) == batch &&
                fallback.Calls == 3, "Only unrelated titles use the fallback. Production cannot open local author files.");
        }
        finally { root.Delete(recursive: true); }
        Console.WriteLine("Passed linked author profile source, revision, edition and read-only checks.");
    }

    private static async Task BulkAsync(LinkedProfileAuthors writer, LinkedProfileAuthors reader, PublishedBook book)
    {
        var edition = book with
        {
            Book = new()
            {
                Id = book.Book.Id, Edition = book.Book.Edition,
                Characters = [new() { Id = "witness", Name = "Ren" }],
                Scenes = Enumerable.Range(1, 514).Select(i => new Scene
                    { Chapter = i, Id = $"quay-{i}", ViewpointId = "pilot" }).ToList()
            }
        };
        var manual = new ProfilePoint("pilot", null, "strength", 1, 0, 0);
        await writer.SaveAuthorProfilesAsync(edition, 0, [manual], default);
        static ProfileEstimateBatch Batch(int chapter, int value = 40, string? target = null) =>
            new("pilot", target, chapter,
                [new("pilot", target, "strength", chapter, 0, value, true, "The pilot hoists the sail.", null, chapter)]);
        var first = Enumerable.Range(1, 512).Select(i => Batch(i)).ToArray();
        Check.That(await writer.StoreApprovedAsync(edition, "model-a", first, default) == 512,
            "A full chunk commits all distinct eligible scopes.");
        var prior = await reader.LoadEstimatesAsync(edition, "model-b", default);
        Check.That(prior.Count == 512 && ReferenceEquals(prior, await reader.LoadEstimatesAsync(edition, "model-c", default)),
            "Repeated reads share a validated immutable snapshot.");
        var additions = new[] { Batch(1, 80), Batch(513, 15), Batch(513, 55), Batch(513, 70, "witness") };
        Check.That(await writer.StoreApprovedAsync(edition, "model-b", additions, default) == 2 &&
            await writer.StoreApprovedAsync(edition, "model-c", additions, default) == 0,
            "Overlapping chunks are idempotent and a private cast member has an independent scope.");
        var next = await reader.LoadEstimatesAsync(edition, "model-c", default);
        Check.That(next.Count == 514 && prior.Count == 512 && next.Single(b => b.Chapter == 1).Points[0].Value == 40 &&
            next.Single(b => b.Chapter == 513 && b.TargetId == null).Points[0].Value == 15 &&
            next.Single(b => b.TargetId == "witness").Points[0].Value == 70 &&
            await reader.LoadAuthorProfilesAsync(edition, default) is { Revision: 1, Points: [{ Value: 0 }] },
            "Another reader sees the atomic replacement without losing manual edits, revision or the first winning estimates.");
        await Check.ThrowsAsync<InvalidDataException>(() =>
            writer.StoreApprovedAsync(edition, "model-b", [Batch(514), Batch(514, 110)], default),
            "An invalid batch cannot partly publish a chunk.");
        await Check.ThrowsAsync<InvalidDataException>(() =>
            writer.StoreApprovedAsync(edition, "model-b", [.. first, Batch(514)], default),
            "Bulk input is bounded independently of overlap.");
        await Check.ThrowsAsync<OperationCanceledException>(() =>
            writer.StoreApprovedAsync(edition, "model-b", [Batch(514)], new CancellationToken(true)),
            "Cancelled analysis cannot modify the linked project.");
        Check.That(ReferenceEquals(next, await reader.LoadEstimatesAsync(edition, "model-b", default)),
            "A failed or cancelled write leaves the prior source unchanged.");
        var estimate = Batch(514).Points[0] with { Trait = "recklessness", Evidence = "Llama estimate · The pilot stops." };
        var fresh = new ProfileEstimateBatch("pilot", null, 514, [estimate]);
        var greed = estimate with { Trait = "greed", Value = 15, Evidence = "Editorial interpretation · The pilot refuses a bribe." };
        await writer.StoreApprovedAsync(edition, "model", [fresh], default);
        var review = new HashSet<string> { ProfileSurvey.Fingerprint(estimate) };
        await writer.StoreSurveyAsync(edition, "review", [fresh with { Points = [greed] }], default, review);
        var completed = await reader.LoadEstimatesAsync(edition, "model", default);
        Check.That(completed.Single(b => b.Chapter == 514).Points.SequenceEqual([greed]) &&
            (await reader.LoadAuthorProfilesAsync(edition, default)).Points.Single() == manual,
            "A review can correct a specific model error without touching the author's score.");
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            writer.StoreSurveyAsync(edition, "review", [fresh], default, review),
            "Replaying an obsolete withdrawal cannot remove changed evidence.");
        Check.That(ReferenceEquals(completed, await reader.LoadEstimatesAsync(edition, "model", default)),
            "A stale review does not change the stored matrix.");
    }
}
