using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class BehaviorReadingChecks
{
    private const string First = "Sela watched Ivo slide a note under the tea tin.";
    private const string Middle = "Daro stood at the corner of the market.";
    private const string Last = "Sela heard Ivo admit that he had hidden the note to keep the route secret.";
    private const string Private = "Ivo may have hidden the note as part of a separate conspiracy.";
    private static readonly BehaviorReading Stated = new("concealment","stated",
        "slide a note under the tea tin","hidden the note to keep the route secret",
        "Ivo says he hid the note under the tea tin to keep the route secret.",null);

    internal static async Task RunAsync()
    {
        var source = new ImportedBook("Crossing.md","crossing",3,
            new[] { First,Middle,Last }.Select((text,i) => new ImportedChapter(i+1,$"Day {i+1}",
                [new($"page-{i+1}",i+1,i+1,text)])).ToArray(),[]);
        var root = Directory.CreateTempSubdirectory("numa-behavior-");
        try
        {
            var editor = new Editor(Stated,true);
            var cast = await ManuscriptCast.ReadAsync(source,null,editor,root.FullName,readLiterature:true);
            var reading = cast.Literary!;
            var result = await LiteraryAnalysis.AnalyzeAsync(source,reading,editor,root.FullName,null,default);
            var retained = result.Reading.Reviews.Single();
            Check.That(editor.Reviews == 1 && editor.Proposals == 1 && retained is { Decision:"arc", Interpretation:Private } &&
                editor.SawBehavior && retained.Behavior == Stated && LiteraryAnalysis.Problems(result.Reading,source).Count == 0,
                "the existing literary review separately authorizes a reader explanation");
            var cached = await LiteraryAnalysis.AnalyzeAsync(source,reading,StudioModelCalls.CacheOnly,root.FullName,null,default);
            Check.That(cached.Reading.Reviews.Single() == retained,"the offline checkpoint preserves the independent approval");
            await CheckAttributionAsync(source,reading,root.FullName);

            var draft = FullBookCompiler.CreateDraft(source,
                new("The crossing","Writer","",["Sela","Daro"]) { Threads = cached.Threads },analysis:cast)
                with { Literary = cached.Reading };
            var actor = draft.Cast.Single(c => c.Name == "Sela").Id;
            var other = draft.Cast.Single(c => c.Name == "Daro").Id;
            PublishedBook Compile(string directory,StudioDraft input)
            {
                var path = Path.Combine(root.FullName,directory);
                EditionCompiler.Write(path,"crossing","1.0","The crossing","Writer",input,source,[actor,other]);
                foreach (var file in new[] { "catalog.json","world.json","book.json" })
                    Check.That(!File.ReadAllText(Path.Combine(path,file)).Contains(Private,StringComparison.Ordinal),
                        "private editorial judgments stay outside reader files");
                return BookCatalog.LoadEditionFolder(path).Edition;
            }
            var current = Compile("reviewed",draft);
            Check.That(current.Book.FormatVersion == BookEdition.BehaviorFormat &&
                current.Book.Scenes.Where(s => s.Chapter < 3).All(s => s.LiteraryLinks.Count == 0),
                "only the later scene carries the retrospective interpretation");
            foreach (var role in new[] { FullBookCompiler.BaselineId,actor,other })
                await FollowAsync(current,role,role != other,Stated);
            RejectTampering(Path.Combine(root.FullName,"reviewed"));

            var uncheckedPair = await ReviewVariantsAsync(source,reading,root.FullName);
            var ordinary = Compile("ordinary",draft with { Literary = uncheckedPair.Reading, Threads = uncheckedPair.Threads });
            Check.That(ordinary.Book.FormatVersion == BookEdition.LiteraryFormat &&
                !File.ReadAllText(Path.Combine(root.FullName,"ordinary","book.json")).Contains("\"behavior\"",StringComparison.Ordinal),
                "a comparison without separate approval retains the earlier package format");
            await FollowAsync(ordinary,actor,true,null);
            var edited = draft with
            {
                Literary = result.Reading with { Reviews=[retained with { Reason=Stated.Explanation }] }
            };
            Check.That(Compile("edited",edited).Book.Scenes.SelectMany(s => s.LiteraryLinks).All(l => l.Behavior == null),
                "recompiling after an editorial edit rechecks private text against the proposed explanation");
            Console.WriteLine("Passed retrospective explanations, independent approval, citation checks, privacy, reload and route isolation.");
        }
        finally { root.Delete(recursive:true); }
    }

    private const string Speaker = "The market clerk looked towards Ivo.";
    private static async Task CheckAttributionAsync(ImportedBook source,LiteraryReading reading,string cache)
    {
        var final = source.Chapters[^1];
        var spoken = final.Paragraphs.Single() with { Text = $"“{Last}”" };
        var chapter = final with { Paragraphs = [new("aside",3,3,Speaker),spoken] };
        var changed = source with { Chapters=[..source.Chapters.SkipLast(1),chapter] };
        var notes = reading with
        {
            Characters=changed.Chapters.SelectMany(c=>c.Paragraphs).Sum(p=>(long)p.Text.Length),
            Windows=StudioSource.Windows(changed).Count(), ReviewedWindows=StudioSource.Windows(changed).Count()
        };
        var editor = new Editor(Stated,true);
        var result = await LiteraryAnalysis.AnalyzeAsync(changed,notes,editor,Path.Combine(cache,"attribution"),null,default);
        Check.That(editor.SawExchange && result.Reading.Reviews.Single().Later.Quote == Last &&
            result.Reading.Reviews.Single().Behavior == Stated,
            "a neighboring line helps the private critic check attribution without expanding the public evidence");
    }

    private static async Task<LiteraryAnalysis.Result> ReviewVariantsAsync(ImportedBook source,LiteraryReading reading,string cache)
    {
        var index = 0;
        async Task<LiteraryAnalysis.Result> Analyze(Editor editor)
        {
            var result = await LiteraryAnalysis.AnalyzeAsync(source,reading,editor,
                Path.Combine(cache,$"variant-{index++}"),null,default);
            Check.That(editor.Proposals == 1 && editor.Reviews == 1,
                "an invalid optional explanation needs no retry of the ordinary review");
            return result;
        }
        foreach (var editor in new[]
        {
            new Editor(Stated,false),
            new Editor(Stated,null),
            new Editor(Stated,"yes"),
            new Editor("malformed",true),
            new Editor(Stated with { EarlierAnchor="the absent letter" },true),
            new Editor(Stated with { LaterAnchor="under the tea tin" },true),
            new Editor(Stated with { Explanation=Private },true),
            new Editor(Stated with { Kind="conflicting-accounts" },true),
            new Editor(Stated with { Kind="changed-mind", Basis="inferred", Alternative=null },true)
        })
        {
            var result = await Analyze(editor);
            Check.That(result.Threads.Count == 1 && result.Reading.Reviews.Single() is { Decision:"arc", Behavior:null },
                "malformed, unsupported and unapproved details leave the ordinary link intact");
        }
        var flawedChoice = await Analyze(new(Stated,true,"accept",invalidChoice:true));
        Check.That(flawedChoice.Threads is [{ Connection:null }] &&
            flawedChoice.Reading.Reviews.Single() is { Decision:"arc", Behavior:not null },
            "an unusable action drops out before review and cannot make an explanation playable");
        var refused = await Analyze(new(Stated,true,"withhold"));
        Check.That(refused.Threads.Count == 0 && refused.Reading.Reviews.Single() is { Decision:"withhold", Behavior:null },
            "approval of an explanation alone cannot restore a withheld development");
        return await Analyze(new(null,null));
    }

    private static async Task FollowAsync(PublishedBook book,string actor,bool expected,BehaviorReading? reading)
    {
        var scenario = book.Book.Scenarios.Single(s => book.Scene(s.Scene).ViewpointId == actor);
        var run = PreviewNavigation.Open(book,book.StartReading(scenario.Id));
        for (int step=0; step<3 && book.Scene(run.State.SceneId).Chapter < 3; step++)
        {
            Check.That(run.Moments[^1].Connections is not { Count:>0 } &&
                !JsonSerializer.Serialize(run).Contains(Stated.Explanation,StringComparison.Ordinal),
                "the reader cannot see the character's later account before the disclosure");
            var next = StoryEngine.Available(book.Book,run.State).Single(a => a.To is { } id &&
                book.Scene(id).ViewpointId == (expected ? actor : FullBookCompiler.BaselineId) &&
                (expected ? ReadingControls.Continue(a) : ReadingControls.Rejoin(a)));
            var prior = Reload(run);
            run = await PreviewNavigation.AdvanceAsync(book,prior,next.Id,null,
                () => throw new InvalidOperationException("An imported reading should play offline."),
                sourcePart: SourceReading.FinalPart(book,prior));
            var ordinary = StoryEngine.Apply(book.Book,prior.State,next.Id);
            Check.That(run.State.Facts.SequenceEqual(ordinary.Facts) && run.State.Minute == ordinary.Minute &&
                run.State.CharacterMemories.SequenceEqual(ordinary.CharacterMemories) &&
                run.State.CharacterBeliefs.SequenceEqual(ordinary.CharacterBeliefs),
                "an explanation changes neither story time nor character knowledge");
        }
        var last = Reload(run).Moments[^1];
        Check.That(last.Chapter == 3 && (expected
            ? last.Connections is [{ Earlier:First, Current:Last } link] && link.Behavior == reading
            : last.Connections is not { Count:>0 }) &&
            !last.Text.Contains(Stated.Explanation,StringComparison.Ordinal) && !JsonSerializer.Serialize(last).Contains(Private),
            "only a witnessed pair earns the reviewed interpretation outside the story prose");

        static SavedRun Reload(SavedRun input) =>
            JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(input))!;
    }

    private static void RejectTampering(string path)
    {
        var data = JsonNode.Parse(File.ReadAllBytes(Path.Combine(path,"book.json")))!.AsObject();
        var world = File.ReadAllBytes(Path.Combine(path,"world.json"));
        void Reject(Action<JsonObject,JsonObject> edit)
        {
            var altered = data.DeepClone().AsObject();
            var scene = altered["scenes"]!.AsArray().First(s => s!["literaryLinks"] is JsonArray { Count:>0 })!;
            var behavior = scene["literaryLinks"]![0]!["behavior"]!.AsObject();
            edit(altered,behavior);
            Check.Throws<BookValidationException>(() => StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(altered),world),
                "reloading must reject an ungrounded or misversioned explanation");
        }
        Reject((book,_) => book["formatVersion"] = BookEdition.LiteraryFormat);
        Reject((_,b) => b["earlierAnchor"] = Stated.LaterAnchor);
        Reject((_,b) => b["laterAnchor"] = "an invented motive");
        Reject((_,b) => b["kind"] = "unknown");
        Reject((_,b) => b["basis"] = "inferred");
        Reject((_,b) => b["explanation"] = "Lucette paid the writer 35 crowns.");
    }

    private sealed class Editor(object? behavior,object? approval,string decision="arc",bool invalidChoice=false) : IStoryProvider
    {
        public bool Enabled => true;
        internal int Proposals, Reviews;
        internal bool SawBehavior, SawExchange;

        public Task<JsonElement?> AskStructuredAsync(StoryTask task,string instruction,object input,JsonElement schema,
            int maxTokens,CancellationToken cancellationToken=default)
        {
            if (instruction.Contains("NUMA_LITERARY_READING_V1"))
                return AskAsync(task,instruction,input,maxTokens,cancellationToken);
            Check.That(schema.GetRawText().Contains("earlierAnchor") && schema.GetRawText().Contains("laterAnchor"),
                "schema-enabled literary selection receives both actual evidence fields");
            return AskAsync(task,instruction,input,maxTokens,cancellationToken);
        }

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (instruction.Contains("NUMA_LITERARY_READING_V1"))
            {
                var text = data.GetProperty("paragraphs")[0].GetProperty("text").GetString()!;
                if (text == Middle) return Reply(new { people=Array.Empty<object>(), observations=Array.Empty<object>() });
                return Reply(new { people=Array.Empty<object>(), observations=new[] { new
                {
                    paragraph=1, quote=text, kind=text == First ? "clue" : "revelation", basis="source",
                    summary="The observer notices the note.", people=new[] { "Sela","Ivo" }, observer="Sela", importance=3
                } } });
            }
            if (instruction.Contains("NUMA_LITERARY_CONNECTIONS"))
            {
                Proposals++;
                var link = JsonSerializer.SerializeToNode(new
                {
                    from=1,to=2,relation="disclosure",interpretation=Private,title="An errand",kind="object",
                    start="Sela watches the note disappear.",end="Sela hears an explanation."
                })!.AsObject();
                if (behavior != null) link["behavior"] = JsonSerializer.SerializeToNode(behavior,JsonSerializerOptions.Web);
                if (invalidChoice)
                    link["choice"] = JsonSerializer.SerializeToNode(new PreparedExploration(
                        new("Consider the note",[],"An observation."),new("Read it again",[],"Another observation.")),
                        JsonSerializerOptions.Web);
                return Reply(new { links = new[] { link } });
            }
            Check.That(instruction.Contains("NUMA_LITERARY_CRITIQUE"),"independent critique of the two passages");
            Reviews++;
            SawExchange = data.GetProperty("passages").EnumerateArray().Any(p =>
                p.GetProperty("context").GetString()!.Contains(Speaker,StringComparison.Ordinal));
            var supplied = data.GetProperty("links")[0];
            if (invalidChoice) Check.That(supplied.GetProperty("proposal").GetProperty("choice").ValueKind == JsonValueKind.Null,
                "a malformed action is absent from the source pair submitted for an independent verdict");
            SawBehavior = supplied.GetProperty("proposal").TryGetProperty("behavior",out var candidate) &&
                candidate.ValueKind == JsonValueKind.Object && instruction.Contains("approveBehavior",StringComparison.Ordinal);
            var verdict = new JsonObject { ["link"]=supplied.GetProperty("link").GetInt32(), ["decision"]=decision,
                ["reason"]="Both encounters are visible to the observer." };
            if (approval != null) verdict["approveBehavior"] = JsonSerializer.SerializeToNode(approval);
            return Reply(new { verdicts = new[] { verdict } });
        }

        private static Task<JsonElement?> Reply(object input) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web));
    }
}
