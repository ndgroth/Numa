using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PreparedExplorationChecks
{
    internal static async Task RunAsync()
    {
        var source = new ImportedBook("Crossing.pdf","1234",1,[new(1,"The crossing",
            [new("p1",1,1,"I count the boards with my heel. The sixth sounds hollow. I plant my foot there and listen again.")])],[]);
        var voice = new ManuscriptVoice { Language="English",NarrativeStance="First person, present tense", Rhythm="Short, measured clauses.",
            Diction="Concrete everyday nouns.",Dialogue="Sparse.",Imagery="Sound comes before explanation." };
        var brush = new PreparedExploration(new("Listen to the board",["listen again"],"I wait for the note beneath my heel to die."),
            new("Count the echoes",["how many echoes"],"One beat, then two. The rest is water."));
        var provider = new WritingProvider(voice,brush);
        var scratch = Directory.CreateTempSubdirectory("numa-book-voice-");
        try
        {
            await CheckSettingsAsync(scratch.FullName);
            var generated = new SourceOpportunities(provider);
            var cache = Path.Combine(scratch.FullName,"cache");
            var progress = new Progress<StudioProgress>();
            var first = await generated.PrepareAsync(source,"Crossing","",cache,progress,default,voice);
            await generated.PrepareAsync(source,"Crossing","",cache,progress,default,voice);
            Check.That(provider.Calls==1 && first.Single().Ambience == "unspecified",
                "an unsupported setting does not discard the manuscript's cached exploration");
            var draft = FullBookCompiler.CreateDraft(source,new("Crossing","Author","",[])) with { Voice=voice };
            var edition = Path.Combine(scratch.FullName,"edition");
            EditionCompiler.Write(edition,"crossing","1.0","Crossing","Author",draft,source,[FullBookCompiler.BaselineId]);
            SourceOpportunities.Bind(edition, source, [first.Single() with { Ambience = "Unseen citadel" }]);
            var published = new BookCatalog(edition).Current("crossing");
            var current = published.StartReading("as-source-narrator");
            Check.That(published.Scene(current.SceneId).Location == FullBookCompiler.UnspecifiedLocation,
                "reapplying an edited observation cannot introduce an unsupported setting into the chapter");
            Check.That(published.Book.NarrativeStyle?.Voice?.Rhythm==voice.Rhythm &&
                StoryEngine.ResolveCustom(published.Book,current,"how many echoes")==null,"a future follow-up is unavailable on arrival");
            var preview = PreviewNavigation.Open(published,current);
            var step = await PreviewNavigation.AdvanceAsync(published,preview,null,"listen again",()=>null);
            Check.That(step.State.SceneId==current.SceneId && step.Moments[^1].Text==brush.Opening.Passage,"prepared chat prose plays verbatim offline");
            var resumed = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(step))!;
            var follow = await PreviewNavigation.AdvanceAsync(published,resumed,null,"how many echoes",()=>null);
            Check.That(follow.Moments[^1].Text==brush.Followup.Passage && follow.State.SceneId==current.SceneId &&
                StoryEngine.Available(published.Book,follow.State).Any(a=>a.To!=null),"the earned response survives reload and leaves a way forward");
            await generated.PrepareAsync(source,"Crossing","",cache,progress,default,voice with {Diction="Spare nouns and swelling vowels."});
            Check.That(provider.Calls==2,"revised voice guidance invalidates a section expansion checkpoint");
        }
        finally { scratch.Delete(true); }
    }

    private static async Task CheckSettingsAsync(string root)
    {
        const string opening = "At the Cobalt Orrery, Mira watched the shadow narrow.";
        var source = new ImportedBook("Orbit.md", "orbit", 4, [
            new(1, "Shadow", [new("p1", 1, 1, opening)]),
            new(2, "Waiting", [new("p2", 2, 2, "Mira waited for a reply. Later she entered the Rain Bazaar.")]),
            new(3, "Hope", [new("p3", 3, 3, "Mira imagined she stood in the paper citadel.")]),
            new(4, "A knock", [new("p4", 4, 4, "At Amber Narrows, Mira waited."),
                new("p5", 4, 4, "Someone knocked on the other side of the door.")])
        ], []);
        var cache = Directory.CreateDirectory(Path.Combine(root, "settings")).FullName;
        var progress = new Progress<StudioProgress>();
        var previous = new { Chapter = 1, Heading = "Shadow", Samples = new[] { new { Id = "p1", Text = opening } } };
        var oldKey = ManuscriptCast.Hash(new { version = 4, title = "Orbit", period = "", voice = (ManuscriptVoice?)null,
            input = previous, revision = (string?)null, text = ManuscriptCast.Hash(new[] { opening }) });
        var old = new ChapterOpportunity(1, "p1", "Earlier choice", "She paused.", "A shadow.", "One shadow.", "ballroom", true);
        await File.WriteAllBytesAsync(Path.Combine(cache, oldKey + ".json"), JsonSerializer.SerializeToUtf8Bytes(old));
        var offline = await new SourceOpportunities(StudioModelCalls.CacheOnly)
            .PrepareAsync(source, "Orbit", "", cache, progress, default);
        Check.That(offline[0] == (old with { Ambience = "unspecified" }),
            "an offline rebuild preserves earlier writing while removing an unsupported setting");

        var writer = new SettingProvider();
        var preparation = new SourceOpportunities(writer);
        var sections = await preparation.PrepareAsync(source, "Orbit", "", cache, progress, default);
        await preparation.PrepareAsync(source, "Orbit", "", cache, progress, default);
        Check.That(writer.Calls == 1 && sections.All(s => s.Generated) &&
            sections.Select(s => s.Ambience).SequenceEqual(["Cobalt Orrery", "unspecified", "unspecified", "interior"]) &&
            sections.All(s => s.Sound == null),
            "new authoring replaces stale settings once and keeps place names separate from sound identifiers");
    }

    private sealed class SettingProvider : IStoryProvider
    {
        public bool Enabled => true;
        public int Calls { get; private set; }
        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            var payload = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web);
            var sections = payload.GetProperty("sections").EnumerateArray().ToArray();
            Check.That(sections.Length == 4 && sections[0].GetProperty("openingLocation").GetString() == "Cobalt Orrery" &&
                sections.Skip(1).All(s => !s.TryGetProperty("openingLocation", out _)) &&
                !payload.GetRawText().Contains("Amber Narrows", StringComparison.Ordinal) &&
                payload.GetProperty("environments").GetArrayLength() == 3,
                "only an observed opening in the supplied excerpts can name a location for its section");
            string[] proposals = ["cobalt orrery", "Rain Bazaar", "Cobalt Orrery", "interior"];
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new
            {
                sections = sections.Select((s, i) => new
                {
                    chapter = s.GetProperty("chapter").GetInt32(), anchor = s.GetProperty("samples")[0].GetProperty("id").GetString(),
                    label = "Notice the change", outcome = "She waited.", memory = "A pause.", recall = "She remembered the pause.",
                    ambience = proposals[i], sound = "Cobalt Orrery"
                })
            }));
        }
    }

    private sealed class WritingProvider(ManuscriptVoice expected,PreparedExploration exploration) : IStoryProvider
    {
        public bool Enabled => true;
        public int Calls { get; private set; }
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var payload=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Check.That(task==StoryTask.Prose && payload.GetProperty("voice").GetProperty("rhythm").GetString()==expected.Rhythm &&
                instruction.Contains("exploration",StringComparison.OrdinalIgnoreCase),"the prose model receives the specific manuscript voice at upload");
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new {sections=new[] { new {
                chapter=1,anchor="p1",label="Feel the river move",outcome="The board trembles under my heel.",memory="The sixth board sounded hollow.",
                recall="I hear it again in the space between steps.",ambience="riverbank",exploration
            } }},JsonSerializerOptions.Web));
        }
    }
}
