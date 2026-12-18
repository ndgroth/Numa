using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using StbImageWriteSharp;

namespace Numa.Checks;

internal static class CinematicReadingChecks
{
    private const string Early = "Iris wore a blue coat. The brass clock stood on the ledge. An alarm sounded.";
    private const string Later = "A year later Iris had silver curls and a green coat. The alcove had a new arch.";

    private static BookEdition Edition(int version=12,string entrance=Early,string ambience="room",string mood="warm",
        int wind=-1) => new()
    {
        FormatVersion=version, Id="alcove", Edition="1.0", Title="The alcove", Author="Writer", Cover="cover.png",
        Description="A clock in a hollow.", StartScene="first",
        NarrativeStyle=new() { Perspective="Third person", Tense="Past", Tone="Quiet" }, IncidentalPolicy=new(),
        Characters=[new() { Id="iris",Name="Iris" }],
        Scenes=[
            new() { Id="first", ViewpointId="iris", ViewpointName="Iris", Title="The clock", Chapter=1,
                Location="Alcove", PlaceId="alcove", Passage=entrance, Surfaces=["ledge"], Ambience=ambience,
                InitialPlacements=[new("clock","clock","ledge")],
                PassageSounds=wind<0 ? null : [new(wind,"wind whistled".Length,"wind")],
                Media=new() { Music=new("discovery",mood,.28),
                    Sounds=wind<0 ? [] : [new(wind,"wind",new(-.62,8,"glass"),new(.45,4,"glass"))] },
                Actions=[new() { Id="next", Label="Wait", Passage="A year passed.", To="second" }] },
            new() { Id="second", ViewpointId="iris", ViewpointName="Iris", Title="The arch", Chapter=2,
                Location="Archway", PlaceId="alcove", Passage=Later, Media=new() { Music=new("discovery","wistful",.2) },
                Actions=[new() { Id="finish", Label="Leave", Passage="The clock stopped.", To="end" }] },
            new() { Id="end", ViewpointId="iris", ViewpointName="Iris", Title="End", Location="Outside", Chapter=2, Passage="Done.", Ending=true }
        ]
    };

    public static async Task RunAsync()
    {
        Check.Throws<BookValidationException>(()=>Edition(11).Validate(),"musical direction requires version 12");
        var book = Edition();
        var edition = new PublishedBook(book,new WorldGuide(),"media",new Dictionary<string,string>());
        var opening = PreviewNavigation.Open(edition,edition.StartReading(null));
        var page = SoundFrame.FromReading(edition,opening,0,4);
        var laterPage = SoundFrame.FromReading(edition,opening,4,10);
        var urgent = SoundFrame.FromReading(edition,opening);
        var later = await PreviewNavigation.AdvanceAsync(edition,opening,"next",null,()=>null);
        var settled = SoundFrame.FromReading(edition,later);
        Check.That(page.Music is { Mood:"warm", Tension:.28 } && laterPage.Music?.Motif == page.Music.Motif &&
            SoundDirector.Local(laterPage).Ambient == "room" && urgent.Music is { Mood:"urgent", Tension:>.8 } &&
            settled.Music is { Mood:"wistful" } && settled.Music.Motif == page.Music.Motif &&
            settled.Music.Colour != page.Music.Colour && SoundFrame.FromReading(edition,opening,100,101).Music is null,
            "only the visible words affect tension, while the motif follows the theme across locations");
        using var director = new SoundDirector();
        using var library = new OpenSoundLibrary(null!);
        var planned = await SoundPlayback.ForPageAsync(page,true,director,
            ()=>throw new InvalidOperationException("Speculative media contacted a provider."),library,default);
        Check.That(planned.Music == page.Music && !JsonSerializer.Serialize(planned).Contains("discovery"),
            "a local page plan reveals no theme identifier and needs no provider");
        await CheckScoreAndAcousticsAsync(page,settled,director,library);
        await CheckAcousticPagesAsync(director,library);
        var root = Directory.CreateTempSubdirectory("numa-art-continuity-");
        try { await CheckArt(root.FullName,book); }
        finally { root.Delete(true); }
        Console.WriteLine("Passed page-scoped music, local preparation and source-checked illustration continuity.");
    }

