using System.Text.Json.Nodes;
using Npgsql;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class UploadClaimChecks
{
    private const string Preparing = "Preparing your book…";
    private const string Reading = "Reading the source · 2 / 3";
    private const string Settling = "Waiting for a previous AI request to settle";

    internal static async Task RunAsync(PostgresReadingStore first, string connection)
    {
        Check.That(UploadProcessor.PublicProgress(new("Reading the source", "Private manuscript", 2, 3, true)) == Reading &&
            UploadProcessor.PublicProgress(new("Reading the source", "Private manuscript", 8, 3, true)) == "Reading the source · 3 / 3" &&
            UploadProcessor.PublicProgress(new("Failed", "Provider response")) is null &&
            UploadProcessor.PublicProgress(new("Queued\nprivate", "", Busy: true)) is null &&
            UploadProcessor.PublicProgress(new(new string('x', 81), "", Busy: true)) is null,
            "heartbeat progress contains only a bounded stage name and valid counters");
        await using var second = new PostgresReadingStore(connection);
        var owner = "upload-claim-check-" + Guid.NewGuid().ToString("N");
        var id = Guid.NewGuid();
        using var root = new TestUploadPackage(id);
        await first.CreateAccountAsync(owner, "Upload claim check", $"{owner}@example.invalid", "FR", "test", null, []);
        try
        {
            var pack = (await first.PrepareCreditCheckoutAsync(owner, 500, default))!;
            await first.RecordCreditCheckoutAsync(pack.Id, owner, "paid", owner, default);
            Check.That(await first.RegisterUploadAsync(id, owner, "Upload claim check", "Fixture", 100),
                "the disposable upload enters the processing queue");
            Check.That((await second.MyUploadsAsync(owner)).Single() is { Status: "processing", Progress: "Queued" },
                "another reader instance sees the unclaimed job in the queue");
            await Check.ThrowsAsync<OperationCanceledException>(() => second.MyUploadsAsync(owner, new CancellationToken(true)),
                "an abandoned upload list request stops before returning a result");

            var claims = await Task.WhenAll(first.TryClaimUploadAsync(id, default), second.TryClaimUploadAsync(id, default));
            var original = claims.OfType<UploadClaim>().Single();
            Check.That(await first.RenewUploadClaimAsync(original, default) &&
                await second.TryClaimUploadAsync(id, default) is null &&
                (await second.MyUploadsAsync(owner)).Single().Progress == Preparing,
                "two workers share exactly one active claim before the first progress report");
            Check.That(await first.RenewUploadClaimAsync(original, default, Reading) &&
                await first.RenewUploadClaimAsync(original, default) &&
                (await second.MyUploadsAsync(owner)).Single().Progress == Reading &&
                (await second.MyUploadsAsync(owner + "-other")).Count == 0,
                "an ordinary renewal retains the last report for the owner on another instance and keeps it private");
            var reservation = await first.ReserveAiCreditsAsync(new(owner, id, 100, original.Token), 10, default);
            Check.That(reservation is not null && (await second.MyUploadsAsync(owner)).Single().Progress == Reading,
                "an active worker keeps its progress while a paid call is in flight");

            await using var inspection = new NpgsqlConnection(connection);
            await inspection.OpenAsync();
            await using var expire = new NpgsqlCommand("""
                UPDATE numa_reader.personal_uploads SET worker_expires=statement_timestamp()-interval '1 second'
                WHERE id=$1
                """, inspection);
            expire.Parameters.AddWithValue(id);
            await expire.ExecuteNonQueryAsync();
            Check.That(!await first.RenewUploadClaimAsync(original, default, Reading) &&
                await second.TryClaimUploadAsync(id, default) is null &&
                (await second.MyUploadsAsync(owner)).Single().Progress == Settling,
                "an expired worker cannot report progress or restart an outstanding charge");
            await first.SettleAiCreditsAsync(reservation!.Value, 0, null, null);
            Check.That((await second.MyUploadsAsync(owner)).Single().Progress == "Waiting for a worker to resume",
                "a settled call leaves the expired job waiting for a replacement");

            var recovered = await second.TryClaimUploadAsync(id, default) ?? throw new InvalidOperationException("The job did not recover.");
            Check.That((await first.MyUploadsAsync(owner)).Single().Progress == Preparing &&
                await second.RenewUploadClaimAsync(recovered, default, "Reading the source · 3 / 3") &&
                !await first.RenewUploadClaimAsync(original, default, Reading) &&
                (await first.MyUploadsAsync(owner)).Single().Progress == "Reading the source · 3 / 3",
                "a replacement starts cleanly and a stale heartbeat cannot overwrite its report");
            Check.That(recovered.Token != original.Token && !await first.ReleaseUploadClaimAsync(original, default) &&
                !await first.FailUploadAsync(original, "stale failure", default), "the previous worker cannot release or fail the recovered job");
            await Check.ThrowsAsync<UploadClaimLostException>(
                () => first.ReserveAiCreditsAsync(new(owner, id, 100, original.Token), 10, default),
                "the previous worker cannot reserve credits for a new paid request");
            await Check.ThrowsAsync<UploadClaimLostException>(() => first.CompleteUploadAsync(original, root.Path, default),
                "the previous worker cannot publish an edition");

            var final = await RetryAsync(first, second, recovered);
            await second.CompleteUploadAsync(final, root.Path, default);
            Check.That((await first.MyUploadsAsync(owner)).Single() is { Status: "private", Progress: null } completed &&
                completed.Id == id && (await first.OwnedBookIdsAsync(owner)).Contains(completed.BookId) &&
                await first.TryClaimUploadAsync(id, default) is null,
                "the recovered worker publishes and grants access exactly once");
        }
        finally { await first.DeleteAccountAsync(owner); }
        Console.WriteLine("Passed upload progress, competing workers, claim recovery, retry revisions and publication.");
    }

    private static async Task<UploadClaim> RetryAsync(PostgresReadingStore first, PostgresReadingStore second, UploadClaim recovered)
    {
        var owner = recovered.Upload.OwnerId;
        var id = recovered.Upload.Id;
        async Task<PersonalUpload> Current() => (await first.MyUploadsAsync(owner)).Single();
        async Task<UploadClaim> Claim() => await second.TryClaimUploadAsync(id, default)
            ?? throw new InvalidOperationException("The queued test upload could not be claimed.");

        var reservation = await second.ReserveAiCreditsAsync(new(owner, id, 100, recovered.Token), 10, default)
            ?? throw new InvalidOperationException("Could not reserve credits before releasing the upload.");
        Check.That(await second.ReleaseUploadClaimAsync(recovered, default) && (await Current()).Progress == Settling &&
            await first.TryClaimUploadAsync(id, default) is null, "release cannot abandon a paid call in flight");
        await second.SettleAiCreditsAsync(reservation, 0, null, null);
        Check.That((await Current()).Progress == "Queued", "a released job returns to the queue after settlement");

        var released = await Claim();
        Check.That(await second.RenewUploadClaimAsync(released, default, Reading) &&
            await second.ReleaseUploadClaimAsync(released, default) && (await Current()).Progress == "Queued" &&
            !await second.RenewUploadClaimAsync(released, default, Reading),
            "releasing a job without an outstanding call drops its progress and retires the worker token");
        var active = await Claim();
        Check.That(await second.RenewUploadClaimAsync(active, default, Reading) &&
            await second.FailUploadAsync(active, "First failure", default), "the active worker can report a failed attempt");
        var failed = await Current();
        Check.That(failed is { Status: "failed", Progress: null, Reason: "First failure" },
            "a failed job displays its reason without outdated progress");
        await Check.ThrowsAsync<InvalidOperationException>(() => first.RetryUploadAsync(owner + "-other", id, failed.Revision, 200),
            "a different owner cannot requeue the job");
        await first.RetryUploadAsync(owner, id, failed.Revision, 200);
        Check.That(await Current() is { Status: "processing", Reason: null, Progress: "Queued", AiLimitCents: 200 },
            "a retry clears the previous failure and starts with its approved limit");
        Check.That(await second.FailUploadAsync(await Claim(), "Second failure", default), "the second attempt can fail independently");
        var latest = await Current();
        await Check.ThrowsAsync<InvalidOperationException>(() => first.RetryUploadAsync(owner, id, failed.Revision, 300),
            "an older retry cannot approve a higher limit for a later failure");
        Check.That(latest.Revision > failed.Revision && latest is { Status: "failed", Reason: "Second failure" } &&
            await Current() == latest, "the rejected retry leaves the later failure, limit and revision intact");
        await first.RetryUploadAsync(owner, id, latest.Revision, 200);
        return await Claim();
    }

    private sealed class TestUploadPackage : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("numa-upload-claim-");
        public string Path => root.FullName;

        public TestUploadPackage(Guid id)
        {
            var fixture = Program.Fixture("station");
            foreach (var source in Directory.EnumerateFiles(fixture, "*", SearchOption.AllDirectories))
            {
                var target = System.IO.Path.Combine(Path, System.IO.Path.GetRelativePath(fixture, source));
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
                File.Copy(source, target);
            }
            var bookPath = System.IO.Path.Combine(Path, "book.json");
            var book = JsonNode.Parse(File.ReadAllText(bookPath))!.AsObject();
            book["id"] = $"upload-{id:N}";
            File.WriteAllText(bookPath, book.ToJsonString());
        }

        public void Dispose() => root.Delete(recursive: true);
    }
}
