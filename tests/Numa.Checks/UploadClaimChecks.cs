using System.Text.Json.Nodes;
using Npgsql;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class UploadClaimChecks
{
    internal static async Task RunAsync(PostgresReadingStore first, string connection)
    {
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

            var claims = await Task.WhenAll(first.TryClaimUploadAsync(id, default), second.TryClaimUploadAsync(id, default));
            var original = claims.OfType<UploadClaim>().Single();
            Check.That(await first.RenewUploadClaimAsync(original, default) &&
                await second.TryClaimUploadAsync(id, default) is null, "two workers share exactly one active claim");
            var reservation = await first.ReserveAiCreditsAsync(new(owner, id, 100, original.Token), 10, default);
            Check.That(reservation is not null, "the current claim can reserve credits for paid generation");

            await using var inspection = new NpgsqlConnection(connection);
            await inspection.OpenAsync();
            await using var expire = new NpgsqlCommand("""
                UPDATE numa_reader.personal_uploads SET worker_expires=statement_timestamp()-interval '1 second'
                WHERE id=$1
                """, inspection);
            expire.Parameters.AddWithValue(id);
            await expire.ExecuteNonQueryAsync();
            Check.That(!await first.RenewUploadClaimAsync(original, default) &&
                await second.TryClaimUploadAsync(id, default) is null, "the expired claim cannot restart a charge still in progress");
            await first.SettleAiCreditsAsync(reservation!.Value, 0, null, null);

            var recovered = await second.TryClaimUploadAsync(id, default) ?? throw new InvalidOperationException("The job did not recover.");
            Check.That(recovered.Token != original.Token && !await first.ReleaseUploadClaimAsync(original, default) &&
                !await first.FailUploadAsync(original, "stale failure", default), "the previous worker cannot release or fail the recovered job");
            await Check.ThrowsAsync<UploadClaimLostException>(
                () => first.ReserveAiCreditsAsync(new(owner, id, 100, original.Token), 10, default),
                "the previous worker cannot reserve credits for a new paid request");
            await Check.ThrowsAsync<UploadClaimLostException>(() => first.CompleteUploadAsync(original, root.Path, default),
                "the previous worker cannot publish an edition");

            await second.CompleteUploadAsync(recovered, root.Path, default);
            Check.That((await first.MyUploadsAsync(owner)).Single() is { Status: "private" } completed &&
                completed.Id == id && (await first.OwnedBookIdsAsync(owner)).Contains(completed.BookId) &&
                await first.TryClaimUploadAsync(id, default) is null,
                "the recovered worker publishes and grants access exactly once");
        }
        finally { await first.DeleteAccountAsync(owner); }
        Console.WriteLine("Passed competing upload workers, expiration, paid-call fencing and recovered publication.");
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
