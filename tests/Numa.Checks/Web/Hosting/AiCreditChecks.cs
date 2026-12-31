using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class AiCreditChecks
{
    internal static async Task RunAsync(PostgresReadingStore database, string connectionString)
    {
        var owner = "credit-check-" + Guid.NewGuid().ToString("N");
        var firstPayment = $"{owner}-first";
        var secondPayment = $"{owner}-second";
        var operation = Guid.NewGuid();
        await database.CreateAccountAsync(owner,"Credit integration check",$"{owner}@example.invalid","FR","test",null,[]);
        try
        {
            var orders = await Task.WhenAll(database.PrepareCreditCheckoutAsync(owner,500,default),
                database.PrepareCreditCheckoutAsync(owner,500,default));
            Check.That(orders[0] is { AiCreditPack:true } && orders[0] == orders[1],"parallel pack checkout reuses the pending order");
            var pack = orders[0]!;
            var session = $"{owner}-session";
            await Task.WhenAll(database.RecordCreditCheckoutAsync(pack.Id,session,"paid",firstPayment,default),
                database.RecordCreditCheckoutAsync(pack.Id,session,"paid",firstPayment,default));
            Check.That(await database.AvailableAiCreditsAsync(owner) == 500,"duplicate payment delivery funds the pack exactly once");
            Check.That((await database.OwnedBookIdsAsync(owner)).Count == 0,"an AI pack never grants a book entitlement");

            var holds = await Task.WhenAll(database.ReserveAiCreditsAsync(owner,operation,500,300,default),
                database.ReserveAiCreditsAsync(owner,Guid.NewGuid(),500,300,default));
            var reservation = holds.OfType<Guid>().Single();
            Check.That(await database.AvailableAiCreditsAsync(owner) == 200,"concurrent requests cannot overspend available credits");
            await database.SettleAiCreditsAsync(reservation,30,"gen-credit-check",0.17m);
            await database.SettleAiCreditsAsync(reservation,30,"gen-credit-check",0.17m);
            Check.That(await database.AvailableAiCreditsAsync(owner) == 470,"settlement charges usage once and releases the rest");

            await using (var locked = await database.TryLockAiOperationAsync(owner,operation))
            {
                Check.That(locked is not null && await database.TryLockAiOperationAsync(owner,operation) is null,
                    "the operation lock excludes another reader transaction");
            }
            await using (var unlocked = await database.TryLockAiOperationAsync(owner,operation))
                Check.That(unlocked is not null,"disposing the lock allows the next operation");

            await ExerciseProviderAsync(database,owner);
            await ExercisePaidImageAsync(database,connectionString,owner);
            await ExerciseReadingLimitAsync(database,owner);

            var beforeRefund = await database.AvailableAiCreditsAsync(owner);
            await database.RecordCreditReversalAsync(firstPayment,100,disputed:false,default);
            await database.RecordCreditReversalAsync(firstPayment,100,disputed:false,default);
            await database.RecordCreditReversalAsync(firstPayment,50,disputed:false,default);
            Check.That(await database.AvailableAiCreditsAsync(owner) == beforeRefund - 100,
                "refunds reverse only the accumulated increase, even when events repeat");

            var second = (await database.PrepareCreditCheckoutAsync(owner,500,default))!;
            Check.That(second.Id != pack.Id,"a user may buy the same pack again");
            await database.RecordCreditReversalAsync(secondPayment,0,disputed:true,default);
            await database.RecordCreditCheckoutAsync(second.Id,$"{session}-second","paid",secondPayment,default);
            Check.That(await database.AvailableAiCreditsAsync(owner) == 0 &&
                await database.ReserveAiCreditsAsync(owner,Guid.NewGuid(),500,10,default) is null,
                "a refund or dispute can block credits even when its event precedes checkout confirmation");
        }
        finally
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var clean = new NpgsqlCommand("""
                WITH removed AS (DELETE FROM numa_reader.ai_credit_payment_blocks WHERE payment_intent IN ($2,$3))
                DELETE FROM numa_reader.checkout_orders WHERE buyer=$1 AND ai_credit_pack
                """, connection);
            clean.Parameters.AddWithValue(owner);
            clean.Parameters.AddWithValue(firstPayment);
            clean.Parameters.AddWithValue(secondPayment);
            await clean.ExecuteNonQueryAsync();
            await database.DeleteAccountAsync(owner);
        }
        Console.WriteLine("Passed AI credit checkout, reading budgets, reservations, actual cost settlement and payment reversal checks in PostgreSQL.");
    }

    private static async Task ExerciseReadingLimitAsync(PostgresReadingStore database, string owner)
    {
        var access = new AiCreditAccess(database);
        var reading = Guid.NewGuid();
        using var authorization = access.AuthorizeReading(owner, Guid.NewGuid(), 30, reading, 40);
        var first = access.Current!;
        var second = first with { Operation = Guid.NewGuid() };
        Task<Guid?> Reserve(AiCreditAccess.Authorization request, int cents) =>
            database.ReserveAiCreditsAsync(request, cents, default);

        Check.That(await Reserve(first with { Model = ReadingModelOption.LocalId }, 1) is null,
            "a local-only reading cannot reserve credits");
        Check.That(await access.ReadingSpendAsync(owner, reading) == 0 &&
            await Reserve(first with { ReadingId = null }, 1) is null &&
            await Reserve(first with { ReadingLimitCents = null }, 1) is null,
            "a reading budget requires both the reading ID and the limit");
        var holds = await Task.WhenAll(Reserve(first, 30), Reserve(second, 30));
        var held = holds.OfType<Guid>().Single();
        var (winner, other) = holds[0].HasValue ? (first, second) : (second, first);
        Check.That(await access.ReadingSpendAsync(owner, reading) == 30,
            "concurrent operations count pending holds against the same reading allowance");
        await database.SettleAiCreditsAsync(held, 13, "reading-check-1", 0.07m);
        Check.That(await access.ReadingSpendAsync(owner, reading) == 13 &&
            await Reserve(winner, 18) is null && await Reserve(other, 28) is null,
            "even without a saved turn, settlement counts against the operation and reading limits");
        var last = await Reserve(other, 27) ?? throw new InvalidOperationException("The remaining reading budget should fit exactly.");
        await database.SettleAiCreditsAsync(last, 27, "reading-check-2", 0.15m);
        Check.That(await access.ReadingSpendAsync(owner, reading) == 40 &&
            await access.ReadingSpendAsync(owner + "-other", reading) == 0 &&
            await Reserve(first with { Operation = Guid.NewGuid() }, 1) is null,
            "a new submission cannot reset the owner's spending on the reading");

        var separate = Guid.NewGuid();
        using (access.AuthorizeReading(owner, Guid.NewGuid(), 30, separate, 40))
        {
            var released = await Reserve(access.Current!, 30) ?? throw new InvalidOperationException("Separate reading budget unavailable.");
            await database.SettleAiCreditsAsync(released, 0, null, null);
            Check.That(await access.ReadingSpendAsync(owner, separate) == 0, "an unused hold is released on its own reading");
        }
        Check.That(access.Current == first, "nested credit scopes restore the original reading limit");
    }

    private static async Task ExercisePaidImageAsync(PostgresReadingStore database,string connectionString,string owner)
    {
        var hash = RandomNumberGenerator.GetBytes(32);
        var operation = Guid.NewGuid();
        var before = await database.AvailableAiCreditsAsync(owner);
        var reservation = (await database.ReserveAiCreditsAsync(owner,operation,7,7,default))!.Value;
        var image = new CandidateImage(".png",[2,3,5]) { CostUsd=0.04m };
        try
        {
            await Check.ThrowsAsync<AiCreditsException>(() => database.GetOrCreatePaidImageAsync(hash,
                _ => Task.FromResult(new PaidImage(image,owner,reservation,8,"fixture-image")),default),
                "the PostgreSQL cache rejects a charge larger than the reservation");
            await Check.ThrowsAsync<PostgresException>(() => database.GetOrCreatePaidImageAsync(hash,
                _ => Task.FromResult(new PaidImage(image with { Extension=".webp" },owner,reservation,6,"fixture-image")),default),
                "an invalid cache write fails even when the image charge fits its reservation");
            Check.That(!await database.HasGeneratedImageAsync(hash,default),"a failed image and charge leave no cached entry");
            await database.GetOrCreatePaidImageAsync(hash,_ => Task.FromResult(new PaidImage(image,owner,reservation,7,"fixture-image")),default);
            var cached = await database.GetOrCreatePaidImageAsync(hash,_ => throw new InvalidOperationException("Repeated paid generation"),default);
            Check.That(cached.Reused && cached.Bytes.SequenceEqual(image.Bytes) &&
                await database.AvailableAiCreditsAsync(owner) == before-7 &&
                await database.ReserveAiCreditsAsync(owner,operation,7,1,default) is null,
                "one successful cache write charges the upload allowance once and retries return the stored image");
        }
        finally
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var clean = new NpgsqlCommand("DELETE FROM numa_reader.generated_images WHERE request_hash=$1",connection);
            clean.Parameters.AddWithValue(hash);
            await clean.ExecuteNonQueryAsync();
        }
    }

    private static async Task ExerciseProviderAsync(PostgresReadingStore database, string owner)
    {
        var access = new AiCreditAccess(database);
        using var stub = new UsageStub();
        using var http = new HttpClient(stub);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Numa:Ai:Enabled"] = "true",
            ["Numa:Ai:ApiKey"] = "credit-check-key",
            ["Numa:Ai:Endpoint"] = "https://numa.invalid/test"
        }).Build();
        var settings = new TestTaskSettings(new Dictionary<StoryTask,ModelTaskSettings>
        {
            [StoryTask.Prose] = new("test/prose",null,null),
            [StoryTask.Reasoning] = new("test/reasoning",null,null)
        });
        var provider = new OpenRouterClient(http,config,settings,NullLogger<OpenRouterClient>.Instance,
            creditAccess:access,creditStore:database);
        Check.That(await provider.AskAsync(StoryTask.Prose,"Write a reply",new { },512) is null && stub.Calls == 0,
            "an unapproved provider call never leaves Numa");

        using (access.Authorize(owner,Guid.NewGuid(),1))
            await Check.ThrowsAsync<AiCreditsException>(() => provider.AskAsync(StoryTask.Prose,"Write a reply",new { },512),
                "a call without enough approved credits is stopped before dispatch");
        using (access.AuthorizeReading(owner,Guid.NewGuid(),100,Guid.NewGuid(),1))
            await Check.ThrowsAsync<AiCreditsException>(() => provider.AskAsync(StoryTask.Prose,"Write a reply",new { },512),
                "a call above the reading cap is stopped even when the prompt cap allows it");
        Check.That(stub.Calls == 0,"denied authorization makes no network request");

        using (access.Authorize(owner,Guid.NewGuid(),100))
        {
            Check.That(await provider.AskAsync(StoryTask.Prose,"Write a reply",new { },512) is not null,
                "an approved call returns the model response");
            Check.That(await database.AvailableAiCreditsAsync(owner) == 467,
                "OpenRouter's reported $0.012 cost settles to three cents at the default loaded rate");
            stub.ReportsCost = false;
            await Check.ThrowsAsync<AiCreditsException>(() => provider.AskAsync(StoryTask.Prose,"Write a reply",new { },512),
                "a response with missing usage is not charged");
            Check.That(await database.AvailableAiCreditsAsync(owner) == 467,"unverifiable usage releases the entire reservation");
        }

        stub.ReportsCost = true;
        var catalog = ProviderAccountingChecks.CreateCatalog();
        var book = catalog.Latest.Single().Book.Id;
        var reader = new ReaderLibrary(catalog,database,new TestIdentity(owner,registered:true),
            new StoryWriter(provider),new MenuComposer(provider,access),access);
        await database.GrantBookAsync(owner,book,default);
        var free = await reader.StartAsync(book);
        var paid = await reader.StartAsync(book);
        try
        {
            var before = stub.Calls;
            var decision = free.Choices.Single().Label;
            await reader.CustomAsync(free.Id,free.Revision,decision,free.SubmissionId);
            Check.That(stub.Calls == before,"the normal reader's prepared and typed local choices are available without model charges");
            var turn = await reader.CustomAsync(paid.Id,paid.Revision,decision,paid.SubmissionId,paidAi:true);
            Check.That(stub.Calls == before + 2 && (await database.GetAsync(owner,turn.Id)).Save.Moments[^1].Source == "ai",
                "a reader opt-in settles the live passage and its review");
            Check.That(await database.AvailableAiCreditsAsync(owner) == 461,"the reading service debits both reported model charges");
            await reader.CustomAsync(paid.Id,paid.Revision,decision,paid.SubmissionId,paidAi:true);
            await reader.GetAsync(paid.Id);
            Check.That(stub.Calls == before + 2,"retries and saved readings do not charge again");

            var other = await reader.ForkAsync(paid.Id, 0);
            try
            {
                var mode = new GenerationSettings(GenerationMode.FullyDynamic, 100, 150);
                await reader.SetGenerationAsync(other.Id, other.Revision, mode);
                var enabled = await reader.GetAsync(other.Id);
                Task<ReadingView> Click() => reader.ChooseAsync(enabled.Id, enabled.Revision,
                    enabled.Choices.Single().Id, enabled.SubmissionId);
                var generated = await Click();
                var retry = await Click();
                Check.That(enabled.Generation == mode && retry.Paragraphs.SequenceEqual(generated.Paragraphs) &&
                    generated.Paragraphs.First() == "The hatch shut with a soft click." && stub.Calls == before + 4 &&
                    await reader.ReadingSpendAsync(other.Id) == 6 && await reader.ReadingSpendAsync(paid.Id) == 0,
                    "a reopened reading uses its own automatic budget once across generation, review and replay");
            }
            finally { await database.DeleteAsync(owner, other.Id); }
        }
        finally
        {
            await database.DeleteAsync(owner,free.Id);
            await database.DeleteAsync(owner,paid.Id);
        }
    }

    private sealed class UsageStub : HttpMessageHandler
    {
        internal int Calls { get; private set; }
        internal bool ReportsCost { get; set; } = true;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Calls++;
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            var reasoning = json.RootElement.GetProperty("model").GetString() == "test/reasoning";
            Check.That(json.RootElement.GetProperty("provider").GetProperty("max_price").GetProperty("completion").GetDecimal() == (reasoning ? 40 : 25),
                "the request caps the upstream provider rate");
            using var input = JsonDocument.Parse(json.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!);
            object content = input.RootElement.TryGetProperty("candidatePassage",out _) ?
                WritingQualityChecks.Approval :
                input.RootElement.TryGetProperty("approvedOutcome",out _) ?
                    new { passage="The hatch shut with a soft click." } :
                    new { ok=true };
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    id = $"gen-credit-response-{Calls}",
                    choices = new[] { new { message = new { content = JsonSerializer.Serialize(content) } } },
                    usage = ReportsCost ? new { cost = 0.012m } : null
                }),Encoding.UTF8,"application/json")
            };
        }
    }
}
