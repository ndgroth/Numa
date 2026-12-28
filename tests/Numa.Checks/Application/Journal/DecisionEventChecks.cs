using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DecisionEventChecks
{
    private const string Signal = "An amber square lights up.";
    private const string Reply = "A strip of paper slides out.";
    private const string Private = "The operator has a private instruction.";

    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-event-journal-");
        try
        {
            var book = Station();
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,book);
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer,menus) = ProviderStub.Services(http,false);
            var reader = new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("station-reader"),writer,menus);
            Task<ReadingView> Pick(ReadingView view,string id) =>
                reader.ChooseAsync(view.Id,view.Revision,id,view.SubmissionId);
            Task<ReadingView> Wait(ReadingView view) =>
                reader.CustomAsync(view.Id,view.Revision,"wait 2 minutes",view.SubmissionId);
            DecisionTrace Trace(ReadingView view) => reader.ReviewDecisions(view).Trace(1);

            var start = await reader.StartAsync(book.Id);
            var sent = await Pick(start,"x7");
            var first = await Wait(sent);
            var second = await Wait(first);
            Check.That(Trace(first).Steps.Count == 1 && Trace(second).Steps is
                [{ Turn:1 },{ Turn:2, FromTurn:1, Title:Signal }],
                "current unread discoveries stay out of earlier decisions");
            var done = await Wait(second);
            var restored = await reader.GetAsync(done.Id);
            var trace = Trace(restored);
            Check.That(trace.Steps is [{ Turn:1 },{ Turn:2, FromTurn:1, Title:Signal },
                { Turn:3, FromTurn:2, Title:Reply }] && !JsonSerializer.Serialize(trace).Contains(Private),
                "the saved action, delayed observation and its child stay linked after reopening without private intentions");

            var row = restored.Snapshot!;
            var saved = row.Save;
            var state = saved.State;
            DecisionTrace Changed(SavedRun copy) => Trace(restored with { Snapshot = row with { Save = copy } });
            DecisionTrace Events(params StoryOccurrence[] events) =>
                Changed(saved with { State = state with { Events = [..events] } });
            var root = state.Events[0];
            var child = state.Events[1];
            Check.That(Events(root,child with { ParentOccurrence = null }).Steps.Count == 2 &&
                Events(root,child with { ParentOccurrence = 1 }).Steps.Count == 2 &&
                Events(root,child with { CauseMinute = child.CauseMinute+1 }).Steps.Count == 2 &&
                Events(root,child,child).Steps.Count == 2 &&
                Events(root with { Outcome = EventOutcome.Cancelled },child).Steps.Count == 1 &&
                Events(root with { RuleId = "r8" },child).Steps.Count == 1,
                "missing, circular, mistimed, duplicate or unrelated receipts cannot stand in for the actual event");
            var moments = saved.Moments.ToList();
            moments[3] = moments[3] with { ReadThrough = moments[3].Text.IndexOf(Reply,StringComparison.Ordinal)+2 };
            var other = state.CharacterMemories.Select(m => m.EventId == child.RuleId ?
                m with { CharacterId = "operator" } : m).ToList();
            var unwitnessed = state.CharacterMemories.Select(m => m.EventId == child.RuleId ?
                m with { SubjectId = "operator" } : m).ToList();
            Check.That(Changed(saved with { Moments = moments }).Steps.Count == 2 &&
                Changed(saved with { State = state with { CharacterMemories = other } }).Steps.Count == 2 &&
                Changed(saved with { State = state with { CharacterMemories = unwitnessed } }).Steps.Count == 2,
                "clipped text, another observer or falsely attributed eyewitness testimony supplies no discovery");
            var clipped = saved.Moments.ToList();
            clipped[2] = clipped[2] with { ReadThrough = clipped[2].Text.IndexOf(Signal,StringComparison.Ordinal)+2 };
            var hidden = state.CharacterMemories.Where(m => m.EventId != root.RuleId).ToList();
            var confidential = state.CharacterMemories.Select(m => m.EventId == root.RuleId
                ? m with { Confidential = true } : m).ToList();
            Check.That(Changed(saved with { Moments = clipped }).Steps.Count == 1 &&
                Changed(saved with { State = state with { CharacterMemories = hidden } }).Steps.Count == 1 &&
                Changed(saved with { State = state with { CharacterMemories = confidential } }).Steps.Count == 1 &&
                Events(root,root,child).Steps.Count == 1,
                "a visible final response cannot bridge a clipped, unobserved or ambiguous intermediate result");

            var idle = await Pick(await reader.ForkAsync(restored.Id,0),"z1");
            Check.That(Trace(await Wait(await Wait(idle))).Steps.Count == 1,
                "skipping the original choice leaves no timed consequences on the new reading");
            var simultaneous = await Pick(await reader.ForkAsync(restored.Id,0),"j6");
            var together = await Wait(await Wait(simultaneous));
            Check.That(together.Snapshot!.Save.State.Events.Count(e => e.Outcome == EventOutcome.Applied) == 2 &&
                Trace(together).Steps.Count == 1, "two discoveries on the same turn have no unique journal title");
            var fork = await Pick(await reader.ForkAsync(restored.Id,0),"x7");
            var distracted = await Wait(await Pick(fork,"m5"));
            Check.That(Trace(distracted).Steps.Count == 1 && reader.ReviewDecisions(distracted).Trace(2).Steps.Count == 1,
                "a different decision made as the light appeared is neither its cause nor its consequence");
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed witnessed event chains, interrupted evidence and private observations.");
    }

    private static BookEdition Station() => new()
    {
        Id = "transit", Edition = "1.0", Title = "A night shift", Author = "Fixture", Description = "A late signal.",
        FormatVersion = 25, Cover = "cover.png", StartScene = "bay", IncidentalPolicy = new(),
        NarrativeStyle = new() { Tense = "Present", Perspective = "First person", Tone = "Plain" },
        Scenes = [new()
        {
            Id = "bay", Title = "Signal booth", Location = "Station", Chapter = 1, ViewpointName = "Jo",
            Passage = "A key rests beside the wire.", People = [new() { Id = "operator", Name = "Fran" }],
            Actions = [
                new() { Id = "x7", Label = "Tap out the code", Passage = "I tap the key twice." },
                new() { Id = "z1", Label = "Put down the key", Passage = "I set it down." },
                new() { Id = "j6", Label = "Test both lines", Passage = "I bridge the terminals." },
                new() { Id = "m5", Label = "Sort the mail", Passage = "I stack the envelopes.", Minutes = 2 }
            ]
        }],
        EventRules = [
            new("r4",new("bay","x7"),"operator","bay",Private)
                { Delay = 2, Witnesses = ["protagonist"], Discoveries = [new("bay",Signal)] },
            new("r2",null,"operator","bay",Private) { AfterEvent = "r4", Delay = 2, Discoveries = [new("bay",Reply)] },
            new("r8",new("bay","j6"),"operator","bay",Private) { Delay = 2, Discoveries = [new("bay","A wire hums.")] },
            new("r9",new("bay","j6"),"operator","bay",Private) { Delay = 2, Discoveries = [new("bay","A buzzer sounds.")] }
        ]
    };
}
