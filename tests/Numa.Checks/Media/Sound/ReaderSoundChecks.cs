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
        var nika = catalog.Current(Program.NikaId);
        // A free detour can continue in the same place. A source chapter with
        // intervention boundaries intentionally clips the intervening prose.
        // Exercise continuity independently of where a book first offers a choice.
        var edition = new BookCatalog(Program.Fixture("station")).Current("station-at-dawn");
        var state = edition.StartReading(null);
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
        await CheckWeatherAsync(director,library);
        await CheckRoofAndFanAsync(nika,director,library);
        await CheckWeatherPagesAsync(nika,director,library);
        await SoundBudgetChecks.RunAsync();
        await SoundDiscoveryChecks.RunAsync(frame);
        await SoundRepairChecks.RunAsync(nika);
        await RecordingSelectionChecks.RunAsync(nika);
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

    private static async Task CheckWeatherAsync(SoundDirector director, OpenSoundLibrary library)
    {
        var fixture = new BookCatalog(Program.Fixture("station")).Current("station-at-dawn");
        async Task<SoundLayer[]> Play(string? sky, string prose, int? start = null, int? end = null,
            string? baseline = null, PassageSound? once = null, int? soundBreak = null, SoundPerformance? performance = null)
        {
            var book = new BookEdition
            {
                Id="lookout", Title="Lookout", Edition="1.0", FormatVersion=StorySound.DescribedFormat, Author="Writer",
                Cover="cover.png", Description="On the lookout.", StartScene="pier", IncidentalPolicy=new(),
                NarrativeStyle=new() { Tense="Past", Perspective="First person", Tone="Quiet" },
                Scenes=[
                    new() { Id="pier", Location="Pier", Title="Arrival", Passage=prose, Ambience=baseline,
                        PassageSounds=once is null ? null : [once],
                        Actions=[new() { Id="leave", To="home", Label="Go home", Passage="I left." }] },
                    new() { Id="home", Location="Home", Title="Home", Passage="I was home.", Ending=true }
                ]
            };
            book.Validate();
            var edition = new PublishedBook(book,fixture.Guide,fixture.Digest,fixture.Assets) {
                Metadata = new()
                {
                    WeatherByScene = sky is null ? null : new Dictionary<string,WeatherOutlook> { ["pier"]=new(sky) },
                    WeatherSoundBreaks = soundBreak is int at
                        ? new Dictionary<string,IReadOnlyList<int>> { ["pier"]=[at] } : null
                }
            };
            var reading = PreviewNavigation.Open(edition,edition.StartReading(null));
            var frame = SoundFrame.FromReading(edition,reading,start,end);
            if (performance != null) frame = SoundPerformances.Prepare(frame, [performance]);
            var plan = await SoundPlayback.BaselineAsync(frame,director,library,default);
            return SoundPerformances.Apply(plan,frame,_ => null).Layers.ToArray();
        }

        const string crossing = "Rain beat the windows. The passengers waited. The cabin was sealed. Rain tapped the glass.";
        var devices = await Play(null, "She typed on the keyboard. The elevator chimed. Her phone rang. A jar shattered.");
        Check.That(devices.Where(layer=>layer.Kind=="effect").SelectMany(layer=>layer.Files)
            .Select(Path.GetFileName).ToHashSet().SetEquals(["recordedtyping-1.mp3","recordedtyping-2.mp3",
                "recordedliftchime-1.mp3","recordedphonering-1.mp3","recordedphonering-2.mp3","glassbreak-1.mp3"]) &&
            devices.All(layer=>layer is { Word:not null, Repeat:"once" }),
            "device and breakage cues resolve to separate timed local recordings without discovery");
        var ignored = await Play(null,"She imagined the phone rang. If a jar shattered she would know. “The elevator chimed,” he said.");
        Check.That(ignored.Length==0,"quoted, remembered and conditional events cannot start object effects");
        const string request = "I asked her to open the door.";
        Check.That((await Play(null,request,4,7)).Length == 0,
            "a page starting on the requested action retains the earlier evidence that it is only a request");
        const string refusal = "I knew she would not answer, then opened the door.";
        Check.That((await Play(null,refusal,7,10)) is [{ Word: 9, Repeat: "once" } door] &&
            door.Key.StartsWith("door:",StringComparison.Ordinal),
            "a completed action after a refusal plays only at its own words");
        const string contact = "Someone knocked on the door. She tapped the desk once.";
        var wood = await Play(null,contact,once:new(0,27,"door"));
        Check.That(wood.SelectMany(layer=>layer.Files).Select(Path.GetFileName).ToHashSet()
            .SetEquals(["recordeddoorknock-1.mp3","recordeddoorknock-2.mp3","tabletap-1.mp3"]) &&
            wood.All(layer=>layer is { Word:not null, Repeat:"once" }),
            "a knock and a tabletop tap sound once at their own words, with no hinge or heel noise");
        var arrival = await Play(null, "Three days later she knocked at Nell’s dressing room door.");
        Check.That(arrival.SelectMany(layer => layer.Files).Select(Path.GetFileName)
            .SequenceEqual(["recordeddoorknock-1.mp3","recordeddoorknock-2.mp3"]), "a named room owner does not mask a knock");
        foreach (var (line,wrong) in new[] {
            ("He indicated the chair.","chair"), ("He swallowed his words.","swallow"),
            ("The file kept both records.","paper"), ("The latch clicked.","snap"),
            ("He laughed once at himself.","laughter"),
            ("There was a stone step into the vault.","footsteps"),
            ("She slipped off her shoes.","heels"), ("His knees buckled.","stepstop"),
            ("His laugh was loud.","femalelaugh"), ("The bed creaked.","chair"),
            ("The headboard struck the wall.","door"), ("I put the phone down.","door"),
            ("I pressed the calculator keys.","keys"), ("She worked the keys with one hand.","keys")
        })
            Check.That(!(await Play(null,line,once:new(0,line.Length,wrong))).Any(l=>l.Key.Split(':')[0]==wrong),
                $"unsupported {wrong} cannot survive a contradictory passage");
        const string recalled = "She remembered his footsteps rang on the tiles.";
        const string possible = "He could change direction.";
        Check.That(!(await Play(null,recalled,3,8,once:new(19,14,"footsteps"))).Any(l=>l.Key.StartsWith("footsteps",StringComparison.Ordinal)) &&
            !(await Play(null,possible,once:new(9,16,"heels"))).Any(l=>l.Key.StartsWith("heels",StringComparison.Ordinal)) &&
            (await Play(null,"We could hear footsteps ringing.",once:new(14,17,"footsteps"))).Any(l=>l.Key.StartsWith("footsteps",StringComparison.Ordinal)),
            "reflow and old cue sheets cannot turn memories or possibilities into walking, while heard footsteps still play");
        const string solo = "Mira laughed. The guests laughed.";
        Check.That(SoundDirector.MergeSourceSounds(solo,[new(0,12,"laughter")],
            new HashSet<string> { "Mira" },describeUnmatched:true).Select(c=>c.Cue).SequenceEqual(["femalelaugh","laughter"]),
            "a known single speaker and an audible group use distinct recordings");
        const string utensil = "I set the fork down.";
        Check.That((await Play(null,utensil,once:new(2,17,"glass"))).SelectMany(l=>l.Files)
            .Select(Path.GetFileName).SequenceEqual(["recordedcutlery-1.mp3"]) &&
            (await Play(null,"The keys jingled on her belt.")).Any(l=>l.Key.StartsWith("keys:",StringComparison.Ordinal)),
            "cutlery replaces a mistaken glass cue and physical keys still jingle");
        const string taps = "One heel struck the rail. Her heel tapped.";
        var hallway = await Play(null,"We heard stiletto heels walking slowly across marble. Then hurried footsteps on carpet.");
        Check.That(hallway.Any(l=>l.Files[0].EndsWith("/stoneheels-1.mp3") && l.Variation?.MaxRate<1) &&
            hallway.Any(l=>l.Files[0].EndsWith("/softsteps-1.mp3") && l.Variation?.MinRate>1),
            "two audible sequences in the same room keep their own surface and cadence");
        var unseen = await Play(null,"One heel struck the hardwood floor.",0,3);
        const string gallery = "A distant heel tapped softly three times on wood. Nearby a heel tapped loudly on stone.";
        var galleryTaps = (await Play(null,gallery)).Where(l=>l.Key.StartsWith("heeltap:",StringComparison.Ordinal)).ToArray();
        Check.That(galleryTaps is [{ Pulses: 3, Word: 3 }, { Pulses: 0 }] &&
            galleryTaps[0].Files[0].EndsWith("/woodheeltap-1.mp3",StringComparison.Ordinal) &&
            galleryTaps[1].Files[0].EndsWith("/stoneheeltap-1.mp3",StringComparison.Ordinal) &&
            galleryTaps[0].Gain < galleryTaps[1].Gain && galleryTaps[0].Space?.From.Metres > (galleryTaps[1].Space?.From.Metres ?? 1),
            "two contacts of the same kind have independent surfaces, intensity, distance and timing");
        var partial = (await Play(null,gallery,0,4)).Single();
        Check.That(partial is { Word: 3, Pulses: 0 } && partial.Files[0].EndsWith("/heeltap-1.mp3",StringComparison.Ordinal),
            "the recording cannot anticipate a count or surface first visible on a later page");
        var tap = SoundDirector.MergeSourceSounds(gallery).First();
        var parts = Enumerable.Range(0,3).Select(i => new SoundPart(0,i*640,new string('d',64),.65,1,0,0,16,16,"wood")).ToArray();
        var prepared = new SoundPerformance("pier",$"{tap.Cue}:{tap.Start}:{tap.Length}",parts);
        Check.That((await Play(null,gallery,0,4,performance:prepared)).Single().Performance is null &&
            (await Play(null,gallery,performance:prepared)).First(l => l.Word == 3).Performance?.Length == 3,
            "a prepared sequence needs the same visible contact details as the local mix");
        Check.That((await Play(null,"Someone knocked three times on the wooden door.")) is [{ Pulses: 3, Repeat: "once" }],
            "a counted knock is a finite sequence of isolated contacts");
        var hardwood = await Play(null,"One heel struck the hardwood floor.");
        Check.That(unseen.Single(l=>l.Key.StartsWith("heeltap:")).Files[0].EndsWith("/heeltap-1.mp3") &&
            hardwood.Single(l=>l.Key.StartsWith("heeltap:")).Files[0].EndsWith("/woodheeltap-1.mp3"),
            "a surface on the next page cannot influence the current contact");
        var contacts = SoundDirector.MergeSourceSounds(taps,[new(0,24,"heeltap"),new(4,11,"heeltap")],
            describeUnmatched:true);
        Check.That(contacts.Count==2 && contacts.All(c=>c.Cue=="heeltap") &&
            contacts[0].Start==0 && contacts[1].Start==taps.LastIndexOf("heel",StringComparison.Ordinal),
            "two descriptions of one strike produce one tap, while a later tap keeps its own onset");
        const string wash = "The washer hummed. I waited. My train arrived that afternoon. I boarded.";
        Check.That((await Play(null,wash,3,5,"washer")).Any(l=>l.Key=="washer") &&
            !(await Play(null,wash,5,10,"washer")).Any(l=>l.Key=="washer") &&
            !(await Play(null,wash,10,12,"washer")).Any(l=>l.Key=="washer") &&
            !(await Play(null,"If we left the engine running, people would notice.",once:new(11,18,"machine")))
                .Any(l=>l.Key=="machine"),
            "a live appliance persists only within its scene and a conditional engine never starts");
        const string vacuum = "The motor hummed. She wound the cord. Her book lay open.";
        Check.That((await Play(null,vacuum,0,3,"machine")).Any(l=>l.Key=="machine") &&
            !(await Play(null,vacuum,7,11,"machine")).Any(l=>l.Key=="machine") &&
            !(await Play(null,"Traffic hummed. She stepped into the library. He was waiting.",7,10,"road")).Any(l=>l.Key=="road") &&
            !(await Play(null,"Voices murmured. The next morning she left.",5,7,"murmur")).Any(l=>l.Key=="murmur"),
            "an ended task, a room move and a time jump retire old local sources including whole-scene suggestions");
        var cut = crossing.IndexOf("The cabin", StringComparison.Ordinal);
        Check.That((await Play("rain", crossing, 4, 7, soundBreak: cut)).Any(l => l.Key == "rain") &&
            !(await Play("rain", crossing, 6, 11, soundBreak: cut)).Any(l => l.Key == "rain") &&
            !(await Play("rain", crossing, 7, 11, soundBreak: cut)).Any(l => l.Key == "rain") &&
            (await Play("rain", crossing, 11, 15, soundBreak: cut)).Any(l => l.Key == "rain" && l.Word == 12),
            "a sound break ends local rain, and a later cue can bring it back at its own word");
        const string sink = "I ran the tap. My hands warmed. The next time it rained she called. We talked.";
        Check.That((await Play(null,sink,0,4)).Any(l=>l.Key=="faucet") &&
            !(await Play(null,sink,4,14)).Any(l=>l.Key=="faucet") &&
            !(await Play(null,sink,14,16)).Any(l=>l.Key=="faucet"),
            "the faucet ends when the next scene starts, including on a page straddling a time jump");
        var mix = await Play("windy-rain","Birds chirped. A motor hummed.");
        Check.That(mix.Count(l => l.Key=="wind")==1 && mix.Count(l => l.Key=="rain")==1 &&
            mix.Any(l => l.Key=="machine") && mix.All(l => l.Key!="birds"),
            "wind and rain mask birds, preserve unrelated effects and use distinct recordings");
        Check.That(await Play("storm","The boat swung on its chain.") is [{Key:"thunderroll",Repeat:"random"}] &&
            (await Play("lightning","A flash lit the sky.")).Length == 0 &&
            (await Play("snow","Birds chirped.",baseline:"rain")).Length == 0,
            "a dry storm rolls without rain, silent lightning stays silent and snow clears stale cues");
        const string transition="We stood outside. Rain beat the windows. The rain stopped. I waited.";
        Check.That((await Play("rain",transition,0,3)).Length == 0 &&
            await Play("rain",transition,3,7) is [{ Key:"rain", Word:4 }] &&
            (await Play("rain",transition,10,12,baseline:"rain")).Length == 0,
            "a prepared rain onset waits for its word, and stopped rain stays off the next page");
        Check.That((await Play("light-rain","Rain fell, too thin to make a sound on the deck.")).Length == 0 &&
            (await Play("wind","The wind had dropped. A rope lay on the deck.",4,10,"wind")).Length == 0,
            "explicitly inaudible weather and ended wind override scene-level ambience");
        var afterStop = "It had stopped raining. " + string.Concat(Enumerable.Repeat("Another minute passed. ",500)) + "We left.";
        Check.That((await Play("rain",afterStop,3,4)).Length == 0 &&
            (await Play("rain",afterStop,1504,1506)).Length == 0 &&
            (await Play("rain","It was raining on the far side of the hills.",0,3)).Length == 0,
            "an isolated final word and a distant page do not restart stopped or remote rain");
        Check.That(!SoundDirector.SourceSoundCues("It had stopped raining. Yesterday rain fell. " +
            "It was raining on the far side of the lake. Tomorrow rain starts. Rain starts tomorrow.").Any() &&
            SoundDirector.SourceSoundCues("La pluie frappait les vitres. Le vent sifflait. Le tonnerre grondait.")
                .Select(s=>s.Cue).ToHashSet().SetEquals(["rain","wind","thunderroll"]),
            "sound cues omit ended, remote and forecast rain and recognize direct French evidence");
        const string onset = "Lightning flashed. Rain fell. Thunder rolled overhead. ";
        var storm = onset + string.Concat(Enumerable.Repeat("The crane swung. ", 600)) +
            "The ship waited. Thunder faded. The rain continued. The next morning we left.";
        var flash = await Play("storm", storm, 0, 2);
        var wet = await Play("storm", storm, 2, 4);
        var roll = await Play("storm", storm, 4, 7);
        var sustained = await Play("storm", storm, 1807, 1810);
        var easing = await Play("storm", storm, 1812, 1815);
        Check.That(flash.Length == 0 && wet is [{ Key:"rain", Word:3 }] &&
            roll.Any(l => l is { Key:"thunderroll", Word:6, Immediate:true, Repeat:"random" }) &&
            sustained.Any(l => l is { Key:"rain", Word:null, Repeat:"loop" }) &&
            sustained.Any(l => l is { Key:"thunderroll", Word:null, Immediate:false, Repeat:"random" }) &&
            easing is [{ Key:"rain" }] && (await Play("storm",storm,1815,1820)).Length == 0,
            "a flash precedes the rain and the first roll; sustained weather survives a long passage until a stop or a new day");
        Check.That((await Play(null,"Once they drove through a downpour. The pavement was dry.",5,10)).Length == 0 &&
            (await Play(null,"A single roll of thunder. We waited.",5,7)).Length == 0 &&
            (await Play(null,"Rain fell. Silence settled. We waited.",4,6)).Length == 0,
            "an excerpt cannot revive a distant memory, an isolated roll or a deliberately quiet scene");
        var brief = new PassageSound(0, "Thunder rumbled".Length, "thunderroll")
            { Design = new("a single distant roll", "once") };
        const string oneRoll = "Thunder rumbled. We waited.";
        Check.That(await Play("storm",oneRoll,0,2,once:brief) is [{ Key:"thunderroll", Repeat:"once",Word:1 }] &&
            (await Play("storm",oneRoll,2,4,once:brief)).Length == 0,
            "an authored one-off roll is heard at its anchor and cannot become storm ambience");
        const string jump = "Thunder rolled. At breakfast the next morning rain fell. We waited.";
        var across = await Play(null,jump,0,9);
        Check.That(across.Any(l=>l is {Key:"thunderroll", Word:1}) && across.Any(l=>l is {Key:"rain",Word:8}) &&
            await Play(null,jump,9,11) is [{Key:"rain",Word:null}],
            "a time jump within the same page leaves both onsets audible and only retains the later weather");
        const string returns = "Rain fell. The next time it rained the drops were inaudible. We waited. Rain beat the roof.";
        Check.That((await Play(null,returns,11,13)).Length == 0 && await Play(null,returns,13,17) is [{Key:"rain", Word:14}],
            "a later shower has its own onset after a quiet interval");
        foreach (var time in new[] { "Another day", "On another evening", "The next thing she knew it was morning",
            "At lunch the next day", "The following afternoon" })
        {
            var later = $"Rain fell. Thunder rolled. {time} we returned.";
            var count = later.Split(' ').Length;
            Check.That((await Play("storm",later,count-2,count)).Length == 0,
                $"rain and rolling thunder do not persist across '{time}'");
        }
        Console.WriteLine("Passed scene weather audio, word timing, rain, wind and thunder checks.");
    }

    private static async Task CheckWeatherPagesAsync(PublishedBook edition, SoundDirector director, OpenSoundLibrary library)
    {
        if (edition.Metadata.WeatherByScene is not { Count: > 0 } weather) return;
        var openings = edition.Book.Scenes.Where(s => s.ViewpointId == "source-narrator").ToArray();
        int checkedPages = 0;
        var issues = new List<string>();
        foreach (var scene in openings)
        {
            var cues = scene.PassageSounds?.Where(c => SoundDirector.IsWeatherCue(c.Cue)).ToArray() ?? [];
            var outlook = weather.GetValueOrDefault(scene.Id)?.Today;
            var stops = new[] { ("rain","The rain had stopped."), ("rain","the rain stopped while"),
                ("rain","It had stopped raining."), ("wind","the wind had dropped.") };
            if (cues.Length == 0 && !stops.Any(c => scene.Passage.Contains(c.Item2)) &&
                !scene.Passage.Contains("too thin to make a sound") && !scene.Passage.Contains("raining across the other side")) continue;
            var state = edition.StartReading("as-source-narrator") with { SceneId=scene.Id };
            var reading = PreviewNavigation.Open(edition,state);
            var text = reading.Moments[^1].Text;
            var segments = SourceReading.Segments(edition,reading,PassageLayout.Current(edition.Book,reading));
            int WordAt(int offset) => Regex.Matches(text[..offset],@"\S+").Count;
            int count = WordAt(text.Length);
            async Task<SoundLayer[]> At(int first, int end)
            {
                var part = segments.Skip(1).Count(s=>s.Blocks.Count>0 && s.Blocks[0].WordStart<=first);
                var frame = SoundFrame.FromReading(edition,reading,first,end,part);
                var mix = await SoundPlayback.BaselineAsync(frame,director,library,default);
                checkedPages++;
                return mix.Layers.Where(l => SoundDirector.IsWeatherCue(l.Key) && !l.Texture).ToArray();
            }
            // Some published weather annotations describe a stop, such as
            // "the rain stopped while he waited". They must never start a loop.
            var endings = SoundDirector.WeatherStops(scene.Passage);
            var started = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cue in cues.OrderBy(c=>c.Start))
            {
                var first = WordAt(cue.Start);
                var end = WordAt(cue.Start+cue.Length);
                bool Match(SoundLayer layer) => layer.Key.Split(':')[0]==cue.Cue;
                if (endings.Any(stop=>stop.Cue==cue.Cue && stop.Length>0 &&
                    stop.Start>=cue.Start && stop.Start+stop.Length<=cue.Start+cue.Length))
                {
                    Check.That(!(await At(first,end)).Any(Match),
                        $"Chapter {scene.Chapter} {cue.Cue} does not restart at a weather stop");
                    continue;
                }
                var firstCue = started.Add(cue.Cue);
                if (firstCue && first>0)
                    Check.That(!(await At(Math.Max(0,first-8),first)).Any(Match),
                        $"Chapter {scene.Chapter} {cue.Cue} waits for the source cue");
                var actual = await At(first,end);
                if (!actual.Any(l=>Match(l) && (!firstCue || l.Word==end-1) && l.Files.Length>0))
                    issues.Add($"Chapter {scene.Chapter} {cue.Cue} word {end-1} got {string.Join(",",actual.Select(l=>l.Key+":"+l.Word))}");
            }
            foreach (var (cue, phrase) in stops)
            {
                var at = text.IndexOf(phrase,StringComparison.Ordinal);
                if (at < 0 || outlook != cue) continue;
                var first = WordAt(at);
                if (first > 0) Check.That((await At(Math.Max(0,first-8),first)).Any(l=>l.Key==cue),
                    $"Chapter {scene.Chapter} {cue} is audible before the stop");
                var end = WordAt(at + phrase.Length);
                if (end < count)
                    Check.That((await At(end,Math.Min(count,end+10))).All(l=>l.Key!=cue) &&
                        (await At(count-8,count)).All(l=>l.Key!=cue), $"Chapter {scene.Chapter} {cue} stays stopped");
            }
            foreach (var phrase in new[] { "too thin to make a sound","raining across the other side" })
            {
                var at = text.IndexOf(phrase,StringComparison.Ordinal);
                if (at < 0) continue;
                var first = WordAt(at);
                Check.That((await At(Math.Max(0,first-8),Math.Min(count,first+15))).All(l=>l.Key!="rain"),
                    $"Chapter {scene.Chapter} rain outside hearing range stays silent");
            }
        }
        Check.That(issues.Count==0,string.Join("; ",issues));
        Console.WriteLine($"Passed {checkedPages} weather cue and stop pages in {edition.Book.Title} {edition.Book.Edition}.");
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
            "the Nika library passage separates the screened fan from roof rain and keeps later rain off the earlier page");
        Console.WriteLine("Passed Nika library roof and fan acoustic playtest.");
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
