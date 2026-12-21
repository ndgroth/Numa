using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DynamicDetourChecks
{
    internal static async Task RunAsync()
    {
        var catalog=new BookCatalog(Program.Fixture());
        using var stub=new ProviderStub();
        using var http=new HttpClient(stub);
        var (writer,menus)=ProviderStub.Services(http,true);
        const string detour = """
            {"accepted":true,"objectChanges":[],"title":"Listen in the passage","location":"Engine passage","passage":"The pump is ticking on the far side of the door.",
             "choices":[{"label":"Listen to the ticking pump","outcome":"The pump pauses, and the passage falls quiet."}]}
            """;
        stub.Reply=(instruction,input)=>
        {
            if (input.TryGetProperty("context", out _) && input.TryGetProperty("choices", out _))
                return """{"opening":true,"choices":[true]}""";
            if (!instruction.Contains("optional side scene",StringComparison.Ordinal)) return "{}";
            if (input.TryGetProperty("request",out var request) && request.ValueKind==System.Text.Json.JsonValueKind.Null)
                return detour.Replace("The pump is ticking on the far side of the door.","The amber light reflects from the pump housing.")
                    .Replace("Listen to the ticking pump","Watch the reflection").Replace("The pump pauses, and the passage falls quiet.","The light stays steady.");
            return detour;
        };
        var store=new MemoryStore();
        var library = new ReaderLibrary(catalog, store, await store.BookOwnerAsync("station-pilot", "station-at-dawn"), writer, menus);
        var reading=await library.StartAsync("station-at-dawn");
        var stages = new List<ReadingStage>();
        reading=await library.WithProgress(stages.Add).CustomAsync(reading.Id,reading.Revision,"step into the engine passage");
        Check.That(stages.Contains(ReadingStage.Understanding) && stages.Contains(ReadingStage.CheckingKnowledge) &&
            stages.TakeLast(3).SequenceEqual([ReadingStage.WritingProse, ReadingStage.CheckingContinuity, ReadingStage.Saving]),
            "a live side scene reports interpretation, context, composition, review and persistence in that operation");
        Check.That(reading.Location=="Engine passage" && reading.SceneTitle=="Listen in the passage" && reading.ImageUrl is null,
            "a plausible unplanned scene is entered in this reading");
        var fork=await library.ForkAsync(reading.Id,reading.History.Count-1);
        Check.That(fork.Location==reading.Location && fork.Choices.SequenceEqual(reading.Choices),"fork inside the side scene keeps its options and location");
        var localStages = new List<ReadingStage>();
        reading=await library.WithProgress(localStages.Add).ChooseAsync(reading.Id,reading.Revision,reading.Choices.Single(c=>c.Label=="Listen to the ticking pump").Id);
        Check.That(localStages.SequenceEqual([ReadingStage.Loading, ReadingStage.CheckingKnowledge, ReadingStage.Saving]) &&
            !stages.Contains(ReadingStage.Forking), "a saved option reports only local work and the previous observer is detached");
        Check.That(reading.KnownFacts.Contains("The pump pauses, and the passage falls quiet.") && (await library.GetAsync(reading.Id)).Location=="Engine passage",
            "committed detour outcomes survive saves and affect what the viewpoint remembers");
        reading=await library.CustomAsync(reading.Id,reading.Revision,"return to the story");
        Check.That(reading.SceneTitle=="The silent station" && reading.History.Count==4 && reading.Minute==0,"a detour returns to the original place and plot time");
        reading=await library.CustomAsync(reading.Id,reading.Revision,"look around");
        reading=await library.CustomAsync(reading.Id,reading.Revision,"inspect the amber indicator");
        var offered=reading.Choices.Single(c=>c.Id=="studio-follow-consequence");
        reading=await library.ChooseAsync(reading.Id,reading.Revision,offered.Id);
        Check.That(reading.Location=="Engine passage" && reading.Choices.Count<=4,"a saved offer arising from accumulated choices opens the resulting local scene");
        var published=catalog.Current("station-at-dawn");
        var preview=Numa.BookStudio.PreviewNavigation.Open(published,published.StartReading(null));
        var origin=preview.State.SceneId;
        preview=await Numa.BookStudio.PreviewNavigation.AdvanceAsync(published,preview,null,"step into the engine passage",()=>writer);
        var frame=SoundFrame.FromReading(published,preview);
        Check.That(frame.Location=="Engine passage" && frame.Scene=="Listen in the passage" && frame.Baseline is null &&
            preview.Moments[^1].Image is null,"preview ambience and imagery follow the generated scene");
        var restored=System.Text.Json.JsonSerializer.Deserialize<SavedRun>(System.Text.Json.JsonSerializer.Serialize(preview))!;
        restored=await Numa.BookStudio.PreviewNavigation.AdvanceAsync(published,restored,"detour-0",null,()=>null);
        Check.That(restored.Moments[^1].Menu!.Count==1 && restored.State.CharacterMemories.Any(m=>m.Item.Contains("falls quiet",StringComparison.Ordinal)),
            "a generated choice survives the preview session round-trip and remembers its audible outcome");
        restored=await Numa.BookStudio.PreviewNavigation.AdvanceAsync(published,restored,null,"return",()=>null);
        Check.That(restored.State.SceneId==origin && restored.Moments[^1].Detour is null && restored.State.Minute==0,
            "returning to the baseline works without another model request");
        restored=await Numa.BookStudio.PreviewNavigation.AdvanceAsync(published,restored,null,"look around",()=>writer);
        restored=await Numa.BookStudio.PreviewNavigation.AdvanceAsync(published,restored,null,"inspect the amber indicator",()=>writer);
        Check.That(restored.Moments[^1].OfferedDetour!=null,"accumulated preview actions offer the same generated follow-up as the reader");
        for(var i=0;i<55;i++)
            restored=await Numa.BookStudio.PreviewNavigation.AdvanceAsync(published,restored,null,"look around",()=>null);
        Check.That(restored.Moments.Count==48 && restored.State.Turns[0].Passage.Length==0 && restored.State.Turns[0].ActionId.Length>0,"the Studio preview retains a bounded window of displayed moments");
        Console.WriteLine("Passed generated side scenes, cumulative choices, return, fork and resume.");
    }
}
