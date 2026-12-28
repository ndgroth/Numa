using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    private static void ProfileEditionKey(NpgsqlCommand command, PublishedBook book)
    {
        command.Parameters.AddWithValue(book.Book.Id);
        command.Parameters.AddWithValue(book.Book.Edition);
        command.Parameters.AddWithValue(book.Digest);
    }

    // Take the same title lock as catalogue replacement. Check the digest
    // afterwards so a late analysis or editor cannot write a retired edition.
    private static async Task LockProfileEditionAsync(NpgsqlConnection connection, NpgsqlTransaction tx,
        PublishedBook book, CancellationToken token)
    {
        await LockBookPublicationAsync(connection, tx, book.Book.Id, token);
        await using var live = new NpgsqlCommand("""
            SELECT true FROM numa_reader.book_editions
            WHERE book_id=$1 AND edition=$2 AND digest=$3
                AND NOT EXISTS (SELECT 1 FROM numa_reader.personal_uploads WHERE book_id=$1)
            FOR KEY SHARE
            """, connection, tx);
        ProfileEditionKey(live, book);
        if (await live.ExecuteScalarAsync(token) is not true)
            throw new InvalidOperationException("The selected edition changed. Reopen the character profile.");
    }

}
