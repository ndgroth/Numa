using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class ConsequenceEditingChecks
{
    private const string First = "Mina examined the folded map beside the lock.";
    private const string Next = "Mina opened the station ledger on the counter.";
    private const string Detail = "two blue strokes";
    private const string Motivation = "Mina might want to test the route before committing to it.";
    private const string Cost = "Checking the lock instead leaves the tracing unfinished.";
    private const string Action = "Compare the tracing with the station ledger";
    private const string Hidden = "The records conceal a missing week.";

    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-decision-edit-");
        try
        {
            var source = new ImportedBook("Basin.md","test-basin",2,[
                new(1,"The map",[new("c",1,1,First)]),new(2,"The station",[new("f",2,2,Next)])],[]);
            var start = new StudioEvidence("c",First);
            var end = new StudioEvidence("f",Next);
            var initial = FullBookCompiler.CreateDraft(source,new("The basin","Author","",["Mina"]));
            var actor = initial.Cast.Single(c => c.Name=="Mina").Id;
            var earlier = initial.Scenes.Find(s => s.Viewpoint==actor && s.Chapter==1)!;
            var pair = new List<SceneChoice> {
                new("Trace the route","Mina traced the route with two blue strokes.","",null,null,"","") { ChoiceEvidence=start },
                new("Check the lock","Mina tested the catch.","",null,null,"","") { ChoiceEvidence=start }
            };
            var review = new WholeBookReview(2,source.Sha256,2,2,2,0,0,0,[]) { Evidence=[start,end] };
            var reading = new LiteraryReading(1,source.Sha256,2,2,First.Length+Next.Length,
                [new(1,start,"event","source",Hidden,["Mina"],"Mina",2),new(2,end,"event","source",Hidden,["Mina"],"Mina",2)])
                { WholeBook=review };
            var draft = initial with { Literary=reading,Scenes=initial.Scenes.Select(s => s==earlier ?
                s with { RoleEnriched=true,Choices=pair,Passage=First,Evidence=[start] } :
                s.Viewpoint==actor && s.Chapter==2 ? s with { Passage=Next,Evidence=[end] } : s).ToList() };
            var issues = EditionCompiler.Check(draft,source,[actor]);
            Check.That(issues.Count==0,string.Join(", ",issues));
            Task<StudioDraft> Run(StudioDraft input,IStoryProvider editor,string dir,CancellationToken token=default) =>
                ConsequenceEditing.ImproveAsync(input,source,[actor],editor,Path.Combine(temp.FullName,dir),null,token);
            var writer = new Editor();
            var updated = await Run(draft,writer,"one");
            Check.That(writer.Calls == 2 && updated.DecisionReview is { Tested:1,Cosmetic:1,Proposed:1,
                Verified:[{ Steps:1,Opportunity:Action,Motivation:Motivation,Cost:Cost }] } &&
                updated.DecisionReview.Matches(updated),
                $"One cosmetic pair earns a verified future decision. Calls {writer.Calls}, review {JsonSerializer.Serialize(updated.DecisionReview)}");
            var replay = await Run(draft,StudioModelCalls.CacheOnly,"one");
            var stored = JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.Serialize(updated,StudioWorkspace.Json),StudioWorkspace.Json)!;
            var report = await ReviewAsync(temp.CreateSubdirectory("review"),stored,source);
            Check.That(stored.DecisionReview!.Matches(stored) && report.Contains(Action) && report.Contains(Motivation) &&
                report.Contains(Cost) && report.Contains("Earlier evidence") && report.Contains("Later evidence"),
                "The private review exposes the verified tradeoff and both source citations after reload.");
            var amended = updated with { Scenes=updated.Scenes.Select(s => s.Viewpoint==actor && s.Chapter==2
                ? s with { Passage="A different encounter." } : s).ToList() };
            Check.That(!updated.DecisionReview!.Matches(amended),"A changed passage cannot inherit the earlier proof.");
            Check.That(replay.DecisionReview?.Verified.Single() == updated.DecisionReview!.Verified.Single() &&
                updated.DecisionReview.Matches(draft)==false && pair.All(c => c.CallbackTarget==null) &&
                ReferenceEquals(updated,await Run(updated,writer,"one")) && writer.Calls == 2,
                "The saved proposal reopens without another charge and is bound to the revised draft alone.");
            var folder = Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(folder,"basin","1.0","The basin","Author",updated,source,[actor]);
            var package = StoryPackage.Load(folder);
            var play = await EditionPlaytest.RunAsync(package,updated,default,source);
            Check.That(package.Book.FormatVersion == BookEdition.PsychologyFormat &&
                play.Agency is { Verified:>=1 } && !File.ReadAllText(Path.Combine(folder,"book.json")).Contains(Motivation) &&
                !JsonSerializer.Serialize(play).Contains(Cost),
                "The real playtest confirms the action without exporting private psychology into the book or aggregate.");
            var state = package.StartReading("as-"+actor);
            var options = StoryEngine.Available(package.Book,state);
            Reading Take(string label) => StoryEngine.Apply(package.Book,state,options.Single(a => a.Label == label).Id);
            static Reading Load(Reading state) => JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(state))!;
            var traced = Load(Take(pair[0].Label));
            var skipped = Load(Take(pair[1].Label));
            var response = StoryEngine.Available(package.Book,traced).Single(a => a.Label == Action);
            Check.That(!StoryEngine.Available(package.Book,skipped).Any(a => a.Label == Action) &&
                !StoryEngine.Available(package.Book,Load(StoryEngine.Apply(package.Book,traced,response.Id))).Any(a => a.Label == Action),
                "The alternative cannot reuse the tracing and the result is spent exactly once.");
            var retried = new Editor("retry");
            Check.That((await Run(draft,retried,"retry")).DecisionReview is { Verified.Count:1 } && retried.Calls == 3,
                "Only a corrected and separately reviewed action is retained after a malformed attempt.");
            foreach (var mode in new[] {"reject","fake","cosmetic","copied","empty","wrong-site"})
            {
                var bad = new Editor(mode);
                var kept = await Run(draft,bad,mode);
                Check.That(kept.Scenes.SequenceEqual(draft.Scenes) && kept.DecisionReview is { Verified.Count:0 },
                    $"Unsupported {mode} work cannot alter an existing choice or story route.");
                var again = new Editor(mode);
                await Run(draft,again,mode);
                Check.That(again.Calls==0,"A rejected proposal or refusal is checkpointed.");
            }
            await Check.ThrowsAsync<OperationCanceledException>(() => Run(draft,writer,"one",new(true)),
                "Cancellation precedes both compilation and cache access.");
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed automatic cosmetic decision repair, motivation, grounded later choice, vetoes, skip and reload.");
    }

    private static async Task<string> ReviewAsync(DirectoryInfo root,StudioDraft draft,ImportedBook source)
    {
        await using var host = new StudioReviewHost(root);
        var workspace = host.Workspace;
        var project = new StudioProject(Guid.NewGuid(),"The basin","Author","basin","1.0","","Mina",
            source.FileName,2,2,2,DateTimeOffset.UtcNow,Draft:"v1",Build:null);
        var folder = Directory.CreateDirectory(workspace.Folder(project.Id)).FullName;
        static Task Save<T>(string file,T value) =>
            File.WriteAllBytesAsync(file,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));
        await Save(Path.Combine(folder,"project.json"),project);
        await Save(Path.Combine(folder,"source.json"),source);
        await Save(workspace.DraftPath(project),draft);
        return System.Net.WebUtility.HtmlDecode(await host.GetAsync($"/manuscripts/{project.Id}/review?tab=analysis&q=Decision%20review"));
    }

    private sealed class Editor(string mode="ok") : IStoryProvider
    {
        public int Calls { get; private set; }
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken cancellationToken=default)
        {
            Calls++;
            Check.That(!JsonSerializer.Serialize(input).Contains(Hidden) && maxTokens<=720,"No private reading supplied.");
            if (prompt.StartsWith("NUMA_EARNED_REVIEW"))
                return Reply(new { grounded=true,exclusive=mode!="reject",inCharacter=true,realTradeoff=true,
                    viewpointSafe=true,compatible=true });
            Check.That(prompt.StartsWith("NUMA_EARNED_DECISION"),"Only existing outcomes can be developed.");
            if (mode=="empty") return Reply(new { opportunity=(object?)null });
            if (mode=="retry" && Calls==2)
                Check.That(JsonSerializer.Serialize(input).Contains("details"),"The retry uses the actual result as evidence.");
            return Reply(new { opportunity=new { detail=mode=="fake" || mode=="retry" && Calls==1 ? "six green lines" : Detail,
                quote=mode=="wrong-site" ? "hidden register" : "station ledger",label=Action,
                outcome=mode switch { "cosmetic"=>"Mina looked down.", "copied"=>Motivation+" "+Detail,
                    _=>"Mina checked whether the station ledger followed the two blue strokes." },
                motivation=Motivation,cost=Cost } });
        }
        private static Task<JsonElement?> Reply(object value) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }
}
