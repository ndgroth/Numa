using Npgsql;
using NpgsqlTypes;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    private const string OrderColumns = "id, buyer, book_id, title, amount_cents, currency, numa_cents, author_account, session_id, status, created, ai_credit_pack";
    public bool SupportsTestPayments => database is "numa_reader_dev" or "numa_reader_test";
    public bool SupportsLivePayments => database == ProductionDatabase;

    private static async Task EnsureCheckoutTablesAsync(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        await using var command = new NpgsqlCommand("""
            ALTER TABLE numa_reader.accounts ADD COLUMN IF NOT EXISTS stripe_account_id text;
            CREATE UNIQUE INDEX IF NOT EXISTS accounts_stripe_id ON numa_reader.accounts(stripe_account_id)
                WHERE stripe_account_id IS NOT NULL;
            CREATE TABLE IF NOT EXISTS numa_reader.checkout_orders (
                id uuid PRIMARY KEY,
                buyer text REFERENCES numa_reader.accounts(id) ON DELETE SET NULL,
                book_id text NOT NULL, title text NOT NULL,
                amount_cents integer NOT NULL CHECK (amount_cents > 0),
                currency text NOT NULL CHECK (currency ~ '^[A-Z]{3}$'),
                numa_cents integer NOT NULL CHECK (numa_cents BETWEEN 0 AND amount_cents),
                author_account text, session_id text UNIQUE,
                status text NOT NULL DEFAULT 'pending' CHECK (status IN ('pending','paid','expired')),
                created timestamptz NOT NULL DEFAULT now(), confirmed timestamptz
            );
            CREATE UNIQUE INDEX IF NOT EXISTS checkout_active_order ON numa_reader.checkout_orders(buyer,book_id)
                WHERE status IN ('pending','paid');
            ALTER TABLE numa_reader.checkout_orders ADD COLUMN IF NOT EXISTS ai_credit_pack boolean NOT NULL DEFAULT false;
            ALTER TABLE numa_reader.checkout_orders ADD COLUMN IF NOT EXISTS payment_intent text;
            CREATE UNIQUE INDEX IF NOT EXISTS checkout_credit_payment ON numa_reader.checkout_orders(payment_intent)
                WHERE ai_credit_pack AND payment_intent IS NOT NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS checkout_pending_credit_pack ON numa_reader.checkout_orders(buyer,amount_cents)
                WHERE ai_credit_pack AND status='pending';
            """, connection, transaction);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<string?> StripeSellerAsync(string owner, CancellationToken token = default)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var command = new NpgsqlCommand("SELECT stripe_account_id FROM numa_reader.accounts WHERE id=$1", connection);
        command.Parameters.AddWithValue(owner);
        return await command.ExecuteScalarAsync(token) as string;
    }

    public async Task<string> SaveStripeSellerAsync(string owner, string stripeAccount, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var command = new NpgsqlCommand("""
            UPDATE numa_reader.accounts SET stripe_account_id=coalesce(stripe_account_id,$2)
            WHERE id=$1 RETURNING stripe_account_id
            """, connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(stripeAccount);
        return await command.ExecuteScalarAsync(token) as string ?? throw new InvalidOperationException("The author account is unavailable.");
    }

    // A circuit may still show an earlier catalogue revision. Recheck the
    // current edition and seller without loading the manuscript or its media.
    public async Task<BookSale?> CurrentSaleAsync(string bookId, string edition, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var command = new NpgsqlCommand("""
            SELECT e.edition, e.metadata_bytes, u.status, u.edition, u.price_cents, a.stripe_account_id
            FROM numa_reader.book_editions e
            LEFT JOIN numa_reader.personal_uploads u ON u.book_id=e.book_id
            LEFT JOIN numa_reader.accounts a ON a.id=u.owner
            WHERE e.book_id=$1
            ORDER BY string_to_array(e.edition,'.')::integer[] DESC, e.edition LIMIT 1
            """, connection);
        command.Parameters.AddWithValue(bookId);
        await using var row = await command.ExecuteReaderAsync(token);
        if (!await row.ReadAsync(token) || row.GetString(0) != edition) return null;
        var metadata = CatalogMetadata.Parse(row.GetFieldValue<byte[]>(1));
        if (metadata.Unlisted) return null;
        if (row.IsDBNull(2))
            return metadata.RequiresPurchase && !IsUploadBookId(bookId) ? new(metadata.PriceCents!.Value, metadata.Currency, null) : null;
        if (row.GetString(2) != "approved" || row.IsDBNull(3) || row.GetString(3) != edition ||
            row.GetInt32(4) <= 0 || row.IsDBNull(5)) return null;
        return new(row.GetInt32(4), "EUR", row.GetString(5));
    }

    public async Task<CheckoutOrder?> PrepareCheckoutAsync(string buyer, string bookId, string title, BookSale sale, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var command = new NpgsqlCommand($"""
            INSERT INTO numa_reader.checkout_orders(id,buyer,book_id,title,amount_cents,currency,numa_cents,author_account)
            SELECT $1,id,$3,$4,$5,$6,$7,$8 FROM numa_reader.accounts
            WHERE id=$2 AND NOT EXISTS (SELECT 1 FROM numa_reader.account_books WHERE owner=$2 AND book_id=$3)
            ON CONFLICT (buyer,book_id) WHERE status IN ('pending','paid') DO UPDATE SET book_id=excluded.book_id
            RETURNING {OrderColumns}
            """, connection);
        command.Parameters.AddWithValue(Guid.NewGuid());
        command.Parameters.AddWithValue(buyer);
        command.Parameters.AddWithValue(bookId);
        command.Parameters.AddWithValue(title);
        command.Parameters.AddWithValue(sale.AmountCents);
        command.Parameters.AddWithValue(sale.Currency);
        command.Parameters.AddWithValue(sale.NumaCents);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)sale.AuthorAccount ?? DBNull.Value);
        return await ReadOrderAsync(command, token);
    }

    public async Task<CheckoutOrder?> CheckoutAsync(Guid id, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var command = new NpgsqlCommand($"SELECT {OrderColumns} FROM numa_reader.checkout_orders WHERE id=$1", connection);
        command.Parameters.AddWithValue(id);
        return await ReadOrderAsync(command, token);
    }

    public async Task<CheckoutOrder?> BuyerCheckoutAsync(string buyer, string session, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var command = new NpgsqlCommand(
            $"SELECT {OrderColumns} FROM numa_reader.checkout_orders WHERE session_id=$1 AND buyer=$2", connection);
        command.Parameters.AddWithValue(session);
        command.Parameters.AddWithValue(buyer);
        return await ReadOrderAsync(command, token);
    }

    private static async Task<CheckoutOrder?> ReadOrderAsync(NpgsqlCommand command, CancellationToken token)
    {
        await using var row = await command.ExecuteReaderAsync(token);
        return await row.ReadAsync(token) ? new CheckoutOrder(row.GetGuid(0), row.IsDBNull(1) ? null : row.GetString(1),
            row.GetString(2), row.GetString(3), row.GetInt32(4), row.GetString(5), row.GetInt32(6),
            row.IsDBNull(7) ? null : row.GetString(7), row.IsDBNull(8) ? null : row.GetString(8), row.GetString(9),
            row.GetFieldValue<DateTimeOffset>(10), row.GetBoolean(11)) : null;
    }

    public async Task<string> RecordCheckoutSessionAsync(Guid order, string session, string status, CancellationToken token,
        string? paymentIntent = null)
    {
        if (status == "paid" && string.IsNullOrWhiteSpace(paymentIntent))
            throw new InvalidDataException("A paid book must identify its payment.");
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await using var command = new NpgsqlCommand("""
            WITH recorded AS (
                UPDATE numa_reader.checkout_orders
                SET session_id=$2, status=$3, confirmed=CASE WHEN $3='paid' THEN now() END, payment_intent=$4
                WHERE id=$1 AND NOT ai_credit_pack AND (session_id IS NULL OR session_id=$2) AND status='pending'
                RETURNING buyer,book_id,status
            ), granted AS (
                INSERT INTO numa_reader.account_books(owner,book_id)
                SELECT buyer,book_id FROM recorded WHERE status='paid' AND buyer IS NOT NULL
                ON CONFLICT DO NOTHING
            )
            SELECT status FROM recorded
            """, connection, transaction);
        command.Parameters.AddWithValue(order);
        command.Parameters.AddWithValue(session);
        command.Parameters.AddWithValue(status);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)paymentIntent ?? DBNull.Value);
        var result = await command.ExecuteScalarAsync(token) as string ??
            await ExistingCheckoutStatusAsync(connection, transaction, order, session, status, paymentIntent, false, token);
        await transaction.CommitAsync(token);
        return result;
    }

    // Read again after the update has waited for a concurrent webhook.
    // A stale open-session response must report the committed terminal state.
    private static async Task<string> ExistingCheckoutStatusAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid order, string session, string status, string? paymentIntent, bool credits, CancellationToken token)
    {
        await using var command = new NpgsqlCommand("""
            SELECT status FROM numa_reader.checkout_orders
            WHERE id=$1 AND session_id=$2 AND ai_credit_pack=$3
                AND ($4='pending' OR status=$4)
                AND ($4<>'paid' OR payment_intent IS NULL OR payment_intent=$5)
            """, connection, transaction);
        command.Parameters.AddWithValue(order);
        command.Parameters.AddWithValue(session);
        command.Parameters.AddWithValue(credits);
        command.Parameters.AddWithValue(status);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)paymentIntent ?? DBNull.Value);
        return await command.ExecuteScalarAsync(token) as string ??
            throw new InvalidDataException("This payment conflicts with the saved checkout.");
    }
}
