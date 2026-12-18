using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SourceSpeechChecks
{
    internal static async Task RunAsync()
    {
        const string text = "Ada entered the landing. Liv nodded.\n\n“Ready?”\n\n“Nearly.”\n\n“Go,” said Ada.\n\n“Wait!”\n\n“A signal?”";
        var source = new ImportedBook("ferry.pdf","speakers",2,[
            new(1,"On the quay",[new("p1",1,1,text)]),
            new(2,"Next morning",[new("p2",2,2,"Mara entered the landing. The signal was off.")])],[]);
        var draft = FullBookCompiler.CreateDraft(source,new("The crossing","Writer","",["Ada","Liv","Mara"]));
        var root = Directory.CreateTempSubdirectory("numa-chapter-speakers-");
        try
        {
            var directory = Path.Combine(root.FullName,"edition");
            var cache = Path.Combine(root.FullName,"cache");
            EditionCompiler.Write(directory,"crossing","1.0.0","The crossing","Writer",draft,source,
                draft.Scenes.Select(s=>s.Viewpoint).Distinct().ToList());
            var book = StoryPackage.Load(directory).Book;
            var chapter = book.Scenes.Single(s=>s.Chapter==1 && s.ViewpointId==FullBookCompiler.BaselineId);
            var provider = new Attributor();
            await SourceSpeech.ApplyAsync(directory,provider,cache);
            var result = StoryPackage.Load(directory).Book.Scenes.Single(s=>s.Id==chapter.Id);
            var names = book.Characters.ToDictionary(c=>c.Id,c=>c.Name);
            Check.That(result.Passage==text && provider.Calls==1 &&
                result.Speech.Select(line=>(names[line.CharacterId],text.Substring(line.Start,line.Length)))
                    .SequenceEqual([("Liv","“Ready?”"),("Ada","“Nearly.”"),("Ada","“Go,”")]),
                "original chapter retains every word, merging exact grammar with local evidenced speaker assignments");
            provider.Enabled=false;
            var replay = await SourceSpeech.AnalyzeAsync(book,chapter,provider,cache);
            Check.That(provider.Calls==1 && replay.SequenceEqual(result.Speech),"attribution uses the source checkpoint when offline");
            var fallback = await SourceSpeech.AnalyzeAsync(book,chapter,provider,Path.Combine(root.FullName,"empty"));
            Check.That(fallback.Count==1 && text.Substring(fallback[0].Start,fallback[0].Length)=="“Go,”",
                "a missing speaker checkpoint leaves unambiguous local attribution intact");
        }
        finally { root.Delete(true); }
    }

    private sealed class Attributor : IStoryProvider
    {
        public bool Enabled { get; set; } = true;
        public int Calls { get; private set; }

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            Calls++;
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            var cast = data.GetProperty("cast").EnumerateArray().ToDictionary(c=>c.GetProperty("name").GetString()!,
                c=>c.GetProperty("speaker").GetInt32());
            Check.That(task==StoryTask.Reasoning && !data.ToString().Contains("Mara",StringComparison.Ordinal) &&
                data.GetProperty("lines").GetArrayLength()==4,"only ambiguous lines and the already visible local cast reach the model");
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { assignments=new[]
            {
                new { line=1, speaker=cast["Liv"], evidence="Liv nodded." },
                new { line=2, speaker=cast["Ada"], evidence="Ada entered the landing." },
                new { line=3, speaker=cast["Ada"], evidence="An invented source phrase." },
                new { line=4, speaker=99, evidence="Liv nodded." }
            }}));
        }
    }
}
