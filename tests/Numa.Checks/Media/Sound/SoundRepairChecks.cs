extern alias reader;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.BookStudio;
using Numa.Web.Services;
using ReaderEndpoints = reader::Numa.Web.Services.SoundAssetEndpoints;

namespace Numa.Checks;

internal static class SoundRepairChecks
{
    internal static async Task RunAsync(PublishedBook edition)
    {
        await CheckRepairs();
        await CheckProviders();
        await CheckAtmospheresAsync();
        await CheckEdition(edition);
        Console.WriteLine("Passed keyword repairs, original cue matching, host checks, provider cooldown and caching.");
    }

    private static async Task CheckRepairs()
    {
        using var wire=new Transport(uri =>
        {
            if (uri.Host=="cdn.freesound.org") return Audio();
            var terms=Terms(uri);
            object[] results=terms switch
            {
                "heel clicks" => [Hit(81,"Slow heels walking on marble")],
                "switch click" => [Hit(82,"Light switch click")],
                "single heel tap wood" => [Hit(83,"Single heel tap wood walking"),Hit(84,"Single heel tap wood twice"),
                    Hit(85,"Single heel tap hardwood")],
                _ => [Hit(86,"Fast high heel footsteps stone"),Hit(87,"Slow heel footsteps wood"),
                    Hit(88,"Single heel tap marble"),Hit(89,"Slow footsteps on marble")]
            };
            return Json(new {results});
        });
        using var library=new OpenSoundLibrary(wire,commons:false);
        var cue=new LibraryCue("Stiletto heels walking slowly across marble","effect");
        var ids=await library.FindAsync(cue,default);
        Check.That(ids.SequenceEqual([81L]) && wire.Searches.SequenceEqual(["stiletto marble footsteps",
            "high heels stone floor","heels hard floor walking","high heel footsteps","heel clicks"]) &&
            wire.Downloads==1,"repairs retain material, pace and shoe type through the last attempt");
        Check.That((await library.FindAsync(new("slow stiletto heels on marble","effect"),default)).SequenceEqual(ids)
            && wire.Searches.Count==5,"aliases share the same validated cache entry");
        Check.That((await library.FindAsync(new("single heel strike on hardwood","effect"),default)).SequenceEqual([85L])
            && wire.Downloads==2,"an isolated contact cannot become a walk or a repeated tap");
        Check.That((await library.FindAsync(new("switch clicking","effect"),default)).SequenceEqual([82L]) &&
            wire.Searches.TakeLast(2).SequenceEqual(["switch clicking","switch click"]) && wire.Downloads==3,
            "a rejected first result allows an equivalent action noun, then stops");
        var before=wire.Searches.Count;
        using var disabled=new OpenSoundLibrary(wire,freesound:false,commons:false);
        Check.That(!disabled.Enabled && (await disabled.FindAsync(cue,default)).Count==0 &&
            (await library.FindAsync(new("Pat's stiletto heels on marble","effect"),default)).Count==0 &&
            (await library.FindAsync(new("stiletto heels walking slowly across marble\n","effect"),default)).Count==0 &&
            wire.Searches.Count==before,"disabled sources and private or malformed phrases never reach the network");
    }