    internal static async Task CheckAcousticPagesAsync(SoundDirector director,OpenSoundLibrary library)
    {
        const string entrance = "In the kitchen the wind whistled. She stepped into the hall. " +
            "“I went into the bedroom.” She remembered she was in the bathroom. " +
            "She opened the window. She waited. An alarm sounded. Silence fell. She walked into the garden.";
        var book = Edition(entrance:entrance,wind:entrance.IndexOf("wind",StringComparison.Ordinal));
        var edition = new PublishedBook(book,new WorldGuide(),"media",new Dictionary<string,string>());
        var run = PreviewNavigation.Open(edition,edition.StartReading(null));
        int WordsBefore(string line) => entrance[..entrance.IndexOf(line,StringComparison.Ordinal)]
            .Split(' ',StringSplitOptions.RemoveEmptyEntries).Length;
        var hush = WordsBefore("Silence fell");
        var opening = SoundFrame.FromReading(edition,run,0,6);
        var quote = SoundFrame.FromReading(edition,run,6,WordsBefore("bedroom"));
        var wait = SoundFrame.FromReading(edition,run,WordsBefore("She waited"),WordsBefore("An alarm"));
        var alarm = SoundFrame.FromReading(edition,run,WordsBefore("An alarm"),hush+2);
        var garden = SoundFrame.FromReading(edition,run,hush+2,100);
        var plan = await SoundPlayback.BaselineAsync(wait,director,library,default);
        Check.That(opening.Changes is [{ Word:2,Room:"tile" }] &&
            quote.Changes.All(c=>c.Room!="soft") && wait.Changes is [{ Word:-1,Room:"hall",WindowOpen:true }] &&
            wait.Music?.Mood=="warm" && plan.Acoustics=="hall" &&
            plan.Layers.Single(l=>l.Key=="wind") is { Word:null, Space.From.Pan:.45, Space.To:null } &&
            alarm.Music is { Mood:"urgent",LeadMood:"warm" } &&
            alarm.Changes.Any(c=>c.Urgent==true && c.Word==hush-2) && alarm.Changes.Any(c=>c.Hush==true) &&
            garden.Continuing.Count==0 && garden.Changes[0].Hush==true && garden.Changes[^1].Room=="open",
            "room and movement follow actual words, preserve audible positions and ignore memories and quoted travel");
        const string pause = "Voices murmured behind the closed door. She checked the alarm clock. " +
            "If the alarm sounded she would leave.";
        var lobby = new PublishedBook(Edition(entrance:pause),new WorldGuide(),"media",new Dictionary<string,string>());
        var lobbyRun = PreviewNavigation.Open(lobby,lobby.StartReading(null));
        var next = SoundFrame.FromReading(lobby,lobbyRun,6,100);
        var nextMix = await SoundPlayback.BaselineAsync(next,director,library,default);
        Check.That(nextMix.Music?.Mood=="warm" && nextMix.Layers.Single(l=>l.Key=="murmur").Space?.From.Material=="wood",
            "carry inferred screening without treating clock descriptions or imagined alarms as danger");

        const string threshold = "Rain fell. She stepped under the covered porch. She stepped into the hall. " +
            "She pulled the front door shut. She imagined the front door swung open. " +
            "She waited. She opened the front door. She stepped outside.";
        var house = new PublishedBook(Edition(entrance:threshold,ambience:"silence"),new WorldGuide(),"media",new Dictionary<string,string>());
        var visit = PreviewNavigation.Open(house,house.StartReading(null));
        int At(string phrase) => threshold[..threshold.IndexOf(phrase,StringComparison.Ordinal)]
            .Split(' ',StringSplitOptions.RemoveEmptyEntries).Length;
        var approach = SoundFrame.FromReading(house,visit,0,At("She waited"));
        var inside = SoundFrame.FromReading(house,visit,At("She waited"),At("She opened"));
        var leaving = SoundFrame.FromReading(house,visit,At("She opened"),100);
        var outdoorPlan = await SoundPlayback.BaselineAsync(approach,director,library,default);
        var shelteredPlan = await SoundPlayback.BaselineAsync(inside,director,library,default);
        Check.That(approach.Changes.Select(c=>c.Room).OfType<string>().SequenceEqual(["shelter","hall"]) &&
            approach.Changes.Where(c=>c.ExteriorDoorOpen.HasValue).Select(c=>c.ExteriorDoorOpen).SequenceEqual([false]) &&
            inside.Changes is [{ Word:-1,Room:"hall",ExteriorDoorOpen:false }] &&
            leaving.Changes.Skip(1).Select(c=>(c.Room,c.ExteriorDoorOpen)).SequenceEqual([(null,true),("open",null)]) &&
            outdoorPlan.Layers.Any(l=>l is { Key:"room",IndoorBed:true,Gain:<.5 }) &&
            shelteredPlan.Layers.Any(l=>l is { Key:"rain",Outdoors:true,Space.RoomBoundary:true,Space.From.Material:"wood" }),
            "covered entry, open ground and interior crossings retain exterior sound with the right aperture across screens");
    }

