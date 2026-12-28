using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using Microsoft.Extensions.Configuration;
using System.Text.Json;

namespace Numa.Checks;

internal static class StudioCompilerChecks
{
    internal static async Task RunAsync()
    {
        PossessionChecks.Run();
        const string first = "Ada folded the chart. Liv stood by the hatch. Liv watched Ada and declined the offer.";
        const string next = "At dawn Ada counted two ferries where there should have been three. Liv watched the ropes loosen at the landing.";
        var source = new ImportedBook("ferries.pdf", new string('a',64), 2, [
            new(1, "At the quay", [new("p1", 1, 1, first)]),
            new(2, "At dawn", [new("p2", 2, 2, next)])
        ], []);
        var a = new StudioEvidence("p1", "Ada folded the chart.");
        var b = new StudioEvidence("p1", "Liv stood by the hatch.");
        var c = new StudioEvidence("p2", "Ada counted two ferries");
        var setting = new SettingProfile("A medieval port", "The quay", ["Use hand tools and sail."], ["smartphone"], [a]);
        var people = new List<CastProfile> {
            new("ada", "Ada", [], "A ferry clerk.", "Keep an accurate count.", "Dossier-only future assessment.", [a]),
            new("liv", "Liv", [], "A deck hand.", "Reach the crossing.", "Liv struggles to admit uncertainty.", [b]) };
        var detail = new SceneDetail("prop", "Chalk", "A stub of chalk rests by the ledger.", "inferred", [a]);
        var aid = new SceneChoice("Ask Liv for help", "Ada shares the chart.", "Liv knows the second landing.",
            "liv", "I trust Liv with the chart.", "Ask Liv about the missing ferry", "Liv points to the upstream landing.");
        var silent = new SceneChoice("Keep the chart", "Ada folds it away.", "", null, null, "", "");
        var firstScene = new AdaptedScene(1,1,"ada","A narrow quay","Chart room",first, ["liv"], ["Hesitant to speak."], [a],[detail],[aid, silent])
        { Participants = [new("liv", true, new("decline", "decline"), [new("p1", "Liv watched Ada and declined the offer.")])] };
        var later = new AdaptedScene(2,2,"ada","One short","Landing",next,["liv"],["Resolved to find the boat."],[c],[],[silent]);
        var other = new AdaptedScene(1,1,"liv","By the hatch","Lower deck","Liv waits for the bell.",[],["Watching the crew."],[b],[],
            [new("Listen for the bell", "Liv hears two strokes from the landing.", "", null, null, "", "")]);
        var draft = new StudioDraft(setting, people, [firstScene, later, other]);
        string[] roles = ["ada", "liv"];
        await CheckSceneReviewAsync(draft, source, firstScene, later);

        bool Invalid(AdaptedScene wrong) => EditionCompiler.Check(draft with { Scenes = [wrong, later, other] }, source, roles).Count > 0;
        Check.That(Invalid(firstScene with { Details = [detail with { Description = "A smartphone rings." }] }), "period exclusions apply to inferred props");
        Check.That(Invalid(firstScene with { Evidence = [c] }), "future-chapter evidence is rejected");
        Check.That(Invalid(firstScene with { Evidence = [new("p1", "A quote that never appeared")] }), "invented quotes cannot ground an import");
        Check.That(Invalid(firstScene with { Present = [] }), "the relationship must involve a present character");
        Check.That(Invalid(firstScene with { Participants = [firstScene.Participants[0] with { Evidence = [c] }] }),
            "a supporting character's intent cannot rely on events in a future chapter");
        Check.That(Invalid(firstScene with { ReviewFindings = ["Check when the clerk hears about the missing crossing."] }),
            "outstanding editorial findings prevent a partial draft from becoming a reader edition");
        Check.That(EditionCompiler.Check(draft, source, ["ada", "unknown"]).Count > 0, "playable roles must exist and have scenes");
        var temp = Directory.CreateTempSubdirectory("numa-studio-check-");
        try
        {
            var directory = Path.Combine(temp.FullName, "edition");
            // The reader filters isolated cameos in a book with longer
            // routes. Exercise both an advertised role and the original cameo.
            var landing = new AdaptedScene(2,2,"liv","At the ropes","Landing","Liv watched the ropes loosen at the landing.",
                [],[],[new("p2","Liv watched the ropes loosen at the landing.")],[],
                [new("Secure the ropes", "Liv secured the ropes.", "", null, null, "", "")]);
            EditionCompiler.Write(directory, "ferries", "1.0.0", "Ferries", "A. Writer",
                draft with { Scenes=[..draft.Scenes,landing] }, source, roles);
            var paid = Path.Combine(temp.FullName, "paid-edition");
            EditionCompiler.Write(paid, "private-ferries", "1.0.0", "Private Ferries", "A. Writer", draft, source, roles);
            File.WriteAllText(Path.Combine(paid, "catalog.json"), """{"catalogueOnly":true,"priceCents":999}""");
            var catalog = new BookCatalog(temp.FullName);
            var published = catalog.Current("ferries");
            var compiledPerson = published.Book.Scenes.Single(s => s.Id == "role.ada.1").People.Single();
            Check.That(compiledPerson.ObservesActions && compiledPerson.Agency?.Offers == "decline" &&
                published.Book.Scenes.Single(s => s.Id == "role.ada.1").Actions.Single(a => a.Label == aid.Label).WitnessSummary is not null,
                "the edition compiles local evidence into the participant's visible response and witnessed dialogue");
            var store = new MemoryStore();
            using var http = new HttpClient(new ProviderStub());
            var (writer, menus) = ProviderStub.Services(http, false);
            var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                { ["Numa:Promotions:private-ferries"] = "FERRY-TRIAL" }).Build();
            var promotions = new BookPromotions(settings);
            var reader = new ReaderLibrary(catalog, store, new TestIdentity("existing-reader", registered: true), writer, menus,
                promotions: promotions);
            var catalogue = await reader.CatalogueForReaderAsync();
            Check.That(!catalogue.Single(b => b.Id == "ferries").CatalogueOnly && catalogue.Single(b => b.Id == "private-ferries").CatalogueOnly,
                "existing accounts see published included editions unlocked and unpurchased editions locked in the catalogue");
            Check.That((await reader.BooksForReaderAsync()).Select(b => b.Id).SequenceEqual(["ferries"]) &&
                (await store.OwnedBookIdsAsync("existing-reader")).SequenceEqual(["ferries"]), "the grant persists in account ownership");
            var secondReader = new ReaderLibrary(catalog, store, new TestIdentity("shelf-first", registered: true), writer, menus);
            Check.That((await secondReader.BooksForReaderAsync()).Single().Id == "ferries" &&
                (await secondReader.BookOwnerCountsAsync())["ferries"] == 2, "opening the shelf also records the included grant exactly once per reader");
            const string paidBook = "private-ferries";
            var guest = new ReaderLibrary(catalog, store, new TestIdentity("guest"), writer, menus, promotions: promotions);
            Check.That(await guest.RedeemPromotionAsync(paidBook, "FERRY-TRIAL") == PromotionRedemption.AccountRequired &&
                await reader.RedeemPromotionAsync("missing", "FERRY-TRIAL") == PromotionRedemption.BookUnavailable &&
                await reader.RedeemPromotionAsync(paidBook, "FERRY") == PromotionRedemption.InvalidCode &&
                (await reader.CatalogueForReaderAsync()).Single(b => b.Id == paidBook).CatalogueOnly,
                "redemption requires an account, a listed paid book and a valid code");
            var redemptions = await Task.WhenAll(reader.RedeemPromotionAsync(paidBook, " ferry-trial "),
                reader.RedeemPromotionAsync(paidBook, "FERRY-TRIAL"));
            Check.That(redemptions.All(result => result == PromotionRedemption.Redeemed) &&
                (await store.OwnedBookIdsAsync("existing-reader")).Count(id => id == paidBook) == 1 &&
                (await reader.BooksForReaderAsync()).Any(b => b.Id == paidBook) &&
                !(await reader.CatalogueForReaderAsync()).Single(b => b.Id == paidBook).CatalogueOnly &&
                (await secondReader.CatalogueForReaderAsync()).Single(b => b.Id == paidBook).CatalogueOnly &&
                (await reader.StartAsync(paidBook)).BookId == paidBook,
                "a valid promotion adds one readable book to the redeeming account");
            var started = await reader.StartAsync("ferries", "as-liv");
            Check.That(started.ViewpointName == "Liv" && started.Choices.Any(a=>a.Label=="Listen for the bell"),
                "a previously registered reader can start a newly included edition");
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.StartAsync(paidBook, "as-liv"),
                "owning the book cannot turn an incidental encounter into a selectable route");
            var book = published.Book;
            var open = published.StartReading(null);
            Check.That(StoryEngine.Available(book, open).Select(o => o.Label).ToHashSet().SetEquals(["Follow Ada", "Follow Liv"]),
                "the edition offers each requested viewpoint at the normal reading entry");
            var ada = StoryEngine.Apply(book, open, "follow-ada");
            Check.That(published.StartReading("as-ada").Facts.SequenceEqual(ada.Facts), "alternate and main entrances seed the same stage");
            var joined = StoryEngine.Apply(book, ada, "role.ada.1.choice.1");
            var alone = StoryEngine.Apply(book, ada, "role.ada.1.choice.2");
            var callback = "role.ada.1.choice.1.recall";
            Check.That(StoryEngine.Available(book, joined).Any(o => o.Id == callback) &&
                !StoryEngine.Available(book, alone).Any(o => o.Id == callback), "choice produces a later playable consequence");
            var recalled = StoryEngine.Apply(book, joined, callback);
            Check.That(!StoryEngine.Available(book, recalled).Any(o => o.Id == callback), "an earlier consequence is recalled once");
            var thoughts = FactVisibility.ForPrompt(book, published.Scene(joined.SceneId), joined).Select(x => x.Label).ToArray();
            Check.That(thoughts.Contains("Resolved to find the boat.") && !thoughts.Contains("Hesitant to speak.") &&
                thoughts.Contains("I trust Liv with the chart."), "new psychology replaces the previous stage while a chosen relationship persists");
            var liv = published.StartReading("as-liv");
            var livScene = published.Scene(liv.SceneId);
            Check.That(!FactVisibility.ForPrompt(book, livScene, joined).Any() &&
                !published.ContextFor(livScene, liv).Any(s => s.Contains("chalk")), "knowledge and local props stay with the appropriate viewpoint");
            Check.That(published.Scene(StoryEngine.Apply(book, recalled, "role.ada.2.choice.1").SceneId).Ending,
                "generated role reaches an authored endpoint");
            var publicJson = File.ReadAllText(Path.Combine(directory, "book.json"));
            var privateJson = File.ReadAllText(Path.Combine(directory, "authoring", "adaptation.json"));
            Check.That(privateJson.Contains("Dossier-only") && !publicJson.Contains("Dossier-only") &&
                published.Guide.Entries.Single().Source.Contains("inference"), "private dossiers and evidence provenance are retained separately");
            Check.Throws<IOException>(() => EditionCompiler.Write(directory, "ferries", "1.0.0", "Ferries", "A. Writer", draft, source, roles),
                "a rerun cannot partly overwrite an edition");
        }
        finally
        {
            if (Path.GetDirectoryName(temp.FullName) == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
                temp.Name.StartsWith("numa-studio-check-", StringComparison.Ordinal))
                Directory.Delete(temp.FullName, recursive: true);
        }
        Console.WriteLine("Passed Studio source coherence, era constraints, selectable perspectives and evolving relationship routes.");
    }

    private static async Task CheckSceneReviewAsync(StudioDraft draft, ImportedBook source, AdaptedScene first, AdaptedScene later)
    {
        var model = new ReviewStub();
        var reviewer = new StudioSceneReviewer(model);
        foreach (var malformed in new[] { "{}", "[]", """{"accept":true,"problems":["Unresolved timing"]}""",
            """{"accept":false,"problems":[]}""", """{"accept":"yes","problems":[]}""",
            """{"accept":true,"problems":[],"extra":42}""", """{"accept":false,"problems":[3]}""" })
        {
            model.Reply = malformed;
            await Check.ThrowsAsync<InvalidDataException>(() => reviewer.ReviewAsync(draft, source, first), "malformed review never clears findings");
        }
        model.Reply = """{"accept":false,"problems":["The actor only learns the ferry is missing later."]}""";
        Check.That((await reviewer.ReviewAsync(draft, source, first)).Single().Contains("later"), "an explicit objection is preserved");
        Check.That(model.LastInput.GetProperty("citedSource")[0].GetProperty("aroundQuote").GetString()!.Contains("Ada folded the chart") &&
            model.LastInput.GetProperty("nextViewpointEpisode").GetProperty("location").GetString() == later.Location, "review uses verified source and following episode");
        model.Reply = """{"accept":true,"problems":[]}""";
        Check.That((await reviewer.ReviewAsync(draft, source, later)).Count == 0 &&
            model.LastInput.GetProperty("earlierViewpointEpisodes")[0].GetProperty("possibleBranches").GetArrayLength() == 2,
            "earlier knowledge is supplied as conditional choices and only an explicit clean verdict clears findings");
        var calls = model.Calls;
        await Check.ThrowsAsync<InvalidDataException>(() => reviewer.ReviewAsync(draft, source, first with { Evidence = [new("p1", "Made-up citation")] }),
            "unanchored scene cannot pass a fresh review");
        Check.That(model.Calls == calls, "unverified citations are rejected before calling the provider");
    }

    private sealed class ReviewStub : IStoryProvider
    {
        public bool Enabled => true;
        public string Reply { get; set; } = "{}";
        public JsonElement LastInput { get; private set; }
        public int Calls { get; private set; }
        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens, CancellationToken token = default)
        {
            Calls++;
            LastInput = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web);
            return Task.FromResult<JsonElement?>(JsonSerializer.Deserialize<JsonElement>(Reply));
        }
    }
}