    private static async Task CheckProviders()
    {
        using var wire=new Transport(uri =>
        {
            if (uri.Host=="api.openverse.org")
            {
                var limited=new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                limited.Headers.RetryAfter=new(TimeSpan.FromHours(4));
                return limited;
            }
            if (uri.Host=="upload.wikimedia.org") return Audio();
            Check.That(uri.Host=="commons.wikimedia.org" && uri.AbsolutePath=="/w/api.php","only trusted audio hosts");
            if (Terms(uri)!="door knocking filetype:audio") return Json(new {batchcomplete=true});
            return Json(new { query=new { pages=new[]
            {
                Page(11,license:"cc-by-sa"),Page(12,host:"upload.wikimedia.org.example.org"),
                Page(13,filename:"Different.ogg"),Page(14,duration:12),Page(15,description:"Spoken words"),
                Page(16,title:"LL-Q1860 Door knocking.ogg"),Page(17,restriction:"personality rights"),Page(18)
            }}});
        });
        using var library=new OpenSoundLibrary(wire);
        var plan=await SoundPlayback.PlanAsync(new("silence","silence",new("door knock","effect")),library,default);
        Check.That(plan.Effect.SequenceEqual(["/sound-library/commons-10000000018.mp3"]) && wire.Downloads==1 &&
            library.Credits() is [{Creator:"Field & Sound",Provider:"Wikimedia Commons",DurationMs:1474}] &&
            library.Get(18) is null,$"one eligible MP3 after filtering, isolated IDs and plain text credit. " +
                $"Found {string.Join(',',plan.Effect)}, {wire.Downloads} downloads, {JsonSerializer.Serialize(library.Credits())}");
        var miss=new LibraryCue("switch clicking","effect");
        await library.FindAsync(miss,default);
        await library.FindAsync(miss,default);
        Check.That(wire.Searches.SequenceEqual(["door knocking","door knocking filetype:audio",
            "switch clicking filetype:audio","switch click filetype:audio","light switch filetype:audio"]),
            "cooldown only affects the rate-limited provider and a miss is cached");
        await CheckEndpoints(library,plan.Effect.Single());
    }

