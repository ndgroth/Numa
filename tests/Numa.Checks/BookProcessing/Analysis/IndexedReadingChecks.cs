using System.Text.Json;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class IndexedReadingChecks
{
    private const string First = "Brin opened the brass case.";
    private const string Next = "One of the weights was missing.";
    private const string Absent = "The bag was empty.";

    internal static async Task RunAsync()
    {
        var source = new ImportedBook("Weights.md","weights",1,
            [new(1,"Market",[new("left",1,1,First),new("right",1,1,Next)])],[]);
        var temp = Directory.CreateTempSubdirectory("numa-indexed-reading-");
        try
        {
            Task<ManuscriptCast> ReadAsync(string cache,IStoryProvider provider) =>
                ManuscriptCast.ReadAsync(source,null,provider,cache,readLiterature:true);
            var editor = new Editor();
            var cast = await ReadAsync(temp.FullName,editor);
            var reading = cast.Literary!;
            Check.That(editor.Calls == 3 && cast.Anchors is [{ Person.Name:"Brin" }] &&
                reading is { EmptyWindows:0,RejectedObservations:3,Observations:[
                    { Kind:"clue",Basis:"source",People.Count:0,Observer:null,Importance:1,Summary:Next,
                        Evidence.ParagraphId:"right",Evidence.Quote:Next }] } &&
                LiteraryAnalysis.Problems(reading,source).Count == 0,
                "A single indexed review can select an exact source excerpt without repairing unsupported attributions.");
            var offline = await ReadAsync(temp.FullName,StudioModelCalls.CacheOnly);
            Check.That(offline.Literary is { RejectedObservations:3,Observations:[{ Summary:Next,Observer:null }] } &&
                offline.Anchors.Count == 1,"The corrected evidence and rejection totals reopen offline.");
            foreach (var failure in new[] { "empty","duplicate","range","category","unusable","invented","inference" })
            {
                var invalid = new Editor(failure);
                var folder = temp.CreateSubdirectory(failure).FullName;
                await Check.ThrowsAsync<InvalidDataException>(() => ReadAsync(folder,invalid),
                    $"A {failure} reply cannot be saved as a successful reading.");
                Check.That(invalid.Calls == (failure is "invented" or "inference" ? 2 : 3),
                    "Only direct, verified source evidence can trigger one extra call.");
                await Check.ThrowsAsync<InvalidDataException>(() => ReadAsync(folder,StudioModelCalls.CacheOnly),
                    "An unsuccessful recovery cannot satisfy an offline manuscript read.");
            }
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed indexed recovery of source observations, rejection handling and offline reuse.");
    }

    private sealed class Editor(string? failure=null) : IStoryProvider
    {
        public bool Enabled => true;
        public int Calls { get; private set; }
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken token=default) => throw new InvalidOperationException("The reading must be structured.");

        public Task<JsonElement?> AskStructuredAsync(StoryTask task,string instruction,object input,JsonElement schema,
            int maxTokens,CancellationToken token=default)
        {
            Calls++;
            static Task<JsonElement?> Reply(object data) =>
                Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(data,JsonSerializerOptions.Web));
            if (Calls <= 2)
            {
                Check.That(instruction.Contains("NUMA_LITERARY_READING_V1"),"The initial correction still uses the full reading.");
                var row = new LiteraryAnalysis.Note(1,First,"invented-kind","source","Private comment",["Brin"],"bystander",2);
                var notes = new List<LiteraryAnalysis.Note?>
                {
                    row, row with { Quote=Next,Kind="event",Observer=null,Summary=new string('x',241) },
                    row with { Quote=Absent }, row with { Quote=Next,Basis="hypothesis" }
                };
                if (failure == "invented") notes = [row with { Quote=Absent }];
                if (failure == "inference") notes = [row with { Basis="inference" }];
                return Reply(new LiteraryAnalysis.WindowReport([new("Brin",1,First,"Weigher","Brin inspects a case.")],notes));
            }
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Check.That(Calls == 3 && task == StoryTask.Reasoning && instruction.Contains("NUMA_INDEXED_READING_V1") &&
                schema.GetProperty("properties").TryGetProperty("selections",out _) && maxTokens <= 512 &&
                data.EnumerateObject().Count() == 1 && data.GetProperty("entries").EnumerateArray().Select(p =>
                    (p.GetProperty("number").GetInt32(),p.GetProperty("text").GetString())).SequenceEqual([(1,First),(2,Next)]) &&
                !data.ToString().Contains("Private comment") && !data.ToString().Contains("bystander"),
                "Only numbered, verified source excerpts are submitted for the final bounded review.");
            var selection = new { entry=failure == "range" ? 3 : 2, kind=failure == "category" ? "hearsay" : "clue" };
            if (failure == "unusable") return Task.FromResult<JsonElement?>(null);
            return Reply(new { selections=failure switch
            {
                "duplicate" => new[] { selection,selection },
                "empty" => Array.Empty<object>(),
                _ => new[] { selection }
            } });
        }
    }
}
