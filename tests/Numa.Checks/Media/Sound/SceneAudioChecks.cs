using System.Text.Json;
using System.Text.RegularExpressions;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SceneAudioChecks
{
    public static async Task RunAsync(PublishedBook book)
    {
        GeographicSoundChecks.Run();
        const string taps="The crop struck once. It struck again.";
        Check.That(SoundDirector.MergeSourceSounds(taps, [new(0,20,"crop"),new(9,11,"crop"),new(22,16,"crop")])
            .Count(c=>c.Cue=="crop")==2,"Two spans ending on the same impact must leave the later impact intact.");
        using var director = new SoundDirector();
        using var library = new OpenSoundLibrary(null!);
        var account = book.StartReading("as-source-narrator");
        var sources=book.Book.Scenes.Where(s=>s.ViewpointId=="source-narrator" && !s.Ending).ToArray();
        var swallows=sources.Where(s=>s.Passage.Contains("He swallowed twice",StringComparison.Ordinal)).ToArray();
        Check.That(swallows.Length>0,"The manuscript includes a repeated swallow.");
        // The current edition puts the full confrontation in one section.
        // Exercise both ways of reaching it from the previous section.
        var legacy=book.Book.FindScene("baseline-48") is not null;
        var target=legacy ? null : sources.Single(s=>s.Passage.Contains("a flat close sound",StringComparison.Ordinal)).Id;
        var previous=legacy ? book.Scene("baseline-48") :
            sources.Single(s=>s.Actions.Any(a=>a.To==target && ReadingControls.Continue(a)));
        var start=PreviewNavigation.Open(book,(legacy ? book.StartReading(null) : account) with {SceneId=previous.Id});
        var next=legacy ? "act-48" : previous.Actions.Single(a=>a.To==target && ReadingControls.Continue(a)).Id;
        var corrected = await PreviewNavigation.AdvanceAsync(book,start,next,null,()=>null);
        SavedRun alternate;
        if (legacy) alternate=await PreviewNavigation.AdvanceAsync(book,start,"observe-48",null,()=>null);
        else
        {
            var rejoin=(from scene in book.Book.Scenes
                        where scene.Chapter==previous.Chapter && scene.ViewpointId!="source-narrator"
                        from action in scene.Actions
                        where action.To==target && ReadingControls.Rejoin(action)
                        select (scene,action.Id)).First();
            var role=book.StartReading("as-"+rejoin.scene.ViewpointId) with { SceneId=rejoin.scene.Id };
            alternate=await PreviewNavigation.AdvanceAsync(book,PreviewNavigation.Open(book,role),rejoin.Id,null,()=>null);
        }

        SoundFrame Paragraph(SavedRun run,string phrase)
        {
            var text = run.Moments[^1].Text;
            var position = text.IndexOf(phrase,StringComparison.Ordinal);
            Check.That(position>=0,$"source includes {phrase}");
            var before = text.LastIndexOf("\n\n",position,StringComparison.Ordinal);
            var after = text.IndexOf("\n\n",position+phrase.Length,StringComparison.Ordinal);
            var first=Regex.Matches(text[..Math.Max(0,before)],@"\S+").Count;
            var segments=SourceReading.Segments(book,run,PassageLayout.Current(book.Book,run));
            var part=segments.Skip(1).Count(s=>s.Blocks.Count>0 && s.Blocks[0].WordStart<=first);
            return SoundFrame.FromReading(book,run,first,Regex.Matches(text[..(after<0 ? text.Length : after)],@"\S+").Count,part);
        }

        async Task<SoundPlaylist> Play(SavedRun run,string phrase) =>
            await SoundPlayback.BaselineAsync(Paragraph(run,phrase),director,library,default);

        var clock = await Play(legacy ? start : corrected,"clock on her dressing table");
        var clockPlan=SoundEstimator.Preview(Paragraph(legacy ? start : corrected,"clock on her dressing table"),book,default);
        Check.That(clockPlan.Placements.Any(p=>p.Cue=="clock" && p.Repeat=="loop" &&
            p.Word==clock.Layers.Single(l=>l.Key=="clock").Word),"The mixer lost the published clock's word anchor.");
        var prior = await Play(corrected,"There’s something I need to tell you.");
        Check.That(clock.Layers.Single(l=>l.Key=="clock") is { Repeat:"loop", Word:not null } &&
            !prior.Layers.Any(l=>l.Key.StartsWith("whip:",StringComparison.Ordinal)),
            "the clock starts where heard and the confrontation does not preview the later impacts");
        foreach (var run in new[] { corrected,alternate })
        {
            var strokes = (await Play(run,"a flat close sound")).Layers
                .Where(l=>l.Key.StartsWith("whip:",StringComparison.Ordinal)).ToArray();
            var preview=SoundEstimator.Preview(Paragraph(run,"a flat close sound"),book,default);
            Check.That(preview.Placements.Where(p=>p.Cue=="whip" && p.Repeat=="once")
                .Select(p=>p.Word).SequenceEqual(strokes.Select(l=>l.Word)),
                "The estimate must match the three authorized one-shot placements on each route.");
            Check.That(strokes.Length==3 && strokes.All(l=>l is { Repeat:"once",Crisp:true,Word:not null }) &&
                strokes.Select(layer=>layer.Word).SequenceEqual(strokes.Select(layer=>layer.Word).Distinct().Order()),
                "the three separately described impacts produce three ordered, finite onsets on both choices");
            var heel = (await Play(run,"click of Karla’s heel")).Layers.Single(l=>l.Kind=="effect");
            Check.That(heel.Key.StartsWith("heeltap:",StringComparison.Ordinal) && heel.Word is not null &&
                heel.Files.All(file=>file.Contains("/heeltap-",StringComparison.Ordinal)),
                "one heel contact uses the heel take without a walking sequence");
        }

        const string imagined = "She remembered the keys rattling. She might turn on the faucet. He did not strike her with the whip. “The clock ticked,” she said.";
        Check.That(SoundDirector.MergeSourceSounds(imagined).Count==0,"quotes, memories and unrealized actions contribute no sound");
        var setting = new SoundFrame("Workshop","Late afternoon",
            "The washer hummed. Water ran from the tap. The glass clinked. She laughed. Thunder rolled in the distance. The crop struck the leather cushion.",
            null,[],[],[],"room",false);
        var mix = await SoundPlayback.BaselineAsync(setting,director,library,default);
        foreach (var cue in new[] { "washer","faucet","glass","femalelaugh","thunderroll","crop" })
            Check.That(mix.Layers.Any(l=>l.Key.Split(':')[0]==cue && l.Files.Length>0),$"the bundling and detector agree on {cue}");
        foreach (var (phrase,cue) in new[]
        {
            ("ice dropping into the bin in the refrigerator","icebin"),
            ("heard water begin to run in the pipes","pipes"),
            ("sound of the refrigerator","refrigerator"),
            ("hear the hot-water pipes","pipes")
        })
        {
            var scenes=book.Book.Scenes.Where(s=>s.Passage.Contains(phrase,StringComparison.Ordinal)).ToArray();
            Check.That(scenes.Any(s=>s.ViewpointId=="source-narrator"),$"source includes {phrase}");
            foreach (var scene in scenes)
            {
                var viewpoint=book.StartReading(scene.ViewpointId is null ? null : "as-"+scene.ViewpointId);
                var run = PreviewNavigation.Open(book,viewpoint with { SceneId=scene.Id });
                var household = await Play(run,phrase);
                var layer = household.Layers.Single(l=>l.Key.Split(':')[0]==cue);
                Check.That(layer is { Kind:"effect",Repeat:"once",Word:not null,Gain:<=.55 } &&
                    layer.Files.Length>0 && layer.Files.All(f=>SoundPlayback.BundledFiles.Contains(Path.GetFileName(f))) &&
                    (cue!="icebin" || layer.Crisp && household.Layers.All(l=>!l.Key.StartsWith("refrigerator",StringComparison.Ordinal))),
                    $"chapter {scene.Chapter} on {scene.Id} stages only the audible household event at its words");
            }
        }
        const string silent = "She passed the refrigerator and inspected the hot-water pipes. He filled the ice bin. " +
            "She could not hear the hot-water pipes. She recalled the sound of the refrigerator. " +
            "He remembered ice dropping into the bin in the refrigerator. There was no sound of the refrigerator. " +
            "If water began to run through the pipes, he would leave. “The fridge hummed,” she said. " +
            "He heard the refrigerator door close. She imagined water running through the pipes.";
        Check.That(SoundDirector.MergeSourceSounds(silent,describeUnmatched:true)
            .All(s=>s.Cue is not ("icebin" or "pipes" or "refrigerator")),
            "mentions, memories, door movement and unrealised household sounds cannot start the appliances");
        const string physical = "She drew a deep breath. He swallowed twice. Mara breathed out. " +
            "His coat rustled. He lowered himself into the chair. Her footsteps stopped.";
        var physicalFrame = setting with { Passage=physical };
        string[] movements = ["inhale","swallow","sigh","fabric","chair","stepstop"];
        var foley = await SoundPlayback.BaselineAsync(physicalFrame,director,library,default);
        Check.That(movements.All(cue=>foley.Layers.Single(l=>l.Key==cue) is
            { Repeat:"once",Kind:"effect",Gain:<.5,Files.Length:2 }) &&
            foley.Layers.Single(l=>l.Key=="swallow").Pulses==2,
            "each physical detail is quiet and finite with two local takes, including a counted repeat");
        const string imaginedMovement = "She remembered he swallowed twice. The wind sighed in the trees. " +
            "If Mary took a deep breath she might not cry. “He sighed.” He swallowed his pride. " +
            "He sat in a chair with a coat on. She had never heard the footsteps stop.";
        Check.That(!SoundDirector.MergeSourceSounds(imaginedMovement).Any(c=>movements.Contains(c.Cue)) &&
            !(await SoundPlayback.BaselineAsync(physicalFrame with { AnchoredFoley=true },director,library,default))
                .Layers.Any(l=>movements.Contains(l.Key)),
            "quoted, figurative, unconfirmed and hypothetical movements are silent");
        foreach (var scene in swallows)
        {
            var swallowed=PreviewNavigation.Open(book,account with { SceneId=scene.Id });
            var gulp = (await Play(swallowed,"He swallowed twice")).Layers
                .Single(l=>l.Key.StartsWith("swallow:",StringComparison.Ordinal));
            Check.That(gulp is { Word:not null, Repeat:"once", Pulses:2 } &&
                gulp.Files.All(f=>SoundPlayback.BundledFiles.Contains(Path.GetFileName(f))),
                $"chapter {scene.Chapter} anchors a genuine double swallow to the spoken words");
        }
        var unknown = SoundDirector.MergeSourceSounds("They could hear the valve clattering.",describeUnmatched:true);
        Check.That(unknown.Single() is { Cue:"custom",Design.Search:"valve clattering" },
            "the offline review can derive a recording query from an audible source outside the bundled catalogue");
        Check.That(SoundDirector.MergeSourceSounds("She heard the bottom step upon which snow had fallen give a ringing creak.",
            describeUnmatched:true).All(s=>s.Design?.Search!="snow ringing"),
            "a nearby noun is not treated as the source of the sound when the sentence does not link them");

        await ImportAsync(director,library);
        Console.WriteLine("Passed separately staged impacts, single heels, physical ambience and open-vocabulary sound from a new import.");
    }

    private static async Task ImportAsync(SoundDirector director,OpenSoundLibrary library)
    {
        const string opening = "The apprentice sorted the bowls in the studio.";
        const string eventText = "The loose ceramic lid chattered against the glazed jar.";
        var source = new ImportedBook("kiln.pdf",new string('c',64),1,
            [new(1,"The kiln",[new("p1",1,1,opening),new("p2",1,1,eventText)])],[]);
        var draft = FullBookCompiler.CreateDraft(source,new("The kiln","Writer","",[]));
        var folder = Directory.CreateTempSubdirectory("numa-scene-audio-");
        try
        {
            var prepared = await FullBookAmbience.ApplyAsync(draft,new SoundAnalysisProbe(),Path.Combine(folder.FullName,"analysis"));
            var edition = Path.Combine(folder.FullName,"edition");
            EditionCompiler.Write(edition,"kiln","1.0.0","The kiln","Writer",prepared,source,[FullBookCompiler.BaselineId]);
            var published = new BookCatalog(edition).Current("kiln");
            var story = PreviewNavigation.Open(published,published.StartReading("as-source-narrator"));
            var length = Regex.Matches(opening,@"\S+").Count;
            var before = SoundFrame.FromReading(published,story,0,length);
            var after = SoundFrame.FromReading(published,story,length,length+Regex.Matches(eventText,@"\S+").Count);
            var plan = await SoundPlayback.BaselineAsync(after,director,library,default);
            Check.That(published.Book.FormatVersion==StorySound.DescribedFormat && before.Anchors.All(a=>a.Design is null) &&
                after.Anchors.Single(a=>a.Design is not null).Design?.Description=="a hollow ceramic lid rattling against a jar" &&
                plan.CanResolveRecordings && !plan.Layers.Any(l=>l.Key.StartsWith("custom:",StringComparison.Ordinal)),
                "a new imported sound outside the bundled vocabulary is saved at its exact passage and becomes eligible for recording lookup on its page");
        }
        finally { folder.Delete(true); }
    }

    private sealed class SoundAnalysisProbe : IStoryProvider
    {
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken cancellationToken=default)
        {
            using var request=JsonDocument.Parse(JsonSerializer.Serialize(input));
            var rows=request.RootElement.GetProperty("scenes").EnumerateArray().Select(scene =>
            {
                var id=scene.GetProperty("id").GetInt32();
                var excerpt=scene.GetProperty("passage").GetString();
                return excerpt is null ? new { id,cue="room",line="q1" } as object : new
                {
                    id,sounds=new[]{new { cue="custom",quote="The loose ceramic lid chattered against the glazed jar.",
                        design=new { description="a hollow ceramic lid rattling against a jar",mode="once",search="ceramic rattling",seconds=2 } }}
                };
            }).ToArray();
            using var response=JsonDocument.Parse(JsonSerializer.Serialize(new { scenes=rows }));
            return Task.FromResult<JsonElement?>(response.RootElement.Clone());
        }
    }
}
