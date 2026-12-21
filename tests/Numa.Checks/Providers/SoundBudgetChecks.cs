using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Numa.Web.Services;

namespace Numa.Checks;

internal sealed class TestSoundBudget : ISoundBudget
{
    private int? limit;
    internal int Spent { get; private set; }
    public Task<SoundBudget> GetBudgetAsync(CancellationToken token) => Task.FromResult(new SoundBudget(limit,Spent));
    public Task SetBudgetAsync(int? value, CancellationToken token)
    {
        limit = value;
        return Task.CompletedTask;
    }
    public Task<bool> TrySpendAsync(int credits, CancellationToken token)
    {
        if (Spent + credits > limit) return Task.FromResult(false);
        Spent += credits;
        return Task.FromResult(true);
    }
}

internal static class SoundBudgetChecks
{
    internal static async Task RunAsync()
    {
        Check.That(SoundBudget.Estimate(2) == 80 && SoundBudget.Estimate(4) == 160 && SoundBudget.Estimate(8) == 320,
            "explicit effect durations use the ElevenLabs per-second rate");
        Check.Throws<ArgumentOutOfRangeException>(() => SoundBudget.Estimate(0), "an attempt must have a positive duration");

        const string setting = "Numa:Ai:Tasks:SoundEffects:ApiKey";
        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config[setting] = "test";
        using var http = new SubscriptionHttp();
        var balance = new ElevenLabsBalance(http, config);
        async Task<int?> Read(string body, HttpStatusCode status = HttpStatusCode.OK)
        {
            http.Reply = () => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            return await balance.RemainingAsync(default);
        }

        Check.That(await Read("""{"character_count":120,"character_limit":30000,"max_credit_limit_extension":"unlimited"}""") == 29880 &&
            await Read("""{"character_count":120,"character_limit":100}""") == 0,
            "the live subscription excludes extensions and clamps overage to zero");
        Check.That(await Read("{}", HttpStatusCode.Forbidden) is null &&
            await Read("""{"character_count":5}""") is null &&
            await Read("""{"character_count":-1,"character_limit":10}""") is null &&
            await Read("""{"character_count":"0","character_limit":10}""") is null &&
            await Read("""{"character_count":1,"character_count":2,"character_limit":10}""") is null &&
            await Read("{") is null &&
            await Read("""{"character_count":5,"character_limit":10}""" + new string(' ', 128 * 1024)) is null,
            "missing permissions, malformed balances and large responses leave the balance unknown");
        http.Reply = () => throw new HttpRequestException();
        Check.That(await balance.RemainingAsync(default) is null, "an unavailable subscription leaves the balance unknown");
        http.Reply = () => throw new TaskCanceledException();
        Check.That(await balance.RemainingAsync(default) is null, "provider timeout leaves the balance unknown");
        await Check.ThrowsAsync<OperationCanceledException>(() => balance.RemainingAsync(new CancellationToken(true)),
            "the caller can cancel a subscription lookup");
        config[setting] = "";
        http.Reply = () => throw new InvalidOperationException("Unexpected balance lookup without a key.");
        Check.That(await balance.RemainingAsync(default) is null, "missing credentials skip the subscription request");
        Console.WriteLine("Passed ElevenLabs effect estimates and bounded subscription checks.");
    }

    internal static async Task CheckPostgresAsync(PostgresReadingStore database, string connection)
    {
        if (!database.SupportsTestPayments ||
            new NpgsqlConnectionStringBuilder(connection) is not { Database: "numa_reader_dev" or "numa_reader_test", Username: "numa_reader_app" })
            throw new InvalidOperationException("Exercise sound budgeting on a Numa test database.");
        _ = await database.GetBudgetAsync(default);
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        // All changes are private to this transaction, including the simulated month boundary.
        await using var tx = await db.BeginTransactionAsync();
        await using var seed = new NpgsqlCommand("""
            SET LOCAL TIME ZONE 'Pacific/Kiritimati';
            UPDATE numa_reader.sound_budget
            SET month_start = DATE '2001-01-01', credit_limit = 160, spent = 160 WHERE id;
            """, db, tx);
        await seed.ExecuteNonQueryAsync();
        var ledger = new SoundBudgetLedger(db, tx);
        Check.That(await ledger.GetBudgetAsync(default) == new SoundBudget(160, 0) &&
            await ledger.TrySpendAsync(80, default) && !await ledger.TrySpendAsync(81, default) &&
            await ledger.TrySpendAsync(80, default) && !await ledger.TrySpendAsync(1, default),
            "a new month keeps the cap, permits the exact remaining spend and rejects excess attempts");
        await using var month = new NpgsqlCommand("""
            SELECT month_start = date_trunc('month', statement_timestamp() AT TIME ZONE 'UTC')::date
            FROM numa_reader.sound_budget WHERE id
            """, db, tx);
        Check.That(await month.ExecuteScalarAsync() is true, "the ledger month is UTC even in a different session time zone");
        await ledger.SetBudgetAsync(0, default);
        Check.That(!await ledger.TrySpendAsync(1, default) && await ledger.GetBudgetAsync(default) == new SoundBudget(0, 160),
            "a zero cap pauses new effects without clearing previous attempts");
        await ledger.SetBudgetAsync(null, default);
        Check.That(await ledger.TrySpendAsync(320, default) && await ledger.GetBudgetAsync(default) == new SoundBudget(null, 480),
            "unlimited generation still counts attempts");
        await ledger.SetBudgetAsync(480, default);
        Check.That(!await ledger.TrySpendAsync(1, default), "restoring a cap includes uncapped spend");
        await Check.ThrowsAsync<ArgumentOutOfRangeException>(() => ledger.SetBudgetAsync(-1, default), "negative caps are invalid");
        await Check.ThrowsAsync<ArgumentOutOfRangeException>(() => ledger.TrySpendAsync(-1, default), "a request cannot refund credits");
        await tx.RollbackAsync();
        Console.WriteLine("Passed PostgreSQL sound budget rollover, limit changes and reservations.");
    }

    private sealed class SubscriptionHttp : HttpMessageHandler, IHttpClientFactory
    {
        public Func<HttpResponseMessage> Reply { get; set; } = () => throw new InvalidOperationException();

        public HttpClient CreateClient(string name)
        {
            Check.That(name == nameof(ContextSoundEffects), "the balance uses the effects client with redirects disabled");
            return new(this, disposeHandler: false);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Check.That(request.Method == HttpMethod.Get && request.RequestUri?.AbsoluteUri == "https://api.elevenlabs.io/v1/user/subscription" &&
                request.Headers.GetValues("xi-api-key").Single() == "test", "subscription requests authenticate by header only");
            return Task.FromResult(Reply());
        }
    }
}
