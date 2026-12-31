using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    // Session validation runs for every authenticated request, including media.
    // Leave credential material and the rest of the profile in the database.
    public async Task<bool> IsAccountActiveAsync(string id, int passwordVersion, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureAccountsAsync(connection, cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM numa_reader.accounts WHERE id=$1 AND password_version=$2)", connection);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(passwordVersion);
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    private readonly SemaphoreSlim accountLock = new(1, 1);
    private volatile bool accountsReady;

    public async Task InitializeAccountsAsync(CancellationToken token = default)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
    }

    private async Task EnsureAccountsAsync(NpgsqlConnection connection, CancellationToken cancellationToken = default)
    {
        if (accountsReady) return;
        await accountLock.WaitAsync(cancellationToken);
        try
        {
            if (accountsReady) return;
            await using var tx = await connection.BeginTransactionAsync(cancellationToken);
            await using var guard = new NpgsqlCommand("SELECT pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('numa_reader.accounts.v1', 0))", connection, tx);
            await guard.ExecuteNonQueryAsync(cancellationToken);
            await using var command = new NpgsqlCommand("""
                DO $$ BEGIN
                  IF EXISTS (SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
                    WHERE n.nspname='numa_reader' AND c.relname IN ('accounts','account_books','catalogue_authors','sample_purchases','personal_uploads','catalog_revision','checkout_orders','ai_credit_calls','ai_credit_payment_blocks','generated_images','upload_inputs','generated_sound_prompts','generated_sounds','generated_sound_plans','sound_budget','foley_pack_sources')
                    AND (c.relkind <> 'r' OR c.relpersistence <> 'p' OR c.relowner <> (SELECT oid FROM pg_catalog.pg_roles WHERE rolname=current_user)))
                  THEN RAISE EXCEPTION 'Unexpected account table ownership or type'; END IF;
                END $$;
                CREATE TABLE IF NOT EXISTS numa_reader.accounts (
                    id text PRIMARY KEY, name text NOT NULL, email text NOT NULL UNIQUE,
                    country text NOT NULL, password_hash text NOT NULL, created timestamptz NOT NULL DEFAULT now(),
                    failed_attempts integer NOT NULL DEFAULT 0, locked_until timestamptz
                );
                -- Even ADD COLUMN IF NOT EXISTS takes an exclusive table lock.
                -- A live journal read can already hold personal_uploads and need
                -- accounts next. Keep both out of that lock cycle on startup.
                DO $$ BEGIN
                  IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_attribute
                      WHERE attrelid='numa_reader.accounts'::regclass AND NOT attisdropped
                        AND attname='is_admin') THEN
                    ALTER TABLE numa_reader.accounts ADD COLUMN IF NOT EXISTS is_admin boolean NOT NULL DEFAULT false;
                  END IF;
                  IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_attribute
                      WHERE attrelid='numa_reader.accounts'::regclass AND NOT attisdropped
                        AND attname='password_version') THEN
                    ALTER TABLE numa_reader.accounts ADD COLUMN password_version integer NOT NULL DEFAULT 0
                      CHECK (password_version >= 0);
                  END IF;
                  IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_attribute
                      WHERE attrelid='numa_reader.accounts'::regclass AND NOT attisdropped
                        AND attname='reset_code_hash') THEN
                    ALTER TABLE numa_reader.accounts
                      ADD COLUMN reset_code_hash bytea,
                      ADD COLUMN reset_requested_at timestamptz,
                      ADD COLUMN reset_attempts integer NOT NULL DEFAULT 0;
                  END IF;
                END $$;
                CREATE TABLE IF NOT EXISTS numa_reader.account_books (
                    owner text NOT NULL REFERENCES numa_reader.accounts(id) ON DELETE CASCADE,
                    book_id text NOT NULL, PRIMARY KEY(owner, book_id)
                );
                CREATE INDEX IF NOT EXISTS account_books_by_book ON numa_reader.account_books(book_id);
                CREATE TABLE IF NOT EXISTS numa_reader.catalogue_authors (
                    owner text NOT NULL, book_id text NOT NULL, PRIMARY KEY(owner, book_id),
                    FOREIGN KEY (owner, book_id) REFERENCES numa_reader.account_books(owner, book_id) ON DELETE CASCADE
                );
                CREATE TABLE IF NOT EXISTS numa_reader.sample_purchases (
                    owner text NOT NULL REFERENCES numa_reader.accounts(id) ON DELETE CASCADE,
                    book_id text NOT NULL, title text NOT NULL,
                    price_cents integer NOT NULL CHECK (price_cents >= 0),
                    currency text NOT NULL CHECK (currency ~ '^[A-Z]{3}$'),
                    purchased_at timestamptz NOT NULL,
                    PRIMARY KEY(owner, book_id)
                );
                """, connection, tx);
            await command.ExecuteNonQueryAsync(cancellationToken);
            await EnsureSharedReadingsAsync(connection, tx, cancellationToken);
            await EnsureUploadTablesAsync(connection, tx);
            await EnsureCheckoutTablesAsync(connection, tx);
            await EnsureAiCreditTablesAsync(connection, tx);
            await EnsureGeneratedImagesAsync(connection,tx);
            await EnsureGeneratedSoundsAsync(connection,tx);
            await EnsureSoundBudgetAsync(connection,tx);
            await tx.CommitAsync(cancellationToken);
            accountsReady = true;
        }
        finally { accountLock.Release(); }
    }

    public async Task<ReaderAccount?> AccountAsync(string value, bool byEmail = false, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureAccountsAsync(connection, cancellationToken);
        const string selectAccount = """
            SELECT id, name, email, country, created, password_hash, failed_attempts, locked_until, password_version
            FROM numa_reader.accounts
            """;
        await using var command = new NpgsqlCommand(selectAccount + (byEmail ? " WHERE email=$1" : " WHERE id=$1"), connection);
        command.Parameters.AddWithValue(value);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
            reader.GetFieldValue<DateTimeOffset>(4), reader.GetString(5), reader.GetInt32(6),
            reader.IsDBNull(7) ? null : reader.GetFieldValue<DateTimeOffset>(7), reader.GetInt32(8));
    }

    public async Task CreateAccountAsync(string id, string name, string email, string country, string passwordHash, string? guestId, IReadOnlyList<string> starterBooks)
    {
        await using var connection = await OpenAsync();
        await EnsureFeedbackTablesAsync(connection);
        await EnsureAccountsAsync(connection);
        await using var tx = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand("INSERT INTO numa_reader.accounts(id,name,email,country,password_hash) VALUES ($1,$2,$3,$4,$5)", connection, tx);
        command.Parameters.AddWithValue(id); command.Parameters.AddWithValue(name); command.Parameters.AddWithValue(email);
        command.Parameters.AddWithValue(country); command.Parameters.AddWithValue(passwordHash);
        await command.ExecuteNonQueryAsync();
        if (starterBooks.Count > 0)
        {
            await using var books = new NpgsqlCommand("""
                INSERT INTO numa_reader.account_books(owner,book_id)
                SELECT $1, b.book_id FROM unnest($2::text[]) b(book_id)
                WHERE numa_reader.can_read_upload($1, b.book_id, false)
                """, connection, tx);
            books.Parameters.AddWithValue(id);
            books.Parameters.AddWithValue(starterBooks.Distinct(StringComparer.Ordinal).ToArray());
            await books.ExecuteNonQueryAsync();
        }
        if (guestId is not null)
        {
            await using var shared = new NpgsqlCommand("""
                UPDATE numa_reader.shared_readings
                SET host = CASE WHEN host=$2 THEN $1 ELSE host END,
                    guest = CASE WHEN guest=$2 THEN $1 ELSE guest END
                WHERE host=$2 OR guest=$2
                """, connection, tx);
            shared.Parameters.AddWithValue(id);
            shared.Parameters.AddWithValue(guestId);
            await shared.ExecuteNonQueryAsync();
            foreach (var sql in new[] { "UPDATE numa_reader.shared_reading_seats SET owner=$1 WHERE owner=$2", "UPDATE numa_reader.readings SET owner=$1 WHERE owner=$2", "UPDATE numa_reader.book_feedback SET owner=$1 WHERE owner=$2", "UPDATE numa_reader.favorite_imports SET owner=$1 WHERE owner=$2", "UPDATE numa_reader.book_reviews SET owner=$1 WHERE owner=$2" })
            {
                await using var move = new NpgsqlCommand(sql, connection, tx);
                move.Parameters.AddWithValue(id); move.Parameters.AddWithValue(guestId);
                await move.ExecuteNonQueryAsync();
            }
            await using var savedBooks = new NpgsqlCommand("INSERT INTO numa_reader.account_books(owner,book_id) SELECT DISTINCT owner,book_id FROM numa_reader.readings WHERE owner=$1 ON CONFLICT DO NOTHING", connection, tx);
            savedBooks.Parameters.AddWithValue(id);
            await savedBooks.ExecuteNonQueryAsync();
            await using var reviews = new NpgsqlCommand("UPDATE numa_reader.book_reviews SET reviewer=$1 WHERE owner=$2", connection, tx);
            reviews.Parameters.AddWithValue(name); reviews.Parameters.AddWithValue(id);
            await reviews.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
    }

    public async Task<IReadOnlyList<string>> OwnedBookIdsAsync(string id, IReadOnlyList<string>? includedBooks = null)
    {
        await using var connection = await OpenAsync();
        await EnsureAccountsAsync(connection);
        const string selectOwned = "SELECT book_id FROM numa_reader.account_books WHERE owner=$1 ORDER BY book_id";
        const string grantAndSelect = """
            WITH included AS (
                SELECT a.id, b.book_id FROM numa_reader.accounts a CROSS JOIN unnest($2::text[]) b(book_id)
                WHERE a.id=$1 AND numa_reader.can_read_upload(a.id,b.book_id,false)
            ), granted AS (
                INSERT INTO numa_reader.account_books(owner,book_id) SELECT id,book_id FROM included
                ON CONFLICT(owner,book_id) DO NOTHING
            )
            SELECT book_id FROM numa_reader.account_books WHERE owner=$1
            UNION SELECT book_id FROM included ORDER BY book_id
            """;
        var grantIncluded = includedBooks is { Count: > 0 };
        await using var command = new NpgsqlCommand(grantIncluded ? grantAndSelect : selectOwned, connection);
        command.Parameters.AddWithValue(id);
        if (grantIncluded)
            command.Parameters.AddWithValue(includedBooks!.ToArray());
        var books = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) books.Add(reader.GetString(0));
        return books;
    }

    public async Task<IReadOnlyDictionary<string, long>> BookOwnerCountsAsync(IReadOnlyList<string> bookIds)
    {
        await using var connection = await OpenAsync();
        await EnsureAccountsAsync(connection);
        await using var command = new NpgsqlCommand("SELECT book_id, count(*) FROM numa_reader.account_books WHERE book_id = ANY($1) GROUP BY book_id", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text, Value = bookIds.ToArray() });
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) counts.Add(reader.GetString(0), reader.GetInt64(1));
        return counts;
    }

    public async Task GrantBookAsync(string owner, string bookId, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureAccountsAsync(connection);
        await AddBookOwnershipAsync(connection, owner, bookId, cancellationToken: cancellationToken);
    }

    public async Task<IReadOnlyList<BookPurchase>> PurchasesAsync(string owner)
    {
        await using var connection = await OpenAsync();
        await EnsureAccountsAsync(connection);
        await using var command = new NpgsqlCommand("""
            WITH confirmed AS (
                SELECT book_id,title,amount_cents AS price_cents,currency,confirmed AS purchased_at
                FROM numa_reader.checkout_orders WHERE buyer=$1 AND status='paid'
            )
            SELECT book_id,title,price_cents,currency,purchased_at FROM confirmed
            UNION ALL
            SELECT book_id,title,price_cents,currency,purchased_at FROM numa_reader.sample_purchases sample
            WHERE owner=$1 AND $2 AND NOT EXISTS (SELECT 1 FROM confirmed WHERE book_id=sample.book_id)
            ORDER BY purchased_at DESC,book_id
            """, connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(database == "numa_reader_dev");
        var result = new List<BookPurchase>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) result.Add(new(reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetString(3), reader.GetFieldValue<DateTimeOffset>(4)));
        return result;
    }

    public async Task SeedDevelopmentPurchasesAsync(IReadOnlyList<SampleBookPrice> prices, string demoPasswordHash, string? currentOwner = null)
    {
        if (database != "numa_reader_dev") throw new InvalidOperationException("Sample purchases are available only in the local development database.");
        var byId = prices.ToDictionary(p => p.BookId, StringComparer.Ordinal);
        if (prices.Any(p => p.PriceCents < 0 || p.Currency.Length != 3 || !p.Currency.All(char.IsAsciiLetterUpper)))
            throw new ArgumentException("Invalid sample catalogue price.");
        var people = new[] { "Camille Laurent", "Alex Morgan", "Marie Dubois", "Sam Taylor", "Léa Martin", "Jordan Reed", "Thomas Petit", "Sarah Bennett", "Chloé Bernard" };
        var secondBooks = new string?[] { "the-red-glove", null, "the-red-glove", null, "the-bookshop-by-the-sea", null, "tom-sawyer", null, "the-bookshop-by-the-sea" };
        var extraBooks = new string?[] { null, null, null, "the-red-glove", null, "the-bookshop-by-the-sea", null, "tom-sawyer", null };
        await using var connection = await OpenAsync();
        await EnsureAccountsAsync(connection);
        await using var tx = await connection.BeginTransactionAsync();
        for (var i = 0; i < people.Length; i++)
        {
            var id = $"numa-demo-reader-{i + 1:00}";
            var email = $"demo-reader-{i + 1:00}@numa.invalid";
            await using var account = new NpgsqlCommand("INSERT INTO numa_reader.accounts(id,name,email,country,password_hash,created) VALUES ($1,$2,$3,'FR',$4,now()-interval '90 days') ON CONFLICT (id) DO NOTHING", connection, tx);
            account.Parameters.AddWithValue(id); account.Parameters.AddWithValue(people[i]); account.Parameters.AddWithValue(email); account.Parameters.AddWithValue(demoPasswordHash);
            await account.ExecuteNonQueryAsync();
            await using var verify = new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM numa_reader.accounts WHERE id=$1 AND email=$2)", connection, tx);
            verify.Parameters.AddWithValue(id); verify.Parameters.AddWithValue(email);
            if (!(bool)(await verify.ExecuteScalarAsync())!) throw new InvalidOperationException("A demo reader identifier is already in use.");
            await AddBookOwnershipAsync(connection, id, "nika", tx);
            if (byId.TryGetValue("nika", out var nika)) await AddSamplePurchase(connection, tx, id, nika, i + 20);
            if (secondBooks[i] is string second && byId.TryGetValue(second, out var price))
            {
                await AddBookOwnershipAsync(connection, id, price.BookId, tx);
                await AddSamplePurchase(connection, tx, id, price, i + 1);
            }
            if (extraBooks[i] is string extra && byId.TryGetValue(extra, out var additional))
            {
                await AddBookOwnershipAsync(connection, id, extra, tx);
                await AddSamplePurchase(connection, tx, id, additional, i + 12);
            }
            await using var dates = new NpgsqlCommand("""
                UPDATE numa_reader.accounts SET created = (SELECT min(purchased_at) - interval '1 day' FROM numa_reader.sample_purchases WHERE owner=$1)
                WHERE id=$1 AND created > (SELECT min(purchased_at) FROM numa_reader.sample_purchases WHERE owner=$1)
                """, connection, tx);
            dates.Parameters.AddWithValue(id);
            await dates.ExecuteNonQueryAsync();
        }
        if (currentOwner is not null)
        {
            if (byId.ContainsKey("the-red-glove"))
                await AddBookOwnershipAsync(connection, currentOwner, "the-red-glove", tx);
            await using var owned = new NpgsqlCommand("SELECT book_id FROM numa_reader.account_books WHERE owner=$1", connection, tx);
            owned.Parameters.AddWithValue(currentOwner);
            var bookIds = new List<string>();
            await using (var reader = await owned.ExecuteReaderAsync())
                while (await reader.ReadAsync()) bookIds.Add(reader.GetString(0));
            foreach (var bookId in bookIds)
                if (byId.TryGetValue(bookId, out var price)) await AddSamplePurchase(connection, tx, currentOwner, price, 0);
        }
        await tx.CommitAsync();
    }

    private static async Task AddBookOwnershipAsync(NpgsqlConnection connection, string owner, string bookId,
        NpgsqlTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        await using var command = new NpgsqlCommand("INSERT INTO numa_reader.account_books(owner,book_id) VALUES ($1,$2) ON CONFLICT DO NOTHING", connection, transaction);
        command.Parameters.AddWithValue(owner); command.Parameters.AddWithValue(bookId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task AddSamplePurchase(NpgsqlConnection connection, NpgsqlTransaction tx, string owner, SampleBookPrice price, int daysAgo)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO numa_reader.sample_purchases(owner,book_id,title,price_cents,currency,purchased_at)
            VALUES ($1,$2,$3,$4,$5,now() - ($6 * interval '1 day')) ON CONFLICT DO NOTHING
            """, connection, tx);
        command.Parameters.AddWithValue(owner); command.Parameters.AddWithValue(price.BookId); command.Parameters.AddWithValue(price.Title);
        command.Parameters.AddWithValue(price.PriceCents); command.Parameters.AddWithValue(price.Currency); command.Parameters.AddWithValue(daysAgo);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<bool> RecordAccountLoginAsync(string id, bool success, int passwordVersion, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureAccountsAsync(connection, cancellationToken);
        // A reset or another login may have changed the credentials or locked
        // this account since the password hash was read.
        await using var command = new NpgsqlCommand("""
            UPDATE numa_reader.accounts
            SET failed_attempts = CASE WHEN $2 THEN 0 WHEN locked_until IS NOT NULL THEN 1 ELSE failed_attempts + 1 END,
                locked_until = CASE WHEN NOT $2 AND locked_until IS NULL AND failed_attempts >= 4
                                     THEN now() + interval '15 minutes' ELSE NULL END
            WHERE id = $1 AND password_version = $3 AND (locked_until IS NULL OR locked_until <= now())
            """, connection);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(success);
        command.Parameters.AddWithValue(passwordVersion);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task UpdateAccountCountryAsync(string id, string country, int passwordVersion)
    {
        await using var connection = await OpenAsync();
        await EnsureAccountsAsync(connection);
        await using var command = new NpgsqlCommand(
            "UPDATE numa_reader.accounts SET country=$2 WHERE id=$1 AND password_version=$3", connection);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(country);
        command.Parameters.AddWithValue(passwordVersion);
        if (await command.ExecuteNonQueryAsync() != 1) throw new InvalidOperationException("Account is unavailable.");
    }

    public async Task<bool> DeleteAccountAsync(string id, int? passwordVersion = null)
    {
        await using var connection = await OpenAsync();
        await EnsureFeedbackTablesAsync(connection);
        await EnsureAccountsAsync(connection);
        await EnsureCatalogAsync(connection);
        await using var tx = await connection.BeginTransactionAsync();
        // Lock before deleting any uploads. A concurrent reset must invalidate
        // the password confirmation, and no new upload can claim this owner.
        await using var account = new NpgsqlCommand(
            "SELECT password_version FROM numa_reader.accounts WHERE id=$1 FOR UPDATE", connection, tx);
        account.Parameters.AddWithValue(id);
        if (await account.ExecuteScalarAsync() is not int current || passwordVersion is not null && passwordVersion != current)
            return false;
        await DeletePrivateUploadsAsync(connection, tx, id);
        foreach (var sql in new[] {
            "DELETE FROM numa_reader.book_reviews WHERE owner=$1", "DELETE FROM numa_reader.book_feedback WHERE owner=$1",
            "DELETE FROM numa_reader.favorite_imports WHERE owner=$1", "DELETE FROM numa_reader.readings WHERE owner=$1",
            "DELETE FROM numa_reader.accounts WHERE id=$1" })
        {
            await using var command = new NpgsqlCommand(sql, connection, tx);
            command.Parameters.AddWithValue(id);
            await command.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
        return true;
    }
}
