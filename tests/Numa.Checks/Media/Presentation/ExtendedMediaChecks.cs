using System.Security.Cryptography;
using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ExtendedMediaChecks
{
    private sealed class Offline : IHttpClientFactory,IStoryProvider
    {
        public bool Enabled=>false;
        public HttpClient CreateClient(string name)=>throw new InvalidOperationException("Unexpected remote sound lookup.");
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken cancel=default) =>
            throw new InvalidOperationException("Unexpected generation request.");
    }

    private static async Task<BookCatalog> PackageAsync(DirectoryInfo folder)
    {
        // Each reviewed slot uses the existing test PNG. Here we verify the
        // selected asset and its digest, never the subject of an illustration.
        var fixture=Program.Fixture("station","assets","cover.png");
        var hash=Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(fixture)));
        var assets=folder.CreateSubdirectory("assets");
        File.Copy(fixture,Path.Combine(assets.FullName,"cover.png"));
        Scene Make(bool outside)
        {
            var id=outside ? "garden" : "hall";
            var images=new List<ReviewedImage>();
            foreach (var weather in new[]{"clear","rain","storm"})
            foreach (var slot in new[]{"portrait","plate"})
            {
                var file=$"{id}-{weather}-{slot}.png";
                File.Copy(fixture,Path.Combine(assets.FullName,file));
                images.Add(new(file,hash,["protagonist"],new(){ Environment=weather=="clear" ? null : weather },
                    slot=="portrait" ? "protagonist" : null));
            }
            return new()
            {
                Id=id,Location=outside ? "Garden" : "Hall",Title=id,ViewpointName="Iris",
                Passage=outside ? "Birds chirped in the branches." : "The fire crackled.",
                Ambience=outside ? "birds" : "hearth",
                Media=new() { Images=images,Music=new("home","still",.22) },
                Actions=[
                    new() { Id="move",Label=outside ? "Go inside" : "Return to the garden",
                        Passage="The door closed.",To=outside ? "hall" : "garden" },
                    new() { Id="start",Label="Start the motor",Passage="The motor hummed." },
                    new() { Id="stop",Label="Stop the motor",Passage="The motor stopped." },
                    new() { Id="open",Label="Open the window",Passage="I opened the window." },
                    new() { Id="close",Label="Close the window",Passage="I closed the window." },
                    new() { Id="clock",Label="Listen to the clock",Passage="The clock ticked." },
                    new() { Id="pause",Label="Look at the shelves",Passage="I counted two shelves above the table." },
                    new() { Id="finish",Label="Go home",Passage="I walked home.",To="home" }
                ]
            };
        }
        var book=new BookEdition
        {
            Id="seasons",Title="Seasons",FormatVersion=12,Description="In the garden.",Edition="1.0",Author="Writer",
            Cover="cover.png",StartScene="garden",IncidentalPolicy=new(),
            NarrativeStyle=new(){ Tense="Past",Perspective="First person",Tone="Quiet" },
            Scenes=[Make(true),Make(false),new(){Id="home",Title="Home",Location="Home",Ending=true,Passage="I was home."}]
        };
        await File.WriteAllBytesAsync(Path.Combine(folder.FullName,"book.json"),JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
        await File.WriteAllTextAsync(Path.Combine(folder.FullName,"world.json"),"""{"entries":[]}""");
        return new BookCatalog(folder.FullName);
    }

    internal static async Task RunAsync()
    {
        var folder=Directory.CreateTempSubdirectory("numa-seasons-");
        try
        {
            const string owner="media-continuity";
            var catalog=await PackageAsync(folder);
            var edition=catalog.Current("seasons");
            var store=new MemoryStore();
            var offline=new Offline();
            using var library=new OpenSoundLibrary(offline);
            using var director=new SoundDirector();
            var reader=new ReaderLibrary(catalog,store,new TestIdentity(owner),new(offline),new(offline));
            var clips=new HashSet<string>();
            var checks=new HashSet<(string,string?)>();
            int? motif=null;
            async Task<string> Verify(ReadingView view)
            {
                var save=(await store.GetAsync(owner,view.Id)).Save;
                var scene=edition.Scene(save.State.SceneId);
                var frame=SoundFrame.FromReading(edition,save);
                var sound=await SoundPlayback.ForPageAsync(frame,true,director,()=>offline,library,default);
                var layers=sound.Layers;
                var weather=view.Environment?.Kind;
                checks.Add((scene.Id,weather));
                Check.That(layers.Count<=SoundPlayback.MaximumLayers && layers.DistinctBy(l=>l.Key).Count()==layers.Count &&
                    layers.All(l=>l.Files.Length>0),"bounded unique sources on every saved turn");
                foreach (var name in layers.SelectMany(l=>l.Files).Select(f=>Path.GetFileName(f)).Where(clips.Add))
                {
                    using var audio=SoundPlayback.OpenBundled(name);
                    Check.That(audio is { Length:>0 } && audio.ReadByte()>=0,"each chosen clip exists in the packaged sound library");
                }
                motif??=sound.Music?.Motif;
                if (weather=="quiet") Check.That(sound.Music==null && layers.Count==0,"explicit quiet suppresses score and effects");
                else
                {
                    Check.That(sound.Music?.Motif==motif && motif!=null,"same musical motif persists between locations");
                    if (scene.Id=="hall") Check.That(layers.Any(l=>l.Key=="hearth"),"the indoor fire survives compatible weather changes");
                    if (weather is "storm" or "rain")
                        Check.That(layers.Any(l=>l is { Key:"rain", Repeat:"loop", Outdoors:true } &&
                            (scene.Id=="hall" ? l.Space is { RoomBoundary:true, From: { Material:"glass", Metres:>=3 } } :
                                l.Space?.From.Material is null or "open")) &&
                            layers.All(l=>l.Key!="birds"),"active rain suppresses birds and softens indoors");
                    if (weather=="storm")
                        Check.That(sound.Music!.Tension>=.64 && layers.Any(l=>l.Key=="thunder" && l.Repeat=="random" &&
                            l.Immediate==frame.EnvironmentChange),"only storm onset starts thunder immediately");
                    else Check.That(layers.All(l=>l.Key!="thunder"),"no thunder after leaving a storm");
                    if (weather==null && scene.Id=="garden")
                        Check.That(layers.Any(l=>l.Key=="birds") && layers.All(l=>l.Key!="rain"),"clear garden returns to birdsong");
                }
                var appearance=weather is null or "quiet" ? "clear" : weather;
                string? Selected(string role)=>appearance=="fog" ? null : $"{scene.Id}-{appearance}-{role}.png";
                var plate=Selected("plate");
                var face=Selected("portrait");
                Check.That(PassageLayout.CurrentIllustration(edition,save)==plate && Path.GetFileName(view.ImageUrl)==plate &&
                    Path.GetFileName(view.Portraits.SingleOrDefault()?.Url)==face,"only the reviewed pair for the current weather and place is selected");
                foreach (var asset in edition.Book.ReviewedImages())
                {
                    bool allowed=asset.File==plate || asset.File==face;
                    Check.That(PassageLayout.AllowsArt(edition,save,asset.File,null,0)==allowed,"stale image cannot leak into this branch");
                    if (allowed)
                        Check.That(await edition.AssetBytesAsync(asset.File,(_,_,_,_)=>throw new InvalidOperationException(),default)
                            is { Length:>0 },"serve hash-verified packaged art");
                }
                return JsonSerializer.Serialize(new{plate,face,sound});
            }

            var opening=await reader.StartAsync(edition.Book.Id);
            var dry=await Verify(opening);
            var onset=await reader.ChangeEnvironmentAsync(opening.Id,0,"Thunder starts rolling and it begins to rain");
            var wet=await Verify(onset);
            var original=await reader.CustomAsync(onset.Id,onset.Revision,"I go inside.");
            await Verify(original);
            var stormFork=await reader.ForkAsync(original.Id,1);
            var clearFork=await reader.ForkAsync(original.Id,0);
            Check.That(await Verify(stormFork)==wet && await Verify(clearFork)==dry,"journal forks restore the exact original audiovisual plans");

            // A weather-adapted observation used to mute the restored garden
            // even after a reset, until enough newer turns displaced it.
            stormFork=await reader.CustomAsync(stormFork.Id,stormFork.Revision,"What do I notice?");
            Check.That(stormFork.Paragraphs.Any(p=>p.Contains("birds fell silent",StringComparison.Ordinal)),
                "the observation describes the current conditions");
            stormFork=await reader.ChangeEnvironmentAsync(stormFork.Id,stormFork.Revision,"clear");
            await Verify(stormFork);
            stormFork=await reader.CustomAsync(stormFork.Id,stormFork.Revision,"wait 1 minute");
            await Verify(stormFork);

            clearFork=await reader.CustomAsync(clearFork.Id,clearFork.Revision,"I start the motor.");
            clearFork=await reader.ChangeEnvironmentAsync(clearFork.Id,clearFork.Revision,"It begins to rain.");
            async Task<bool> Humming()
            {
                var saved=(await store.GetAsync(owner,clearFork.Id)).Save;
                var plan=await SoundPlayback.PlanAsync(SoundDirector.Local(SoundFrame.FromReading(edition,saved)),library,default);
                return plan.Layers.Any(l=>l.Key=="machine");
            }
            Check.That(await Humming(),"a compatible independent source survives a change of weather");
            clearFork=await reader.CustomAsync(clearFork.Id,clearFork.Revision,"I stop the motor.");
            clearFork=await reader.ChangeEnvironmentAsync(clearFork.Id,clearFork.Revision,"clear");
            Check.That(!await Humming(),"a reset cannot restart a stopped independent sound");

            var study = await reader.ForkAsync(original.Id, original.History.Count - 1);
            async Task Act(string command) =>
                study = await reader.CustomAsync(study.Id,study.Revision,command,study.SubmissionId);
            async Task CheckRoom(string material, bool motor)
            {
                var saved = (await store.GetAsync(owner,study.Id)).Save;
                foreach (var frame in new[] { SoundFrame.FromReading(edition, saved), SoundFrame.FromReading(edition, saved, 0, 3) })
                {
                    var plan = await SoundPlayback.BaselineAsync(frame,director,library,default);
                    Check.That(plan.Layers.Single(l => l.Key == "rain").Space?.From.Material == material &&
                        plan.Layers.Any(l => l.Key == "machine") == motor && plan.Layers.Any(l => l.Key == "clock") &&
                        !JsonSerializer.Serialize(frame).Contains("I opened the window.",StringComparison.Ordinal),
                        "independent activity and window state survive intervening turns and paging without forwarding old prose");
                }
            }
            await Act("Open the window");
            await Act("Start the motor");
            await Act("Listen to the clock");
            for (int i = 0; i < 6; i++) await Act("Look at the shelves");
            await CheckRoom("open", true);
            await Act("Close the window");
            await Act("Stop the motor");
            for (int i = 0; i < 6; i++) await Act("Look at the shelves");
            await CheckRoom("glass", false);
            await Act("Return to the garden");
            await Act("Go inside");
            var returned = SoundFrame.FromReading(edition, (await store.GetAsync(owner,study.Id)).Save);
            var returnedPlan = await SoundPlayback.BaselineAsync(returned,director,library,default);
            Check.That(returnedPlan.Layers.All(l => l.Key is not ("clock" or "machine")),
                "re-entering the same location starts a fresh history of local sounds");

            var receipts=new Dictionary<Guid,string>();
            foreach (var (index,branch) in new[]{original,stormFork,clearFork}.Index())
            {
                var random=new Random(710+index);
                var view=branch;
                for (int i=0;i<80;i++)
                {
                    // Draw another free request from the current state at each decision.
                    var next=random.Next(10);
                    if (next<4)
                    {
                        var targets=new (string? Kind,string Input)[]{("quiet","Silence falls."),("storm","Le tonnerre gronde et il commence à pleuvoir."),
                            ("rain","It begins to rain."),("fog","A thick fog rolls in."),(null,"clear")};
                        var choice=targets.Where(t=>t.Kind!=view.Environment?.Kind).ElementAt(random.Next(targets.Length-1));
                        view=await reader.ChangeEnvironmentAsync(view.Id,view.Revision,choice.Input);
                        Check.That(view.Environment?.Kind==choice.Kind,"the media follows the requested environment");
                    }
                    else
                    {
                        var text=next<7 ? view.Location=="Garden" ? "I go inside." : "I return to the garden." :
                            next==7 ? "What do I notice?" : $"wait {random.Next(1,21)} minutes";
                        view=await reader.CustomAsync(view.Id,view.Revision,text);
                    }
                    receipts[view.Id]=await Verify(view);
                }
            }
            foreach (var (id,plan) in receipts)
                Check.That(await Verify(await reader.GetAsync(id))==plan,"continuing a different fork leaves the earlier playlist and art intact");
            Check.That(checks.Count==10 && clips.Count>=4,"both locations exercise all weather states and bundled recordings");
            Console.WriteLine($"Passed 240 seeded free-form media turns on three branches and verified {clips.Count} bundled clips across {checks.Count} settings.");
        }
        finally { folder.Delete(true); }
    }
}
