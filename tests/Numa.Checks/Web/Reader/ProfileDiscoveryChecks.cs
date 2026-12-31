using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ProfileDiscoveryChecks
{
    private sealed class Model : HttpMessageHandler, IHttpClientFactory
    {
        internal int Second = 2;
        internal bool Directed;
        internal string Endpoint = "http://127.0.0.1:18180/";
        internal int Calls;
        public HttpClient CreateClient(string name) => new(this, false) { BaseAddress = new Uri(Endpoint) };
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.Method == HttpMethod.Get && request.RequestUri?.AbsolutePath == "/v1/models")
                return new() { Content = JsonContent.Create(LlamaFixture.Catalog("qwen35-9b")) };
            Check.That(request.Method == HttpMethod.Post && request.RequestUri?.AbsolutePath == "/v1/chat/completions",
                "The local model receives only a chat request after model discovery.");
            Calls++;
            var input = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            var prompt = input.GetProperty("messages")[1].GetProperty("content").GetString()!;
            Check.That(request.RequestUri!.IsLoopback && prompt.Contains("Mira prayed") &&
                !prompt.Contains("never") && !prompt.Contains("unknown") && !prompt.Contains("private-register") &&
                !prompt.Contains("unplayed"), "Discovery sends only bounded named events from the publication.");
            object Example(int line) => new { line, directed = Directed, situational = false };
            var suggestion = new { label = "Ritual diligence", instances = new[] { Example(1), Example(Second) } };
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(LlamaFixture.Completion("qwen35-9b",
                    JsonSerializer.Serialize(new { traits = new[] { suggestion } })))
            };
        }
    }

    private sealed class Empty : IProfileAuthorStore, IEditionEditorialFiles
    {
        public Task<ProfileAuthorSettings> LoadAuthorProfilesAsync(PublishedBook book, CancellationToken token) =>
            throw new InvalidOperationException("Unexpected fallback read.");
        public Task<ProfileAuthorSettings> SaveAuthorProfilesAsync(PublishedBook book, long expected,
            IReadOnlyList<ProfilePoint> points, CancellationToken token) => throw new InvalidOperationException("Unexpected fallback write.");
        public Task<byte[]?> EditorialFileAsync(string bookId, string edition, string name, CancellationToken token) =>
            Task.FromResult<byte[]?>(null);
    }

    internal static async Task RunAsync()
    {
        const string first = "Mira prayed before dawn. Mira prayed at the chapel. Mira never prayed for rain. " +
            "Finn prayed at the shrine. Mira displayed unusual craftsmanship. During the crossing, Mira sought approval from Finn.";
        const string last = "Mira showed craftsmanship. At work, Mira wanted approval from Finn. " +
            "Mira heard that Finn prayed. Mira showed unusual foresight.";
        var book = new BookEdition
        {
            Id = "wheat", Edition = "2.0", StartScene = "one",
            Characters = [new() { Id = "m", Name = "Mira" }, new() { Id = "f", Name = "Finn" }],
            Scenes = [
                new() { Id = "one", Chapter = 1, ViewpointId = FullBookCompiler.BaselineId, Passage = first,
                    Actions = [new() { Id = "skip", Label = "Leave", Passage = "Mira prayed on an unplayed path." }] },
                new() { Id = "away", Chapter = 1, ViewpointId = "m", Passage = "Mira prayed at an unknown place." },
                new() { Id = "two", Chapter = 2, ViewpointId = FullBookCompiler.BaselineId, Passage = last }
            ]
        }.WithProfileCast(new Dictionary<string, string> { ["m"] = "private-register" });
        var scan = TraitDiscovery.Scan(book, ProfileCast.Empty, "m", default);
        var devotion = scan.Proposals.Single(p => p.Label == "Religious devotion");
        var approval = scan.Proposals.Single(p => p.Label == "Need for approval");
        var craft = scan.Proposals.Single(p => p.Label == "Craftsmanship");
        Check.That(scan.Chapters == 2 && devotion.Evidence.Count == 2 && craft.Evidence.Count == 2 &&
            approval.Evidence.Count == 2 && approval.Evidence.All(e => e.TargetId == "f" && e.Situational) &&
            scan.Proposals.All(p => p.Label != "Foresight") && scan.Sample.All(e => e.ActorId == "m" &&
                book.FindScene(e.SceneId)!.Passage.Substring(e.Start, e.Text.Length) == e.Text) &&
            TraitDiscovery.Scan(book, ProfileCast.Empty, "f", default).Proposals.Count == 0,
            "Repeated tendencies need attributed distinct evidence, including arbitrary labels and combined scopes.");
        var french = new BookEdition
        {
            Id = "fruit", Edition = "1.0", StartScene = "dock",
            Characters = [new() { Id = "m", Name = "Mira" }, new() { Id = "f", Name = "Finn" }],
            Scenes = [
                new() { Id = "dock", Chapter = 1, ViewpointId = FullBookCompiler.BaselineId,
                    Passage = "Mira montra une grande prévenance envers Finn. Mira vérifia chaque quittance du pont. " +
                        string.Join(" ", Enumerable.Range(1, 23).Select(i => $"Mira pagaie le jour {i}.")) },
                new() { Id = "boat", Chapter = 2, ViewpointId = FullBookCompiler.BaselineId,
                    Passage = "Mira manifestait une prévenance envers Finn. Mira vérifia chaque quittance du bac. Mira gagna le port." }
            ]
        };
        var local = TraitDiscovery.Scan(french, ProfileCast.Empty, "m", default);
        Check.That(local.Proposals.Any(p => p.Label == "Prévenance" && p.Evidence.All(e => e.TargetId == "f")) &&
            local.Sample.Count == 18 && local.Sample.Count(c => c.Text.Contains("quittance")) == 2,
            "The local review keeps repeated actions in an unfamiliar French title and preserves their direction.");
        using var model = new Model();
        var reader = new LlamaProfileReader(model, new ConfigurationBuilder().Build());
        Check.That(await reader.DiscoverAsync(scan, default) is [{ Label: "Ritual diligence", Evidence.Count: 2 }],
            "A local suggestion reuses the supplied event coordinates.");
        model.Directed = true;
        Check.That(await reader.DiscoverAsync(scan, default) is { Count: 0 }, "A model cannot invent an addressee.");
        model.Second = 1;
        Check.That(await reader.DiscoverAsync(scan, default) == null, "Duplicate event numbers do not establish repetition.");
        model.Endpoint = "https://example.invalid/";
        Check.That(await reader.DiscoverAsync(scan, default) == null && model.Calls == 3,
            "A nonlocal destination receives no manuscript or catalogue.");

        DiscoveryEdit Add(TraitProposal item) => new(DiscoveryOperation.Approve, item.Label, Proposal: item, Value: 61);
        var one = ProfileEditions.EditDiscoveries(book, [], Add(approval));
        var both = ProfileEditions.EditDiscoveries(book, one, Add(craft));
        var renamed = ProfileEditions.EditDiscoveries(book, both, new(DiscoveryOperation.Rename, "Artisanship", both[1].Key));
        var merged = ProfileEditions.EditDiscoveries(book, renamed,
            new(DiscoveryOperation.Merge, renamed[1].Label, renamed[1].Key, one[0].Key));
        Check.That(renamed[1].Label == "Artisanship" && renamed[1].Key == both[1].Key &&
            merged is [{ Occurrences.Count: 4 }] && ProfileEditions.EditDiscoveries(book, merged,
                new(DiscoveryOperation.Remove, "", merged[0].Key)).Count == 0 && both.Count == 2,
            "Rename preserves keys, merge preserves citations and removal touches only a discovery.");
        Check.Throws<InvalidOperationException>(() => ProfileEditions.EditDiscoveries(book, [], Add(craft) with
            { Excluded = new HashSet<int> { 0 } }), "Dropping evidence must leave at least two distinct events.");
        Check.Throws<InvalidDataException>(() => ProfileEditions.EditDiscoveries(book, [], Add(approval) with
            { Destination = "wisdom" }), "A merge cannot turn a directed score into a personal characteristic.");

        var root = Directory.CreateTempSubdirectory("numa-discovery-");
        try
        {
            var host = new LinkedProfileAuthorChecks.Host(root.CreateSubdirectory("reader").FullName);
            var path = Path.Combine(root.CreateSubdirectory("edition/world-details/continuity").FullName, "traits.json");
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
                ["Numa:Studio:ProfileSources:wheat"] = path }).Build();
            var files = new Empty();
            var linked = new LinkedProfileAuthors(files, config, host);
            var edition = new PublishedBook(book, new(), new string('B', 64), new Dictionary<string, string>())
                { DatabaseBacked = true };
            var manual = new ProfilePoint("m", null, "wisdom", 1, 0, 0, true);
            await linked.SaveAuthorProfilesAsync(edition, 0, [manual], default);
            var service = new ProfileEditions(files, linked);
            var opening = await service.OpenAsync(edition, default);
            Check.That(opening.Discoveries.Count == 0, "Opening a register creates no proposed or approved dimensions.");
            await service.SaveDiscoveryAsync(opening, 1, Add(approval), default);
            await Check.ThrowsAsync<InvalidOperationException>(() => service.SaveDiscoveryAsync(opening, 1,
                Add(devotion), default), "Discovery and author writes share one optimistic revision.");
            var fresh = new LinkedProfileAuthors(files, config, host);
            var saved = await fresh.LoadAuthorProfilesAsync(edition, default);
            Check.That(saved.Revision == 2 && saved.Points.SequenceEqual([manual]) &&
                saved.Discoveries.Single().Occurrences.SequenceEqual(one[0].Occurrences) &&
                !(await File.ReadAllTextAsync(path)).Contains("Mira"), "The linked register stores coordinates and preserves manual ratings.");
            var refreshed = new ProfileEditions(files, fresh);
            var editor = await refreshed.OpenAsync(edition, default);
            var index = await new CharacterProfileService.ReviewCache().LoadAsync(editor, default);
            var live = await refreshed.OpenAsync(edition, default, forReading: true);
            var data = live.Edition.Book;
            var here = new Reading { BookId = book.Id, Edition = book.Edition, SceneId = "one" };
            var away = here with { SceneId = "away", Revision = 1,
                Turns = [new() { Revision = 1, FromSceneId = "one", SceneId = "away", ObservedPassage = true }] };
            var trait = one[0].Key;
            Check.That(index.Entries.Count(e => e.Trait == trait && e.Source == "Discovery" && e.Located == true) == 2 &&
                index.Traits[trait].Label == approval.Label && live.Discoveries.Count == 0 &&
                ProfileTimeline.Resolve(data, here, "m", "f", trait) is [{ Value: 61, Evidence: null }] &&
                ProfileTimeline.Resolve(data, away, "m", "f", trait).Count == 0 &&
                ProfileTimeline.Resolve(data, here, "f", "m", trait).Count == 0,
                "The reviewer sees dated evidence. A situational estimate cannot follow the reader into another scene or direction.");
            Check.That((await fresh.SaveAuthorProfilesAsync(edition, 2, [], default)).Discoveries.Count == 1,
                "A later manual adjustment retains approved discoveries.");
        }
        finally { root.Delete(true); }
    }
}
