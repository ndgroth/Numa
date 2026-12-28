using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using static Numa.Checks.HistoryComparisonChecks;

namespace Numa.Checks;

internal static class FutureDisplayChecks
{
    internal static async Task RunAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-future-display-");
        try
        {
            var (source,draft,actor)=await FutureGenerationChecks.PrepareAsync(root.FullName);
            var directory=Path.Combine(root.FullName,"edition");
            EditionCompiler.Write(directory,"future-display","1.0","Alternative futures","Author",draft,source,[actor]);
            var report=await EditionPlaytest.RunAsync(StoryPackage.Load(directory),draft,source:source);
            await RenderAsync(draft,source,directory,report,longRoute:true,future:true);
            await FutureReactionDisplayChecks.RenderReactionAsync(Path.Combine(root.FullName,"response"));
        }
        finally { root.Delete(true); }
    }

    internal static async Task FollowAsync(AlternativeHistory path,string start,ViewPage view,
        Func<string,string,Task<string>> choose)
    {
        var future=path.Future!;
        if (future.Reaction!=null)
        {
            await FutureReactionDisplayChecks.FollowAsync(path,await view(start),choose);
            return;
        }
        var back=future.Return!;
        var replaced=future.Encounters.Single(c=>c.Treatment=="replace");
        var kept=future.Encounters.Single(c=>c.Treatment=="preserve");
        var opening=await view(start);
        var privatePlan=opening[opening.IndexOf("id=\"future\"",StringComparison.Ordinal)..];
        Check.That(future.Encounters.Select(e=>e.Evidence).Append(back.Evidence).All(e=>
                privatePlan.Contains("#"+e.ParagraphId+"\"") && privatePlan.Contains(e.Quote)) &&
            privatePlan.Contains("Changed futures across the draft") && privatePlan.Contains("1 verified") &&
            privatePlan.Contains("Replaced") && privatePlan.Contains("Preserved") &&
            privatePlan.Contains(replaced.PursuedPassage!) && privatePlan.Contains(replaced.Passage) &&
            privatePlan.Contains(kept.Passage) && privatePlan.Contains(back.Reason) &&
            privatePlan.Contains(future.Ending.Passage),"private future review links to the cited evidence and shows each proposed outcome");
        static string Comparison(string html) => html[html.IndexOf("id=\"next-move\"",StringComparison.Ordinal)..
            html.IndexOf("id=\"future\"",StringComparison.Ordinal)];
        var committed=await choose(await choose(opening,path.Story.Prepare.Label),path.Story.Commit.Label);

        async Task<string> Continue(string decision)
        {
            var page=await choose(committed,decision);
            foreach (var scene in path.Continuation?.Encounters.Where(e=>e.Chapter<path.LaterChapter) ?? [])
                page=await choose(page,scene.Forward.Label);
            return await choose(page,future.Continue.Label);
        }

        var pursued=await Continue(path.Story.Pursue.Label);
        var yielded=await Continue(path.Story.Relent.Label);
        Check.That(Comparison(pursued).Contains(replaced.PursuedPassage!) && !Comparison(pursued).Contains(replaced.Passage) &&
            Comparison(yielded).Contains(replaced.Passage) && !Comparison(yielded).Contains(replaced.PursuedPassage!),
            "each decision shows its own replacement on the next move");
        var exit=await choose(pursued,replaced.Forward!.Label);
        Check.That(Comparison(exit).Contains(kept.Passage) && Choices(exit).ContainsKey(back.Action.Label) &&
            Choices(exit).ContainsKey(future.Ending.Label),"the preserved scene offers both exits");
        var returned=await choose(exit,back.Action.Label);
        Check.That(Comparison(returned).Contains("Rejoined the original path") &&
            !Comparison(returned).Contains("No further move") && !Comparison(returned).Contains(back.Reason) &&
            Comparison(returned).Contains($"data-current-section=\"{back.Chapter}\""),
            "rejoining stops the comparison on the original scene and keeps the reason private");
        var ending=await choose(await choose(returned,"Undo last move"),future.Ending.Label);
        Check.That(Comparison(ending).Contains(future.Ending.Passage) &&
            !Comparison(ending).Contains("Rejoined the original path"),"undo restores the separate ending");
        await view(start+"&steps=6",400);
    }

    internal static async Task MismatchAsync(StudioWorkspace workspace,StudioProject project,StudioDraft draft,
        ImportedBook source,string start,ViewPage view)
    {
        var plan=draft.Histories!;
        var path=plan.Paths.Single(p=>p.Future!=null);
        var future=path.Future!;
        var stale=path with { Future=future with { Return=future.Return! with { Evidence=path.Earlier } } };
        var changed=draft with { Histories=plan with { Paths=plan.Paths.Select(p=>p==path ? stale : p).ToArray() } };
        Task Write<T>(string file,T value) => File.WriteAllTextAsync(file,JsonSerializer.Serialize(value,StudioWorkspace.Json));
        await Write(workspace.DraftPath(project),changed);
        var wrongCitation=await view(start,409);
        await Write(workspace.DraftPath(project),draft);
        await Write(Path.Combine(workspace.Folder(project.Id),"source.json"),source with { Sha256=new string('0',64) });
        var wrongSource=await view(start,409);
        Check.That(!wrongCitation.Contains(future.Return!.Reason) && !wrongSource.Contains(future.Return.Reason),
            "a stale source or changed return citation cannot expose an earlier plan or replay checkpoint");
    }
}
