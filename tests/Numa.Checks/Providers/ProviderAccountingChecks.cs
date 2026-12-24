using System.Diagnostics.Metrics;
using System.Security.Cryptography;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ProviderAccountingChecks
{
    internal static async Task RunAsync(PostgresReadingStore? database = null, string? connectionString = null)
    {
        if (database != null && (!database.SupportsTestPayments || string.IsNullOrEmpty(connectionString)))
            throw new InvalidOperationException("Use a dedicated local Numa database for provider accounting checks.");
        var catalog = CreateCatalog();
        var book = catalog.Latest.Single();
        var owner = "provider-accounting-" + Guid.NewGuid().ToString("N");
        IReadingStore store = database is null ? new MemoryStore() : database;
        var credit = database is null ? null : new AiCreditAccess(database);
        var stub = new ProviderStub
        {
            Usage = new { prompt_tokens = 42, completion_tokens = 7, cost = 0.0012 },
            // A billable response that supplies no usable passage keeps the
            // fixture to one request while also checking the authored fallback.
            FinishReason = "safety"
        };
        using var http = new HttpClient(stub);
        var (writer, menus) = ProviderStub.Services(http, true, credit, database);
        var reader = new ReaderLibrary(catalog, store, new TestIdentity(owner, registered: true), writer, menus, credit);
        // The standalone check may be the first consumer of this meter. Bind
        // by identity only after the static instrument fields are populated.
        _ = StoryMetrics.ProviderRequests;
        using var listener = new MeterListener();
        int requests = 0, retries = 0, tokens = 0, timings = 0;
        double cost = 0;
        listener.InstrumentPublished = (instrument, source) =>
        {
            if (instrument == StoryMetrics.ProviderRequests || instrument == StoryMetrics.ProviderRetries ||
                instrument == StoryMetrics.ProviderDuration || instrument == StoryMetrics.ProviderTokens ||
                instrument == StoryMetrics.ProviderCost)
                source.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<int>((metric, amount, _, _) =>
        {
            if (metric == StoryMetrics.ProviderRequests) requests += amount;
            else if (metric == StoryMetrics.ProviderRetries) retries += amount;
            else if (metric == StoryMetrics.ProviderTokens) tokens += amount;
        });
        listener.SetMeasurementEventCallback<double>((metric, amount, _, _) =>
        {
            if (metric == StoryMetrics.ProviderCost) cost += amount;
            else if (metric == StoryMetrics.ProviderDuration) timings++;
        });
        listener.Start();
        const int initialCredits = 500;
        var readings = new List<Guid>(2);
        if (database is not null)
            await database.CreateAccountAsync(owner, "Provider accounting check", $"{owner}@example.invalid", "FR", "test", null, []);
        try
        {
            if (database is not null)
            {
                var pack = (await database.PrepareCreditCheckoutAsync(owner, initialCredits, default))!;
                await database.RecordCreditCheckoutAsync(pack.Id, owner, "paid", owner, default);
            }
            await store.GrantBookAsync(owner, book.Book.Id, default);
            var prepared = await reader.StartAsync(book.Book.Id);
            readings.Add(prepared.Id);
            var choice = prepared.Choices.Single();
            var committed = await reader.ChooseAsync(prepared.Id, prepared.Revision, choice.Id, prepared.SubmissionId);
            var repeated = await reader.ChooseAsync(prepared.Id, prepared.Revision, choice.Id, prepared.SubmissionId);
            var opening = await reader.StartAsync(book.Book.Id);
            readings.Add(opening.Id);
            Check.That(requests == 0 && stub.Calls == 0 && repeated.History.SequenceEqual(committed.History),
                "opening, a prepared choice and its retry do not dispatch a model request");

            Task<ReadingView> Submit() => reader.CustomAsync(opening.Id, opening.Revision, choice.Label,
                opening.SubmissionId, paidAi: database is not null);
            var written = await Submit();
            var replay = await Submit();
            var reopened = await reader.GetAsync(opening.Id);
            Check.That(stub.Calls == 1 && requests == 1 && retries == 0 && timings == 1 && tokens == 49 &&
                Math.Abs(cost - 0.0012) < 0.000001,
                $"one response records usage once ({stub.Calls} calls, {requests} requests, {retries} retries, {timings} timings, {tokens} tokens, {cost} USD)");
            Check.That(written.History.SequenceEqual(committed.History) &&
                written.History.SequenceEqual(replay.History) && written.History.SequenceEqual(reopened.History),
                "retries and reloads preserve the authored result");
            if (database is not null)
                Check.That(await database.AvailableAiCreditsAsync(owner) == initialCredits -
                    AiCreditAccess.PriceCents(0.0012m, 1.20m), "the paid turn and its retry settle one charge");
        }
        finally
        {
            foreach (var id in readings) await store.DeleteAsync(owner, id);
            if (database is not null) await MarketplaceChecks.RemoveFixtureAsync(database, connectionString!, owner);
        }
        Console.WriteLine("Passed single-call provider accounting, authored fallback and saved replay.");
    }

    internal static BookCatalog CreateCatalog()
    {
        var book = """
            {"id":"provider-accounting","edition":"1.0","title":"The cabin","author":"Fixture","description":"An evening watch.",
             "cover":"cover.png","startScene":"cabin","scenes":[
             {"id":"cabin","title":"Cabin","location":"Cabin","passage":"A wooden chair stood by the hatch.",
              "actions":[{"id":"close","label":"Close the hatch","passage":"The hatch clicked shut.","to":"ending"}]},
             {"id":"ending","title":"Evening","location":"Cabin","passage":"The room was quiet.","ending":true}]}
            """u8.ToArray();
        return CreateCatalog(book);
    }

    internal static BookCatalog CreateCatalog(byte[] book)
    {
        var world = """{"entries":[]}"""u8.ToArray();
        var package = StoryPackage.Load(book, world);
        var cover = SHA256.HashData([3,5,8]);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        digest.AppendData(package.BookDigest.Span);
        digest.AppendData(package.WorldDigest.Span);
        digest.AppendData("cover.png"u8);
        digest.AppendData(cover);
        var catalog = new BookCatalog();
        catalog.Replace([new(package.Book.Id, package.Book.Edition, book, world, "{}"u8.ToArray(),
            Convert.ToHexString(digest.GetHashAndReset()), [], [new("cover.png", cover)])]);
        return catalog;
    }
}
