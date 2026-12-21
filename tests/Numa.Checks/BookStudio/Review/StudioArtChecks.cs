using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using StbImageSharp;
using StbImageWriteSharp;

namespace Numa.Checks;

internal static class StudioArtChecks
{
    internal static async Task RunAsync()
    {
        var source=Program.Fixture("station");
        var root=Directory.CreateTempSubdirectory("numa-art-check-");
        try
        {
            var edition=Path.Combine(root.FullName,"edition");
            var cache=Path.Combine(root.FullName,"cache");
            foreach(var input in Directory.EnumerateFiles(source,"*",SearchOption.AllDirectories))
            {
                var target=Path.Combine(edition,Path.GetRelativePath(source,input));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(input,target);
            }
            var plan=StudioIllustrator.Plan(edition);
            Check.That(plan.Portraits>0 && plan.ScenePlates>1 && plan.Requests<plan.Portraits+plan.ScenePlates+1,
                "cast and scene sheets reduce model requests");
            using var provider=new Stub();
            using var client=new HttpClient(provider);
            var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{["Numa:Ai:ApiKey"]="unit-fixture"}).Build();
            var illustrator=new StudioIllustrator(new OpenRouterImages(client),new Models(),config);
            await illustrator.IllustratePackageAsync(edition,cache,null);
            Check.That(provider.Requests==plan.Requests && provider.SawReferences && provider.Attempts==provider.Requests+1,
                "a refused credit reservation is retried and completed scene sheets retain their portrait references");
            var pub=new BookCatalog(edition).Current("station-at-dawn");
            var scene=pub.Scene("flight-deck");
            var portraits=pub.Book.PortraitsFor(scene).ToList();
            Check.That(scene.Image!=null && pub.Assets.ContainsKey(scene.Image) && portraits.Any(p=>p.Name=="Engineer Chen" && pub.Assets.ContainsKey(p.File)),
                "package registers the scene plate and portraits including characters declared in modules");
            Check.That(pub.Book.PublicImages().All(name=>File.Exists(pub.Assets[name])),"all registered public art is present");
            var pictures=pub.Book.Scenes.Where(s=>!s.Ending).Select(s=>s.Image).Distinct().ToList();
            Check.That(pictures.Count>1 && !pictures.Contains(null),"every narrative scene has its own cropped panel");
            var colors=pictures.Select(name=>ImageResult.FromMemory(File.ReadAllBytes(pub.Assets[name!]), StbImageSharp.ColorComponents.RedGreenBlue).Data[0]).Distinct().Count();
            Check.That(colors>1,"different scene slots actually contain different pixels");
            await illustrator.IllustratePackageAsync(edition,cache,null);
            Check.That(provider.Requests==plan.Requests,"an unchanged resumed build reuses complete model responses");
            var attempts = provider.Attempts;
            await illustrator.IllustrateRevisionAsync(edition,cache,cache,null,default,cacheOnly:true);
            await Check.ThrowsAsync<InvalidDataException>(()=>illustrator.IllustrateRevisionAsync(
                edition,Path.Combine(root.FullName,"empty"),cache,null,default,cacheOnly:true),
                "a speaker edit cannot request a missing illustration");
            Check.That(provider.Attempts == attempts, "speaker edits only read saved artwork");
            var original = pictures[0]!;
            var parts = Path.GetFileNameWithoutExtension(original).Split('-');
            var key = Path.GetFileNameWithoutExtension(Directory.GetFiles(cache,parts[^2]+"*.image").Single());
            var committed = Directory.CreateDirectory(Path.Combine(cache,"approved")).FullName;
            var panel = Path.Combine(committed,$"{key}-{parts[^1]}.jpg");
            var other = File.ReadAllBytes(pub.Assets[pictures[1]!]);
            File.WriteAllBytes(panel,other);
            File.WriteAllText(panel+".sha256",Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(other)));
            await illustrator.IllustratePackageAsync(edition,cache,null);
            Check.That(provider.Requests == plan.Requests && File.ReadAllBytes(pub.Assets[original]).SequenceEqual(other)
                && File.ReadAllBytes(pub.Assets[pictures[1]!]).SequenceEqual(other), "a reviewed replacement survives a rebuild without changing the adjacent panel");
            File.WriteAllText(panel+".sha256",new string('0',64));
            await Check.ThrowsAsync<InvalidDataException>(()=>illustrator.IllustratePackageAsync(edition,cache,null),
                "edited image bytes must still match the approved checksum");
            var serial=Path.Combine(root.FullName,"long");
            Directory.CreateDirectory(serial);
            var episodes=Enumerable.Range(1,48).Select(chapter=>new Scene
            {
                Id=$"section-{chapter}",Title=$"Part {chapter}",Location="The orchard",Chapter=chapter,ViewpointId="keeper",
                ViewpointName="The keeper",Passage=$"The keeper lifted the grate at row {chapter}.",
                Actions=[new StoryAction {Id=$"advance-{chapter}",Label="Continue",Passage="Another row.",To=chapter==48?"end":$"section-{chapter+1}"}]
            }).ToList();
            episodes.Add(new Scene{Id="end",Title="End",Location="The orchard",Chapter=48,Passage="Done.",Ending=true});
            for(var n=1;n<=48;n++)
                episodes.Add(new Scene {Id=$"narration-{n}", Title=n>=23 ? "Epilogue: 1820" : "Book One: 1805",Chapter=n,Location="The orchard",
                    ViewpointId=FullBookCompiler.BaselineId,ViewpointName="The narrator",Passage=n>=23 ? "The keeper had married and grown older by the time the trees bore fruit." : "The keeper first appeared as a youth.",
                    Actions=[new StoryAction{Id=$"page-{n}",Label="Continue",Passage="Another row.",To=n==48?"end":$"narration-{n+1}"}]});
            var serialBook=new BookEdition{Id="orchard",Title="The orchard",Author="Fixture",Edition="1.0",Cover="cover.png",StartScene="section-1",
                Description="An orchard through the year.",Scenes=episodes,Scenarios=[new Scenario{Id="narration",Title="Read the whole book",Scene="narration-1"}],Characters=[new StoryCharacter{Id="keeper",Name="The keeper"}]};
            File.WriteAllText(Path.Combine(serial,"book.json"),JsonSerializer.Serialize(serialBook,JsonSerializerOptions.Web));
            File.WriteAllText(Path.Combine(serial,"world.json"),"{\"entries\":[]}");
            var season=StudioIllustrator.Plan(serial);
            Check.That(season.StoryMomentPlates==16 && season.ScenePlates==17,"long books retain selected character actions alongside recurring setting illustrations");
            await illustrator.IllustratePackageAsync(serial,cache,null);
            using var index=JsonDocument.Parse(File.ReadAllText(Path.Combine(serial,"authoring","illustrations.json")));
            var selected=index.RootElement.GetProperty("plates").EnumerateArray().Where(a=>a.GetProperty("kind").GetString()=="story moment")
                .Select(a=>int.Parse(a.GetProperty("scenes")[0].GetString()!.Split('-')[^1])).Order().ToArray();
            Check.That(provider.SawTimeJump,"a later story plate carries the source-attested maturation and dating alongside the earlier portrait");
            Check.That(selected.Length==16 && selected.First()<=3 && selected.Last()>=46 && selected.Any(n=>n is >=22 and <=27),
                "story moments spread real, illustrated source actions across the beginning, middle and end");
            var inputBook = new ImportedBook("orchard.pdf",new string('b',64),48,[
                new ImportedChapter(1,"The orchard",[new SourceParagraph("p1",1,1,"The keeper wore a straw hat.")]),
                new ImportedChapter(48,"A new hat",[new SourceParagraph("p2",48,48,"The keeper wore felt now.")])],[]);
            var guide = new
            {
                inputBook.Sha256, direction="A nineteenth-century orchard.",cover="An orchard gate in spring.",
                characters=new[]{new {name="The keeper",brief="A broad straw hat.",evidence=new[]{new StudioEvidence("p1","wore a straw hat")}}},
                stages=new[]{new {fromChapter=46,toChapter=48,brief="A later felt hat.",evidence=new[]{new StudioEvidence("p2","wore felt now")}}}
            };
            static void Save(string path,object item) => File.WriteAllBytes(path,JsonSerializer.SerializeToUtf8Bytes(item,JsonSerializerOptions.Web));
            Save(Path.Combine(root.FullName,"source.json"),inputBook);
            Save(Path.Combine(root.FullName,"appearance.json"),guide);
            Save(Path.Combine(serial,"authoring","adaptation.json"),new {inputBook.Sha256});
            await illustrator.IllustratePackageAsync(serial,cache,null);
            Check.That(provider.SawPortraitNotes && provider.StagePrompts == 1, "source-linked direction applies the portrait and limits later appearance to its chapter band");
            var before = provider.Requests;
            Save(Path.Combine(root.FullName,"source.json"),inputBook with {Sha256=new string('a',64)});
            await Check.ThrowsAsync<InvalidDataException>(()=>illustrator.IllustratePackageAsync(serial,cache,null),
                "a different source PDF must not reuse appearance directions");
            Check.That(provider.Requests==before,"source mismatch is resolved before any image requests");
            await CheckRequestIdentityAsync(client,provider);
            Console.WriteLine("Passed Studio visual package, portrait references, chronological story plates, per-panel crops and media resume.");
        }
        finally {root.Delete(true);}
    }

    private static async Task CheckRequestIdentityAsync(HttpClient client,Stub provider)
    {
        var store = new TestImageCache();
        var images = new OpenRouterImages(client,cache:store);
        var before = provider.Requests;
        Task<CandidateImage> Render(string scope,string quality,IReadOnlyList<byte[]> references) =>
            images.GenerateCachedAsync(scope,"fixture/image","test-key","A quiet station",quality,"1:1",references,default);
        var first = await Render("sample/1.0","high",[[1],[2]]);
        var repeated = await new OpenRouterImages(client,cache:store).GenerateCachedAsync(
            "sample/1.0","fixture/image","","A quiet station","high","1:1",[[1],[2]],default);
        Check.That(repeated.Reused && repeated.Bytes.SequenceEqual(first.Bytes) && provider.Requests == before + 1,
            "the same edition and request reuse the image even without provider credentials");
        await Render("sample/1.0","high",[[2],[1]]);
        await Render("sample/1.0","medium",[[1],[2]]);
        await Render("another-book/1.0","high",[[1],[2]]);
        Check.That(provider.Requests == before + 4,"ordered reference bytes, quality and the edition scope distinguish cached requests");
    }

    private sealed class TestImageCache : IGeneratedImageCache
    {
        private readonly Dictionary<string,CandidateImage> images = [];

        public async Task<CandidateImage> GetOrCreateImageAsync(byte[] requestHash,Func<CancellationToken,Task<CandidateImage>> create,
            CancellationToken token)
        {
            var key = Convert.ToHexString(requestHash);
            if (images.TryGetValue(key,out var stored)) return stored with { Reused = true };
            return images[key] = await create(token);
        }
    }

    private sealed class Models:IModelTaskSettings
    {
        public Task<ModelTaskSettings> GetAsync(StoryTask task,CancellationToken cancellationToken=default)=>
            Task.FromResult(task==StoryTask.Image ? new ModelTaskSettings("fixture/image",null,"high") : throw new InvalidOperationException("Expected image task"));
    }

    private sealed class Stub:HttpMessageHandler
    {
        private int requests;
        public int Attempts;
        public int Requests=>requests;
        public bool SawReferences{get;private set;}
        public bool SawTimeJump{get;private set;}
        public bool SawPortraitNotes {get;private set;}
        public int StagePrompts;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if (Interlocked.Increment(ref Attempts) == 1)
            {
                var reserved = new HttpResponseMessage(HttpStatusCode.PaymentRequired)
                {
                    Content = JsonContent.Create(new {error=new {message="Insufficient available credits for in-flight requests. Retry after the requests settle."}})
                };
                reserved.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
                return reserved;
            }
            Interlocked.Increment(ref requests);
            using var data=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            var prompt=data.RootElement.GetProperty("prompt").GetString()!;
            if(prompt.Contains("A broad straw hat.",StringComparison.Ordinal)) SawPortraitNotes=true;
            if(prompt.Contains("A later felt hat.",StringComparison.Ordinal)) Interlocked.Increment(ref StagePrompts);
            if(prompt.Contains("Chronology for The keeper:",StringComparison.Ordinal) && prompt.Contains("Epilogue: 1820",StringComparison.Ordinal)
                && prompt.Contains("keeper had married",StringComparison.Ordinal)) SawTimeJump=true;
            if(data.RootElement.TryGetProperty("input_references",out var refs) && refs.GetArrayLength()>0) SawReferences=true;
            const int side=192;
            var bytes=new byte[side*side*3];
            for(int y=0;y<side;y++)
            for(int x=0;x<side;x++)
                bytes[3*(y*side+x)] = (byte)(x>95 ? (y>95 ? 245:165) : (y>95 ? 90:26));
            using var output=new MemoryStream();
            new ImageWriter().WritePng(bytes,side,side,StbImageWriteSharp.ColorComponents.RedGreenBlue,output);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content=JsonContent.Create(new{data=new[]{new{b64_json=Convert.ToBase64String(output.ToArray()),media_type="image/png"}}})
            };
        }
    }
}
