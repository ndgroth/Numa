using Npgsql;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

// Both entry points require a dedicated loopback test database. Use the
// standard Npgsql test credentials, never the reader's development connection.
internal static class ChapterPlanStorageChecks
{
    internal static async Task RunAsync(int port)
    {
        if (port is <1024 or >65535 or 5432)
            throw new ArgumentOutOfRangeException(nameof(port),"Choose a dedicated Numa test port.");
        var connection=$"Host=127.0.0.1;Port={port};Database=numa_reader_test;Username=numa_reader_app";
        RequireTestDatabase(connection);
        await using var db=new PostgresReadingStore(connection);
        await db.InitializeCatalogAsync();
        Check.That(await db.CatalogCountAsync()==0,"Start with a disposable Numa database with an empty catalogue.");

        var owner="chapter-plan-check-"+Guid.NewGuid().ToString("N");
        var book=ProviderAccountingChecks.CreateCatalog().Latest.Single();
        var opening=PreviewNavigation.Open(book,book.StartReading(null)) with
        {
            Generation=new(GenerationMode.FullyDynamic,20,50) { Model=ReadingModelOption.LocalId,ReconcilePassages=true }
        };
        var initial=await db.WriteAsync(owner,book,opening,null);
        try
        {
            await RunAsync(db,connection,owner,initial);
            await CheckRecoveryAsync(db,connection,owner,book,initial);
        }
        finally { await db.DeleteAsync(owner,opening.State.Id); }
        await CheckDeletedAsync(connection,opening.State.Id);
        Check.That((await db.ListAsync(owner)).Count==0 && await db.CatalogCountAsync()==0,
            "The isolated plan check left a synthetic reading or publication behind.");
        Console.WriteLine("Passed PostgreSQL chapter plan ownership, version races, inline and segmented saves, recovery leases and cleanup.");
    }

    private static void RequireTestDatabase(string connection)
    {
        var target=new NpgsqlConnectionStringBuilder(connection);
        Check.That(target is { Host:"127.0.0.1", Database:"numa_reader_test", Username:"numa_reader_app" },
            "Chapter plan storage checks require the disposable Numa database.");
    }

    private static async Task CheckRecoveryAsync(PostgresReadingStore db,string connection,string owner,
        PublishedBook book,StoredRun initial)
    {
        RequireTestDatabase(connection);
        var id=initial.Save.State.Id;
        await using var peer=new PostgresReadingStore(connection);
        await using var inspection=new NpgsqlConnection(connection);
        await inspection.OpenAsync();
        await using (var alone=new NpgsqlCommand(
            "SELECT NOT EXISTS(SELECT 1 FROM numa_reader.reading_chapter_work WHERE reading_id<>$1)",inspection))
        {
            alone.Parameters.AddWithValue(id);
            Check.That(await alone.ExecuteScalarAsync() is true,"Use a dedicated test database without other pending work.");
        }
        async Task<bool> Marker(int revision, bool dueNow=false)
        {
            // Advance just this fixture's lease rather than sleeping through a restart.
            var sql=dueNow ? """
                UPDATE numa_reader.reading_chapter_work SET due=statement_timestamp()-interval '1 second'
                WHERE reading_id=$1 AND reading_revision=$2 RETURNING true
                """ : """
                SELECT w.due=r.updated+interval '30 seconds'
                FROM numa_reader.reading_chapter_work w JOIN numa_reader.readings r ON r.id=w.reading_id
                WHERE w.reading_id=$1 AND w.reading_revision=$2 AND r.revision=$2
                """;
            await using var command=new NpgsqlCommand(sql,inspection);
            command.Parameters.AddWithValue(id);
            command.Parameters.AddWithValue(revision);
            return await command.ExecuteScalarAsync() is true;
        }
        Check.That(await Marker(initial.Revision) && await Marker(initial.Revision,true),
            "The original opted-in save must schedule a delayed recovery.");
        var claims=await Task.WhenAll(db.ClaimChapterWorkAsync(1,default),peer.ClaimChapterWorkAsync(1,default));
        Check.That(claims.SelectMany(batch=>batch).Single()==new PendingChapterWork(owner,id,initial.Revision) &&
            (await db.ClaimChapterWorkAsync(1,default)).Count==0 && await Marker(initial.Revision,true) &&
            (await peer.ClaimChapterWorkAsync(1,default)).Single().ReadingId==id,
            "Concurrent workers must not share a lease. An abandoned job must be recoverable.");

        var newer=await db.WriteAsync(owner,book,initial.Save with { Bookmarks=[0] },initial.Revision);
        var off=newer.Save with { Generation=GenerationSettings.Authored };
        await Check.ThrowsAsync<InvalidOperationException>(()=>peer.WriteAsync(owner,book,off,initial.Revision),
            "A stale write must not revoke a newer head's pending work.");
        await peer.CompleteChapterWorkAsync(id,initial.Revision,default);
        Check.That(await Marker(newer.Revision) && await Marker(newer.Revision,true) &&
            (await db.ClaimChapterWorkAsync(1,default)).Single().Revision==newer.Revision,
            "An old worker must not settle or postpone the newer reading.");
        await db.CompleteChapterWorkAsync(id,newer.Revision,default);
        Check.That(!await Marker(newer.Revision,true),"Completion did not remove the claimed revision.");
        var resumed=await db.WriteAsync(owner,book,initial.Save,newer.Revision);
        var disabled=await db.WriteAsync(owner,book,off,resumed.Revision);
        Check.That(!await Marker(resumed.Revision,true) && !await Marker(disabled.Revision,true),
            "Switching to Authored must clear recovery and schedule no replacement.");
        var last=await db.WriteAsync(owner,book,initial.Save,disabled.Revision);
        Check.That(await Marker(last.Revision),"Re-enabling chapter work must create a new marker.");
        // The caller deletes this reading and verifies both cascades.
    }

