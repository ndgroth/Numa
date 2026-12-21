using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class StoryArcChecks
{
    internal static async Task RunAsync()
    {
        var bench = new Scene
        {
            Id = "bench",
            Title = "At the bench",
            Location = "Workshop",
            Passage = "The receiver was quiet.",
            Actions = [
                new() { Id="listen", Label="Listen for the signal", Passage="Two notes came from the speaker.", Add=["signal"] },
                new() { Id="notify", Label="Notify the station", Passage="The station answered.", Add=["reported"] },
                new() { Id="letter", Label="Follow the clerk", To="office", Passage="The letter arrived." }
            ]
        };
        var office = new Scene
        {
            Id = "office",
            Title = "The desk",
            Location = "Office",
            Passage = "The reply lay on the blotter.",
            ViewpointId = "clerk",
            ViewpointName = "The clerk",
            Actions = [
                new() { Id="seal", Label="Seal the letter", Passage="The reply was sealed.", Add=["sealed"] },
                new() { Id="return", Label="Return to the workshop", Passage="A bell rang.", To="bench" }
            ]
        };
        var book = new BookEdition
        {
            Id = "signal",
            Edition = "1",
            Title = "The signal",
            Author = "Writer",
            Cover = "cover.jpg",
            Description = "A village awaits a radio signal.",
            StartScene = bench.Id,
            Scenes = [bench, office],
            Facts = [
                new() { Id="signal", Kind="knowledge", Label="Two notes sounded.", ReaderVisible=true },
                new() { Id="reported", Kind="knowledge", Label="The station has heard.", ReaderVisible=true },
                new() { Id="sealed", Kind="knowledge", Label="The reply is sealed.", ReaderVisible=true, KnownTo=["clerk"] }
            ]
        };
        var opening = StoryEngine.Start(book);
        Check.That(StoryEngine.CurrentBeats(book, opening).Count == 0 && StoryEngine.Available(book, opening).Count > 0,
            "a book can be playable with no declared arcs");

        StoryArc Arc(string id, string? kind, params StoryBeat[] beats) =>
            new() { Id = id, Kind = kind, Title = id, ReaderVisible = true, Beats = [.. beats] };
        var signal = new StoryBeat { Id = "received", Title = "The two notes", Scenes = ["bench"], Requires = ["signal"], Forbids = ["reported"] };
        var letter = new StoryBeat { Id = "sealed-letter", Title = "The sealed reply", Scenes = ["office", "bench"], Requires = ["sealed"] };
        var unwritten = new StoryBeat { Id = "open-letter", Title = "The unsealed reply", Scenes = ["office", "bench"], Forbids = ["sealed"] };
        book.Arcs.AddRange([
            Arc("radio", "Technological change", signal),
            Arc("festival","Village calendar and customary work",new StoryBeat { Id="bells", Title="The village bells", Scenes=["bench"] }),
            Arc("correspondence",null,letter,unwritten)
        ]);
        book.Validate();
        var heard = StoryEngine.Apply(book, opening, "listen");
        var current = StoryEngine.CurrentBeats(book, heard);
        Check.That(current.Where(p => p.ReaderVisible).Select(p => p.Kind).ToHashSet().SetEquals(["Technological change", "Village calendar and customary work"]) &&
            !current.Single(p => p.BeatId == "open-letter").ReaderVisible, "multiple open-ended arcs can overlap, and an absent private fact stays private");
        var clerk = StoryEngine.Apply(book, StoryEngine.Apply(book, heard, "letter"), "seal");
        Check.That(StoryEngine.CurrentBeats(book, clerk).Single() is { BeatId: "sealed-letter", ReaderVisible: true, Kind: null },
            "a beat may omit its kind and show a remembered development only to someone who knows it");
        var later = StoryEngine.Apply(book, StoryEngine.Apply(book, clerk, "return"), "notify");
        Check.That(!StoryEngine.CurrentBeats(book, later).Any(p => p.ArcId == "radio") &&
            StoryEngine.CurrentBeats(book, later).Any(p => p.ArcId == "festival" && p.ReaderVisible), "one arc resolves independently while another remains in this scene");

        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, _) = ProviderStub.Services(http, true);
        provider.Reply = (_, _) => """{"passage":"A note lingered."}""";
        var published = new PublishedBook(book, new WorldGuide(), "check", new Dictionary<string, string>());
        await writer.NarrateAsync(published, later, bench.Actions[0], null, bench.Passage);
        Check.That(provider.LastInput.GetProperty("resolution").GetProperty("storyBeats").EnumerateArray().Single().GetProperty("arcTitle").GetString() == "festival",
            "the narrator learns neither the private letter's state nor the retired technology beat");
        signal.Forbids.Add("signal");
        Check.Throws<BookValidationException>(book.Validate, "an arc cannot require and exclude the same event");
        signal.Forbids.Remove("signal");
        signal.Requires.Add("unknown");
        Check.Throws<BookValidationException>(book.Validate, "a beat must reference existing source facts");
    }
}
