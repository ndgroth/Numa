using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class IncrementalSaveChecks
{
    internal static async Task RunAsync(BookCatalog catalog)
    {
        if(Environment.GetEnvironmentVariable("NUMA_CHECK_LOCAL_POSTGRES")!="1") return;
        var connection=NumaLocalConnection.Resolve(new ConfigurationBuilder().Build(),Environment.CurrentDirectory);
        await using var a=new PostgresReadingStore(connection);
        await using var b=new PostgresReadingStore(connection);
        using var stub=new ProviderStub();
        using var http=new HttpClient(stub);
        var (writer,menus)=ProviderStub.Services(http,false);
        var owner="journal-check-"+Guid.NewGuid().ToString("N");
        ReaderLibrary Reader(IReadingStore store)=>new(catalog,store,new TestIdentity(owner),writer,menus);
        var book=catalog.Current(Program.NikaId);
        var save=PreviewNavigation.Open(book,book.StartReading(null));
        var id=save.State.Id;
        await a.WriteAsync(owner,book,save,null);
        await using var inspection=new NpgsqlConnection(connection);
        try
        {
            await inspection.OpenAsync();
            async Task<(int Count,string? Original)> Journal(Guid reading)
            {
                await using var count=new NpgsqlCommand("""
                    SELECT count(*)::int,min(xmin::text) FILTER (WHERE turn_no=1)
                    FROM numa_reader.reading_journal WHERE reading_id=$1
                    """,inspection);
                count.Parameters.AddWithValue(reading);
                await using var rows=await count.ExecuteReaderAsync();
                await rows.ReadAsync();
                return (rows.GetInt32(0),rows.IsDBNull(1)?null:rows.GetString(1));
            }
            var run=await Reader(a).GetAsync(id);
            Task<ReadingView> Wait(ReadingView origin,IReadingStore store)=>
                Reader(store).CustomAsync(origin.Id,origin.Revision,"wait 1 minute",origin.SubmissionId);
            for(int i=1;i<=15;i++) run=await Wait(run,a);
            Check.That((await Journal(id)).Count==0,"a short inline reading needs no journal entries");
            var parent=run;
            run=await Wait(parent,b);
            var expected=await Journal(id);
            Check.That(expected is (16,not null) && (await Wait(parent,a)).Revision==run.Revision &&
                (await Journal(id))==expected,"threshold migration and an identical retry append each transition once");
            run=await Reader(a).BookmarkAsync(id,run.Revision);
            Check.That((await Journal(id))==expected,"a bookmark updates the head only");
            parent=run;
            run=await Wait(parent,b);
            var advanced=await Journal(id);
            Check.That(advanced.Count==17 && advanced.Original==expected.Original &&
                (await Wait(parent,a)).Revision==run.Revision && (await Journal(id))==advanced,
                "new turns append, and the original row survives reloads and retries");
            await Check.ThrowsAsync<KeyNotFoundException>(()=>b.GetAsync(owner+"-other",id),"journal visibility follows its reading");
            var prior=await a.GetAsync(owner,id);
            var detached=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(prior.Save))!;
            detached.Moments[2]=detached.Moments[2] with {Text="Revised history."};
            await Check.ThrowsAsync<InvalidOperationException>(()=>b.WriteAsync(owner,book,detached,prior.Revision),
                "a detached edit cannot replace sealed text");
            await Check.ThrowsAsync<InvalidDataException>(()=>b.WriteAsync(owner,book,prior.Save with {EditionDigest="other"},prior.Revision),
                "a different edition cannot be persisted under the same reading");
            // Force a unique-key conflict on the append for this test-only ID.
            // A failed insertion must roll back the header in the same statement.
            var pending=await PreviewNavigation.AdvanceAsync(book,prior.Save,null,"wait 1 minute",()=>null);
            // Studio compacts old moments. A persistent reader keeps its full journal.
            pending=pending with {Moments=[..prior.Save.Moments,pending.Moments[^1]]};
            await using(var inject=new NpgsqlCommand("""
                INSERT INTO numa_reader.reading_journal(reading_id,turn_no,entry)
                VALUES($1,18,'{}'::bytea)
                """,inspection))
            {
                inject.Parameters.AddWithValue(id);
                await inject.ExecuteNonQueryAsync();
            }
            await Check.ThrowsAsync<PostgresException>(()=>a.WriteAsync(owner,book,pending,prior.Revision),
                "conflicting append aborts the head update");
            await Check.ThrowsAsync<InvalidDataException>(()=>b.GetAsync(owner,id),"an inconsistent journal never displays");
            await using(var clear=new NpgsqlCommand("""
                DELETE FROM numa_reader.reading_journal WHERE reading_id=$1 AND turn_no=18
                """,inspection))
            {
                clear.Parameters.AddWithValue(id);
                await clear.ExecuteNonQueryAsync();
            }
            var other=await b.GetAsync(owner,id);
            Check.That(other.Revision==prior.Revision && other.Save.State.Revision==17,"failed append preserved both revisions");
            var alternative=await PreviewNavigation.AdvanceAsync(book,other.Save,null,"wait 2 minutes",()=>null);
            alternative=alternative with {Moments=[..other.Save.Moments,alternative.Moments[^1]]};
            async Task<bool> Compete(IReadingStore db,SavedRun candidate)
            {
                try { await db.WriteAsync(owner,book,candidate,prior.Revision);return true; }
                catch(InvalidOperationException) { return false; }
            }
            var won=await Task.WhenAll(Compete(a,pending),Compete(b,alternative));
            var winner=await a.GetAsync(owner,id);
            var chosen=won[0]?pending:alternative;
            Check.That(won.Count(x=>x)==1 && (await Journal(id)).Count==18 &&
                winner.Save.State.Minute==chosen.State.Minute && winner.Save.Moments[^1].Text==chosen.Moments[^1].Text &&
                winner.Save.State.Turns[^1].Label==chosen.State.Turns[^1].Label &&
                winner.Save.Bookmarks.SequenceEqual([16]),"concurrent appends preserve exactly one selected history");
            var fork=await Reader(a).ForkAsync(id,16);
            Check.That((await Journal(fork.Id)).Count==16,"a long fork has its own journal");
            await a.DeleteAsync(owner,id);
            Check.That((await Journal(id)).Count==0 && (await b.GetAsync(owner,fork.Id)).Save.ParentId==id,
                "deleting a parent cascades only its own journal rows");
            var next=await Wait(fork,b);
            Check.That(next.Minute==fork.Minute+1 && (await Journal(fork.Id)).Count==17,"a fork can advance after parent deletion");

            // Seed one original, pre-migration save. The first update could be a
            // bookmark and its store revision need not equal the turn count.
            var legacy=(await a.GetAsync(owner,fork.Id)).Save;
            var legacyId=Guid.NewGuid();
            legacy=legacy with {State=legacy.State with {Id=legacyId}};
            await using(var old=new NpgsqlCommand("""
                INSERT INTO numa_reader.readings(id,owner,revision,updated,book_id,title,scene_title,ended,save_json)
                VALUES($1,$2,42,now(),$3,'Journal test','Journal test',false,$4::jsonb)
                """,inspection))
            {
                old.Parameters.AddWithValue(legacyId);
                old.Parameters.AddWithValue(owner);
                old.Parameters.AddWithValue(book.Book.Id);
                old.Parameters.AddWithValue(JsonSerializer.Serialize(legacy,JsonSerializerOptions.Web));
                await old.ExecuteNonQueryAsync();
            }
            var restored=await b.GetAsync(owner,legacyId);
            Check.That(restored.Revision==42 && (await Journal(legacyId)).Count==0,"loading an older save changes no rows");
            var migrated=await Reader(a).BookmarkAsync(legacyId,42);
            var loaded=await b.GetAsync(owner,legacyId);
            Check.That(migrated.Revision==43 && (await Journal(legacyId)).Count==17 &&
                loaded.Save.State.Revision==17 && loaded.Save.Bookmarks.Contains(17) &&
                loaded.Save.LastSubmission==legacy.LastSubmission && loaded.Save.Moments.Select(m=>m.Text)
                    .SequenceEqual(legacy.Moments.Select(m=>m.Text)) && stub.Calls==0,
                "an original save migrates in one commit without changed receipts, text or model calls");
            // Corrupt the checksum on the first compact entry of this disposable copy only.
            await using var damage=new NpgsqlCommand("""
                UPDATE numa_reader.reading_journal SET entry=set_byte(entry,2,get_byte(entry,2) # 1)
                WHERE reading_id=$1 AND turn_no=(
                    SELECT min(turn_no) FROM numa_reader.reading_journal
                    WHERE reading_id=$1 AND get_byte(entry,0)=2)
                """,inspection);
            damage.Parameters.AddWithValue(legacyId);
            Check.That(await damage.ExecuteNonQueryAsync()==1,"repetitive turns have compact representations");
            await Check.ThrowsAsync<InvalidDataException>(()=>a.GetAsync(owner,legacyId),
                "an invalid delta cannot create a plausible but false journal");
        }
        finally
        {
            foreach(var reading in await a.ListAsync(owner)) await a.DeleteAsync(owner,reading.Id);
        }
        Console.WriteLine("Passed append-only journals, legacy migration, atomic rollback, retries, bookmarks and fork deletion.");
    }
}
