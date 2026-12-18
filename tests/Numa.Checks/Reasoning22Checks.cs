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

    public static async Task RunAsync()
    {
        var path=Path.Combine(Program.FindBooks(),"the-last-beacon","1.2.1");
        var root=Directory.CreateTempSubdirectory("numa-questions-");
        try
        {
            var result=await EditionUpgrade.CreateAsync(path,root.FullName,"2.8.0",enrich:true,
                proposalsFile:Path.Combine(Program.FindBooks(),"the-last-beacon","adaptations","1.2.1-format22.json"));
            var book=new BookCatalog(result.Directory).Current("the-last-beacon");
            await Beacon(book);
            await ReplaySuggestions(result.Directory,book);
        }
        finally { root.Delete(true); }
    }

    public static async Task CandidatesAsync(string root)
    {
        foreach (var name in new[]{"gold-rush","the-last-beacon"})
        {
            string folder=Path.Combine(root, name, name == "gold-rush" ? "2.8.1" : "2.8.0");
            var book=new BookCatalog(folder).Current(name);
            if (name=="the-last-beacon") await Beacon(book);
            else await Gold(book);
            await ReplaySuggestions(folder,book);
        }
    }

    private static async Task Beacon(PublishedBook book)
    {
        var counter=await Follow(book,null,"give-time","ask-about-tin","read-fare-time","check-fare-rule","read-quay-entry");
        var proof=await Follow(book,counter,"check-clock");
        var answer=await Follow(book,proof,"When did the ferry really depart?");
        var basis=await Follow(book,Reload(answer),"How did you work that out?");
        Check.That(answer.Moments[^1].Text.Contains("08:06") && basis.Moments[^1].Text.Contains("six minutes") &&
            basis.Moments[^1].Text.Contains("8.12") && basis.State.Minute==proof.State.Minute,
            "A paraphrase and its follow-up use the correct calculation after reload.");
        var print=await Follow(book,proof,"check-landing-print","check-camera-clock");
        var split=await Follow(book,print,"Could both statements be true?");
        var reason=await Follow(book,Reload(split),"Does that actually make sense?");
        Check.That(reason.Moments[^1].Text.Contains("Supported") && reason.Moments[^1].Text.Contains("Contradicted") &&
            !reason.Moments[^1].Text.Contains("omitted"),"Explain the two parts independently from actual knowledge.");
        var source=await Follow(book,print,"Who originally reported the landing was empty?");
        Check.That(source.Moments[^1].Text.Contains("harbour log"),"The attribution identifies the source.");
        var ask=await Follow(book,counter,"Show Bea the clock evidence");
        var heard=await Follow(book,ask,"check-clock","Show Bea the clock evidence");
        var person=await Follow(book,heard,"check-landing-print","check-camera-clock","Show Bea the photograph","follow-bea");
        var quiet=await Follow(book,print,"follow-bea");
        Check.That(DeductionDialogue.Response(ask.State,"protagonist","bea-vale","the sailing")=="requested" &&
            DeductionDialogue.Response(heard.State,"protagonist","bea-vale","the sailing")=="accepted" &&
            Can(book,person,"note-camera") && !Can(book,quiet,"note-camera"),
            "Partial proof invites a question. Accepted proof enables only the relevant action.");
        var mistaken=await Follow(book,proof,"thin-copy","follow-bea","read-thin-copy","understand-thin-copy");
        Check.That(Can(book,mistaken,"enter-carbon") && !Can(book,mistaken,"fix-board") &&
            Correspondence.Acknowledgement(mistaken.State,"thin-copy","protagonist")=="pending",
            "A silent misunderstanding stays with its recipient.");
        foreach (bool late in new[]{false,true})
        {
            var prior=late ? await Follow(book,mistaken,"enter-carbon") : mistaken;
            var back=await Follow(book,prior,"carbon-echo","keep-letter","go-back-for-tin","read-carbon-echo");
            var error=await Follow(book,Reload(back),"understand-carbon-echo");
            Check.That(!Can(book,back,"clear-copy") && Can(book,error,"clear-copy") &&
                Correspondence.Acknowledgement(error.State,"thin-copy","protagonist")=="misunderstood",
                "The sender learns of the error only by understanding the read-back.");
            var fixedTime=await Follow(book,error,"clear-copy","follow-bea","read-clear-copy","understand-clear-copy");
            Check.That(Can(book,fixedTime,"fix-board") && !Can(book,fixedTime,"enter-carbon") &&
                KnowledgeHistory.Preferred(fixedTime.State,"bea-vale","the departure board")?.Item.Contains("08:06")==true &&
                CorrectionHistory.Impacts(fixedTime.State,"bea-vale").Count==(late ? 1 : 0),
                "A clarification can prevent an incorrect entry and never erases earlier actions.");
            var confirmed=await Follow(book,fixedTime,"fix-board","confirm-board","keep-letter",
                "read-confirm-board","understand-confirm-board");
            Check.That(Correspondence.Acknowledgement(fixedTime.State,"thin-copy","protagonist")=="misunderstood" &&
                Correspondence.Acknowledgement(confirmed.State,"thin-copy","protagonist")=="clarified",
                "Kit cannot assume a repair worked until the new read-back arrives and is understood.");
        }
        var light=await Follow(book,null,"step-outside","follow-low-light");
        Check.That(light.Moments[^1].Text.Contains("underside"),"The changing sightline gives the reader a new investigation.");
        Console.WriteLine("Passed natural questions, evidence-specific behaviour, private misunderstandings and both correction orders.");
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
        Console.WriteLine("Passed Gold Rush through the actual work, deadline, notebook, cross-chapter and alternative routes.");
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
