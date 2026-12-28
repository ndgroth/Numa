using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class ChoiceRecoveryChecks
{
    private const string Opening = "Riva looked at the chipped star beside the copper clasp.";
    private const string Return = "Riva looked at the printed seal on the receipt.";
    private const string FirstLabel = "Trace the chipped star";
    private const string OtherLabel = "Inspect the copper clasp";
    private const string LaterLabel = "Compare the printed seal with the chipped star";
    private const string Private = "The editor privately imagines a theft.";

    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-choice-pair-");
        try
        {
            var source = new ImportedBook("Receipt.md",new string('7',64),2,[
                new(1,"The box",[new("leaf",1,1,Opening)]),new(2,"The bill",[new("sheet",2,2,Return)])],[]);
            var a = new StudioEvidence("leaf",Opening);
            var b = new StudioEvidence("sheet",Return);
            var reading = new LiteraryReading(1,source.Sha256,2,2,Opening.Length+Return.Length,
                [new(1,a,"clue","source",Private,["Riva"],"Riva",2),
                 new(2,b,"event","source",Private,["Riva"],"Riva",2)])
            {
                WholeBook=new WholeBookReview(1,source.Sha256,2,2,2,1,0,0,
                    [new("motif",Private,"A maker's mark.","supported","The design returns.",a,b,null,false)])
                    { Evidence=[a,b] }
            };
            var draft = FullBookCompiler.CreateDraft(source,new("The receipt","Author","",["Riva"])) with
                { Voice=null,Literary=reading };
            var actor = draft.Cast.Single(p => p.Name=="Riva").Id;
            var earlier = draft.Scenes.Single(s => s.Viewpoint==actor && s.Chapter==1);
            Task<StudioDraft> Read(IStoryProvider editor,string cache) =>
                FullRoleEnrichment.EnrichAsync(draft,editor,Path.Combine(temp.FullName,cache),maxAttempts:1,concurrency:1);

            var writer = new Editor();
            var prepared = await Read(writer,"ok");
            var scene = prepared.Scenes.Single(s => s.Viewpoint==actor && s.Chapter==1);
            Check.That(writer.Special == 3 && scene.Passage == earlier.Passage &&
                scene.Choices.Take(earlier.Choices.Count).SequenceEqual(earlier.Choices) &&
                scene.Choices.Where(c => c.RecoveredFromReview).ToArray() is
                    [{ ChoiceEvidence.Quote:"chipped star",CallbackTarget.Evidence.Quote:"printed seal" },
                     { ChoiceEvidence.Quote:"copper clasp",CallbackTarget:null }],
                "The two choices and earned return each cite a different, visible source phrase.");
            var cached = await Read(StudioModelCalls.CacheOnly,"ok");
            Check.That(cached.Scenes.Single(s => s.Viewpoint==actor && s.Chapter==1).Choices
                .Select(c => c.Label).SequenceEqual(scene.Choices.Select(c => c.Label)),
                "The independently reviewed choices reopen without model access.");

            var edition = Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(edition,"receipt","1.0","The receipt","Writer",cached,source,[actor]);
            var package = StoryPackage.Load(edition);
            var book = package.Book;
            var start = package.StartReading("as-"+actor);
            Reading Choose(Reading state,string label) => StoryEngine.Apply(book,state,
                StoryEngine.Available(book,state).Single(x => x.Label==label).Id);
            static Reading Reload(Reading state) => JsonSerializer.Deserialize<Reading>(
                JsonSerializer.SerializeToUtf8Bytes(state,JsonSerializerOptions.Web),JsonSerializerOptions.Web)!;
            var chosen = Reload(Choose(start,FirstLabel));
            var alternate = Reload(Choose(start,OtherLabel));
            var skipped = Reload(Choose(start,earlier.Choices[0].Label));
            Check.That(new[] { start,alternate,skipped }.All(s => !StoryEngine.Available(book,s).Any(x => x.Label==LaterLabel)) &&
                chosen.SceneId == alternate.SceneId && chosen.SceneId == skipped.SceneId &&
                StoryEngine.Available(book,chosen).Any(x => x.Label==LaterLabel) &&
                !StoryEngine.Available(book,Reload(Choose(chosen,LaterLabel))).Any(x => x.Label==LaterLabel) &&
                !File.ReadAllText(Path.Combine(edition,"book.json")).Contains(Private),
                "Only the specific earlier act earns the one-time comparison after reload, without exposing the private reading.");

            var partial = await Read(new Editor("existing"),"existing");
            var completed = partial.Scenes.Single(s => s.Viewpoint == actor && s.Chapter == 1);
            Check.That(completed.Choices.Count == earlier.Choices.Count+2 &&
                completed.Choices.Single(c => c.Label == FirstLabel) is { CallbackLabel:LaterLabel,Outcome:"Riva noticed the chipped star." } &&
                completed.Choices.Single(c => c.Label == OtherLabel).Outcome == "Riva saw the copper clasp.",
                "A previously recovered pair can earn a later action without rewriting or duplicating the approved choices.");
            var reloaded = await Read(StudioModelCalls.CacheOnly,"existing");
            Check.That(reloaded.Scenes.Single(s => s.Viewpoint==actor && s.Chapter==1).Choices
                .Single(c => c.Label==FirstLabel).CallbackLabel == LaterLabel,"Recovered choices reload with their later effect.");

            foreach (var mode in new[] { "empty","fabricated","duplicate","unseen","irrelevant","reject","same","malformed" })
            {
                var failed = new Editor(mode);
                var kept = await Read(failed,mode);
                Check.That(kept.Scenes.SequenceEqual(draft.Scenes) && failed.Special is >0 and <=3,
                    $"Unsafe or unsupported {mode} work leaves the source route intact.");
                var replay = new Editor(mode);
                await Read(replay,mode);
                Check.That(replay.Special == 0,"An omitted or rejected recovery does not trigger a repeat request.");
            }
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed cited choice recovery, independent review, source fallback, skipping and replay.");
    }

    private sealed class Editor(string mode="ok") : IStoryProvider
    {
        public bool Enabled => true;
        public int Special { get; private set; }
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            if (!prompt.StartsWith("NUMA_DECISION_",StringComparison.Ordinal))
            {
                if (mode != "existing") return Reply(new { scenes=Array.Empty<object>() });
                var scenes=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web).GetProperty("scenes");
                if (prompt.StartsWith("NUMA_ROLE_CHOICE_REVIEW",StringComparison.Ordinal))
                    return Reply(new { approved=scenes[0].GetProperty("choices").EnumerateArray().Select(c => c.GetProperty("id")) });
                var id=scenes.EnumerateArray().Single(s => s.GetProperty("paragraphId").GetString()=="leaf").GetProperty("id");
                return Reply(new { scenes=new[] { new { id,choices=new[] {
                    new { label=FirstLabel,outcome="Riva noticed the chipped star." },
                    new { label=OtherLabel,outcome="Riva saw the copper clasp." }
                } } } });
            }
            Special++;
            var text = JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            Check.That(!text.Contains(Private) && maxTokens <= 500,"Only bounded source evidence goes to choice recovery.");
            if (prompt.StartsWith("NUMA_DECISION_ANCHORS",StringComparison.Ordinal))
                return Reply(new { first="chipped star",second="copper clasp" });
            if (prompt.StartsWith("NUMA_DECISION_OPENING",StringComparison.Ordinal))
            {
                Check.That(!text.Contains("printed seal") && text.Contains("chipped star"),"The opening cannot see the next scene.");
                if (mode=="empty") return Reply(new { choices=Array.Empty<object>() });
                return Reply(new { choices=new[] {
                    new { quote=mode=="fabricated" ? "missing star" : "chipped star",label=FirstLabel,outcome="Riva followed the chipped star with her eyes." },
                    new { quote="copper clasp",label=mode=="duplicate" ? FirstLabel : OtherLabel,outcome="Riva examined the copper clasp." }
                } });
            }
            if (prompt.StartsWith("NUMA_DECISION_RETURN",StringComparison.Ordinal))
            {
                Check.That(!text.Contains(OtherLabel) && text.Contains(FirstLabel),"The later proposal knows only the performed choice.");
                return Reply(new { choices=new[] {
                    new { quote=mode=="unseen" ? "the hidden letter" : "printed seal",
                        label=mode=="irrelevant" ? "Look at the printed seal" : LaterLabel,
                        outcome="Riva examined the fine edge of the printed seal." }
                } });
            }
            if (mode=="malformed") return Reply(new { approved=true });
            return Reply(new { first=true,second=true,later=mode!="reject",distinct=mode!="same",
                requiresFirst=true,viewpointSafe=true });
        }

        private static Task<JsonElement?> Reply(object value) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }
}