    private static async Task CheckScoreAndAcousticsAsync(SoundFrame page,SoundFrame settled,SoundDirector director,
        OpenSoundLibrary library)
    {
        SoundFrame Opening(string ambience)
        {
            var book = Edition(entrance:"Iris smiled. A witness laughed.",ambience:ambience,mood:"uneasy");
            var edition = new PublishedBook(book,new WorldGuide(),"media",new Dictionary<string,string>());
            return SoundFrame.FromReading(edition,PreviewNavigation.Open(edition,edition.StartReading(null)));
        }
        Check.That(Opening("room").Music is { Mood:"uneasy",Tension:.28,Variation:0 } &&
            Opening("silence").Music is null && settled.Music?.Variation is >=1 and <=16,
            "a smile preserves musical direction, silence rests and the resolved action colours the next phrase");

        Task<SoundPlaylist> Mix(SoundFrame frame) => SoundPlayback.BaselineAsync(frame,director,library,default);
        var hallway = page with { Location="Entrance hall", Passage="Voices murmured behind the closed door.",
            Baseline="room", Arrival=false, Outcome=null };
        var closed = await Mix(hallway);
        var open = await Mix(hallway with { Outcome="I opened the door." });
        var wish = await Mix(hallway with { Outcome="I wished I had opened the door." });
        var rain = page with { Location="Kitchen", Passage="Rain fell.", Baseline="rain",Arrival=false,Outcome=null };
        var outside = await Mix(rain with { Location="Garden" });
        var inside = await Mix(rain);
        var window = await Mix(rain with { Recent=["I opened the window."] });
        Check.That(closed.Acoustics=="hall" && closed.Layers.Single().Space?.From.Material=="wood" &&
            open.Layers.Single(l=>l.Key=="murmur").Space?.From.Material=="open" &&
            wish.Layers.Single(l=>l.Key=="murmur").Space?.From.Material=="wood" &&
            inside.Acoustics=="tile" && inside.Layers.Single().Space?.From.Material=="glass" &&
            window.Layers.Single().Space?.From.Material=="open" &&
            outside.Acoustics=="open" && outside.Layers.Single().Space is null,
            "rooms colour existing sources and only a committed opening changes their obstruction");
    }

