using Numa.BookStudio;
using Numa.Core;
using System.Text.Json;

namespace Numa.Checks;

internal static class HistoryFuturePlaytestChecks
{
    internal static async Task RunAsync()
    {
        var folder=Directory.CreateTempSubdirectory("numa-future-playtest-");
        try
        {
            var (source,draft,actor)=await FutureGenerationChecks.PrepareAsync(folder.FullName);
            await CheckRoutes(source,draft,EditionCompiler.Rehearse(draft,source,[actor]));
        }
        finally { folder.Delete(true); }
    }

    private static async Task CheckRoutes(ImportedBook source,StudioDraft draft,StoryPackage package)
    {
        var histories=draft.Histories!;
        var path=histories.Paths.Single(p=>p.Future?.Return!=null);
        var future=path.Future!;
        var back=future.Return!;
        var scenes=draft.Scenes.Where(s=>s.Viewpoint==path.Viewpoint).OrderBy(s=>s.Order).ToArray();
        var target=EditionCompiler.RouteSceneId(path.Viewpoint,Array.FindIndex(scenes,s=>s.Order==back.Order));
        bool Verified(HistoryFuture idea) =>
            HistoryPlaytest.VerifiedFuture(package,path with { Future=idea },default,target);

        Check.That(Verified(future) && !HistoryPlaytest.VerifiedFuture(package,path,default,
            EditionCompiler.RouteSceneId(path.Viewpoint,0)),
            "A reviewed return must rejoin its own later source scene after surviving reload.");
        var replacement=future.Encounters.First(e=>e.Treatment=="replace");
        var preserved=future.Encounters.First(e=>e.Treatment=="preserve");
        HistoryFuture Change(FutureEncounter original,FutureEncounter altered) => future with
        {
            Encounters=future.Encounters.Select(e=>e==original ? altered : e).ToArray()
        };
        Check.That(!Verified(Change(replacement,replacement with { PursuedPassage=replacement.Passage })) &&
            !Verified(Change(replacement,replacement with { PursuedPassage="A different promised consequence." })) &&
            !Verified(Change(preserved,preserved with { Passage="An edited passage." })),
            "The replay must reach both decision-specific versions of a replacement and the exact preserved scene.");

        Check.That(!Verified(future with { Return=back with { Evidence=path.Earlier } }) &&
            !Verified(future with { Ending=future.Ending with { Passage="An uncompiled ending." } }) &&
            !Verified(future with { Continue=future.Continue with { Aliases=[path.Story.Close.Label] } }) &&
            !Verified(future with { Continue=future.Continue with { Label=path.Story.Close.Label } }),
            "The reviewed source, ending and eligible command must agree with the compiled book.");

        var origin=new AgencyPlaytest(package).HistoryVisits(package.Book.Scenes.Single(s=>
            s.ViewpointId==path.Viewpoint && s.HistoryScope==null &&
            s.Actions.Any(a=>a.Topic==EditionCompiler.HistoryKey(path))),default).First();
        HistoryPlaytestReport? Replay(HistoryFuture idea)
        {
            var replay=new HistoryPlaytest(draft with
                { Histories=histories with { Paths=[path with { Future=idea }] } });
            replay.Observe(origin,StoryEngine.Available(package.Book,origin));
            return replay.Run(package.Book,default);
        }
        Check.That(Replay(future)?.Futures is { Proposed:1,Reached:1,Verified:1,Rejoined:1,AlternateEndings:1 } &&
            Replay(future with { Return=back with { Order=-1 } }) is { Reached:1,Futures:{ Reached:0,Verified:0 } },
            "Reaching a choice in the source is distinct from reaching its reviewed future.");
        Check.That(Replay(future with { Ending=future.Ending with { Title="An uncompiled title" } }) is
            { Verified:0,DistinctEndings:0,Futures:{ Proposed:1,Reached:1,Verified:0,Rejoined:0,AlternateEndings:0 } },
            "A reached but unverifiable candidate earns no ending or return credit.");
        Check.Throws<OperationCanceledException>(()=>HistoryPlaytest.VerifiedFuture(package,path,new(true)),
            "A cancelled preflight never starts to explore a book.");

        var without=path with { Future=future with { Return=null } };
        var branch=draft with { Histories=histories with { Paths=[without] } };
        var edition=EditionCompiler.Rehearse(branch,source,[path.Viewpoint]);
        Check.That(HistoryPlaytest.VerifiedFuture(edition,without) &&
            !HistoryPlaytest.VerifiedFuture(edition,path,default,target),
            "An independently reachable ending counts even when no return is offered.");
        var result=await EditionPlaytest.RunAsync(edition,branch,default,source);
        Check.That(result.Histories is { Verified:1,DistinctEndings:4, Futures:
            { Version:1,Proposed:1,Reached:1,Verified:1,Rejoined:0,AlternateEndings:1,Replaced:1,Preserved:1,Reactions:0 } },
            "Count a verified future once across all the preparation, withdrawal and decision paths.");
        var proof=JsonSerializer.SerializeToElement(result.Histories!.Futures);
        Check.That(proof.EnumerateObject().All(entry=>entry.Value.ValueKind==JsonValueKind.Number),
            "The public future summary contains only counts and its version.");

        var legacy=new HistoryPlaytest(draft with { Histories=histories with { Paths=[path with { Future=null }] } });
        var old=legacy.Run(package.Book,default);
        Check.That(old is { Futures:null } && !JsonSerializer.Serialize(old).Contains("Futures",StringComparison.Ordinal),
            "Reports without reviewed futures retain their original serialized shape.");
        CheckTimers(source,draft,path,target);
    }

