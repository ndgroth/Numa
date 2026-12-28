using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SourceObserverChecks
{
    private static readonly string[] Lines =
    [
        "Mara decided to keep the salt key",
        "Mara concealed the salt key from Teo",
        "Mara guessed Teo already knew about the salt key",
        "Mara told Teo about the salt key",
        "Teo heard Mara mention the salt key",
        "An empty cart stood by the gate"
    ];

    internal static async Task RunAsync()
    {
        CheckNameSpacing();
        const string speech = "“You’re late,” Runa said.";
        var original = new ReadingWindow(1,"Quay",[new("p1",speech)]);
        var quote = new LiteraryAnalysis.Note(1,"\"You're late,\" Runa said.","event","source","A greeting.",["Runa"],"Runa",2);
        Check.That(LiteraryAnalysis.Bind(original,[quote]).Single().Evidence.Quote == speech,
            "straight quotation marks bind back to exact manuscript typography");
        var ambiguous = new ReadingWindow(1,"Quay",[new("p1",speech+" "+speech)]);
        Check.Throws<InvalidDataException>(() => LiteraryAnalysis.Bind(ambiguous,[quote]),
            "repeated punctuation variants cannot supply an unambiguous original");
        Check.Throws<InvalidDataException>(() => LiteraryAnalysis.Bind(original,[quote with { Quote="\"You're...,\" Runa said." }]),
            "an ellipsis cannot stand in for missing words");
        var source = new ImportedBook("Salt.md","salt",1,[new(1,"The gate",
            Lines.Select((s,i) => new SourceParagraph($"p{i}",1,1,s+".")).ToArray())],[]);
        var directory = Directory.CreateTempSubdirectory("numa-source-observer-");
        try
        {
            var reader = new Reader();
            Task<ManuscriptCast> ReadAsync(string cache,IStoryProvider provider) =>
                ManuscriptCast.ReadAsync(source,null,provider,cache,readLiterature:true);
            var fresh = await ReadAsync(directory.FullName,reader);
            var reading = fresh.Literary!;
            Check.That(reader.Calls == 1 && reading is { ReviewedWindows:1, RejectedObservations:1 } &&
                reading.Observations.Select(o => o.Observer).SequenceEqual(["Mara","Mara","Mara","Mara","Teo",null]) &&
                reading.Observations.Select(o => o.Evidence.Quote).SequenceEqual(Lines) &&
                LiteraryAnalysis.Problems(reading,source).Count == 0,
                "one combined read keeps plans, concealment, estimates, speech and hearing with their observers");
            var resumed = await ReadAsync(directory.FullName,StudioModelCalls.CacheOnly);
            Check.That(resumed.Literary!.Observations[4].Observer == "Teo" && resumed.Anchors.Count == 2,
                "the current checkpoint preserves the recipient and the cast");

            var legacy = directory.CreateSubdirectory("legacy").FullName;
            var cache = new StudioModelCalls(StudioModelCalls.CacheOnly,legacy);
            Task SaveAsync(string quote) => cache.SaveCheckpointAsync("literary reading",StoryTask.Reasoning,
                reader.FormerPrompt,reader.Input,new LiteraryAnalysis.WindowReport([],
                    [new(1,quote,"choice","source","A private decision.",["Mara"],null,2)]),default);
            await SaveAsync(Lines[0]);
            var old = await ReadAsync(legacy,StudioModelCalls.CacheOnly);
            Check.That(old.Literary!.Observations is [{ Observer:null }],
                "an earlier checkpoint still opens offline without inferring an observer from a name");
            var attributed = directory.CreateSubdirectory("attributed").FullName;
            await new StudioModelCalls(StudioModelCalls.CacheOnly,attributed).SaveCheckpointAsync("literary reading",
                StoryTask.Reasoning,reader.AttributedPrompt,reader.Input,new LiteraryAnalysis.WindowReport([],
                    [new(2,Lines[1],"choice","source","A concealment.",["Mara","Teo"],"Mara",3)]),default);
            Check.That((await ReadAsync(attributed,StudioModelCalls.CacheOnly)).Literary!.Observations is [{ Observer:"Mara" }],
                "existing attributed passages can be rebound without another paid read");
            await SaveAsync("Text absent from this manuscript");
            var recovered = await ReadAsync(legacy,reader);
            Check.That(reader.Calls == 2 && recovered.Literary!.Observations.Count == Lines.Length,
                "a broken earlier checkpoint uses the new observer instructions on its next read");
            foreach (var failure in new[] { "kind","observer" })
            {
                var correction = new Reader(failure);
                var reread = await ReadAsync(directory.CreateSubdirectory(failure).FullName,correction);
                Check.That(correction.Calls == 2 && reread.Literary!.Observations.Count == Lines.Length,
                    "an unsupported category or unnamed observer receives a specific correction");
            }
            var limited = new Reader("unresolved");
            var undecided = directory.CreateSubdirectory("unresolved").FullName;
            var retained = await ReadAsync(undecided,limited);
            var offline = await ReadAsync(undecided,StudioModelCalls.CacheOnly);
            Check.That(limited.Calls == 2 && retained.Literary!.Observations is [{ Observer:null } observation] &&
                observation.Evidence.Quote == Lines[1] && offline.Literary!.Observations is [{ Observer:null }] &&
                LiteraryAnalysis.Problems(retained.Literary,source).Count == 0,
                "a verified event can remain unattributed after a retry and reload");
            await Check.ThrowsAsync<InvalidDataException>(() =>
                ReadAsync(directory.CreateSubdirectory("invented").FullName,new Reader("invented")),
                "dropping an invalid observer cannot rescue a fabricated quotation");
            Console.WriteLine("Passed observer attribution on the combined manuscript scan and checkpoint reuse.");
        }
        finally { directory.Delete(true); }
    }

    private static void CheckNameSpacing()
    {
        const string quote = "Iris raised the lantern.";
        var window = new ReadingWindow(1,"Quay",[new("p1",quote)]);
        var note = new LiteraryAnalysis.Note(1,quote,"event","source","A signal.",["Ir is"],"Ir is",2);
        var cast = new CastSighting("Iris",1,quote,"Guard","Iris keeps watch.");
        Check.That(LiteraryAnalysis.Bind(window,[note],[cast]) is [{ Observer:"Iris", People:["Iris"] } row] &&
            row.Evidence.Quote == quote,"only the exact unbroken name inside the source quotation can correct spacing");
        Check.That(LiteraryAnalysis.Bind(window,[note with { Observer=null }],[cast]).Single().Observer == null,
            "a spelling correction does not create an observer");
        Check.Throws<InvalidDataException>(() => LiteraryAnalysis.Bind(window,[note],[]),
            "a spelling variant without a corresponding name is unsupported");
        Check.Throws<InvalidDataException>(() => LiteraryAnalysis.Bind(window,[note with { Quote="Ir is raised the lantern." }],[cast]),
            "the observation quote cannot be repaired by rewriting the source");
        Check.Throws<InvalidDataException>(() => LiteraryAnalysis.Bind(window,[note with { Quote="raised the lantern." }],[cast]),
            "presence elsewhere in the paragraph cannot resolve a name within a quote");
    }

    private sealed class Reader(string? failure=null) : IStoryProvider
    {
        public bool Enabled => true;
        public int Calls { get; private set; }
        public string FormerPrompt { get; private set; } = "";
        public string AttributedPrompt { get; private set; } = "";
        public object Input { get; private set; } = null!;

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken token=default) => throw new InvalidOperationException("Expected a structured first reading.");

        public Task<JsonElement?> AskStructuredAsync(StoryTask task,string instruction,object input,JsonElement schema,int maxTokens,
            CancellationToken token=default)
        {
            var note = schema.GetProperty("properties").GetProperty("observations").GetProperty("items");
            if (note.TryGetProperty("anyOf",out var alternatives)) note = alternatives[0];
            var fields = note.GetProperty("properties");
            Check.That(fields.GetProperty("kind").GetProperty("enum").EnumerateArray().Select(e => e.GetString())
                    .SequenceEqual(LiteraryCue.Kinds) &&
                fields.GetProperty("basis").GetProperty("enum").EnumerateArray().Select(e => e.GetString())
                    .SequenceEqual(LiteraryAnalysis.Bases) &&
                fields.GetProperty("importance").GetProperty("enum").EnumerateArray().Select(e => e.GetInt32())
                    .SequenceEqual([1,2,3]),"the first reading uses the same observation categories as source validation");
            Calls++;
            int start = instruction.IndexOf(LiteraryAnalysis.Instructions,StringComparison.Ordinal);
            Check.That(task == StoryTask.Reasoning && start > 0 && instruction.Contains("NUMA_CAST_PASS") &&
                instruction.Contains("speaker is the observer") && instruction.Contains("listener is the") &&
                instruction.Contains("person guessing"),"the first scan requests distinct observers");
            FormerPrompt = instruction[..start] + LiteraryAnalysis.PreviousInstructions;
            AttributedPrompt = instruction[..start] + LiteraryAnalysis.ObserverInstructions;
            Input = input;
            if (failure != null && (Calls == 1 || failure is "unresolved" or "invented"))
            {
                var invalid = new LiteraryAnalysis.WindowReport([],
                    [new(2,failure == "invented" ? "Words absent from this manuscript" : Lines[1],
                        failure == "kind" ? "deception" : "choice","source","A concealment.",
                        ["Mara","Teo"],failure == "kind" ? "Mara" : "narrator",3)]);
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(invalid,JsonSerializerOptions.Web));
            }
            if (failure != null)
                Check.That(instruction.Contains(failure == "kind" ? "these kinds only" : "exact name in that observation"),
                    "the retry explains the failed check without supplying an answer");
            var result = new LiteraryAnalysis.WindowReport(
                [new("Mara",1,Lines[0],"Keeper","Mara tends the gate."),
                 new("Teo",5,Lines[4],"Courier","Teo waits nearby.")],
                [new(1,Lines[0],"choice","source","A plan.",["Mara"],"Mara",2),
                 new(2,Lines[1],"choice","source","Deliberate concealment.",["Mara","Teo"],"Mara",3),
                 new(3,Lines[2],"belief","source","An estimate.",["Mara","Teo"],"Mara",2),
                 new(4,Lines[3],"revelation","source","A disclosure.",["Mara","Teo"],"Mara",3),
                 new(5,Lines[4],"event","source","A report heard.",["Mara","Teo"],"Teo",3),
                 new(6,Lines[5],"object","source","An empty cart.",[],null,1),
                 new(6,Lines[5],"belief","source","An unsupported bystander.",["Mara"],"Teo",1)]);
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(result,JsonSerializerOptions.Web));
        }
    }
}
