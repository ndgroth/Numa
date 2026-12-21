using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SituationImportChecks
{
    private const string Opening = "Rima counted 11.25 crowns and owed Ezra 7.25 crowns. Her wrist was aching.";
    private const string Balance = "Rima had 11.25 crowns.";
    private const string Stage = "Her wrist had healed.";
    private const string Later = Balance + " A cat crossed the sill. " + Stage;
    private const string Alternate = "Rima counted what she had. A cat crossed the sill. She flexed her wrist.";
    private const string Payment = "Rima paid Ezra 2.25 crowns.";
    private const string Relief = "Her wrist felt less sore.";
    private const string Future = "In the evening Rima found 30 crowns.";

    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-situation-import-");
        try
        {
            var source = new ImportedBook("office.pdf","accounts",2,[
                new(1,"Morning",[new("opening",1,1,Opening + " " + Future)]),
                new(2,"Later",[new("later",2,2,Later)])],[]);
            var citation = new StudioEvidence("opening",Opening);
            SceneChoice Choice(string label,string text,bool local = false) => new(label,text,"",null,null,"","") { Local=local };
            var first = new AdaptedScene(10,1,"rima","The count","Office",Opening,["ezra"],[],[citation],[],[
                Choice("Make a payment",Payment,true), Choice("Rest the wrist",Relief,true),
                Choice("Leave the office","Rima went home.")]);
            var last = new AdaptedScene(20,2,"rima","Another day","Home",Later,[],[],[new("later",Later)],[],
                [Choice("Finish","The day was over.")]);
            var draft = new StudioDraft(new("A trading town","Town",["Use local currency."],[],[citation]),
                [new("rima","Rima",[],"A courier.","","",[citation]),new("ezra","Ezra",[],"An agent.","","",[citation])],
                [first,last]);
            var provider = new Planner();
            var cache = Path.Combine(root.FullName,"cache");
            var prepared = await WorldPreparation.EnrichAsync(draft,source,provider,cache);
            Check.That(provider.Calls == 4 && provider.Verified && prepared.Scenes[0].SituationEvidence?.Count == 3,
                "existing world preparation and review also verify situation evidence and precise choice effects");
            provider.Enabled = false;
            var resumed = await WorldPreparation.EnrichAsync(draft,source,provider,cache);
            Check.That(provider.Calls == 4 && resumed.Scenes[1].SituationEvidence?.Count == 2,
                "situation proposals and reviews resume from source-keyed checkpoints");
            var path = Path.Combine(root.FullName,"edition");
            EditionCompiler.Write(path,"office","1.0","Office","Writer",resumed,source,["rima"]);
            var edition = new BookCatalog(path).Current("office");
            var book = edition.Book;
            var opening = PreviewNavigation.Open(edition,edition.StartReading("as-rima"));
            var here = edition.Scene(opening.State.SceneId);
            var visible = Situations.Visible(book,here,opening.State);
            Check.That(book.FormatVersion == 4 && book.Situations.Count == 3 &&
                book.Situations.Single(d => d.Kind == "obligation").CounterpartyId == "ezra" &&
                visible.Contains("Purse — 11.25 crowns") && visible.Contains("Balance due — 7.25 crowns") &&
                visible.Contains("Wrist — aching") && visible.All(s => !s.Contains("healed")) &&
                Situations.Visible(book,here,opening.State,"ezra").Count == 0,
                "a verified amount, obligation and qualitative state expose only the current, permitted information");
            Task<SavedRun> Take(SavedRun run,string label) => PreviewNavigation.AdvanceAsync(edition,run,null,label,()=>null);
            var paid = await Take(opening,"Make a payment");
            var clicked = await PreviewNavigation.AdvanceAsync(edition,opening,
                opening.Moments[^1].Menu!.Single(c => c.Label == "Make a payment").Id,null,()=>null);
            var balances = Situations.Visible(book,here,paid.State);
            Check.That(balances.Contains("Purse — 9.00 crowns") && balances.Contains("Balance due — 5.00 crowns") &&
                balances.SequenceEqual(Situations.Visible(book,here,clicked.State)) &&
                paid.State.SituationHistory.TakeLast(2).All(r => r.Cause == SituationCause.Action && r.Evidence == "opening"),
                "typed and selected payments change each balance exactly once with the same evidence");
            var exhausted = await Take(await Take(paid,"Make a payment"),"Make a payment");
            Check.That(StoryEngine.ResolveCustom(book,exhausted.State,"Make a payment") is null &&
                StoryEngine.ResolveCustom(book,exhausted.State,"Leave the office") is not null,
                "a payment larger than the outstanding obligation is blocked and another route remains");
            var recovered = await Take(paid,"Rest the wrist");
            var restored = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(recovered))!;
            var branch = await Take(restored,"Leave the office");
            var untouched = await Take(opening,"Leave the office");
            var home = edition.Scene(branch.State.SceneId);
            var changed = Situations.Visible(book,home,branch.State);
            Check.That(changed.Contains("Purse — 9.00 crowns") && changed.Contains("Wrist — less sore") &&
                Situations.Visible(book,home,untouched.State).Contains("Wrist — healed") &&
                branch.Moments[^1].Text.EndsWith(Alternate,StringComparison.Ordinal) &&
                untouched.Moments[^1].Text.EndsWith(Later,StringComparison.Ordinal),
                "later evidence follows the source only when the reader has not changed the condition");
            var invalid = prepared with
            {
                Scenes = [prepared.Scenes[0] with { Choices=[first.Choices[0] with { Outcome="Rima stayed put." },..first.Choices.Skip(1)] },last]
            };
            Check.That(EditionCompiler.Check(invalid,source,["rima"]).Count > 0,
                "changing a cited outcome invalidates its previously approved effect");
            var trimmed = await TransferPreparation.EnrichAsync(prepared,source,new DropFirst(),Path.Combine(root.FullName,"transfers"));
            Check.That(trimmed.Scenes[0].SituationEvidence!.SelectMany(s => s.Updates ?? []).Single() is
                { Choice:0,Contact:Relief } && trimmed.Scenes[0].Choices[0].Outcome == Relief &&
                EditionCompiler.Check(trimmed,source,["rima"]).Count == 0,
                "later transfer review keeps each accepted effect with its cited action when another action is removed");
            foreach (var error in new[] { "value","future","change","stage","review" })
                await Check.ThrowsAsync<InvalidDataException>(() => WorldPreparation.EnrichAsync(draft,source,new Planner(error),
                    Path.Combine(root.FullName,error)),"reject unsupported situation evidence or failed review");
            var safeWording = await WorldPreparation.EnrichAsync(draft,source,new Planner("wording"),Path.Combine(root.FullName,"wording"));
            Check.That(safeWording.Scenes[0].SituationEvidence!.Single(s => s.Key == "purse").Wording is null &&
                safeWording.Scenes[1].SituationEvidence!.Select(s => s.Key).SequenceEqual(["wrist"]),
                "the import drops unsupported wording and omits a recurring assertion it cannot safely replace");
            var authored = draft with
            {
                Situations=[new("oxygen","rima","Air") { Minimum=0, Maximum=5, Unit="hours" }],
                Scenes=[first with { SituationChanges=[new("oxygen") { Initialize=4 }],
                    Choices=[first.Choices[0] with { SituationRequires=[new("oxygen") { AtLeast=1 }],
                        SituationChanges=[new("oxygen") { Delta=-1 }] },..first.Choices.Skip(1)] }, last]
            };
            var manual = Path.Combine(root.FullName,"authored");
            EditionCompiler.Write(manual,"authored","1.0","Authored","Writer",authored,source,["rima"]);
            var explicitBook = StoryPackage.Load(manual);
            var start = explicitBook.StartReading("as-rima");
            var step = StoryEngine.Apply(explicitBook.Book,start,StoryEngine.ResolveCustom(explicitBook.Book,start,"Make a payment")!);
            Check.That(step.SituationHistory.Last().Value == 3,"explicit authoring supports additional kinds without a provider");
            await CheckInventedWorldAsync(root.FullName);
            await CheckWrittenNumbersAsync(root.FullName);
            Console.WriteLine("Passed reviewed situation import, exact quantities, independent stages, branch continuity and authoring.");
        }
        finally { root.Delete(true); }
    }

    private static async Task CheckWrittenNumbersAsync(string root)
    {
        const string text = "Il restait douze mesures de brume.";
        const string spend = "Lila libéra trois mesures de brume.";
        var evidence = new StudioEvidence("fog",text);
        var chapter = new ImportedBook("fog.pdf","fog",1,[new(1,"Au port",[new("fog",1,1,text)])],[]);
        var scene = new AdaptedScene(1,1,"lila","Le quai","Le port",text,[],[],[evidence],[],[
            new SceneChoice("Libérer un peu de brume",spend,"",null,null,"","") { Local=true },
            new("Rentrer","Lila rentra.","",null,null,"","")]);
        var draft = new StudioDraft(new("Les marées","Le port",["Un port."],[],[evidence]),
            [new("lila","Lila",[],"Une voyageuse.","","",[evidence])],[scene]);
        var reader = new WordAmounts(correct:true);
        var prepared = await WorldPreparation.EnrichAsync(draft,chapter,reader,Path.Combine(root,"fog-cache"));
        var path = Path.Combine(root,"fog");
        EditionCompiler.Write(path,"fog","1.0","Le port","Auteur",prepared,chapter,["lila"]);
        var edition = StoryPackage.Load(path);
        var start = edition.StartReading("as-lila");
        var after = StoryEngine.Apply(edition.Book,start,StoryEngine.ResolveCustom(edition.Book,start,"Libérer un peu de brume")!);
        Check.That(after.SituationHistory.Last().Value == 9m && reader.Calls == 2,
            "two independent readings establish an amount written in the manuscript language and its signed change");
        await Check.ThrowsAsync<InvalidDataException>(() => WorldPreparation.EnrichAsync(draft,chapter,
            new WordAmounts(correct:false),Path.Combine(root,"fog-uncertain")),"a mismatched reading cannot introduce an invented number");
    }

    private sealed class WordAmounts(bool correct) : IStoryProvider
    {
        public bool Enabled => true;
        public int Calls;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            object answer;
            if (instruction.Contains("NUMA_WORLD_REVIEW",StringComparison.Ordinal))
            {
                var suggestion = data.GetProperty("proposed").GetProperty("scenes")[0].GetProperty("situations")[0];
                Check.That(suggestion.GetProperty("value").ValueKind == JsonValueKind.Null &&
                    suggestion.GetProperty("updates")[0].GetProperty("delta").ValueKind == JsonValueKind.Null,
                    "the independent reviewer receives the actual words with both numeric guesses withheld");
                answer = new { accepted=true,reason="",readings=new[] { 12,correct ? -3 : 3 } };
            }
            else
            {
                var observation = new CitedSituation("mist","Brume","réserve",new("fog","Il restait douze mesures de brume."),
                    Value:12,Unit:"mesures",Minimum:0,ValueWords:"douze",
                    Updates:[new(0,"Lila libéra trois mesures de brume.",Delta:-3,DeltaWords:"trois")]);
                answer = new { scenes=new[]{new { scene=0,elements=Array.Empty<object>(),situations=new[] { observation } }} };
            }
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(answer,JsonSerializerOptions.Web));
        }
    }

    private sealed class DropFirst : IStoryProvider
    {
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            object answer = data.TryGetProperty("decisions",out var decisions)
                ? new { decisions=decisions.EnumerateArray().Select(d => new
                {
                    key=d.GetProperty("key").GetString(),
                    first=new { kind=d.GetProperty("first").GetProperty("passage").GetString() == Payment ? "unresolved" : "none" }
                }) }
                : new { transfers=Array.Empty<object>() };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(answer));
        }
    }

    private const string FirstSignal = "Nori looked at the tide wheels. The cadence was falling. Displacement was −2.75 reeds.";
    private const string LaterSignal = "Nori waited. The cadence was falling. A gull cried.";
    private const string OuterWorld = "The last arch cast a violet shadow.";
    private const string Change = "Nori turned the wheel. The cadence became rising. Displacement increased by 1.25 reeds.";
    private const string Listen = "Only the falling cadence could produce the echo.";

    private static async Task CheckInventedWorldAsync(string root)
    {
        var source = new ImportedBook("wheels.pdf","wheels",2,[
            new(1,"Wheels",[new("mechanism",1,1,FirstSignal),new("distance",1,1,"Farther down, the street narrowed."),
                new("arch",1,1,OuterWorld)]),
            new(2,"The crossing",[new("crossing",2,2,LaterSignal)])],[]);
        var original = FullBookCompiler.CreateDraft(source,new("The crossing","Writer","",["Nori"]));
        var actor = original.Cast.Single(c => c.Name == "Nori").Id;
        var draft = original with { Scenes=original.Scenes.Select(s => s.Viewpoint != actor ? s : s.Chapter == 2 ? s with
        {
            Passage=LaterSignal,Evidence=[new("crossing",LaterSignal)]
        } : s with
        {
            Passage=FirstSignal, Evidence=[new("mechanism",FirstSignal)],
            Choices=[new("Reverse the cadence",Change,"",null,null,"","") { Local=true },
                new("Listen for the echo",Listen,"",null,null,"","") { Local=true },
                new("Walk on","The path wound uphill.","",null,null,"","")]
        }).ToList() };
        var planner = new WheelPlanner();
        var cache = Path.Combine(root,"reanalysis");
        var old = draft with { Scenes=draft.Scenes.Select(s => s with { WorldPrepared=true, Surfaces=["ledge"] }).ToList() };
        var prepared = await WorldPreparation.EnrichAsync(old,source,planner,cache);
        Check.That(planner.Calls == 4 && prepared.Scenes.All(s => s.Surfaces.SequenceEqual(["ledge"])),
            "reprocessing a previous world adds only new situation observations and reuses approved places");
        await WorldPreparation.EnrichAsync(old,source,planner,cache);
        Check.That(planner.Calls == 4,"a repeated analysis of a previous draft resumes its situation checkpoints");
        var path = Path.Combine(root,"wheels");
        EditionCompiler.Write(path,"wheels","1.0","Wheels","Writer",prepared,source,[actor]);
        var edition = new BookCatalog(path).Current("wheels");
        var book = edition.Book;
        var start = edition.StartReading("as-" + actor);
        var changed = StoryEngine.Apply(book,start,StoryEngine.ResolveCustom(book,start,"Reverse the cadence")!);
        Check.That(Situations.Visible(book,edition.Scene(start.SceneId),start).Contains("Displacement — -2.75 reeds") &&
            Situations.Visible(book,edition.Scene(changed.SceneId),changed).Contains("Displacement — -1.50 reeds") &&
            StoryEngine.ResolveCustom(book,start,"Listen for the echo") != null &&
            StoryEngine.ResolveCustom(book,changed,"Listen for the echo") == null,
            "a newly imported mechanism has independent signed measurements, named stages and a stage-specific opportunity");
        var listened = StoryEngine.Apply(book,start,StoryEngine.ResolveCustom(book,start,"Listen for the echo")!);
        Check.That(listened.SituationHistory.SequenceEqual(start.SituationHistory),"a state-dependent observation requires no change");
        var rejoin = edition.Scene(start.SceneId).Actions.Single(a => a.Id.StartsWith("rejoin-",StringComparison.Ordinal));
        var actual = StoryEngine.Apply(book,changed,rejoin.Id);
        var originalBranch = StoryEngine.Apply(book,start,rejoin.Id);
        Check.That(SceneContinuity.Passage(edition.Scene(actual.SceneId),actual) == "Nori waited. The wheel kept time. A gull cried." &&
            SceneContinuity.Passage(edition.Scene(originalBranch.SceneId),originalBranch) == LaterSignal,
            "a reviewed change affects the correct role and complete-source passage while keeping unrelated words intact");
        var complete = edition.StartReading("as-source-narrator");
        Check.That(complete.SituationHistory.Count == 0,"an observation from a later paragraph is withheld at chapter entry");
        var route = StoryEngine.Available(book,complete).First(a => a.To == "role.source-narrator.2");
        var after = StoryEngine.Apply(book,complete,route.Id);
        Check.That(Situations.Visible(book,edition.Scene(after.SceneId),after).SequenceEqual(["Arch colour — violet"]),
            "the narrator learns an unfamiliar environmental condition only after its cited position");
    }

    private sealed class WheelPlanner : IStoryProvider
    {
        public bool Enabled => true;
        public int Calls;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            if (instruction.Contains("NUMA_WORLD_REVIEW",StringComparison.Ordinal))
                return Reply(new { accepted=true,reason="" });
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Check.That(data.GetProperty("situationContext").EnumerateArray().All(c => c.GetProperty("situationsOnly").GetBoolean()),
                "archived world work is marked for supplemental analysis");
            var plans = new List<object>();
            foreach (var scene in data.GetProperty("scenes").EnumerateArray())
            {
                var id = scene.GetProperty("scene").GetInt32();
                var narrator = scene.GetProperty("viewpoint").GetString() == FullBookCompiler.BaselineId;
                var first = scene.GetProperty("chapter").GetInt32() == 1;
                CitedSituation[] entries;
                if (!first) entries = narrator ? [] : [
                    new("cadence","Cadence","rhythm",new("crossing",LaterSignal),Stage:"falling",
                        Wording:new("The cadence was falling.","The wheel kept time."))];
                else if (narrator)
                {
                    Check.That(data.GetProperty("situationContext").EnumerateArray().Single(c => c.GetProperty("scene").GetInt32() == id)
                        .GetProperty("section").EnumerateArray().Any(p => p.GetProperty("text").GetString() == OuterWorld),
                        "narrator analysis samples beyond the chapter's opening");
                    entries=[new("arch","Arch colour","shadow",new("arch",OuterWorld),Stage:"violet")];
                }
                else entries=[
                    new("cadence","Cadence","rhythm",new("mechanism",FirstSignal),Stage:"falling",
                        Updates:[new(0,Change,Stage:"rising"),new(1,Listen,RequireCurrent:true)]),
                    new("shift","Displacement","phase",new("mechanism",FirstSignal),Value:-2.75m,Unit:"reeds",
                        Updates:[new(0,Change,Delta:1.25m)])];
                plans.Add(new { scene=id,elements=Array.Empty<object>(),situations=entries,reason="Previously prepared." });
            }
            return Reply(new { scenes=plans });
        }
        private static Task<JsonElement?> Reply(object value) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }

    private sealed class Planner(string? error = null) : IStoryProvider
    {
        public bool Enabled { get; set; } = true;
        public int Calls;
        public bool Verified;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (instruction.Contains("NUMA_WORLD_REVIEW",StringComparison.Ordinal))
            {
                var updates = data.GetProperty("proposed").GetProperty("scenes")[0].GetProperty("situations")[0].GetProperty("updates");
                Verified |= instruction.Contains("situation",StringComparison.Ordinal) && updates.ValueKind == JsonValueKind.Array &&
                    updates[0].GetProperty("contact").GetString() == Payment;
                return Reply(new { accepted=error != "review", reason=error == "review" ? "Incorrect amount." : "" });
            }
            if (data.TryGetProperty("input",out var prior)) data=prior;
            var scene = data.GetProperty("scenes")[0];
            var first = scene.GetProperty("chapter").GetInt32() == 1;
            var context = data.GetProperty("situationContext")[0];
            Check.That(first ? context.GetProperty("choices")[0].GetProperty("outcome").GetString() == Payment :
                context.GetProperty("previous").GetArrayLength() == 3,"the planner sees supplied choices and prior identities");
            var amount = new StudioEvidence(first ? "opening" : "later",first ? Opening : Later);
            var payment = new SituationUpdate(0,Payment,Delta:error == "change" ? -2.35m : -2.25m);
            var purse = new CitedSituation("purse","Purse","resource",error == "future" ? new("opening",Future) : amount,
                Value:error == "future" ? 30 : error == "value" ? 47 : 11.25m,Unit:"crowns",Updates:first ? [payment] : null,
                Wording:error == "wording" ? new("An unsupported quotation.","Rima counted what she had.") :
                    first ? null : new(Balance,"Rima counted what she had."),Minimum:0);
            var debt = new CitedSituation("due","Balance due","obligation",amount,Value:7.25m,Unit:"crowns",CounterpartyId:"ezra",Updates:[payment],Minimum:0);
            var wrist = new CitedSituation("wrist","Wrist","condition",amount,Stage:error == "stage" ? "severe" : first ? "aching" : "healed",
                Updates:first ? [new(1,Relief,Stage:"less sore")] : null,Wording:first ? null : new(Stage,"She flexed her wrist."));
            CitedSituation[] situations = first ? [purse,debt,wrist] : [purse,wrist];
            return Reply(new { scenes=new[]{new { scene=scene.GetProperty("scene").GetInt32(),elements=Array.Empty<object>(),situations }} });
        }

        private static Task<JsonElement?> Reply(object value) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }
}