    private static void CheckTimers(ImportedBook source,StudioDraft draft,AlternativeHistory path,string target)
    {
        var actor=path.Viewpoint;
        var route=draft.Scenes.Where(s=>s.Viewpoint==actor).OrderBy(s=>s.Order).ToArray();
        string Site(int chapter) => EditionCompiler.RouteSceneId(actor,Array.FindIndex(route,s=>s.Chapter==chapter));
        var start=Site(path.Chapter);
        var later=Site(path.LaterChapter);
        var timed=draft with
        {
            Facts=[..draft.Facts,new() { Id="turned",Kind="event",Label="The boat turned east." },
                new() { Id="rang",Kind="event",Label="The harbour clock sounded." }],
            EventRules=[..draft.EventRules,
                new("turn",null,actor,later,"An eastern turn.")
                    { OnEntry=[start],Delay=5,Evidence=path.Later.Quote,Add=["turned"] },
                new("clock",null,actor,later,"The harbour clock sounded.")
                    { OnEntry=[start],Delay=5,Evidence="The harbour clock sounded.",Add=["rang"] }]
        };
        var package=EditionCompiler.Rehearse(timed,source,[actor]);
        var book=package.Book;
        Check.That(HistoryPlaytest.VerifiedFuture(package,path,default,target),
            "The event schedule remains playable through the tested return.");
        var state=new AgencyPlaytest(package).HistoryVisits(book.FindScene(start)!,default).First();
        void Choose(string label) => state=StoryEngine.Apply(book,state,StoryEngine.ResolveCustom(book,state,label)!);
        Choose(path.Story.Commit.Label);
        Choose(path.Story.Pursue.Label);
        var future=path.Future!;
        Choose(future.Continue.Label);
        foreach (var scene in future.Encounters)
            if (scene.Forward is {} move) Choose(move.Label);
        Choose(future.Return!.Action.Label);
        var joined=EditionPlaytest.Restore(state);
        Check.That(joined.SceneId==target && joined.Facts.Contains("rang") && !joined.Facts.Contains("turned") &&
            joined.Events.Any(e=>e.RuleId=="turn" && e.Outcome==EventOutcome.Cancelled) &&
            joined.Events.Any(e=>e.RuleId=="clock" && e.Outcome==EventOutcome.Applied),
            "The resumed source keeps the independent clock and never reinstates the prevented event.");
    }
}
