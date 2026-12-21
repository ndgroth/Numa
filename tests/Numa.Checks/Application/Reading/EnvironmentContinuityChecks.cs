using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class EnvironmentContinuityChecks
{
    private sealed class Offline : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => throw new InvalidOperationException("Unexpected remote sound lookup.");
    }

    private const string Storm = "Thunder starts rolling and it begins to rain";
    private const string Line = "“The sky was clear.”";

    internal static async Task RunAsync(IReadingStore? database = null)
    {
        var root = Directory.CreateTempSubdirectory("numa-environment-");
        var store = database ?? new MemoryStore();
        var owner = "environment-" + Guid.NewGuid().ToString("N");
        var created = new List<Guid>();
        try
        {
            var book = Build();
            var assets = Directory.CreateDirectory(Path.Combine(root.FullName,"assets"));
            File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,book.Cover));
            await File.WriteAllBytesAsync(Path.Combine(root.FullName,"book.json"),JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(root.FullName,"world.json"),"""{"entries":[]}""");
            var catalog = new BookCatalog(root.FullName);
            var published = catalog.Current(book.Id);
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            using var library = new OpenSoundLibrary(new Offline());
            var (writer,menu) = ProviderStub.Services(http,false);
            ReaderLibrary Reader() => new(catalog,store,new TestIdentity(owner),writer,menu);
            async Task<IReadOnlyList<SoundLayer>> Sound(Guid id)
            {
                var current = (await store.GetAsync(owner,id)).Save;
                var frame = SoundFrame.FromReading(published,current);
                return (await SoundPlayback.PlanAsync(SoundDirector.Local(frame),library,default)).Layers;
            }
            var opening = await Reader().StartAsync(book.Id);
            created.Add(opening.Id);
            Check.That(opening.CanChangeEnvironment && opening.Environment == null &&
                (await Sound(opening.Id)).Any(c=>c.Key=="birds"),"the original reading opens with its own sounds");
            async Task<ReadingView> Set() => await Reader().ChangeEnvironmentAsync(opening.Id,0,Storm,opening.SubmissionId);
            var storm = await Set();
            var replay = await Set();
            Check.That(storm.Environment is { Kind:"storm",Revision:1 } && replay.Revision==1 &&
                replay.History.SequenceEqual(storm.History) && storm.Minute==opening.Minute &&
                storm.Inventory.SequenceEqual(opening.Inventory) && storm.KnownFacts.SequenceEqual(opening.KnownFacts),
                "environment commands are replayable without granting the viewpoint possessions, knowledge or time");
            await Check.ThrowsAsync<InvalidOperationException>(()=>Reader().CustomAsync(opening.Id,0,Storm,opening.SubmissionId),
                "a character prompt cannot claim a committed environment receipt");
            var onset = await Sound(opening.Id);
            Check.That(onset.Any(c=>c.Key=="rain" && c.Repeat=="loop") && onset.All(c=>c.Key!="birds") &&
                onset.Any(c=>c.Key=="thunder" && c.Immediate && c.Repeat=="random"),
                "the new weather replaces incompatible wildlife and starts intermittent thunder");
            var arrived = await Reader().ChooseAsync(storm.Id,storm.Revision,"enter");
            var after = await Reader().GetAsync(arrived.Id);
            var audio = await Sound(after.Id);
            Check.That(after.Environment == storm.Environment && after.Paragraphs.Any(p=>p.Contains("rain",StringComparison.OrdinalIgnoreCase)) &&
                after.Paragraphs.Any(p=>p.Contains("overcast")) &&
                after.Passage.Any(p=>p.Speaker=="Lin" && p.Text[..p.VoicedLength]==Line) &&
                audio.Any(c=>c is { Key:"rain", Outdoors:true, Space.RoomBoundary:true, Space.From.Material:"glass" }) &&
                audio.Any(c=>c.Key=="hearth") &&
                audio.Any(c=>c.Key=="door" || c.Key.StartsWith("door:action-", StringComparison.Ordinal) && c.Word != null) &&
                audio.Any(c=>c.Key=="thunder" && !c.Immediate),
                "on entering shelter the active condition changes the prose, preserves spoken words and blends local audio");
            var other = await Reader().ChooseAsync(after.Id,after.Revision,"follow");
            Check.That(other.Environment==storm.Environment && other.ViewpointName=="Lin" &&
                other.Paragraphs.Any(p=>p.Contains("wet path")) && other.Paragraphs.All(p=>!p.Contains("chirped")),
                "switching perspective keeps the current environment and adapts the new opening");
            var restored = await Reader().ChangeEnvironmentAsync(other.Id,other.Revision,"clear");
            Check.That(restored.Environment is null && (await Sound(restored.Id)).Any(c=>c.Key=="birds") &&
                (await Sound(restored.Id)).All(c=>c.Key is not ("rain" or "thunder")) &&
                restored.Passages[2].Value.SequenceEqual(arrived.Passage),
                "reset returns to the edition baseline while journal words and voice offsets stay fixed");
            foreach (var (index,active) in new[] { (0,false), (2,true), (4,false) })
            {
                var fork = await Reader().ForkAsync(restored.Id,index);
                created.Add(fork.Id);
                Check.That((fork.Environment!=null)==active,"fork restores the condition at the selected revision");
                if(!active)continue;
                string monitor;
                try
                {
                    await Reader().CustomAsync(fork.Id,fork.Revision,ReaderPlans.ShowFollowUps,fork.SubmissionId);
                    throw new InvalidDataException("Opening the list should not save a turn.");
                }
                catch(ClarificationNeeded q) { monitor=q.Options.Single(); }
                var wait=await Reader().CustomAsync(fork.Id,fork.Revision,monitor,fork.SubmissionId);
                var repeated=await Reader().CustomAsync(fork.Id,fork.Revision,monitor,fork.SubmissionId);
                var resumed=await Reader().GetAsync(fork.Id);
                Check.That(wait.Revision==fork.Revision+1 && repeated.Revision==wait.Revision &&
                    resumed.Minute==fork.Minute+5 && resumed.Environment==fork.Environment &&
                    resumed.Choices.All(c=>c.Label!=monitor) && resumed.KnownFacts.Any(f=>f.Contains("persisted through the pause")) &&
                    (await Reader().GetAsync(restored.Id)).Environment==null,
                    "monitoring on a fork survives reload and duplicate submission without changing the original");
            }
            Check.That(provider.Calls==0 && published.Scene("house").Passage.StartsWith("The sky was clear."),
                "local playback and environmental directions leave the published edition intact");
            if (database is null) await LayersAsync(library);
            Console.WriteLine($"Passed environment persistence, perspective changes, adaptive layers and reset using {store.GetType().Name}.");
        }
        finally
        {
            foreach (var id in created) await store.DeleteAsync(owner,id);
            root.Delete(true);
        }
    }

    private static async Task LayersAsync(OpenSoundLibrary library)
    {
        var frame = new SoundFrame("Waterside","A busy quay",
            "The wind whistled. Rain fell. The fire crackled. Water rushed past. The crowd murmured. Hoofbeats sounded. An engine hummed. Birds chirped.",
            "The door closed. Footsteps rang out. Glasses clinked. Paper rustled. Thunder rumbled.",[],[],[],null,false);
        var mix = await SoundPlayback.PlanAsync(SoundDirector.Local(frame),library,default);
        Check.That(mix.Layers.Count is >= 10 and <= SoundPlayback.MaximumLayers &&
            mix.Layers.Select(c=>c.Key).Distinct().Count()==mix.Layers.Count &&
            mix.Layers.All(c=>c.Files.Length>0 && c.Gain is >=.1 and <=1 && c.Key!="birds"),
            $"distinct, compatible quay sources: {string.Join(", ", mix.Layers.Select(c=>c.Key))}");
        var saturated = frame with
        {
            Anchors = Enumerable.Range(0, SoundPlayback.MaximumLayers + 2)
                .Select(i => new SoundAnchor($"door:{i}", "door", i, "The door closed.")).ToArray()
        };
        Check.That((await SoundPlayback.PlanAsync(SoundDirector.Local(saturated), library, default)).Layers.Count == SoundPlayback.MaximumLayers,
            "a saturated playlist stops at the reader's layer limit");
        var quiet = frame with { EnvironmentKind="quiet", EnvironmentAmbient="silence" };
        Check.That((await SoundPlayback.PlanAsync(SoundDirector.Local(quiet),library,default)).Layers.Count==0,
            "explicit silence fades the entire mix");
        var stopped = frame with { Passage="The engine hummed. Water rushed past.", Outcome="The engine stopped." };
        var heard = (await SoundPlayback.PlanAsync(SoundDirector.Local(stopped),library,default)).Layers;
        Check.That(heard.Any(l=>l.Key=="stream") && heard.All(l=>l.Key!="machine"),
            "a stopped source does not silence unrelated sounds");
        using var director = new SoundDirector();
        var oldWeather = frame with { Passage = "Rain fell. Birds chirped. Thunder rumbled.", Outcome = null,
            Anchors = [new("rain:20", "rain", 17, "Rain fell")], EnvironmentAmbient = "rain", EnvironmentKind = "rain" };
        async Task<IReadOnlyList<SoundLayer>> WeatherMix(string kind, string? bed) =>
            (await SoundPlayback.BaselineAsync(oldWeather with { EnvironmentKind = kind, EnvironmentAmbient = bed },
                director, library, default)).Layers;
        var rain = await WeatherMix("rain", "rain");
        var dryStorm = await WeatherMix("storm", null);
        var snow = await WeatherMix("snow", null);
        Check.That(rain is [{ Key: "rain", Word: null, Repeat: "loop" }] &&
            dryStorm.Any(l => l.Key == "thunder") && dryStorm.All(l => l.Key is not ("rain" or "birds")) &&
            snow.All(l => l.Key is not ("rain" or "thunder" or "thunderroll" or "birds")),
            "ongoing rain starts at page entry and incompatible passage weather stays silent");
        var online = new MixedSounds();
        var active = frame with { EnvironmentKind="storm",EnvironmentAmbient="rain" };
        var planned = await director.ChooseAsync(active,()=>online,default);
        var layered = (await SoundPlayback.PlanAsync(planned,library,default)).Layers;
        Check.That(layered.Any(l=>l.Key=="stream") && layered.Any(l=>l.Key=="rain") && layered.Any(l=>l.Key=="thunder") &&
            layered.All(l=>l.Key is not ("birds" or "machine" or "unlisted")),
            "model layers require evidence and cannot revive an incompatible sound or invent an asset");
        var passage = "Yesterday the sky was clear. The dry path stretched ahead.";
        var adapted = StoryEnvironment.Adapt(new Scene(),new(passage,[],[]),
            new("Rain","Rain continues.","It starts raining.","rain",null,1) { Kind="rain" });
        Check.That(adapted.Passage=="Yesterday the sky was clear. The wet path stretched ahead.",
            "the active weather affects current detail without changing memories");
    }

    private sealed class MixedSounds : IStoryProvider
    {
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken cancellationToken=default) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new
            {
                ambient="birds", effect="door", layers=new[]
                {
                    new { sound="stream", evidence="Water rushed past" },
                    new { sound="machine", evidence="A generator roared" },
                    new { sound="unlisted", evidence="The wind whistled" }
                }
            }));
    }

    private static BookEdition Build()
    {
        var house = "The sky was clear. The fire crackled. " + Line;
        return new()
        {
            Id="orchard",Edition="1.0",Title="The orchard",Description="A visit",Author="Writer",Cover="cover.png",StartScene="garden",
            Scenes=[
                new() { Id="garden", Title="Garden", Location="Orchard", ViewpointName="Bo",
                    Ambience="birds", Passage="Birds chirped in the branches.",
                    Actions=[new() { Id="enter", Label="Go inside", Passage="The door closed.", To="house" }] },
                new() { Id="house", Title="By the fire", Location="Hall", ViewpointName="Bo", Passage=house,
                    Ambience="hearth", People=[new() { Id="lin",Name="Lin" }],
                    Speech=[new(house.IndexOf(Line,StringComparison.Ordinal),Line.Length,"lin")],
                    Actions=[new() { Id="follow", Label="Follow Lin", Passage="A moment passed.", To="path" }] },
                new() { Id="path", Title="Outside", Location="Garden path", ViewpointId="lin", ViewpointName="Lin",
                    Passage="Birds chirped beside the dry path.", Ambience="birds",
                    Actions=[new() { Id="back", Label="Go back", Passage="Lin returned.", To="garden" }] }
            ]
        };
    }
}
