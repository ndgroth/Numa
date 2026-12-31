using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class RecordingSelectionChecks
{
    // Opt-in check against the configured local embedding model and database.
    // The test transport supplies the metadata and the MP3 inside this process.
    internal static async Task CheckLocalRankingAsync()
    {
        var config = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        var connection = NumaLocalConnection.Resolve(config,Environment.CurrentDirectory);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(_=>new PostgresReadingStore(connection));
        services.AddStoryWriter(config,development:true);
        await using var container = services.BuildServiceProvider();
        var store = container.GetRequiredService<PostgresReadingStore>();
        var index = await store.MemoryVectorIndexAsync(default) ?? throw new InvalidOperationException("pgvector unavailable");
        var model = config["Numa:Ai:SemanticRecall:Model"] ?? "bge-m3";
        using var http = container.GetRequiredService<IHttpClientFactory>().CreateClient(LlamaMemoryRanker.ClientName);
        var installed = await LlamaStoryEmbeddings.InstalledAsync(http,model);
        var warm = await LlamaStoryEmbeddings.EmbedAsync(http,model,["Sound effect"],default);
        using var handler = new Recordings();
        using var library = new OpenSoundLibrary(handler,container.GetRequiredService<IStoryMemoryRanker>());
        var ids = await library.FindAsync(new("switch clicking","effect"),default);
        var ambience=await library.FindAsync(new("quiet library room tone","atmosphere"),default);
        string[] labels = ["Switch clicking interior", "Switch clicking oak","Library room tone","Quiet library interior"];
        var keys = labels.Select(label=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(label)))).ToArray();
        var missing = await index.MissingAsync(installed.Digest,warm[0].Length,keys,default);
        Check.That(ids.Count==2 && ambience.Count==1 && missing.Length==0,"eligible recording descriptors are present in pgvector");
        Console.WriteLine($"Passed two effects and two atmosphere candidates with {installed.Name}, {warm[0].Length} dimensions and pgvector.");
    }

    internal static async Task RunAsync(PublishedBook edition)
    {
        using var director = new SoundDirector();
        using var requests = new Recordings();
        var ranks = new Ranking();
        using var library = new OpenSoundLibrary(requests,ranks);
        SoundFrame Page(string words,string cue="custom",string? design=null) =>
            new("Gallery","Arrival",words,null,[],[],[],null,false)
            {
                Anchors = [new(cue+":5",cue,4,words,design is null ? null : new(design,"once"))]
            };
        async Task<SoundLayer> Contact(string words,string cue) =>
            (await SoundPlayback.BaselineAsync(Page(words,cue),director,library,default)).Layers.Single(l=>l.Key==cue+":5");
        var hard = await Contact("Her heels clicked slowly on marble.","heels");
        var soft = await Contact("Hurried footsteps rang across the carpet.","footsteps");
        var tap = await Contact("One heel struck the wooden floor.","heels");
        var pair = await Contact("The shoes made two brisk taps on the tiles.","heels");
        Check.That(hard.Files[0].EndsWith("/stoneheels-1.mp3") && hard.Variation?.MaxRate<1 &&
            soft.Files[0].EndsWith("/softsteps-1.mp3") && soft.Variation?.MinRate>1 &&
            tap.Files[0].EndsWith("/woodheeltap-1.mp3") && tap.Pulses==0 &&
            pair.Files[0].EndsWith("/stoneheeltap-1.mp3") && pair.Pulses==2,
            "surface, pace and number of actual contacts select distinct mixes");
        const string strike = "One heel struck the wooden floor.";
        var labelled = Page(strike+" "+strike,"heels") with
        {
            Anchors=[new("heeltap:0","heeltap",5,strike),new("heels:0","heels",5,strike),
                new("heeltap:34","heeltap",11,strike)]
        };
        var plain = await SoundPlayback.BaselineAsync(labelled,director,library,default);
        var take = new SoundPart(0,0,new string('d',64),.8,1,0,0,1,1,"wood");
        var directed = labelled with { Prepared=new Dictionary<string,SoundPerformance>
            { ["heels:0"]=new("gallery","heels:0",[take]) } };
        var placed = SoundPerformances.Apply(await SoundPlayback.BaselineAsync(directed,director,library,default),directed,_=>null);
        Check.That(plain.Layers is [{ Key:"heeltap:0" },{ Key:"heeltap:34" }] &&
            placed.Layers is [{ Key:"heels:0",Performance:[var assigned] },{ Key:"heeltap:34" }] &&
            assigned.File==SoundClip.PlaybackUrl(take.RecordingId),
            "a repeated contact plays once at each occurrence and keeps a prepared take on its alternate label");
        var cup = await SoundPlayback.BaselineAsync(Page("The spoon made a double knock against the cup.",
            design:"china tapping"),director,library,default,resolveRecordings:true);
        var hand = await SoundPlayback.BaselineAsync(Page("He put his hand flat on the stone.",
            design:"ceramic clink"),director,library,default,resolveRecordings:true);
        Check.That(cup.Layers is [{ Pulses:2, Files:["/sound-library/recordedchinaclick-1.mp3"] }] &&
            hand.Layers.Count==0 && requests.Searches==0,"two real cup clicks and no phantom crockery");
        var toggle = Page("The switch clicked.","custom","switch clicking");
        var baseline = await SoundPlayback.BaselineAsync(toggle,director,library,default);
        Check.That(baseline.CanResolveRecordings && requests.Searches==0 &&
            baseline.Layers.Single().Files[0].EndsWith("/switchclick-1.mp3"),"immediate fallback never needs a search");
        var found = await SoundPlayback.BaselineAsync(toggle,director,library,default,resolveRecordings:true);
        var layer = SoundPlayback.AddEnrichment(baseline,found).Layers.Single();
        Check.That(layer.Files.Single().EndsWith("/freesound-35.mp3") && layer.Word==4 &&
            layer.FallbackFiles?.Single().EndsWith("/switchclick-1.mp3")==true &&
            requests.Downloads.SequenceEqual([35,34]) && ranks.Calls==1,
            "only vetted previews reach ranking, replace the same key and retain a local fallback");
        var again = await SoundPlayback.BaselineAsync(toggle,director,library,default);
        Check.That(again.Layers.Single().Files.SequenceEqual(layer.Files) && requests.Searches==1,
            "a warm recording is ready before the cue fires");
        var authored = await SoundPlayback.BaselineAsync(toggle,director,library,default,
            _=>"chapter-4-custom.wav",resolveRecordings:true);
        Check.That(authored.Layers.Single().Files.Single()=="chapter-4-custom.wav",
            "the edition's recording wins over cached or remote audio");
        using var offline = new OpenSoundLibrary(requests,enabled:false);
        var disabled = await SoundPlayback.BaselineAsync(toggle,director,offline,default,resolveRecordings:true);
        var quiet = await SoundPlayback.BaselineAsync(toggle with { EnvironmentKind="quiet" },director,library,default,
            resolveRecordings:true);
        Check.That(!disabled.CanResolveRecordings && disabled.Layers.Single().Files.SequenceEqual(baseline.Layers.Single().Files)
            && quiet.Layers.Count==0 && requests.Searches==1,"disabling discovery or setting silence makes no requests");
        using var unranked = new OpenSoundLibrary(requests,new Ranking(unavailable:true));
        Check.That((await unranked.FindAsync(new("switch clicking","effect"),default)).First()==34,
            "a failed embedding service still permits a verified preview");
        Check.That(LibraryCue.Parse("switch clicking\n","effect") is null &&
            LibraryCue.Parse("door private knocking","effect") is null,"no arbitrary text can ride on a fixed query");
        await CheckEdition(edition,director,offline);
        Console.WriteLine("Passed recording priority, semantic shortlist, surface mixes, fallback and offline checks.");
    }

    private static async Task CheckEdition(PublishedBook edition,SoundDirector director,OpenSoundLibrary library)
    {
        foreach (var (phrase,clip,pulses) in new[]
        {
            ("One black stiletto clicked against the shelf ladder","heeltap",0),
            ("Her cream stilettos made two brisk taps","heeltap",2),
            ("A heel came down on the boards","woodheeltap",0),
            ("On the runner the sound dulled","softheels",0),
            ("the little bell rang three times","recordedhandbelltriple",0),
            ("double knock of the spoon against the china","recordedchinaclick",2),
            ("His stiletto heels rang on the stone in the hall","stoneheels",0)
        })
        {
            var scene = edition.Book.Scenes.FirstOrDefault(s=>s.ViewpointId=="source-narrator" &&
                s.Passage.Contains(phrase,StringComparison.Ordinal));
            if (scene is null) continue;
            var reading = PreviewNavigation.Open(edition,edition.StartReading("as-source-narrator") with { SceneId=scene.Id });
            var text = reading.Moments[^1].Text;
            var offset = text.IndexOf(phrase,StringComparison.Ordinal);
            Check.That(offset>=0,"opening includes scored contact");
            var first = Regex.Matches(text[..offset],@"\S+").Count;
            var last = first + Regex.Matches(phrase,@"\S+").Count;
            var segments = SourceReading.Segments(edition,reading,PassageLayout.Current(edition.Book,reading));
            var part = segments.Skip(1).Count(s=>s.Blocks.Count>0 && s.Blocks[0].WordStart<=first);
            var frame = SoundFrame.FromReading(edition,reading,first,last,part);
            var mix = await SoundPlayback.BaselineAsync(frame,director,library,default);
            Check.That(mix.Layers.Any(l=>l.Word==last-1 && l.Pulses==pulses && l.Files[0].EndsWith($"/{clip}-1.mp3")),
                $"Chapter {scene.Chapter} needs {clip} at word {last-1}, got {string.Join(',',mix.Layers.Select(l=>l.Files[0]+"@"+l.Word))}");
            if (clip.EndsWith("heeltap",StringComparison.Ordinal))
            {
                // A chapter may describe the same contact as both a heel and
                // a tap. Verify the one audible take against the import plan.
                var contacts = frame.Anchors.Where(a => a.Word == last - 1 && a.Cue is "heels" or "heeltap")
                    .Select(a=>a.Key).ToHashSet(StringComparer.Ordinal);
                var audible = mix.Layers.Where(l=>contacts.Contains(l.Key)).ToArray();
                var needs = SoundDirector.ImportNeeds(new BookEdition { Scenes = [scene] }, default)
                    .Where(n=>contacts.Contains(n.Key)).ToArray();
                Check.That(needs is [{ Source: "heels", Seconds: 1 } need] && need.Contacts==Math.Max(1,pulses) &&
                    audible is [var played] && played.Key==need.Key && played.Pulses==pulses,
                    $"Chapter {scene.Chapter} needs one matching heel performance, " +
                    $"got {string.Join(',',audible.Select(l=>l.Key))} from {string.Join(',',needs.Select(n=>n.Key))}");
            }
            Console.WriteLine($"Passed chapter {scene.Chapter} cue using {clip}.");
        }
    }

    private sealed class Ranking(bool unavailable=false) : IStoryMemoryRanker
    {
        public int Calls { get; private set; }
        public Task<IReadOnlyList<int>> RankAsync(string request,IReadOnlyList<string> candidates,int limit,
            CancellationToken cancellationToken=default)
        {
            Calls++;
            Check.That(request=="Isolated sound effect of switch clicking" && candidates.Count==2 &&
                candidates.All(c=>c.StartsWith("Switch clicking",StringComparison.Ordinal)),
                "local ranking receives only generic labels and approved public metadata");
            if (unavailable) throw new HttpRequestException();
            return Task.FromResult<IReadOnlyList<int>>([1,0]);
        }
    }

    private sealed class Recordings : HttpMessageHandler,IHttpClientFactory
    {
        public int Searches { get; private set; }
        public List<int> Downloads { get; } = [];
        public HttpClient CreateClient(string name) => new(this,false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var uri = request.RequestUri!;
            if (uri.Host=="api.openverse.org")
            {
                Searches++;
                var room=Uri.UnescapeDataString(uri.Query).EndsWith("&q=quiet library room tone");
                Check.That(room || Uri.UnescapeDataString(uri.Query).EndsWith("&q=switch clicking"),"generic search terms only");
                object Hit(int id,string title,int duration=780) => new
                {
                    title,creator="field",source="freesound",provider="freesound",license="cc0",license_version="1.0",
                    license_url="https://creativecommons.org/publicdomain/zero/1.0/",duration,filetype="wav",
                    filesize=920000,mature=false,url=$"https://cdn.freesound.org/previews/0/{id}_9-hq.mp3",
                    foreign_landing_url=$"https://freesound.org/people/field/sounds/{id}/"
                };
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content=JsonContent.Create(new
                {
                    results=room ? new[] {Hit(40,"Library room tone",68000),Hit(41,"Quiet library interior",68000)} :
                        new[] { Hit(30,"Keyboard clicking"),Hit(31,"Switch clicking with speech"),
                        Hit(32,"Switch clicking",7000),Hit(33,"Switch jammed"),Hit(34,"Switch clicking interior"),
                        Hit(35,"Switch clicking oak",900),Hit(35,"Switch clicking oak",900) }
                }) });
            }
            Check.That(uri.Host=="cdn.freesound.org","validated preview host");
            Downloads.Add(int.Parse(uri.Segments.Last().Split('_')[0]));
            using var stream=SoundPlayback.OpenBundled(Downloads[^1]>=40 ? "atmolibrary-1.mp3" : "doorknock-1.mp3")!;
            using var data=new MemoryStream();
            stream.CopyTo(data);
            var content=new ByteArrayContent(data.ToArray());
            content.Headers.ContentType=new("audio/mpeg");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=content});
        }
    }
}
