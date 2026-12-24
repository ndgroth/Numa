using System.Text.Json;
using Numa.BookStudio;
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
            await SaveAsync("Text absent from this manuscript");
            var recovered = await ReadAsync(legacy,reader);
            Check.That(reader.Calls == 2 && recovered.Literary!.Observations.Count == Lines.Length,
                "a broken earlier checkpoint uses the new observer instructions on its next read");
            Console.WriteLine("Passed observer attribution on the combined manuscript scan and checkpoint reuse.");
        }
        finally { directory.Delete(true); }
    }

    private sealed class Reader : IStoryProvider
    {
        public bool Enabled => true;
        public int Calls { get; private set; }
        public string FormerPrompt { get; private set; } = "";
        public object Input { get; private set; } = null!;

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken token=default)
        {
            Calls++;
            int start = instruction.IndexOf(LiteraryAnalysis.Instructions,StringComparison.Ordinal);
            Check.That(task == StoryTask.Reasoning && start > 0 && instruction.Contains("NUMA_CAST_PASS") &&
                instruction.Contains("speaker is the observer") && instruction.Contains("listener is the") &&
                instruction.Contains("person guessing"),"the first scan requests distinct observers");
            FormerPrompt = instruction[..start] + LiteraryAnalysis.PreviousInstructions;
            Input = input;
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
