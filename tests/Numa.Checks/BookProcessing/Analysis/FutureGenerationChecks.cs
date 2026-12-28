using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static partial class FutureGenerationChecks
{
    internal static async Task<(ImportedBook Source,StudioDraft Draft,string Actor)> PrepareAsync(string folder)
    {
        var (source,draft,actor)=await ContinuationChecks.FutureBaseAsync(folder);
        var writer=new Writer();
        var prepared=await AlternativeHistories.DevelopAsync(draft,source,[actor],writer,folder,null,default);
        var future=prepared.Histories!.Paths.Single().Future;
        Check.That(writer.Calls==2 && future is { Return.Chapter:6,Encounters.Count:2 },
            $"A checked alternative and a credible return should survive the rehearsal ({writer.Calls} calls, "+
            $"future={future!=null}, return={future?.Return?.Chapter}).");
        return (source,prepared,actor);
    }

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-future-");
        try
        {
            var folder=temp.FullName;
            var (source,prepared,actor)=await PrepareAsync(folder);
            var (_,draft,_)=await ContinuationChecks.FutureBaseAsync(folder);
            var path=prepared.Histories!.Paths.Single();
            var future=path.Future!;
            var package=EditionCompiler.Rehearse(prepared,source,[actor]);
            Check.That(package.Book.FormatVersion==BookEdition.FutureFormat &&
                !JsonSerializer.Serialize(package.Book).Contains("Private explanation") &&
                future.Encounters[0].Treatment=="replace" && future.Encounters[1].Treatment=="preserve" &&
                future.Encounters[1].Passage=="Tavi heard the evening bell in the tower.",
                "only playable text and the approved return are in the edition");
            var cached=await AlternativeHistories.DevelopAsync(draft,source,[actor],StudioModelCalls.CacheOnly,folder,null,default);
            Check.That(cached.Histories!.Paths.Single().Future?.Fingerprint==future.Fingerprint,
                "generation and review survive an offline resume");
            var restored=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.Serialize(prepared,StudioModelCalls.Options),
                StudioModelCalls.Options)!;
            Check.That(AlternativeHistories.Problems(restored,source).Count==0,"future approvals survive a save");
            var changed=prepared with { Histories=prepared.Histories with { Paths=[
                path with { Future=future with { Return=future.Return! with { Order=1 } } }] } };
            Check.That(AlternativeHistories.Problems(changed,source).Count!=0,"a redirected return loses approval");
            var search=new PreparedExploration(new("Look at the margin",["Study the margin"],"A brown edge curled up."),
                new("Trace the crease",["Follow the crease"],"The fold ran under the binding."));
            StudioDraft WithSearch(PreparedExploration extra) => draft with
            {
                Scenes=draft.Scenes.Select(s=>s.Viewpoint==actor && s.Chapter==6 ?
                    s with { Exploration=extra,RoleEnriched=true } :s).ToList()
            };
            var enriched=await AlternativeHistories.DevelopAsync(WithSearch(search),source,[actor],new Writer("search"),
                Path.Combine(folder,"search"),null,default);
            Check.That(enriched.Histories!.Paths.Single().Future?.Return?.Chapter==6,
                "a reviewed, independent local investigation can remain on the original route");
            var unsafeSearch=search with { Followup=search.Followup with { Passage=path.Later.Quote } };
            var blocked=new Writer("unsafe-search");
            var fallback=await AlternativeHistories.DevelopAsync(WithSearch(unsafeSearch),source,[actor],blocked,
                Path.Combine(folder,"unsafe-search"),null,default);
            Check.That(blocked.Calls==1 && fallback.Histories!.Paths.Single().Future==null,
                "a local investigation that repeats the prevented event cannot support a return");
            foreach (var mode in new[]{"reject","rewrite","future","replay","reorder","same","no-return","empty"})
            {
                var writer=new Writer(mode);
                var result=await AlternativeHistories.DevelopAsync(draft,source,[actor],writer,Path.Combine(folder,mode),null,default);
                var route=result.Histories!.Paths.Single().Future;
                Check.That((mode=="no-return" ? route is { Return:null } : result==draft) &&
                    writer.Calls==(mode switch { "empty"=>1, "reject"=>3, _=>2 }),
                    "a declined or invalid proposal retains the approved story, and an unsafe return can be dropped alone ("+mode+")");
            }
            await CheckRevisionsAsync(draft,source,actor,folder);
            await CheckPursuitAsync(draft,source,actor,folder);
            await CheckReturnRouteAsync(Path.Combine(folder,"return-route"));
            var displaced=draft with { Scenes=draft.Scenes.Select(s=>s.Viewpoint==actor && s.Chapter==4 ?
                s with { PlaceId="port" } : s).ToList() };
            var unused=new Writer();
            Check.That(await AlternativeHistories.DevelopAsync(displaced,source,[actor],unused,folder,null,default)==displaced &&
                unused.Calls==0,"no bridging over an unexplained move");
            Console.WriteLine("Passed alternative futures, distinct consequences, preserved passages, review and return safeguards.");
        }
        finally { temp.Delete(true); }
    }

    private static async Task CheckReturnRouteAsync(string folder)
    {
        var (source,draft,actor)=await ContinuationChecks.FutureBaseAsync(folder,"Tavi checked the temperature chart.");
        var built=await AlternativeHistories.DevelopAsync(draft,source,[actor],new Writer(),folder,null,default);
        var package=EditionCompiler.Rehearse(built,source,[actor]);
        var path=built.Histories!.Paths.Single();
        Check.That(path.Future is { Return.Chapter:6 } && HistoryPlaytest.VerifiedFuture(package,path),
            "a return is checked through the remaining decisions on the original route");
        var receipt=package.Book.Scenes.SelectMany(s=>s.Actions).Single(a=>a.HistoryReturn!=null)
            .HistoryReturn!.CommitmentFact;
        var next=package.Book.Scenes.Single(s=>s.ViewpointId==actor && s.Chapter==7 && !s.Ending && s.HistoryScope==null);
        foreach (var action in next.Actions.Where(a=>a.To!=null)) action.Forbids.Add(receipt);
        Check.That(!HistoryPlaytest.VerifiedFuture(package,path),
            "a working first move after the bridge cannot excuse a later dead end");
    }

    private static async Task CheckPursuitAsync(StudioDraft draft,ImportedBook source,string actor,string folder)
    {
        foreach (var mode in new[]{"earned","unearned"})
        {
            var writer=new Writer(mode);
            var built=await AlternativeHistories.DevelopAsync(draft,source,[actor],writer,Path.Combine(folder,mode),null,default);
            var plan=built.Histories!.Paths.Single();
            var future=plan.Future!;
            Check.That(writer.Calls==2 && (mode=="earned" ? future is { Version:2,PursuitEnding:not null } :
                future is { Version:1,PursuitEnding:null }),"a conditional ending needs independent approval ("+mode+")");
            if (future.PursuitEnding is not {} earned) continue;
            var package=EditionCompiler.Rehearse(built,source,[actor]);
            var book=package.Book;
            var start=book.Scenes.Single(s=>s.Actions.Any(a=>a.Label==plan.Story.Commit.Label));
            var before=new AgencyPlaytest(package).HistoryVisits(start,default).First();
            Reading Follow(Reading state,string command) =>
                EditionPlaytest.Restore(StoryEngine.Apply(book,state,StoryEngine.ResolveCustom(book,state,command)!));
            var fork=Follow(before,plan.Story.Commit.Label);
            Reading Arrive(PreparedTurn decision)
            {
                var next=Follow(Follow(fork,decision.Label),future.Continue.Label);
                foreach (var turn in future.Encounters.Select(e=>e.Forward).OfType<PreparedTurn>())
                    next=Follow(next,turn.Label);
                return next;
            }
            var pressed=Arrive(plan.Story.Pursue);
            var yielded=Arrive(plan.Story.Relent);
            var action=StoryEngine.ResolveCustom(book,pressed,earned.Label)!;
            Check.That(pressed.SceneId==yielded.SceneId && StoryEngine.ResolveCustom(book,yielded,earned.Label)==null &&
                StoryEngine.Suggest(book,yielded).All(a=>a.Id!=action) &&
                book.FindScene(Follow(pressed,earned.Label).SceneId)?.Passage==earned.Passage &&
                book.FindScene(Follow(yielded,future.Ending.Label).SceneId)?.Passage==future.Ending.Passage,
                "a distinct ending survives reload and the common ending remains available after either decision");
            Check.Throws<InvalidOperationException>(()=>StoryEngine.Apply(book,yielded,action),
                "supplying the identifier cannot confer the reward for pursuit");
            var report=await EditionPlaytest.RunAsync(package,built,source:source);
            Check.That(report.Histories is { Verified:1,DistinctEndings:5,Futures.AlternateEndings:2 } &&
                !HistoryPlaytest.VerifiedFuture(package,plan with { Future=future with { PursuitEnding=earned with
                    { Passage="An unreviewed consequence." } } }),"both outcomes must be verified against the actual edition");
        }
    }

    private sealed class Writer(string mode="") : IStoryProvider
    {
        public bool Enabled=>true;
        public int Calls;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var json=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Check.That(!json.ToString().Contains("PRIVATE editorial cause") && maxTokens<=3300,
                "bounded future prompts exclude private reasoning");
            if(prompt.Contains("NUMA_CHANGED_FUTURE_REVIEW"))
            {
                Check.That(mode!="search" || json.ToString().Contains("Trace the crease"),
                    "the critic checks optional remaining interactions");
                return Reply(new { caused=mode!="reject",independent=true,chronology=true,viewpoint=true,
                    responsive=true,distinctEnding=true,safeReturn=mode!="no-return",pursuitEarned=mode=="earned" });
            }
            if (prompt.StartsWith("NUMA_CHANGED_FUTURE_REVISION",StringComparison.Ordinal))
                json=json.GetProperty("input");
            if (mode=="unsafe-search")
            {
                Check.That(json.GetProperty("returnSite").ValueKind==JsonValueKind.Null,
                    "no return site offered when an original exploration contradicts the new history");
                return Reply(new { future=(object?)null });
            }
            Check.That(prompt.Contains("NUMA_CHANGED_FUTURE") && json.GetProperty("sections").GetArrayLength()==2 &&
                json.GetProperty("returnSite").GetString()=="Tavi opened the weather book on the tower desk.",
                "a replacement followed by an independent section and a checked destination: "+json);
            if(mode=="empty") return Reply(new { future=(object?)null });
            const string blank="The arrival column waited for an entry.";
            return Reply(new { future=new
            {
                @continue=new PreparedTurn("Check the book",["Review the watch"],"Tavi turned to the desk."),
                scenes=new object[]
                {
                    new { chapter=mode=="reorder"?5:4,title="The open page",passage=mode switch
                    {
                        "replay"=>"Tavi wrote the eastern arrival in the station log.",
                        "future"=>"Tavi heard the evening bell in the tower.",
                        _=>blank
                    }, pursuedPassage=mode=="same"?blank:"Tavi kept one hand on the cover while studying the empty column.",
                        forward=new PreparedTurn("Wait by the book",["Listen at the desk"],"The minute hand crept round.") },
                    new { chapter=5,title=mode=="rewrite"?"An unsolicited edit":null, passage=(string?)null,
                        pursuedPassage=(string?)null,forward=(PreparedTurn?)null }
                },
                ending=new CitedEnding("Sign off","Tavi put the pen away.","The last shift","The log closed on a blank line."),
                pursuitEnding=mode is "earned" or "unearned" ? new CitedEnding("Seal the cover",
                    "Tavi knotted the loose cords around the lens.","Closed channel","Darkness held until dawn.") : null,
                @return=new { action=new PreparedTurn("Check the forecast",["Find the forecast"],"Tavi reached across the desk."),
                    reason="Private explanation of the independent task." }
            }});
        }
        private static Task<JsonElement?> Reply(object value)=>Task.FromResult<JsonElement?>(
            JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }
}
