using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class AdaptiveMediaChecks
{
    private sealed class Offline : IStoryProvider
    {
        public bool Enabled => false;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default) =>
            throw new InvalidOperationException("The offline media test contacted a provider.");
    }

    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-adaptive-media-");
        try
        {
            var assets = Directory.CreateDirectory(Path.Combine(root.FullName,"reviewed"));
            const string opening = "The engine hummed.";
            const string text = opening + " “Wait,” Iris whispered. “Stop!” Iris shouted. “Well,” Iris stammered. “Help,” Iris gasped.";
            var source = new ImportedBook("signal.pdf",new string('a',64),1,[new(1,"The signal",[new("p1",1,1,text)])],[]);
            var evidence = new StudioEvidence("p1",opening);
            var person = new CastProfile("iris","Iris",[],"A keeper.","Read the signal.","Attentive.",[evidence]);
            // Existing test bytes stand in for reviewed files. No illustration is generated.
            var fixture = Program.Fixture("station","assets","cover.png");
            var hash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(fixture)));
            var weather = new MediaCondition { Environment="rain" };
            ReviewedImage Review(string name,MediaCondition when,string? portrait = null)
            {
                File.Copy(fixture,Path.Combine(assets.FullName,name));
                return new(name,hash,["iris"],when,portrait);
            }
            var media = new SceneMedia
            {
                Images=[Review("original.png",new()),Review("rain.png",weather),
                    Review("face.png",new(),"iris"),Review("hood.png",weather,"iris")],
                Voices=[new("iris","strain",weather)],
                Sounds=[new(4,"machine",new(.55,8,"glass"),When:weather),
                    new(4,"machine",new(-.8,14,"wood"),new(.4,2))]
            };
            var scene = new AdaptedScene(1,1,"iris","The signal","Radio room",text,[],["Attentive."],[evidence],[],
                [new("Close the log","Iris put the log away.","",null,null,"","")])
            {
                PassageSounds=[new(4,14,"machine")], Speech=[new("iris","“Wait,”")], Media=media
            };
            var draft = new StudioDraft(new SettingProfile("Autumn","Radio room",["A paper log."],[],[evidence]),[person],[scene]);
            var soundCache = Path.Combine(root.FullName,"directions");
            draft = await FullBookAmbience.ApplyAsync(draft,new Offline(),soundCache);
            draft = await FullBookAmbience.ApplyAsync(draft,new Offline(),soundCache);
            Check.That(draft.Scenes.Single().PassageSounds!.Single(s=>s.Cue=="machine") is { Start:4, Length:14 },
                "repeating sound preparation keeps the reviewed anchor and removes an overlapping automatic guess");
            var path = Path.Combine(root.FullName,"edition");
            EditionCompiler.Write(path,"signal","1.0.0","The signal","A. Writer",draft,source,["iris"],approvedArtDirectory:assets.FullName);
            var catalog = new BookCatalog(path);
            var edition = catalog.Current("signal");
            var run = PreviewNavigation.Open(edition,edition.StartReading("as-iris"));
            var roles = PassageLayout.Current(edition.Book,run).Where(b=>b.Speaker != null).Select(PassageVoiceChecks.Directions).ToList();
            Check.That(edition.Book.FormatVersion == 11 && roles.Select(v=>v.Delivery).SequenceEqual(["whisper","shout","hesitate","strain"]) &&
                roles.Select(v=>v.Key).Distinct().Count()==1 && run.Moments[0].Image == "original.png" &&
                PassageLayout.AllowsArt(edition,run,"face.png",null,0) && !PassageLayout.AllowsArt(edition,run,"hood.png",null,0),
                "Studio compiles approved media and a single recognizable cast member can perform adjacent lines differently");
            using var library = new OpenSoundLibrary(null!);
            async Task<SoundPlaylist> Mix(SoundFrame frame) =>
                await SoundPlayback.PlanAsync(SoundDirector.Local(frame),library,default);
            var first = await Mix(SoundFrame.FromReading(edition,run));
            Check.That(first.Layers.Single(l=>l.Key=="machine").Space is { From.Pan:-.8, From.Material:"wood", To.Metres:2 } &&
                SoundFrame.FromReading(edition,run,0,1).Positions is null,
                "a spatial source enters with its passage evidence, never before");
            const string rain = "It begins to rain";
            var changed = await PreviewNavigation.AdvanceAsync(edition,run,null,rain,()=>null,environment:true);
            var later = await Mix(SoundFrame.FromReading(edition,changed));
            Check.That(changed.Moments[^1].Image=="rain.png" && later.Layers.Any(l=>l.Key=="machine" &&
                l.Space?.From is { Material:"glass", Metres:8, Pan:.55 }) &&
                PassageLayout.AllowsArt(edition,changed,"hood.png",null,0) && !PassageLayout.AllowsArt(edition,changed,"face.png",null,0) &&
                PassageLayout.AllowsArt(edition,changed,"face.png",0,0),
                "weather changes an existing source and both images without changing the historical portrait");
            var active = changed with { Moments=[changed.Moments[0],changed.Moments[^1] with
                { Text="“Stay.”",GeneratedSpeech=[new(0,7,"iris")] }] };
            var block = PassageLayout.Current(edition.Book,active).Single();
            Check.That(block.Portrait == "hood.png" && PassageVoiceChecks.Directions(block) is { Delivery:"strain" } performance &&
                performance.Key == roles[0].Key,"the same cast reacts to the current reading on newly spoken lines");
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer,menu) = ProviderStub.Services(http,false);
            var store = new MemoryStore();
            ReaderLibrary Reader() => new(catalog,store,new TestIdentity("media"),writer,menu);
            var start = await Reader().StartAsync("signal","as-iris");
            var wet = await Reader().ChangeEnvironmentAsync(start.Id,start.Revision,rain);
            var reloaded = await Reader().GetAsync(start.Id);
            var fork = await Reader().ForkAsync(start.Id,0);
            Check.That(start.ImageUrl!.EndsWith("original.png",StringComparison.Ordinal) &&
                wet.ImageUrl!.EndsWith("rain.png",StringComparison.Ordinal) && wet.ImageUrl==reloaded.ImageUrl &&
                reloaded.Portraits.Single().Url.EndsWith("hood.png",StringComparison.Ordinal) &&
                fork.Portraits.Single().Url.EndsWith("face.png",StringComparison.Ordinal) &&
                fork.ImageUrl!.EndsWith("original.png",StringComparison.Ordinal) && provider.Calls==0,
                "the reader, reload and independent forks select only the art reviewed for that moment, offline");
            var movement = await Mix(new("Quay","Pier","Footsteps echoed from the left to the right behind a stone wall.",null,[],[],[],null,false));
            Check.That(movement.Layers.Single().Space is { From.Pan:<0, To.Pan:>0, From.Material:"stone" },
                "an explicit moving source works in ordinary visible prose");
            CheckStates();
            await CheckAssetsAsync(path,catalog,store,Reader(),wet.Id,changed);
            await CheckInvalidAsync(path);
            Console.WriteLine("Passed supported emotional delivery, moving and screened sounds, reviewed images and media replay.");
        }
        finally { root.Delete(true); }
    }

    private static void CheckStates()
    {
        var dressed = new MediaCondition { Facts=["coat"] };
        var hurt = dressed with { Situations=new Dictionary<string,decimal> { ["mobility"]=2 } };
        var media = new SceneMedia { Images=[new("coat.png","",["iris"],dressed),new("brace.png","",["iris"],hurt)] };
        var scene = new Scene { Id="home",ViewpointId="iris",Image="original.png",Media=media };
        var state = new Reading { SceneId=scene.Id, Facts=["coat"] };
        var track = new SituationRecord("mobility",2,1,1,SituationCause.Action,"lift",scene.Id,["iris"]);
        Check.That(PassageLayout.Illustration(scene,state)=="coat.png" &&
            PassageLayout.Illustration(scene,state with { SituationHistory=[track] })=="brace.png" &&
            PassageLayout.Illustration(scene,state with { SituationHistory=[track with { KnownTo=["another"] }] })=="coat.png" &&
            PassageLayout.Illustration(scene,state with { SituationHistory=[track with { Value=3 }] }) is null,
            "clothing and physical changes compose exactly, an unobserved change stays private, and an unreviewed combination hides art");
    }

    private static async Task CheckInvalidAsync(string path)
    {
        var json = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(path,"book.json")))!;
        var world = await File.ReadAllBytesAsync(Path.Combine(path,"world.json"));
        void Invalid(Action<JsonNode,JsonNode> edit)
        {
            var data = json.DeepClone();
            var media = data["scenes"]!.AsArray().Single(s=>s!["media"] != null)!["media"]!;
            edit(data,media);
            Check.Throws<BookValidationException>(()=>StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),world),
                "invalid or undisclosed adaptive media is rejected during package loading");
        }
        Invalid((data,_)=>data["formatVersion"]=10);
        Invalid((_,m)=>m["sounds"]![0]!["from"]!["pan"]=2);
        Invalid((_,m)=>m["sounds"]![0]!["start"]=0);
        Invalid((_,m)=>m["voices"]![0]!["delivery"]="arbitrary instruction");
        Invalid((_,m)=>m["images"]![0]!["subjects"]![0]="another");
        Invalid((_,m)=>m["images"]![0]!["when"]!["facts"]=new JsonArray("undisclosed"));
        await File.AppendAllTextAsync(Path.Combine(path,"assets","hood.png"),"changed");
        Check.Throws<BookValidationException>(()=>new BookCatalog(path),"an altered image cannot replace a reviewed appearance");
    }
}
