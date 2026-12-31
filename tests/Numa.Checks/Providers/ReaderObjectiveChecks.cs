using System.Text.Json;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReaderObjectiveChecks
{
    private sealed class Offline : IStoryProvider
    {
        public bool Enabled=>false;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)=>throw new InvalidOperationException("Private intention reached a model.");
    }

    internal static async Task RunAsync()
    {
        var catalog=LiteraryDirectorChecks.Catalog(false);
        var book=catalog.Latest.Single();
        var store=new MemoryStore();
        var offline=new Offline();
        var library=new ReaderLibrary(catalog,store,await store.BookOwnerAsync("goals",book.Book.Id),
            new(offline),new(offline));
        var start=await library.StartAsync(book.Book.Id);
        var added=await library.ChangeIntentionAsync(start.Id,start.Revision,null,"add","Leave my blue ticket","Private witness");
        var target=added.Intentions.Single();
        Check.That(start.Minute==added.Minute && start.History.Count==added.History.Count &&
            target is {Status:"active",LastProgress:null},"A private goal advanced the story.");
        await Check.ThrowsAsync<InvalidOperationException>(()=>library.ChangeIntentionAsync(start.Id,
            start.Revision,target.Id,"complete"),"Stale intent edit applied.");
        var moved=await library.WithSnapshot(added).ChooseAsync(start.Id,added.Revision,"act",added.SubmissionId);
        var receipt=moved.Snapshot!.Save;
        var step=RecordedTurn.At(book.Book,receipt,1)!.Value;
        Check.That(ObjectiveEvidence.Classify(book.Book,receipt,step,"Recover the blue ticket")==ObjectiveEffect.Reversed &&
            ObjectiveEvidence.Classify(book.Book,receipt,step,"Investigate the blue ticket")==ObjectiveEffect.Unknown &&
            ObjectiveEvidence.Conflict("Recover the blue ticket","Give the blue ticket away") &&
            ObjectiveEvidence.Conflict("Récupérer le billet jaune","Donner le billet jaune"),
            "Shared words were treated as positive evidence in a conflicting or unrelated outcome.");
        var held=await library.ChangeIntentionAsync(moved.Id,moved.Revision,target.Id,"suspend");
        var seen=await library.GetAsync(moved.Id);
        Check.That(held.Intentions is [{Status:"suspended",LastProgress:1}] &&
            seen.Intentions.SequenceEqual(held.Intentions) &&
            !ReaderLibrary.Export(seen.Snapshot!.Save).Contains("Private witness"),"Intention progress or privacy failed.");
        var fork=await library.ForkAsync(held.Id,0);
        Check.That(fork.Intentions is [{Status:"active",LastProgress:null}] &&
            (await library.StartAsync(book.Book.Id)).Intentions.Count==0,"A future edit migrated to a fork or a sibling.");
        var active=await library.ChangeIntentionAsync(held.Id,held.Revision,target.Id,"resume");
        var changed=await library.ChangeIntentionAsync(active.Id,active.Revision,target.Id,"edit","Find the station");
        var complete=await library.ChangeIntentionAsync(changed.Id,changed.Revision,target.Id,"complete");
        Check.That(complete.Intentions is [{Status:"completed",ConfidentialFrom:null,LastProgress:null}] &&
            complete.Minute==held.Minute,"Journal actions changed story time.");
        Console.WriteLine("Passed private intentions, progress, stale edit, fork, resume, completion and export privacy.");
    }
}
