using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Numa.Checks;

internal static class Reasoning22Checks
{
    private static SavedRun Reload(SavedRun run) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;

    private static async Task<SavedRun> Follow(PublishedBook book,SavedRun? from,params string[] steps)
    {
        var run=from ?? PreviewNavigation.Open(book,book.StartReading(null));
        foreach (var step in steps)
        {
            try
            {
                var choice=run.Moments[^1].Menu?.Any(c=>c.Id==step)==true;
                run=await PreviewNavigation.AdvanceAsync(book,run,choice ? step : null,choice ? null : step,()=>null);
            }
            catch (InvalidOperationException failure)
            {
                throw new InvalidOperationException($"Could not follow '{step}' in {run.State.SceneId}.",failure);
            }
        }
        return run;
    }

    private static bool Can(PublishedBook book,SavedRun run,string action) =>
        StoryEngine.Available(book.Book,run.State).Any(a=>a.Id==action);

    public static async Task CandidatesAsync(string root)
    {
        var folder=Path.Combine(root,"gold-rush","2.8.1");
        var book=new BookCatalog(folder).Current("gold-rush");
        await Gold(book);
        await ReplaySuggestions(folder,book);
    }

    private static async Task Gold(PublishedBook book)
    {
        var hall=await Follow(book,null,"open-gate","count-paid-days");
        var gate=await Follow(book,hall,"take-room","learn-the-gate","try-latch-yourself");
        var witness=await Follow(book,gate,"gate-ask-wear","How do you know?");
        Check.That(witness.Moments[^1].Text.Contains("myself"),
            "A question to a present witness receives their answer even after a prior calculation.");
        var job=await Follow(book,gate,"Ask Graham to measure the gate","wait 2 minutes");
        var busy=await Follow(book,Reload(job),"wait 4 minutes");
        var complete=await Follow(book,busy,"wait 6 minutes");
        Check.That(CharacterSchedules.Work(book.Book,busy.State,"graham-pike") is
            { Worked:4,Remaining:6 } && busy.Moments[^1].Text.Contains("pencil") &&
            complete.State.Events.Count(e=>e.RuleId.StartsWith("measure-gate-drop") && e.Outcome==EventOutcome.Applied)==1,
            "The measurement lasts ten minutes and finishes exactly once.");
        var promised=await Follow(book,gate,"offer-gate","back-to-back-steps");
        var delayed=await Follow(book,promised,"What would happen if I waited until tomorrow?");
        var caution=await Follow(book,promised,"What am I overlooking?");
        Check.That(delayed.State.Minute==promised.State.Minute && delayed.Moments[^1].Text.Contains("past its deadline") &&
            caution.Moments[^1].Text.Contains("min left"),"A forecast cannot advance time or complete the task.");
        var sent=await Follow(book,promised,"prepare-gate-text","send-gate-text");
        var stop=await Follow(book,sent,"Keep working until Graham replies then return to the gate then hold the gate");
        var read=await Follow(book,Reload(stop),"open-gate-reply","consider-gate-reply");
        Check.That(read.Moments[^1].Sequence is { Remaining.Count:3,Next:not null },
            "The revised plan offers a next step after reading mail.");
        var next=Reload(read);
        for (var i=0;i<5 && next.Moments[^1].Sequence?.Next is { } step;i++)
            next=await Follow(book,next,step);
        Check.That(next.State.Turns.Count(t=>t.ActionId=="hold-gate")==1 &&
            ActivityProgress.Latest(next.State,"protagonist","service-path","clean-steps") is { Completed:true,MinutesWorked:12 },
            "The 15-minute assignment leaves unfinished work and the plan returns to it once.");
        var letter=await Follow(book,hall,"take-room","reach-thursday","read-letter");
        var copies=await Follow(book,letter,"write-clue","Are these independent sources?");
        var atKey=await Follow(book,Reload(copies),"turn-globe","open-globe");
        var other=await Follow(book,letter,"turn-globe","open-globe");
        Check.That(copies.Moments[^1].Text.Contains("one source") && Can(book,atKey,"trace-books-line") &&
            !Can(book,other,"trace-books-line") && CharacterReality.Supported(book.Scene("key"),atKey.State,
                "protagonist","books-not-cabinet"),"One document and its copy support a conclusion only with the observed lock.");
        var check=await Follow(book,atKey,"Does my weekly pay add up?");
        Check.That(check.Moments[^1].Text.Contains("$350.00") && !check.Moments[^1].Text.Contains("cabinet"),
            "An explicit question takes precedence over an unrelated recent deduction.");
        var alternative=await Follow(book,atKey,"Is there another way to achieve this?");
        Check.That(StoryEngine.Available(book.Book,atKey.State).Any(a=>alternative.Moments[^1].Text.Contains(a.Label)),
            "A suggested alternative is available in this branch.");
        Console.WriteLine("Passed Nika through the actual work, deadline, notebook, cross-chapter and alternative routes.");
    }

    internal static async Task ReplaySuggestions(string folder,PublishedBook book)
    {
        using var report=JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(folder,"authoring","reanalysis.json")));
        var review=report.RootElement.GetProperty("reasoningReview");
        var routes=review.GetProperty("routes").EnumerateArray().ToArray();
        int count=0;
        static string Hash(string s)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
        // Traverse each shared prefix once, verifying every saved question
        // through the normal offline preview, not by calling the matcher.
        async Task Visit(SavedRun run,JsonElement[] plans,int index)
        {
            var site=book.Scene(run.State.SceneId);
            foreach (var plan in plans.Where(p=>p.GetProperty("actions").GetArrayLength()==index))
            {
                Check.That(plan.GetProperty("scene").GetString()==site.Id,"The recorded scene is reachable.");
                foreach (var note in plan.GetProperty("questions").EnumerateArray())
                {
                    var citation=note.GetProperty("source");
                    var quote=site.Passage.Substring(citation.GetProperty("start").GetInt32(),citation.GetProperty("length").GetInt32());
                    var answer=await Follow(book,run,note.GetProperty("question").GetString()!);
                    Check.That(Hash(quote)==citation.GetProperty("textSha256").GetString() &&
                        Hash(answer.State.Turns[^1].Passage)==note.GetProperty("answerSha256").GetString() &&
                        answer.State.Minute==run.State.Minute,$"The citation and reply agree in {site.Id}.");
                    count++;
                }
            }
            foreach (var group in plans.Where(p=>p.GetProperty("actions").GetArrayLength()>index)
                .GroupBy(p=>p.GetProperty("actions")[index].GetString()!))
                await Visit(await Follow(book,run,group.Key),group.ToArray(),index+1);
        }
        foreach (var group in routes.GroupBy(r=>r.GetProperty("scenario").GetString()))
            await Visit(PreviewNavigation.Open(book,book.StartReading(group.Key)),group.ToArray(),0);
        Check.That(count>0 && count==review.GetProperty("questions").GetInt32() &&
            review.GetProperty("scannedScenes").GetInt32()==book.Book.Scenes.Count,"All proposals and their sources were checked.");
        Console.WriteLine($"Passed {count} cited offline questions for {book.Book.Title}.");
    }
}