    internal static async Task RunAsync(PostgresReadingStore db,string connection,string owner,StoredRun reading)
    {
        RequireTestDatabase(connection);
        await using var peer=new PostgresReadingStore(connection);
        var id=reading.Save.State.Id;
        var digest=reading.Save.EditionDigest;
        var revision=reading.Revision;
        await CheckHeadAsync(connection,owner,id,0);
        var a=new StoredChapterPlan(Guid.NewGuid(),revision,[1]);
        var b=new StoredChapterPlan(Guid.NewGuid(),revision,[2]);
        Check.That(!await db.SaveChapterPlanAsync("another",id,digest,revision,null,a,default) &&
            !await db.SaveChapterPlanAsync(owner,id,"another",revision,null,a,default) &&
            !await db.SaveChapterPlanAsync(owner,id,digest,revision,b.Version,a,default),
            "Only the owner can initialise an unversioned plan for this edition.");
        var added=await Task.WhenAll(db.SaveChapterPlanAsync(owner,id,digest,revision,null,a,default),
            peer.SaveChapterPlanAsync(owner,id,digest,revision,null,b,default));
        var current=await peer.LoadChapterPlanAsync(owner,id,digest,default);
        Check.That(added[0]!=added[1] && current?.Version==(added[0] ? a.Version : b.Version) &&
            await db.LoadChapterPlanAsync("another",id,digest,default)==null &&
            await db.LoadChapterPlanAsync(owner,id,"another",default)==null,
            "Concurrent initial plans must produce one private version.");
        var previous=current!.Version;
        var left=new StoredChapterPlan(Guid.NewGuid(),revision,[3]);
        var right=new StoredChapterPlan(Guid.NewGuid(),revision,[4]);
        Check.That(!await db.SaveChapterPlanAsync("another",id,digest,revision,previous,left,default) &&
            !await db.SaveChapterPlanAsync(owner,id,digest,revision,null,left,default) &&
            !await db.SaveChapterPlanAsync(owner,id,digest,revision,previous,left with { Version=previous },default),
            "An existing private version requires its owner and a fresh replacement token.");
        var replaced=await Task.WhenAll(db.SaveChapterPlanAsync(owner,id,digest,revision,previous,left,default),
            peer.SaveChapterPlanAsync(owner,id,digest,revision,previous,right,default));
        var winner=replaced[0] ? left : right;
        var saved=await db.LoadChapterPlanAsync(owner,id,digest,default);
        var unchanged=await peer.GetAsync(owner,id);
        Check.That(replaced[0]!=replaced[1] && saved!=null && saved.Version==winner.Version && saved.Revision==revision &&
            saved.Data.SequenceEqual(winner.Data) && unchanged.Revision==revision && unchanged.Updated==reading.Updated &&
            !await db.SaveChapterPlanAsync(owner,id,digest,revision,previous,a,default),
            "A stale replacement overwrote a newer plan or changed the shelf.");

        // Migrate an independent reading through the normal journal writer. Its
        // storage revision is deliberately different from its story turn count.
        var book=ProviderAccountingChecks.CreateCatalog("""
            {"id":"plan-study","edition":"1.0","title":"The log","author":"Fixture","description":"A survey.",
             "cover":"cover.png","startScene":"room","scenes":[
             {"id":"room","title":"The chart room","location":"Port","passage":"A log lay open.",
              "actions":[{"id":"note","label":"Mark the log","passage":"An entry was made."},
                         {"id":"leave","label":"Leave","passage":"The clerk went out.","to":"exit"}]},
             {"id":"exit","title":"Outside","location":"Port","passage":"The air was still.","ending":true}]}
            """u8.ToArray()).Latest.Single();
        var opening=PreviewNavigation.Open(book,book.StartReading(null));
        var start=await db.WriteAsync(owner,book,opening,null);
        var other=opening.State.Id;
        try
        {
            var initial=new StoredChapterPlan(Guid.NewGuid(),start.Revision,[5]);
            Check.That(await db.LoadChapterPlanAsync(owner,other,book.Digest,default)==null &&
                await db.SaveChapterPlanAsync(owner,other,book.Digest,start.Revision,null,initial,default),
                "A sibling reading inherited another version.");
            var journey=opening;
            for (int i=0;i<16;i++)
                journey=await PreviewNavigation.AdvanceAsync(book,journey,"note",null,()=>null);
            var segmented=await db.WriteAsync(owner,book,journey,start.Revision);
            await CheckHeadAsync(connection,owner,other,16);
            var full=new StoredChapterPlan(Guid.NewGuid(),segmented.Revision,new byte[StoredChapterPlan.MaximumBytes]);
            var stale=initial with { Version=Guid.NewGuid() };
            Check.That((await peer.LoadChapterPlanAsync(owner,other,book.Digest,default))?.Version==initial.Version &&
                !await db.SaveChapterPlanAsync(owner,other,book.Digest,start.Revision,initial.Version,stale,default) &&
                !await db.SaveChapterPlanAsync(owner,other,book.Digest,segmented.Revision,initial.Version,stale,default) &&
                !await db.SaveChapterPlanAsync(owner,other,digest,segmented.Revision,initial.Version,full,default) &&
                !await db.SaveChapterPlanAsync(owner,other,book.Digest,segmented.Revision,initial.Version,
                    full with { Data=new byte[StoredChapterPlan.MaximumBytes+1] },default) &&
                await peer.SaveChapterPlanAsync(owner,other,book.Digest,segmented.Revision,initial.Version,full,default),
                "Only a bounded plan for the exact current journal head may replace the earlier version.");
            var latest=await db.LoadChapterPlanAsync(owner,other,book.Digest,default);
            var head=await db.GetAsync(owner,other);
            Check.That(latest!=null && latest.Version==full.Version && latest.Data.Length==StoredChapterPlan.MaximumBytes &&
                head.Revision==segmented.Revision && head.Updated==segmented.Updated && head.Save.State.Turns.Count==16 &&
                (await peer.LoadChapterPlanAsync(owner,id,digest,default))?.Version==winner.Version,
                "An incremental plan changed a journal or crossed reading IDs.");
            var sibling=PreviewNavigation.Open(book,book.StartReading(null));
            await db.WriteAsync(owner,book,sibling,null);
            try
            {
                Check.That(await peer.LoadChapterPlanAsync(owner,sibling.State.Id,book.Digest,default)==null &&
                    !await peer.SaveChapterPlanAsync(owner,sibling.State.Id,book.Digest,0,full.Version,initial,default),
                    "A second reading of the same book inherited the first reading's plan or version.");
            }
            finally { await db.DeleteAsync(owner,sibling.State.Id); }
        }
        finally { await db.DeleteAsync(owner,other); }
        await CheckDeletedAsync(connection,other);
    }

