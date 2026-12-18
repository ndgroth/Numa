using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class FullBookAmbienceChecks
{
    internal static async Task RunAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"numa-sound-decisions-{Guid.NewGuid():N}");
        try
        {
            static AdaptedScene Scene(int order,string passage,string? authored=null) => new(order,1,"observer","The yard","Courtyard",passage,
                [],["Attentive."],[new StudioEvidence("p1",passage)],[],[]) { Ambience=authored, SourceContext=passage };
            var authored=Scene(1,"Rain fell on the roof.","silence");
            var quiet=Scene(2,"They waited by the door.");
            var rain=Scene(3,"Rain pattered against the shutters.");
            var draft=new StudioDraft(new SettingProfile("Autumn","House",[],[],[]),[],[authored,quiet,rain,quiet with {Order=4}]);
            var provider=new DirectorProbe();
            var result=await FullBookAmbience.ApplyAsync(draft,provider,path,null);
            Check.That(result.Scenes.Select(s=>s.Ambience).SequenceEqual(["silence","silence","rain","silence"]),
                "authored silence persists and an ungrounded model cue falls back to the source");
            Check.That(provider.Calls==3 && File.ReadLines(Path.Combine(path,"scene-assignments.jsonl")).Count()==4,
                "duplicate contexts share a decision, with a bounded second pass for the chapter");
            var again=await FullBookAmbience.ApplyAsync(draft,provider,path,null);
            Check.That(provider.Calls==3 && again.Scenes.Select(s=>s.Ambience).SequenceEqual(result.Scenes.Select(s=>s.Ambience)),
                "verified ambience checkpoints survive a new compile without a model call");
            await CheckPassageSoundAsync(path,provider);
            await CheckDefaultBookSoundAsync(path,provider);
            Console.WriteLine("Passed automatic chapter sound review, passage pagination, quiet, provider fallback and cache reuse.");
        }
        finally { if(Directory.Exists(path))Directory.Delete(path,true); }
    }

    private static async Task CheckDefaultBookSoundAsync(string path,DirectorProbe provider)
    {
        const string room = "Ada waited inside the library and counted the stamps.";
        const string quiet = "Ada held her breath. She waited in utter stillness.";
        const string bridge = "Ada crossed the bridge. The ivy stirred over the stones.";
        const string later = "The drawer slid out.";
        var longPassage = string.Concat(Enumerable.Repeat("She went over the inventory a second time. ",44)) + later;
        var source = new ImportedBook("notebook.pdf",new string('b',64),4,[
            new(1,"Stamps",[new("c1",1,1,room)]),
            new(2,"Waiting",[new("c2",2,2,quiet)]),
            new(3,"The bridge",[new("c3",3,3,bridge)]),
            new(4,"The inventory",[new("c4",4,4,longPassage)])],[]);
        var draft = FullBookCompiler.CreateDraft(source,new("The inventory","A. Writer","",[]));
        var completed = await FullBookAmbience.ApplyAsync(draft,provider,Path.Combine(path,"whole-book"));
        var chapters = completed.Scenes.Where(s=>s.Viewpoint==FullBookCompiler.BaselineId).ToDictionary(s=>s.Chapter);
        Check.That(chapters[1].PassageSounds?.Single().Cue=="room" &&
            chapters[2] is { Ambience:"silence", PassageSounds:null } &&
            chapters[3].PassageSounds?.Single().Cue=="wind" &&
            chapters[4].PassageSounds?.Single() is { Cue:"drawer", Start:>1400 },
            "an ordinary full import prepares context, deliberate quiet, a reviewed gap and a late effect");

        var folder = Path.Combine(path,"whole-book-edition");
        EditionCompiler.Write(folder,"inventory","1.0.0","The inventory","A. Writer",completed,source,[FullBookCompiler.BaselineId]);
        var published = new BookCatalog(folder).Current("inventory");
        var canonical = published.Book.Scenes.Where(s=>s.ViewpointId==FullBookCompiler.BaselineId && !s.Ending).ToArray();
        Check.That(canonical.Length==4 && canonical[3].Passage==longPassage && canonical[3].PassageSounds?.Single().Cue=="drawer",
            "automatic upload sound cues are retained alongside the complete original text");

        var fallback = await FullBookAmbience.ApplyAsync(draft,new UnavailableProvider(),Path.Combine(path,"provider-down"));
        var local = fallback.Scenes.Where(s=>s.Viewpoint==FullBookCompiler.BaselineId).ToDictionary(s=>s.Chapter);
        Check.That(local[1].PassageSounds?.Single().Cue=="room" && local[2].PassageSounds is null &&
            local[4].PassageSounds?.Single().Cue=="drawer",
            "recognizable effects and grounded room tone remain available when the sound provider fails");
    }

    private sealed class UnavailableProvider : IStoryProvider
    {
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken cancellationToken=default) =>
            throw new HttpRequestException("The sound provider is unavailable.");
    }

    private static async Task CheckPassageSoundAsync(string path,DirectorProbe provider)
    {
        const string first = "Ada slid the first leaf free.";
        const string last = "Ada freed the last leaf with a whisper. The gutters hissed below the sill.";
        const string dialogue = "“The door banged in the wind,” she said.";
        var intervening = string.Concat(Enumerable.Repeat("She studied the marks by the margin. ",45));
        var text = first + "\n\n" + dialogue + " " + intervening + "\n\n" + last;
        var source = new ImportedBook("notebook.pdf",new string('a',64),1,[new(1,"The notebook",[new("p1",1,1,text)])],[]);
        var evidence = new StudioEvidence("p1",first);
        var person = new CastProfile("ada","Ada",[],"A clerk.","Read the notebook.","Attentive.",[evidence]);
        var scene = new AdaptedScene(1,1,"ada","The notebook","Study",text,[],["Attentive."],[evidence],[],
            [new("Close the notebook","Ada put the notebook away.","",null,null,"","")]);
        var draft = new StudioDraft(new SettingProfile("Autumn","Study",["Handwritten notebooks."],[],[evidence]),[person],[scene]);
        var ready = await FullBookAmbience.ApplyAsync(draft,provider,Path.Combine(path,"passages"));
        Check.That(ready.Scenes.Single().PassageSounds?.Select(sound=>sound.Cue).SequenceEqual(["room","paper","paper","rain"])==true,
            "import anchors the study ambience and both early and late effects, rejecting dialogue and invented evidence");

        EditionCompiler.Write(Path.Combine(path,"edition"),"notebook","1.0.0","The notebook","A. Writer",ready,source,["ada"]);
        var published = new BookCatalog(path).Current("notebook");
        var run = PreviewNavigation.Open(published,published.StartReading("as-ada"));
        var lastPage = text[..text.IndexOf(last,StringComparison.Ordinal)]
            .Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Length;
        using var director = new SoundDirector();
        using var library = new OpenSoundLibrary(null!);
        var calls = provider.Calls;
        async Task<SoundPlaylist> Play(int start,int end)
        {
            var frame = SoundFrame.FromReading(published,run,start,end);
            var sound = await director.ChooseAsync(frame,()=>provider,default);
            return await SoundPlayback.PlanAsync(sound,library,default);
        }
        var before = await Play(0,6);
        var after = await Play(lastPage,lastPage+14);
        Check.That(published.Book.FormatVersion==9 && provider.Calls==calls &&
            before.Layers.Any(l=>l.Kind=="background" && l.Key=="room") && after.Layers.Any(l=>l.Kind=="background" && l.Key=="rain") &&
            before.Layers.Single(l=>l.Kind=="effect").Key!=after.Layers.Single(l=>l.Kind=="effect").Key &&
            after.Effect.Length>0 &&
            after.Effect.All(file=>file.StartsWith("/sound-library/paper-",StringComparison.Ordinal)),
            "the compiled edition plays distinct paper effects on different pages and introduces rain only on the later page");
    }

    private sealed class DirectorProbe:IStoryProvider
    {
        public int Calls {get;private set;}
        public bool Enabled=>true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken cancellationToken=default)
        {
            Calls++;
            var json=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            var rows=json.GetProperty("scenes").EnumerateArray().Select<JsonElement,object>(s=>
            {
                if (s.GetProperty("passage").GetString() is { } passage)
                {
                    if (passage.Contains("utter stillness",StringComparison.Ordinal))
                        return new { id=s.GetProperty("id").GetInt32(), sounds=Array.Empty<object>(), quietEvidence="She waited in utter stillness" };
                    if (!s.GetProperty("review").GetBoolean() && passage.Contains("Ada crossed the bridge",StringComparison.Ordinal))
                        return new { id=s.GetProperty("id").GetInt32(), sounds=Array.Empty<object>(), quietEvidence="Ada crossed the bridge" };
                    var sounds = new[]
                    {
                        new { cue="paper", quote="slid the first leaf free" },
                        new { cue="door", quote="The door banged in the wind" },
                        new { cue="paper", quote="freed the last leaf with a whisper" },
                        new { cue="rain", quote="gutters hissed below the sill" }
                    }.Where(s=>passage.Contains(s.quote,StringComparison.Ordinal))
                     .Append(new { cue="wind", quote="the wind bent the trees" }).ToArray();
                    if (s.GetProperty("review").GetBoolean() && passage.Contains("The ivy stirred over the stones",StringComparison.Ordinal))
                        sounds = [new { cue="wind", quote="The ivy stirred over the stones" }];
                    return new { id=s.GetProperty("id").GetInt32(), sounds };
                }
                var line=s.GetProperty("lines")[0];
                var hear=line.GetProperty("quote").GetString()!.Contains("Rain pattered",StringComparison.Ordinal);
                return new {id=s.GetProperty("id").GetInt32(),cue="rain",line=hear?line.GetProperty("id").GetString():"q404"};
            }).ToArray();
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new{scenes=rows}));
        }
    }
}
