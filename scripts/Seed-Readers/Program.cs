using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Npgsql;
using Numa.Web.Services;

if (args is not ["--apply"]) throw new ArgumentException("Pass --apply to add the fictional reader community to the Numa development database.");
var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
var markerPath = Path.Combine(root, "local", "postgres-owner.json");
using var marker = JsonDocument.Parse(await File.ReadAllTextAsync(markerPath));
if (!string.Equals(Path.GetFullPath(marker.RootElement.GetProperty("project").GetString()!), root, StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("The Numa database marker belongs to a different project.");
var port = marker.RootElement.GetProperty("port").GetInt32();
if (port is < 1024 or > 65535) throw new InvalidOperationException("Invalid database port.");
var password = (await File.ReadAllTextAsync(Path.Combine(root, "local", "credentials", "pg-app.txt"))).Trim();
var connectionString = new NpgsqlConnectionStringBuilder { Host = "127.0.0.1", Port = port, Database = "numa_reader_dev", Username = "numa_reader_app", Password = password, SslMode = SslMode.Disable }.ConnectionString;
await using var store = new PostgresReadingStore(connectionString);
var catalog = new BookCatalog();
catalog.Replace(await store.LoadCatalogAsync());
var titles = catalog.Latest.Where(b => b.Metadata.PriceCents.HasValue).ToDictionary(b => b.Book.Id, StringComparer.Ordinal);
if (titles.Count < 6) throw new InvalidOperationException("Import at least six priced books into the development database first.");
_ = await store.AccountAsync("fixture-initialization");
_ = await store.BookFeedbackAsync("fixture-initialization", []);
await using var db = new NpgsqlConnection(connectionString);
await db.OpenAsync();
await using var tx = await db.BeginTransactionAsync();
await using (var guard = new NpgsqlCommand("SELECT pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('numa_reader.community_fixture.v2', 0))", db, tx)) await guard.ExecuteNonQueryAsync();
await using (var schema = new NpgsqlCommand("""
    DO $$ BEGIN
      IF EXISTS (SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='numa_reader' AND c.relname='community_fixture_versions' AND (c.relkind <> 'r' OR c.relpersistence <> 'p' OR c.relowner <> (SELECT oid FROM pg_catalog.pg_roles WHERE rolname=current_user)))
      THEN RAISE EXCEPTION 'Unexpected fixture marker'; END IF;
    END $$;
    CREATE TABLE IF NOT EXISTS numa_reader.community_fixture_versions (version text PRIMARY KEY);
    """, db, tx)) await schema.ExecuteNonQueryAsync();
await using (var done = new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM numa_reader.community_fixture_versions WHERE version='community-v2')", db, tx))
    if ((bool)(await done.ExecuteScalarAsync())!) { Console.WriteLine("Reader community already exists; no changes made."); return; }
var names = new[] { "Camille Laurent", "Alex Morgan", "Marie Dubois", "Sam Taylor", "Léa Martin", "Jordan Reed", "Thomas Petit", "Sarah Bennett", "Chloé Bernard", "Julien Moreau" };
var emails = new[] { "camille.laurent@example.com", "alex.morgan@example.com", "marie.dubois@example.com", "sam.taylor@example.com", "lea.martin@example.com", "jordan.reed@example.com", "thomas.petit@example.com", "sarah.bennett@example.com", "chloe.bernard@example.com", "julien.moreau@example.com" };
var random = new Random(1603);
var passwordHasher = new PasswordHasher<string>();
var fixturePassword = Environment.GetEnvironmentVariable("NUMA_SEED_READER_PASSWORD");
var today = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero);
for (var i = 0; i < names.Length; i++)
{
    var owner = $"numa-demo-reader-{i + 1:00}";
    var passwordHash = passwordHasher.HashPassword(owner, string.IsNullOrWhiteSpace(fixturePassword)
        ? RandomNumberGenerator.GetHexString(64)
        : fixturePassword);
    var oldEmail = $"demo-reader-{i + 1:00}@numa.invalid";
    var created = today.AddDays(-random.Next(150, 1000)).AddHours(random.Next(8, 20));
    await using (var verify = new NpgsqlCommand("SELECT email FROM numa_reader.accounts WHERE id=$1", db, tx))
    {
        verify.Parameters.AddWithValue(owner);
        var existing = (string?)await verify.ExecuteScalarAsync();
        if (existing is not null && existing != oldEmail && existing != emails[i]) throw new InvalidOperationException("A reserved reader identity belongs to another account.");
    }
    await using (var account = new NpgsqlCommand("""
        INSERT INTO numa_reader.accounts(id,name,email,country,password_hash,created) VALUES($1,$2,$3,'FR',$4,$5)
        ON CONFLICT(id) DO UPDATE SET name=EXCLUDED.name,email=EXCLUDED.email,password_hash=EXCLUDED.password_hash,created=EXCLUDED.created,failed_attempts=0,locked_until=NULL
        """, db, tx))
    {
        account.Parameters.AddWithValue(owner); account.Parameters.AddWithValue(names[i]); account.Parameters.AddWithValue(emails[i]);
        account.Parameters.AddWithValue(passwordHash); account.Parameters.AddWithValue(created); await account.ExecuteNonQueryAsync();
    }
    var owned = new HashSet<string>(StringComparer.Ordinal);
    await using (var existingBooks = new NpgsqlCommand("SELECT book_id FROM numa_reader.account_books WHERE owner=$1 UNION SELECT book_id FROM numa_reader.book_feedback WHERE owner=$1 UNION SELECT book_id FROM numa_reader.book_reviews WHERE owner=$1", db, tx))
    {
        existingBooks.Parameters.AddWithValue(owner);
        await using var reader = await existingBooks.ExecuteReaderAsync();
        while (await reader.ReadAsync()) owned.Add(reader.GetString(0));
    }
    if (owned.Any(id => !titles.ContainsKey(id))) throw new InvalidOperationException("A reader owns a book without a catalogue price; no fixture changes were made.");
    var target = i == 9 ? 1 : random.Next(2, 7);
    foreach (var book in titles.Keys.OrderBy(_ => random.Next()).Take(target)) owned.Add(book);
    foreach (var id in owned.Order(StringComparer.Ordinal))
    {
        var book = titles[id];
        var daysAvailable = (int)(today - created).TotalDays;
        var purchased = today.AddDays(-random.Next(1, daysAvailable)).AddHours(random.Next(8, 20));
        var paid = (int)(Math.Round(book.Metadata.PriceCents!.Value * (random.Next(80, 111) / 100m) / 5m, 0) * 5);
        await using (var entitlement = new NpgsqlCommand("INSERT INTO numa_reader.account_books(owner,book_id) VALUES($1,$2) ON CONFLICT DO NOTHING", db, tx))
        { entitlement.Parameters.AddWithValue(owner); entitlement.Parameters.AddWithValue(id); await entitlement.ExecuteNonQueryAsync(); }
        await using (var purchase = new NpgsqlCommand("""
            INSERT INTO numa_reader.sample_purchases(owner,book_id,title,price_cents,currency,purchased_at) VALUES($1,$2,$3,$4,$5,$6)
            ON CONFLICT(owner,book_id) DO UPDATE SET title=EXCLUDED.title,price_cents=EXCLUDED.price_cents,currency=EXCLUDED.currency,purchased_at=EXCLUDED.purchased_at
            """, db, tx))
        {
            purchase.Parameters.AddWithValue(owner); purchase.Parameters.AddWithValue(id); purchase.Parameters.AddWithValue(book.Book.Title);
            purchase.Parameters.AddWithValue(paid); purchase.Parameters.AddWithValue(book.Metadata.Currency); purchase.Parameters.AddWithValue(purchased);
            await purchase.ExecuteNonQueryAsync();
        }
        if (random.Next(100) < 70)
        {
            await using var feedback = new NpgsqlCommand("INSERT INTO numa_reader.book_feedback(owner,book_id,favorite,rating) VALUES($1,$2,$3,$4) ON CONFLICT DO NOTHING", db, tx);
            feedback.Parameters.AddWithValue(owner); feedback.Parameters.AddWithValue(id); feedback.Parameters.AddWithValue(random.Next(2) == 0);
            feedback.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Smallint, Value = random.Next(4) == 0 ? DBNull.Value : (short)random.Next(3, 6) });
            await feedback.ExecuteNonQueryAsync();
        }
        if (random.Next(100) < 40)
        {
            var texts = new[] { "The setting stayed with me, and I enjoyed exploring the choices.", "A compelling story with memorable details and an engaging atmosphere.", "I enjoyed the premise and wanted to see where another choice would lead.", "An intriguing read with moments that made me pause and think." };
            await using var review = new NpgsqlCommand("INSERT INTO numa_reader.book_reviews(owner,book_id,reviewer,review_text,updated) VALUES($1,$2,$3,$4,$5) ON CONFLICT DO NOTHING", db, tx);
            review.Parameters.AddWithValue(owner); review.Parameters.AddWithValue(id); review.Parameters.AddWithValue(names[i]);
            review.Parameters.AddWithValue(texts[random.Next(texts.Length)]); review.Parameters.AddWithValue(purchased.AddHours(3));
            await review.ExecuteNonQueryAsync();
        }
        await using var dates = new NpgsqlCommand("UPDATE numa_reader.book_reviews SET updated=GREATEST(updated,$3),reviewer=$4 WHERE owner=$1 AND book_id=$2", db, tx);
        dates.Parameters.AddWithValue(owner); dates.Parameters.AddWithValue(id); dates.Parameters.AddWithValue(purchased.AddHours(3)); dates.Parameters.AddWithValue(names[i]);
        await dates.ExecuteNonQueryAsync();
    }
}
await using (var mark = new NpgsqlCommand("INSERT INTO numa_reader.community_fixture_versions(version) VALUES('community-v2')", db, tx)) await mark.ExecuteNonQueryAsync();
await tx.CommitAsync();
Console.WriteLine("Ten reader accounts and their purchase histories are ready.");