    private static async Task CheckArt(string root,BookEdition book)
    {
        var edition = Directory.CreateDirectory(Path.Combine(root,"edition")).FullName;
        var editorial = Directory.CreateDirectory(Path.Combine(edition,"authoring")).FullName;
        var cache = Directory.CreateDirectory(Path.Combine(root,"cache")).FullName;
        var refs = Directory.CreateDirectory(Path.Combine(root,"approved-art")).FullName;
        var source = new ImportedBook("sample.pdf",new string('a',64),2,[
            new(1,"The clock",[new("p1",1,1,Early)]),new(2,"The arch",[new("p2",2,2,Later)])],[]);
        static void Save(string file,object data) => File.WriteAllBytes(file,JsonSerializer.SerializeToUtf8Bytes(data,JsonSerializerOptions.Web));
        Save(Path.Combine(edition,"book.json"),book);
        Save(Path.Combine(edition,"world.json"),new WorldGuide());
        Save(Path.Combine(editorial,"adaptation.json"),new { source.Sha256 });
        Save(Path.Combine(root,"source.json"),source);
        var image = EmptySheet();
        var portrait = Path.Combine(refs,"reference.jpg");
        File.WriteAllBytes(portrait,image);
        var hash = Convert.ToHexString(SHA256.HashData(image));
        static object Stage(string kind,string subject,int from,int to,string brief,StudioEvidence evidence) =>
            new { kind,subject,fromChapter=from,toChapter=to,brief,evidence=new[] { evidence } };
        var register = new
        {
            version=2, source.Sha256, direction="Watercolours.", cover="A brass clock.", characters=Array.Empty<object>(),
            stages=Array.Empty<object>(), states=new object[]
            {
                new { kind="identity",subject="iris",fromChapter=1,toChapter=2,brief="Preserve the approved proportions.",
                    evidence=new[]{new StudioEvidence("p1","Iris wore")},reference="reference.jpg",referenceSha256=hash },
                Stage("wardrobe","iris",1,1,"Blue coat.",new("p1","blue coat")),
                Stage("wardrobe","iris",2,2,"Green coat.",new("p2","green coat")),
                Stage("appearance","iris",2,2,"Silver curls.",new("p2","silver curls")),
                Stage("prop","clock",1,1,"Brass clock on a ledge.",new("p1","brass clock")),
                Stage("place","alcove",2,2,"The new arch.",new("p2","new arch"))
            }
        };
        var path = Path.Combine(root,"appearance.json");
        Save(path,register);
        var plan = StudioIllustrator.Plan(edition,cache);
        using var http = new HttpClient(new NoNetwork());
        var sheets = new CachedSheets(image);
        var illustrator = new StudioIllustrator(new OpenRouterImages(http,cache:sheets),new Settings(),
            new ConfigurationBuilder().Build());
        await illustrator.IllustratePackageAsync(edition,cache,null);
        var manifest = Path.Combine(editorial,"illustrations.json");
        JsonNode[] Reports() => JsonNode.Parse(File.ReadAllBytes(manifest))!["continuity"]!.AsArray()
            .Where(s=>s!["kind"]!.GetValue<string>()=="scene").OrderBy(s=>s!["chapter"]!.GetValue<int>()).Select(s=>s!).ToArray();
        var rendered = Reports();
        Check.That(sheets.Count==plan.Requests && rendered.Length==2 &&
            rendered[0]["sheetKey"]!.ToString()!=rendered[1]["sheetKey"]!.ToString() &&
            rendered.All(s=>s["references"]![0]!["sha256"]!.ToString()==hash && s["references"]![0]!["approved"]!.GetValue<bool>()) &&
            rendered[0].ToJsonString().Contains("blue coat") && rendered[0].ToJsonString().Contains("brass clock") &&
            !rendered[0].ToJsonString().Contains("green coat") && rendered[1].ToJsonString().Contains("silver curls") &&
            rendered[1].ToJsonString().Contains("new arch"),"dates, clothing, props, setting and stable identity enter separate generation receipts");
        var revision = JsonSerializer.SerializeToNode(register,JsonSerializerOptions.Web)!;
        revision["states"]![2]!["brief"]="A green coat with the collar raised.";
        Save(path,revision);
        await illustrator.IllustratePackageAsync(edition,cache,null);
        var updated = Reports();
        Check.That(rendered[0]["sheetKey"]!.ToString()==updated[0]["sheetKey"]!.ToString() &&
            rendered[1]["sheetKey"]!.ToString()!=updated[1]["sheetKey"]!.ToString(),
            "a visual correction invalidates only the affected stage's approval");
        var before = sheets.Count;
        revision["states"]![2]!["fromChapter"]=1;
        Save(path,revision);
        await Check.ThrowsAsync<InvalidDataException>(()=>illustrator.IllustratePackageAsync(edition,cache,null),
            "the opening may not adopt a future disclosure");
        Save(path,register);
        File.AppendAllText(portrait,"modified");
        await Check.ThrowsAsync<InvalidDataException>(()=>illustrator.IllustratePackageAsync(edition,cache,null),
            "the cast reference hash is checked before work starts");
        Check.That(sheets.Count==before,"failed evidence and identity checks stop before the image cache");
    }

    private static byte[] EmptySheet()
    {
        using var stream = new MemoryStream();
        new ImageWriter().WriteJpg(new byte[192*192*3],192,192,ColorComponents.RedGreenBlue,stream,90);
        return stream.ToArray();
    }

    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) =>
            throw new InvalidOperationException("No image requests permitted in the cache-only fixture.");
    }

    private sealed class CachedSheets(byte[] bytes) : IGeneratedImageCache
    {
        public int Count;
        public Task<CandidateImage> GetOrCreateImageAsync(byte[] hash,Func<CancellationToken,Task<CandidateImage>> create,CancellationToken token)
        {
            Interlocked.Increment(ref Count);
            return Task.FromResult(new CandidateImage(".jpg",bytes) { Reused=true });
        }
    }

    private sealed class Settings : IModelTaskSettings
    {
        public Task<ModelTaskSettings> GetAsync(StoryTask task,CancellationToken token=default) =>
            Task.FromResult(new ModelTaskSettings("fixture/image",null,"high"));
    }
}
