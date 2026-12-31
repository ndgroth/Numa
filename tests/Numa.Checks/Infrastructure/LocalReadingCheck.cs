using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// Explicit local-only smoke test. Never part of the default check suite.
// Use the same guest identity shape as DeviceProfiles.SetGuestAsync. Do not
// register an account, publish an edition, spend credits or create test tables.
internal static class LocalReadingCheck
{
    private sealed class Offline : IStoryProvider
    {
        public bool Enabled => false;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken token=default) => throw new InvalidOperationException("Unexpected model request.");
    }

    internal static async Task RunAsync(string title)
    {
        var connection=NumaLocalConnection.Resolve(new ConfigurationBuilder().Build(),Environment.CurrentDirectory);
        var target=new NpgsqlConnectionStringBuilder(connection);
        Check.That(target is { Host:"127.0.0.1",Database:"numa_reader_dev",Username:"numa_reader_app" } &&
            target.Port is >=1024 and not 5432,"Use only the dedicated local development reader.");
        await using var database=new PostgresReadingStore(connection);
        await database.InitializeCatalogAsync();
        var catalog=new BookCatalog();
        catalog.Replace(await database.LoadTitleAsync(title));
        var book=catalog.Current(title);
        var guest=Guid.NewGuid().ToString("N");
        var identity=new TestIdentity(guest);
        var offline=new Offline();
        var credits=new AiCreditAccess(database);
        await using var planning=new ChapterPlanning(database,pending:database);
        ReaderLibrary Reader()=>new(catalog,database,identity,new(offline),new(offline,credits),credits,
            chapterPlanning:planning);
        var library=Reader();
        Check.That((await database.ListAsync(guest)).Count==0,"Expected a fresh guest profile.");
        Guid? created=null;
        try
        {
            var view=await library.StartAsync(book.Book.Id);
            created=view.Id;
            Console.WriteLine($"Opened {book.Book.Title} {book.Book.Edition} through the guest reader. Reading {view.Id:D}.");
            if (view.Personas.Count>0)
            {
                var role=view.Personas.OrderBy(r=>r.IsManuscript).ThenByDescending(r=>r.Scenes).First();
                view=await library.WithSnapshot(view).ChoosePersonaAsync(view.Id,view.Revision,role.ActionId,view.SubmissionId);
            }
            view=await library.WithSnapshot(view).BookmarkAsync(view.Id,view.Revision);
            int decisions=0;
            while (!view.Ended && view.Snapshot!.Save.State.Revision<16)
            {
                int? part=view.SourceSegments.Count==0 ? null : view.SourceSegments.Count-1;
                var words=ChoiceWindow.WordCount(view.Snapshot.Save.Moments[^1].Text);
                ChoicePage? page=view.ChoiceWindows==null ? null : new(Math.Max(0,words-200),words);
                var choice=view.Choices.FirstOrDefault(c=>page==null ||
                    view.ChoiceWindows?.GetValueOrDefault(c.Id) is not { } window || window.Overlaps(page.Start,page.End));
                if (choice==null) break;
                var next=await library.WithSnapshot(view,page).ChooseAsync(view.Id,view.Revision,choice.Id,view.SubmissionId,part);
                Check.That(next.Id==created && next.Revision==view.Revision+1 &&
                    next.Snapshot!.Save.State.Revision==view.Snapshot.Save.State.Revision+1,
                    "The offered action did not advance this reading exactly once.");
                view=next;
                decisions++;
            }
            var restored=await Reader().OpenAsync(view.Id);
            Check.That(decisions>0 && restored.Bookmarks.Count==1 && restored.Revision==view.Revision &&
                restored.Paragraphs.SequenceEqual(view.Paragraphs) && restored.Choices.SequenceEqual(view.Choices),
                "A regular guest reload did not preserve the bookmark, passage and choices.");
            var window=await database.ReadWindowAsync(guest,view.Id,null,4,default);
            Check.That(window.LastTurn==view.Snapshot!.Save.State.Revision,"The recent journal is not current.");
            Console.WriteLine($"Verified {decisions} decisions, bookmark, reload and journal. Before deletion {await RowsAsync(view.Id)}");
        }
        finally
        {
            // Recover only a lost acknowledgement of this one StartAsync.
            // Never scan or clean up another guest or a registered account.
            if (created==null && await database.ListAsync(guest) is [var lost] && lost.BookId==book.Book.Id)
                created=lost.Id;
            if (created is Guid id)
            {
                await library.DeleteAsync(id);
                var after=await RowsAsync(id);
                Check.That(after==(0L,0L,0L,0L) && (await database.ListAsync(guest)).Count==0,
                    $"Check reading {id:D} for incomplete cleanup.");
                Console.WriteLine($"Verified deletion of {id:D}. Remaining reading, journal, plan and pending rows {after}.");
            }
        }

        async Task<(long Readings,long Journal,long Plans,long Pending)> RowsAsync(Guid id)
        {
            await using var inspect=new NpgsqlConnection(connection);
            await inspect.OpenAsync();
            await using var command=new NpgsqlCommand("""
                SELECT (SELECT count(*) FROM numa_reader.readings WHERE id=$1),
                    (SELECT count(*) FROM numa_reader.reading_journal WHERE reading_id=$1),
                    (SELECT count(*) FROM numa_reader.reading_chapter_plans WHERE reading_id=$1),
                    (SELECT count(*) FROM numa_reader.reading_chapter_work WHERE reading_id=$1)
                """,inspect);
            command.Parameters.AddWithValue(id);
            await using var reader=await command.ExecuteReaderAsync();
            await reader.ReadAsync();
            return (reader.GetInt64(0),reader.GetInt64(1),reader.GetInt64(2),reader.GetInt64(3));
        }
    }
}
