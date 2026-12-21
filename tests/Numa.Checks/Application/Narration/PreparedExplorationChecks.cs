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
            var generated = new SourceOpportunities(provider);
            var cache = Path.Combine(scratch.FullName,"cache");
            var progress = new Progress<StudioProgress>();
            var first = await generated.PrepareAsync(source,"Crossing","",cache,progress,default,voice);
            await generated.PrepareAsync(source,"Crossing","",cache,progress,default,voice);
            Check.That(provider.Calls==1,"the uploaded manuscript's expansions are generated once and reused");
            var draft = FullBookCompiler.CreateDraft(source,new("Crossing","Author","",[])) with { Voice=voice };
            var edition = Path.Combine(scratch.FullName,"edition");
            EditionCompiler.Write(edition,"crossing","1.0","Crossing","Author",draft,source,[FullBookCompiler.BaselineId]);
            SourceOpportunities.Bind(edition,source,first);
            var published = new BookCatalog(edition).Current("crossing");
            var current = published.StartReading("as-source-narrator");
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
