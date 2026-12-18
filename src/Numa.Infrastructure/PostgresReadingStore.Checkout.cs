using Npgsql;
using NpgsqlTypes;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    private const string OrderColumns = "id, buyer, book_id, title, amount_cents, currency, numa_cents, author_account, session_id, status, created, ai_credit_pack";
    public bool SupportsTestPayments => database is "numa_reader_dev" or "numa_reader_test";
    public bool SupportsLivePayments => database == "numa_reader_prod";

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
        await EnsureAccountsAsync(connection);
        await using var command = new NpgsqlCommand("SELECT stripe_account_id FROM numa_reader.accounts WHERE id=$1", connection);
        command.Parameters.AddWithValue(owner);
        return await command.ExecuteScalarAsync(token) as string;
    }

    public async Task<string> SaveStripeSellerAsync(string owner, string stripeAccount, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection);
        await using var command = new NpgsqlCommand("""
            UPDATE numa_reader.accounts SET stripe_account_id=coalesce(stripe_account_id,$2)
            WHERE id=$1 RETURNING stripe_account_id
            """, connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(stripeAccount);
        return await command.ExecuteScalarAsync(token) as string ?? throw new InvalidOperationException("The author account is unavailable.");
    }

    public async Task<string?> UploadSellerAsync(string bookId, string edition, int priceCents, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection);
        await using var command = new NpgsqlCommand("""
            SELECT a.stripe_account_id FROM numa_reader.personal_uploads u JOIN numa_reader.accounts a ON a.id=u.owner
            WHERE u.book_id=$1 AND u.edition=$2 AND u.price_cents=$3 AND u.status='approved'
            """, connection);
        command.Parameters.AddWithValue(bookId);
        command.Parameters.AddWithValue(edition);
        command.Parameters.AddWithValue(priceCents);
        return await command.ExecuteScalarAsync(token) as string;
    }

    public async Task<CheckoutOrder?> PrepareCheckoutAsync(string buyer, string bookId, string title, BookSale sale, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection);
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
        await EnsureAccountsAsync(connection);
        await using var command = new NpgsqlCommand($"SELECT {OrderColumns} FROM numa_reader.checkout_orders WHERE id=$1", connection);
        command.Parameters.AddWithValue(id);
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

    public async Task RecordCheckoutSessionAsync(Guid order, string session, string status, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection);
        await using var command = new NpgsqlCommand("""
            WITH recorded AS (
                UPDATE numa_reader.checkout_orders
                SET session_id=$2, status=$3, confirmed=CASE WHEN $3='paid' THEN coalesce(confirmed,now()) ELSE confirmed END
                WHERE id=$1 AND NOT ai_credit_pack AND (session_id IS NULL OR session_id=$2) AND (status='pending' OR status=$3)
                RETURNING buyer,book_id,status
            )
            INSERT INTO numa_reader.account_books(owner,book_id)
            SELECT buyer,book_id FROM recorded WHERE status='paid' AND buyer IS NOT NULL
            ON CONFLICT DO NOTHING
            """, connection);
        command.Parameters.AddWithValue(order);
        command.Parameters.AddWithValue(session);
        command.Parameters.AddWithValue(status);
        await command.ExecuteNonQueryAsync(token);
    }
}