    private static async Task CheckHeadAsync(string connection,string owner,Guid id,int journalEntries)
    {
        RequireTestDatabase(connection);
        await using var inspection=new NpgsqlConnection(connection);
        await inspection.OpenAsync();
        await using var command=new NpgsqlCommand("""
            SELECT CASE WHEN $3=0 THEN jsonb_typeof(r.save_json)='object'
                        ELSE jsonb_typeof(r.save_json)='array' AND r.save_json->>0='2' END
                AND (SELECT count(*) FROM numa_reader.reading_journal j WHERE j.reading_id=r.id)=$3
            FROM numa_reader.readings r WHERE r.owner=$1 AND r.id=$2
            """,inspection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(journalEntries);
        Check.That(await command.ExecuteScalarAsync() is true,"The fixture did not exercise the expected journal format.");
    }

    internal static async Task CheckDeletedAsync(string connection,Guid id)
    {
        RequireTestDatabase(connection);
        await using var inspection=new NpgsqlConnection(connection);
        await inspection.OpenAsync();
        await using var command=new NpgsqlCommand("""
            SELECT NOT EXISTS (SELECT 1 FROM numa_reader.reading_chapter_plans WHERE reading_id=$1)
               AND NOT EXISTS (SELECT 1 FROM numa_reader.reading_chapter_work WHERE reading_id=$1)
            """,inspection);
        command.Parameters.AddWithValue(id);
        Check.That(await command.ExecuteScalarAsync() is true,"A removed reading left a private plan or pending job behind.");
    }
}