    private static async Task CheckEndpoints(OpenSoundLibrary library,string preview)
    {
        var builder=WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName="Production" });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        ReaderEndpoints.AddSoundLibrary(builder.Services);
        // Let the hosted refinement service run against an empty, read-only
        // catalogue. The preview fixture must never open the user's database.
        builder.Services.AddSingleton<ISoundCatalogueStore>(new EmptyCatalogue());
        builder.Services.AddSingleton(library);
        await using var app=builder.Build();
        ReaderEndpoints.MapSoundLibrary(app);
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await app.StartAsync(limit.Token);
        try
        {
            using var http=new HttpClient { BaseAddress=new Uri(app.Urls.Single()) };
            using var mp3=await http.GetAsync(preview,limit.Token);
            using var wrong=await http.GetAsync(preview.Replace("commons-","freesound-"),limit.Token);
            var credits=await http.GetStringAsync("/sound-library/discovered/credits",limit.Token);
            var id=library.Credits().Single().Id;
            var credit=await http.GetFromJsonAsync<DiscoveredSound>($"/sound-library/discovered/{id}/credit",limit.Token);
            Check.That(mp3.Content.Headers.ContentType?.MediaType=="audio/mpeg" &&
                (await mp3.Content.ReadAsByteArrayAsync(limit.Token)).SequenceEqual(library.Get(id)!.Audio) &&
                wrong.StatusCode==HttpStatusCode.NotFound && credits.Contains("Field &amp; Sound (Wikimedia Commons)") &&
                credit==library.Get(id)!.Credit,"same-origin preview bytes, correct provider path and escaped credit");
        }
        finally { await app.StopAsync(); }
    }

    private sealed class EmptyCatalogue : ISoundCatalogueStore
    {
        public Task<IReadOnlyList<SoundClip>> ListClipsAsync(string search,bool approvedOnly,int offset,int take,
            CancellationToken token)
        {
            Check.That(approvedOnly && offset==0 && take is >0 and <=4096,"refinement reads a bounded approved catalogue");
            return Task.FromResult<IReadOnlyList<SoundClip>>([]);
        }

        public Task<bool> SetKeywordsAsync(byte[] id,string keywords,CancellationToken token) => throw new NotSupportedException();
        public Task<bool> ApproveClipAsync(byte[] id,CancellationToken token) => throw new NotSupportedException();
        public Task<byte[]?> ApprovedAudioAsync(byte[] id,CancellationToken token) => throw new NotSupportedException();
    }

    private static async Task CheckEdition(PublishedBook edition)
    {
        using var director=new SoundDirector();
        using var wire=new Transport(_=>throw new Exception("Baseline must stay local."));
        using var library=new OpenSoundLibrary(wire,atmosphereDiscovery:false);
        int total=0,eligible=0,local=0,quiet=0,needsTake=0;
        var fixtureTake=new SoundPart(0,0,new string('d',64),.8,1,0,0,1,1,"neutral");
        var fixtureUrl=SoundClip.PlaybackUrl(fixtureTake.RecordingId);
        foreach (var scene in edition.Book.Scenes.Where(s=>s.ViewpointId=="source-narrator"))
        foreach (var cue in scene.PassageSounds ?? [])
        {
            if (cue.Cue!="custom" || cue.Design is null) continue;
            var words=scene.Passage.Substring(cue.Start,cue.Length);
            var key=$"custom:{cue.Start}";
            var frame=new SoundFrame(scene.Location,scene.Title,words,null,[],[],[],null,false)
                { Anchors=[new(key,"custom",0,words,cue.Design)] };
            var plan=await SoundPlayback.BaselineAsync(frame,director,library,default);
            total++;
            var lookup=LibraryCue.ForDesign(cue.Design.Description,cue.Design.Mode,cue.Design.Search);
            if (cue.Design.Description=="ceramic clink" && words.Contains("hand flat on the stone"))
            {
                Check.That(!plan.CanResolveRecordings && plan.Layers.All(l=>l.Key!=key),
                    "a hand resting on stone cannot produce a ceramic clink");
                quiet++;
            }
            else if (plan.CanResolveRecordings)
            {
                Check.That(lookup!=null,"only validated search terms can leave the local catalogue");
                eligible++;
            }
            else if (plan.Layers.Any(l=>l.Key==key && l.Files.Length>0)) local++;
            else
            {
                // Open-vocabulary descriptions need not be safe search terms.
                // A fixture take tests the placement path, not live coverage.
                Check.That(lookup==null && SoundDirector.ObjectClip(cue.Design.Description)==null,
                    $"unresolved local or searchable cue in chapter {scene.Chapter}: {cue.Design.Description}");
                var placed=frame with { Prepared=new Dictionary<string,SoundPerformance>
                    { [key]=new(scene.Id,key,[fixtureTake]) } };
                var baseline=await SoundPlayback.BaselineAsync(placed,director,library,default);
                var audible=SoundPerformances.Apply(baseline,placed,_=>null);
                var layer=audible.Layers.SingleOrDefault(l=>l.Key==key);
                Check.That(!audible.CanResolveRecordings && layer?.Word==0 && (cue.Design.Mode=="continuous"
                    ? layer is { Kind:"background", Repeat:"loop", Files:[var file] } && file==fixtureUrl
                    : layer is { Kind:"effect", Repeat:"once", Performance:[var part] } && part.File==fixtureUrl),
                    $"prepared custom cue in chapter {scene.Chapter} plays its assigned take at the cited word");
                needsTake++;
            }
        }
        Check.That(total>0 && wire.Searches.Count==0 && wire.Downloads==0,"edition baseline stays offline");
        Console.WriteLine($"{edition.Book.Title} isolated custom cues: {total} total, {eligible} lookup eligible, " +
            $"{local} local only, {needsTake} verified with fixture takes, {quiet} intentionally silent.");
    }

    private static async Task CheckAtmospheresAsync()
    {
        using var director=new SoundDirector();
        using var wire=new Transport(uri=>
        {
            if (uri.Host=="cdn.freesound.org")
                return Audio(uri.AbsolutePath.EndsWith("/97_9-hq.mp3") ? "atmolibrary-1.mp3" : "doorknock-1.mp3");
            Check.That(uri.Host=="api.openverse.org" && Terms(uri)=="quiet library room tone","fixed atmospheric terms only");
            return Json(new {results=new[]
            {
                Hit(91,"Quiet library room tone",5000),Hit(92,"Quiet library room tone",181000),
                Hit(93,"Quiet library conversation",68000),Hit(94,"Restaurant room tone",68000),
                Hit(95,"Quiet library room tone with speech",68000),Hit(96,"Library room tone truncated",94000),
                Hit(97,"Library room tone",68000)
            }});
        });
        using var offline=new OpenSoundLibrary(wire,enabled:false);
        SoundFrame Frame(string where,string? baseline="room") =>
            new(where,"Opening","She waited by the door.",null,[],[],[],baseline,false){Daypart="afternoon"};
        Task<SoundPlaylist> Mix(SoundFrame frame) => SoundPlayback.BaselineAsync(frame,director,offline,default);
        async Task Batch(int number,params (SoundFrame Frame,string Id)[] cases)
        {
            foreach (var (frame,id) in cases)
            {
                var plan=await Mix(frame);
                Check.That(plan.Layers.Any(l=>l.Atmosphere && l.Repeat=="loop" && l.Files.Length>0 &&
                    l.Files.All(f=>f.StartsWith("/sound-library/atmo"+id+"-") &&
                        SoundPlayback.BundledFiles.Contains(Path.GetFileName(f)))),
                    $"expected {id} in {frame.Location}, got {string.Join(",",plan.Layers.SelectMany(l=>l.Files))}");
                Check.That(SoundPlayback.BundledFiles.Contains("atmo"+id+"-1.mp3") &&
                    SoundPlayback.BundledFiles.Contains("atmo"+id+"-2.mp3"),"both local arrangements available");
            }
            Console.WriteLine($"Passed atmosphere batch {number}: {string.Join(", ",cases.Select(item=>item.Id))}.");
        }
        await Batch(1,(Frame("Mansion"),"manor"),(Frame("Bedroom"),"bedroom"),(Frame("Library"),"library"),
            (Frame("Marble corridor"),"marblehall"),(Frame("Kitchen"),"kitchen"));
        await Batch(2,(Frame("Bedroom","rain") with {Anchors=[new("rain","rain",4,"light rain on the window")]},"pane"),
            (Frame("House","rain") with {Anchors=[new("rain","rain",4,"heavy rain on the roof")]},"roof"),
            (Frame("Quay","rain") with {EnvironmentKind="storm",EnvironmentAmbient="rain"},"squall"),
            (Frame("Beach","coast"),"shoreline"),(Frame("Garden",null),"garden"));
        await Batch(3,(Frame("Hotel lobby"),"hotellobby"),(Frame("Restaurant"),"restaurant"),
            (Frame("Examination room","ventilation"),"examination"),(Frame("Hospital corridor"),"hospitalhall"),
            (Frame("Clothing boutique"),"boutique"));
        await Batch(4,(Frame("Moving car","road"),"carinterior"),(Frame("Residential street","road"),"residential"),
            (Frame("Elevator"),"liftcar"),(Frame("City street","road") with {Daypart="night"},"nightcity"),
            (Frame("Underground vault"),"underground"));
        var empty=await Mix(Frame("Deserted restaurant"));
        var quiet=await Mix(Frame("Garden","silence"));
        var night=await Mix(Frame("Garden",null) with {Daypart="night"});
        var supplied=await SoundPlayback.BaselineAsync(Frame("Bedroom"),director,offline,default,
            key=>key=="room" ? "chapter-1-room.mp3" : null);
        Check.That(empty.Layers.All(l=>l.Files.All(f=>!f.Contains("restaurant"))) && quiet.Layers.Count==0 &&
            night.Layers.Single().Files is ["/sound-library/atmogarden-2.mp3"] &&
            supplied.Layers.Single().Files is ["chapter-1-room.mp3"] && wire.Searches.Count==0,
            "empty spaces, edition overrides, night wildlife and silence take priority");
        var move=await Mix(Frame("Library") with {Changes=[new(7,Room:"tile"){Setting="kitchen"}]});
        Check.That(move.Layers.Single().Switches is [{Word:7,Files:["/sound-library/atmokitchen-1.mp3",_]}],
            "room change takes effect at its word");
        var dir=Directory.CreateTempSubdirectory("numa-atmospheres-");
        try
        {
            var frame=Frame("Library");
            using (var online=new OpenSoundLibrary(wire,commons:false,atmosphereCache:dir.FullName))
            {
                var plan=await SoundPlayback.BaselineAsync(frame,director,online,default,resolveRecordings:true);
                Check.That(plan.Layers.Single() is {Files:["/sound-library/freesound-97.mp3"],
                    FallbackFiles:["/sound-library/atmolibrary-1.mp3",_]} && wire.Downloads==2,
                    $"filter short, unrelated and vocal tracks and reject a truncated long recording. " +
                    $"Downloads {wire.Downloads}, files {string.Join(",",plan.Layers.SelectMany(l=>l.Files))}");
            }
            using var next=new OpenSoundLibrary(wire,commons:false,atmosphereCache:dir.FullName);
            Check.That((await next.FindAsync(new("quiet library room tone","atmosphere"),default)).SequenceEqual([97L])
                && wire.Searches.Count==1 && next.Credits().Single().DurationMs==68000,"restart reuses vetted audio and credits");
        }
        finally { dir.Delete(true); }
    }

    private static object Hit(int id,string title,int duration=780) => new
    {
        title,creator="field",source="freesound",provider="freesound",license="cc0",license_version="1.0",
        license_url="https://creativecommons.org/publicdomain/zero/1.0/",duration,filetype="wav",
        filesize=920000,mature=false,url=$"https://cdn.freesound.org/previews/0/{id}_9-hq.mp3",
        foreign_landing_url=$"https://freesound.org/people/field/sounds/{id}/"
    };

    private static object Page(int id,string license="cc0",string host="upload.wikimedia.org",string? filename=null,
        double duration=1.474,string description="Door knocked three times",string title="Door knocker.ogg",string restriction="")
    {
        var name=title.Replace(' ','_');
        return new {pageid=id,ns=6,title="File:"+title,imagerepository="local",videoinfo=new[] {new
        {
            size=15032,mediatype="AUDIO",mime="application/ogg",duration,
            descriptionurl="https://commons.wikimedia.org/wiki/File:"+name,
            derivatives=new[] {new {src=$"https://{host}/wikipedia/commons/transcoded/7/7c/{name}/{filename??name}.mp3",
                type="audio/mpeg",transcodekey="mp3"}},
            extmetadata=new {License=new {value=license},LicenseShortName=new {value="CC0"},
                LicenseUrl=new {value="http://creativecommons.org/publicdomain/zero/1.0/deed.en"},
                Artist=new {value="<a>Field &amp; Sound</a>"},ImageDescription=new {value=description},
                Restrictions=new {value=restriction}}
        }}};
    }

    private static string Terms(Uri uri) => Uri.UnescapeDataString(uri.Query.Split('=').Last());
    // Commons extmetadata keys are case-sensitive, including License and Artist.
    private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK)
        { Content=JsonContent.Create(body,options:JsonSerializerOptions.Default) };
    private static HttpResponseMessage Audio(string name="doorknock-1.mp3")
    {
        var content=new StreamContent(SoundPlayback.OpenBundled(name)!);
        content.Headers.ContentType=new("audio/mpeg");
        return new(HttpStatusCode.OK){Content=content};
    }
    private sealed class Transport(Func<Uri,HttpResponseMessage> respond) : HttpMessageHandler,IHttpClientFactory
    {
        public readonly List<string> Searches=[];
        public int Downloads { get; private set; }
        public HttpClient CreateClient(string name) => new(this,false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var uri=request.RequestUri!;
            if (uri.Host is "api.openverse.org" or "commons.wikimedia.org") Searches.Add(Terms(uri));
            else Downloads++;
            return Task.FromResult(respond(uri));
        }
    }
}
