using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Caching.Memory;
using Numa.BookStudio.Pages;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class LiteraryImportChecks
{
    private const string Early = "Iria scratched a selenite crescent on the tally.";
    private const string Late = "Iria saw the same selenite crescent under the seal.";
    private const string Hidden = "PRIVATE meaning withheld";

    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-literary-import-");
        try
        {
            var chapters = Enumerable.Range(1,54).Select(n => new ImportedChapter(n,$"Chapter {n}",
                [new($"p{n}", n,n,n == 54 ? Late : $"The river rose near lock number {n}.")])).ToArray();
            chapters[0] = new(1,"The toll",Enumerable.Range(0,51).Select(i =>
                new SourceParagraph($"s{i}",1,1,i == 5 ? Early : $"A skiff approached pier {i}.")).ToArray());
            var source = new ImportedBook("Passage.md","v1",54,chapters,[]);
            var provider = new Editor();
            var cache = temp.FullName;
            var cast = await ManuscriptCast.ReadAsync(source,null,provider,cache,readLiterature:true);
            var first = cast.Literary!;
            Check.That(first.ReviewedWindows == 54 && first.Observations.Count == 54 &&
                first.Characters == chapters.SelectMany(c => c.Paragraphs).Sum(p => p.Text.Length) &&
                !StudioStoryThreads.Samples(chapters[0]).Any(s => s.Text.Contains(Early)),
                "the ordinary cast read captures a clue between all former sample points");
            var result = await LiteraryAnalysis.AnalyzeAsync(source,first,provider,cache,null,default);
            var thread = result.Threads.Single();
            var key = new BlindEvaluation.Key(1,source.Sha256,[
                new("s5","p54","confirmation",true),new("s5","p3","disclosure",false)]);
            Check.That(BlindEvaluation.Score(source,result.Reading,key)==new BlindEvaluation.Result(1,1,0,1,0),
                "held-out expected and unsupported pairs are scored separately");
            Check.Throws<InvalidDataException>(()=>BlindEvaluation.Score(source,result.Reading,key with {SourceHash="stale"}),
                "a blind comparison requires the correct source fingerprint");
            Check.That(provider.Repairs == 1 && provider.Rechecked && thread.Connection?.Participant == "Iria" &&
                thread.Beats[0].Evidence.ParagraphId == "s5" && thread.Beats[1].Chapter == 54 &&
                result.Reading.Reviews.Single().Decision == "accept",
                "a critic recovers a missed link with a second review across 53 chapters");
            var draft = FullBookCompiler.CreateDraft(source,new("The tally","Author","",[]){Threads=result.Threads},analysis:cast)
                with { Literary = result.Reading };
            var edition = Path.Combine(cache,"compiled");
            EditionCompiler.Write(edition,"toll","1.0","The tally","Author",draft,source,[FullBookCompiler.BaselineId]);
            var compiled = BookCatalog.LoadEditionFolder(edition).Edition;
            Check.That(draft.Cast.Where(c => c.Id != FullBookCompiler.BaselineId).Select(c => c.Id).ToHashSet()
                .SetEquals(compiled.Metadata.CharacterProfiles!.Keys),"a fresh import publishes the full public cast");
            foreach (var name in new[]{"catalog.json","world.json","book.json"})
                Check.That(!File.ReadAllText(Path.Combine(edition,name)).Contains(Hidden), "private interpretations are absent from public files");
            Check.That(File.ReadAllText(Path.Combine(edition,"authoring","adaptation.json")).Contains(Hidden),
                "private work survives in the authoring manifest");
            await CheckReviewAsync(cache,source,draft);
            var moved = source with { Sha256 = "v2", Chapters = chapters.Select(c => c with
                { Paragraphs = c.Paragraphs.Select(p => p with { Id = "moved-"+p.Id }).ToArray() }).ToArray() };
            var rebound = (await ManuscriptCast.ReadAsync(moved,null,StudioModelCalls.CacheOnly,cache,readLiterature:true)).Literary!;
            var cached = await LiteraryAnalysis.AnalyzeAsync(moved,rebound,StudioModelCalls.CacheOnly,cache,null,default);
            Check.That(cached.Threads.Single().Connection?.FromParagraphId == "moved-s5" &&
                LiteraryAnalysis.Problems(result.Reading,moved).Count > 0, "offline reuse rebinds without trusting a stale source");
            var amended = source with { Sha256 = "v3", Chapters = [.. chapters[..^1], new(54,"Flood",[new("p54",54,54,"The river flooded.")])] };
            var before = provider.Reads;
            var update = await ManuscriptCast.ReadAsync(amended,null,provider,cache,readLiterature:true);
            var revised = await LiteraryAnalysis.AnalyzeAsync(amended,update.Literary!,provider,cache,null,default);
            Check.That(provider.Reads == before+1 && revised.Threads.Count == 0,"changed evidence retires a connection and rereads one window");
            await Check.ThrowsAsync<InvalidDataException>(() => ManuscriptCast.ReadAsync(source,null,new Editor(invent:true),
                Path.Combine(cache,"invalid"),readLiterature:true),"fabricated citations cannot be cached as a complete reading");
            using var stop = new CancellationTokenSource();
            stop.Cancel();
            await Check.ThrowsAsync<OperationCanceledException>(() =>
                LiteraryAnalysis.AnalyzeAsync(source,first,provider,cache,null,stop.Token),"cancel before retrieving any cached results");
            var opposite = first with { Observations = first.Observations.Select(o => o.Chapter == 54
                ? o with { People=["Iria","Eda"],Observer="Eda" } : o).ToArray() };
            var split = await LiteraryAnalysis.AnalyzeAsync(source,opposite,provider,cache,null,default);
            Check.That(split.Threads.Single().Connection == null && split.Reading.Reviews.Single().Decision=="arc",
                "a model approval cannot transfer knowledge to another observer");
            var speculative = first with { Observations = first.Observations.Select(o => o.Chapter == 1
                ? o with { Basis="hypothesis" } : o).ToArray() };
            var uncertain = await LiteraryAnalysis.AnalyzeAsync(source,speculative,provider,cache,null,default);
            Check.That(uncertain.Threads.Count==0 && uncertain.Reading.Reviews.Single().Decision=="withhold",
                "a model approval cannot turn a hypothesis into a playable fact");
            var broken = await LiteraryAnalysis.AnalyzeAsync(source,first,new Editor(invalidReview:true),
                Path.Combine(cache,"review"),null,default);
            Check.That(broken.Threads.Count==0 && broken.Reading.UnverifiedGroups>0,
                "an invalid critique cannot silently approve a decision or count as verified");
            var echo = new ImportedBook("Crossing.md","repeated",2,[chapters[0],chapters[^1]],[]);
            var empty = new LiteraryReading(1,echo.Sha256,2,2,echo.Chapters.SelectMany(c=>c.Paragraphs).Sum(p=>(long)p.Text.Length),[]);
            var recovered = await LiteraryAnalysis.AnalyzeAsync(echo,empty,provider,cache,null,default);
            Check.That(recovered.Reading.Reviews.Single() is { Decision:"compare", Earlier.ParagraphId:"s5",
                Later.ParagraphId:"p54", ThreadId:null } && recovered.Threads.Count==0 &&
                LiteraryAnalysis.Problems(recovered.Reading,echo).Count==0,
                "repetition can prompt a private rereading when the model missed both clues, never a playable change");
            var notes = new[]{new LiteraryAnalysis.Note(2,Early,"clue","source","A scratched tally.",["Iria"],"Iria",2),
                new LiteraryAnalysis.Note(1,"unsupported words","object","source","No match.",[],null,1)};
            Check.That(LiteraryAnalysis.Bind(StudioSource.Windows(echo).First(),notes).Single().Evidence.ParagraphId=="s5",
                "a uniquely relocatable quote survives a separate invented observation");
            var multibyte = string.Concat(Enumerable.Repeat("船🚢",6000));
            var giant = new ImportedBook("water","wide",1,[new(1,"航海",[new("one",1,1,multibyte)])],[]);
            Check.That(string.Concat(StudioSource.Windows(giant).SelectMany(w => w.Paragraphs).Select(p => p.Text))==multibyte,
                "passage boundaries preserve the whole paragraph and Unicode scalar pairs");
        }
        finally { temp.Delete(true); }
    }

    private static async Task CheckReviewAsync(string root, ImportedBook source, StudioDraft draft)
    {
        var builder=WebApplication.CreateBuilder();
        builder.Configuration["Numa:Studio:Path"]=root;
        await using var app=builder.Build();
        using var memory=new MemoryCache(new MemoryCacheOptions());
        var workspace=new StudioWorkspace(builder.Configuration,app.Services,app.Lifetime);
        var project=new StudioProject(Guid.NewGuid(),"The tally","Author","toll","1.0","","","original.pdf",
            54,54,104,DateTimeOffset.UtcNow,Draft:Guid.NewGuid().ToString("N"));
        var path=Directory.CreateDirectory(workspace.Folder(project.Id)).FullName;
        File.WriteAllText(Path.Combine(path,"project.json"),JsonSerializer.Serialize(project,JsonSerializerOptions.Web));
        File.WriteAllText(Path.Combine(path,"source.json"),JsonSerializer.Serialize(source,JsonSerializerOptions.Web));
        File.WriteAllText(workspace.DraftPath(project),JsonSerializer.Serialize(draft,JsonSerializerOptions.Web));
        var page=new ReviewModel(workspace,memory,new PlaytestEdition(builder.Configuration,new BookReviewChecks.StoredEditorial(new Dictionary<string,byte[]>())));
        await page.OnGetAsync(project.Id.ToString(),"analysis",Hidden,54);
        Check.That(page.Records.Any(r => r.Kind.Contains("Editorial decision") && r.Evidence.Count()==2),
            "Studio searches the private interpretation by either citation");
    }

    private sealed class Editor(bool invent=false,bool invalidReview=false) : IStoryProvider
    {
        public bool Enabled => true;
        internal int Reads, Repairs;
        internal bool Rechecked;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Check.That(task == StoryTask.Reasoning && maxTokens <= 4096 &&
                JsonSerializer.SerializeToUtf8Bytes(data).Length < 96*1024,"bounded authoring requests");
            if (instruction.Contains("NUMA_LITERARY_READING_V1"))
            {
                Reads++;
                var paragraphs = data.GetProperty("paragraphs");
                var selected = paragraphs.GetArrayLength() > 5 ? paragraphs[5] : paragraphs[0];
                var text = selected.GetProperty("text").GetString()!;
                var person = text is Early or Late;
                return Value(new { people=Array.Empty<object>(), observations=new[] { new
                {
                    paragraph=selected.GetProperty("number").GetInt32(),quote=invent ? "Not present" : text,kind=person ? "clue" : "event",
                    basis="source",summary="A mark on the tally.",people=person ? new[]{"Iria"} : [],observer=person ? "Iria" : null,importance=2
                } } });
            }
            if (instruction.Contains("NUMA_LITERARY_COMPARISON"))
                return Value(new { relation="confirmation",interpretation=Hidden });
            if (instruction.Contains("NUMA_COMPARISON_CRITIQUE"))
                return Value(new { supported=true,reason="Both scenes mention the tally." });
            var passages = data.GetProperty("passages").EnumerateArray().ToArray();
            int Find(string quote) => Array.FindIndex(passages,p => p.GetProperty("quote").GetString()==quote)+1;
            var from=Find(Early);
            var to=Find(Late);
            if (instruction.Contains("NUMA_LITERARY_CRITIQUE"))
            {
                if (invalidReview) return Value(new { verdicts=new[] { new {link=999,decision="accept",reason="wrong"} } });
                if (to == 0) return Value(new { verdicts=Array.Empty<object>(),missed=(object?)null });
                Check.That(from > 0,"the rare shared term retrieves the dormant clue");
                if (!data.GetProperty("final").GetBoolean())
                    return Value(new { verdicts=Array.Empty<object>(),missed=new { from,to,reason="Check the mineral mark." } });
                Rechecked=true;
                return Value(new { verdicts=new[] { new {link=1,decision="accept",reason="The observer can compare both marks."} },missed=(object?)null });
            }
            Check.That(instruction.Contains("NUMA_LITERARY_CONNECTIONS"),"an independent connection analysis precedes review");
            if (data.GetProperty("correction").ValueKind == JsonValueKind.Null)
                return Value(new { links=Array.Empty<object>() });
            Repairs++;
            return Value(new { links=new[] { new
            {
                from,to,relation="confirmation",interpretation=Hidden,title="A merchant's tally",kind="trade",
                start="Iria marked the tally.",end="Iria noticed a mineral mark.",participant="Iria",
                choice=new PreparedExploration(new("Study the scratch",["Look at the crescent"],"A narrow arc crossed the wood."),
                    new("Compare the marks",["Match the scratches"],"The arc bent the same way.")),alternative=(object?)null
            } } });
        }
        private static Task<JsonElement?> Value(object value) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }
}
