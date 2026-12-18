using System.Text.Json;
using System.Text.RegularExpressions;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReaderSoundChecks
{
    internal static async Task RunAsync(BookCatalog catalog)
    {
        var edition = catalog.Current("gold-rush");
        var state = edition.StartReading(null);
        if (PovChoices.IsPicker(edition.Book,edition.Scene(state.SceneId)))
            state = edition.StartReading("as-source-narrator");
        var scene = edition.Scene(state.SceneId);
        var opening = new Moment(scene.Title, scene.Id, scene.Location, scene.Chapter, 0, [], scene.Passage, null, null, "authored",
            ViewpointId:scene.ViewpointId);
        var detour = new ReaderDetour("The millstream","The footbridge","Water rushed beneath the footbridge.",[]);
        var water = opening with { Location=detour.Location, Detour=detour, Text=detour.Passage, Request="a rejected request to hear thunder" };
        var first = SoundFrame.FromReading(edition,new SavedRun(state,edition.Digest,[opening,water],[]));
        Check.That(first.Scene==detour.Title && first.Location==detour.Location && first.Passage==detour.Passage &&
            SoundDirector.Local(first) is { Ambient:"stream",Effect:"silence" }, "a generated detour has its own sound setting");
        var paper = water with { Text="Paper rustled as the note came open.",Request="make an explosion" };
        var frame = SoundFrame.FromReading(edition,new SavedRun(state,edition.Digest,[opening,water,paper],[]));
        Check.That(SoundDirector.Local(frame) is { Ambient:"stream",Effect:"paper" } && !JsonSerializer.Serialize(frame).Contains("explosion"),
            "only the resolved action supplies its transient sound");
        var quiet = paper with { Text="Silence fell as the wheel stopped." };
        var unchanged = paper with { Text="She looked at her shoes." };
        var continued = SoundFrame.FromReading(edition,new SavedRun(state,edition.Digest,[opening,water,paper,quiet,unchanged],[]));
        Check.That(SoundDirector.Local(continued).Ambient=="silence","an earlier change to the same setting persists");
        var back=SoundFrame.FromReading(edition,new SavedRun(state,edition.Digest,[opening,water,paper,opening],[]));
        var original=SoundFrame.FromReading(edition,new SavedRun(state,edition.Digest,[opening],[]));
        Check.That(back.Recent.Length==0 && back.Passage==original.Passage && back.Location==original.Location,
            "returning to the book restores the same bounded sound context as its opening");
        var source = water with { Text = "Rain fell against the roof. The fire crackled in the hearth." };
        var page=SoundFrame.FromReading(edition,new SavedRun(state,edition.Digest,[opening,source],[]),5,11);
        Check.That(page.Passage=="The fire crackled in the hearth." && SoundDirector.Local(page).Ambient=="hearth",
            "a long source passage gets sound for its visible page");
        var mention = frame with { Passage="She remembered the fire crackled beside the mill.", Outcome="“The rain fell all day,” he said.", Recent=[], Anchors=[] };
        Check.That(SoundDirector.Local(mention)==new ReadingSound("silence","silence"),"memory and quoted dialogue do not create a physical sound");
        var coast = frame with { Passage="From the steps he could hear the sea.", Outcome="The keys clinked. The dark key made no sound.",
            Baseline=null, Recent=[], Anchors=[] };
        var keys = SoundDirector.Local(coast);
        Check.That(keys is { Ambient:"coast", Effect:"keys" },
            "a quiet object does not cancel a distinct sound heard in the same scene");
        using var director = new SoundDirector();
        var provider = new SoundProvider("{\"ambient\":\"silence\",\"effect\":\"silence\"}");
        Check.That(await director.ChooseAsync(frame,()=>provider,default)==new ReadingSound("silence","silence"),"the model can choose silence despite a local cue");
        await director.ChooseAsync(frame,()=>provider,default);
        Check.That(provider.Calls==1,"the resolved sound plan is reused");
        var bad = new SoundProvider("{\"ambient\":\"http://example.org/track\",\"effect\":\"paper\"}");
        using var library = new OpenSoundLibrary(null!);
        var fallback=await director.ChooseAsync(first,()=>bad,default);
        var expected=await SoundPlayback.PlanAsync(SoundDirector.Local(first),library,default);
        Check.That(JsonSerializer.Serialize(await SoundPlayback.PlanAsync(fallback,library,default))==JsonSerializer.Serialize(expected),
            "unlicensed or unknown suggestions fall back to the same trusted recordings and timing");
        var ended=first with {AtRest=true};
        Check.That(await director.ChooseAsync(ended,()=>throw new InvalidOperationException(),default)==new ReadingSound("silence","silence"),
            "endings are quiet without contacting a model");
        async Task<SoundLayer> Birdsong(string evidence)
        {
            var ambience = new SoundFrame("Garden","Outside",evidence,null,[],[],[],null,false)
                { Anchors = [new("birds","birds",0,evidence)] };
            return (await SoundPlayback.BaselineAsync(ambience,director,library,default)).Layers.Single(l=>l.Key=="birds");
        }
        var close = await Birdsong("Birds chirped in quick succession.");
        var sparse = await Birdsong("Faint birdsong continued with long gaps.");
        Check.That(close is { Repeat:"random", Variation: { MinGap:2, MaxGap:9, MinRate:<1, MaxRate:>1 } } &&
            sparse is { Repeat:"random", Variation: { MinGap:12, MaxGap:40 } } && sparse.Gain < close.Gain,
            "recurring sources vary their pitch and level and follow the audible cadence of the passage");
        await CinematicReadingChecks.CheckAcousticPagesAsync(director,library);
        await CheckRoofAndFanAsync(edition,director,library);
        await SoundDiscoveryChecks.RunAsync(frame);
        var baseline = new SoundPlaylist([],[])
        {
            Layers = Enumerable.Range(1,5).Select(i => new SoundLayer($"bed-{i}",[$"/sound-library/wind-{i}.mp3"],"background","loop",.5,true)).ToArray()
        };
        var detailed = new SoundPlaylist([],[])
        {
            Layers = [baseline.Layers[0] with { Files=["/sound-library/generated-test.mp3"] }]
        };
        var combined = SoundPlayback.AddEnrichment(baseline,detailed);
        Check.That(combined.Layers.Take(5).SequenceEqual(baseline.Layers) && combined.Layers.Last().Key=="bed-1:generated",
            "a generated texture joins five bundled layers without replacing a compatible bed");
        var assets=typeof(SoundDirector).Assembly.GetManifestResourceNames();
        Check.That(StorySound.Ambiences.Concat(StorySound.Effects).Where(k=>k!="silence")
            .All(k=>assets.Any(a=>a.StartsWith("Numa.Sound."+k+"-",StringComparison.Ordinal) && a.EndsWith(".mp3",StringComparison.Ordinal))),
            "every sound vocabulary item maps to bundled audio");
        Console.WriteLine("Passed reading sound cues for custom actions, generated locations, pagination, persistent changes and silence.");
    }

    private static async Task CheckRoofAndFanAsync(PublishedBook edition,SoundDirector director,OpenSoundLibrary library)
    {
        const string fan = "A fan labored behind a removable panel.";
        const string rain = "Water was beating down on the flat roof";
        var libraryScene = edition.Book.Scenes.FirstOrDefault(scene=>scene.ViewpointId=="source-narrator" &&
            scene.Passage.Contains(fan,StringComparison.Ordinal) && scene.Passage.Contains(rain,StringComparison.Ordinal));
        if (libraryScene is null) return;
        var state = edition.StartReading("as-source-narrator") with { SceneId=libraryScene.Id };
        var reading = PreviewNavigation.Open(edition,state);
        var text = reading.Moments[^1].Text;
        int WordAt(string phrase) => Regex.Matches(text[..text.IndexOf(phrase,StringComparison.Ordinal)],@"\S+").Count;
        var first = SoundFrame.FromReading(edition,reading,WordAt(fan),WordAt(rain));
        var next = SoundFrame.FromReading(edition,reading,WordAt(rain),WordAt(rain)+20);
        var nearFan = await SoundPlayback.BaselineAsync(first,director,library,default);
        var nearRoof = await SoundPlayback.BaselineAsync(next,director,library,default);
        Check.That(nearFan.Layers.Any(l=>l is { Key:"ventilation",Repeat:"loop",Space.From.Material:"panel" }) &&
            !nearFan.Layers.Any(l=>l.Key=="rain") && nearRoof.Layers.Any(l=>l is { Key:"rain",Space.From.Material:"roof" }),
            "the Gold Rush library passage separates the screened fan from roof rain and keeps later rain off the earlier page");
        Console.WriteLine("Passed Gold Rush library roof and fan acoustic playtest.");
    }

    private sealed class SoundProvider(string json):IStoryProvider
    {
        public bool Enabled => true;
        public int Calls {get; private set;}
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken cancellationToken=default)
        {
            Calls++;
            using var doc=JsonDocument.Parse(json);
            return Task.FromResult<JsonElement?>(doc.RootElement.Clone());
        }
    }
}
