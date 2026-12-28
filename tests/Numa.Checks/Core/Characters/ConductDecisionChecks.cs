using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ConductDecisionChecks
{
    private const string Work = "Isa remienda el fuelle con una tira de la vieja cartera.";
    private const string Rescue = "Isa protege a Teo con el escudo.";
    private const string Secret = "Isa se pregunta si Teo le devolverá la moneda.";
    private sealed class Reader : IConductReader
    {
        internal readonly List<ConductSample> Calls = [];
        internal IReadOnlyList<ConductCue>? Result;
        public Task<IReadOnlyList<ConductCue>?> ReadAsync(ConductSample sample, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Calls.Add(sample);
            return Task.FromResult(Result);
        }
    }

    internal static async Task RunAsync()
    {
        var raw = new BookEdition
        {
            Id = "brass", Edition = "1.1", Author = "Author", Title = "Taller", Description = "La fragua.",
            StartScene = "u6", Cover = "cover.png", FormatVersion = BookEdition.DeliberationFormat,
            IncidentalPolicy = new(), NarrativeStyle = new() { Tense = "Present", Perspective = "Third", Tone = "Quiet" },
            Characters = [new() { Id = "i", Name = "Isa" }, new() { Id = "t", Name = "Teo" },
                new() { Id = "l", Name = "Luz" }, new() { Id = "o", Name = "Ori" }],
            Scenes = [
                new() { Id = "u6", Location = "Puerta", ViewpointId = "i", ViewpointName = "Isa", Chapter = 1,
                    Title = "El fuego", Passage = "Teo entra en la fragua. Isa enciende el fuego.",
                    People = [new() { Id = "t", Name = "Teo", SubjectName = "Isa", ObservesActions = true },
                        new() { Id = "l", Name = "Luz", SubjectName = "Isa", ObservesActions = true },
                        new() { Id = "o", Name = "Ori", SubjectName = "Isa", HearsSpeech = true }],
                    Actions = [new() { Id = "w4", Label = "Reparar el fuelle", Passage = Work },
                        new() { Id = "z3", Label = "Proteger a Teo", Passage = Rescue + " " + Secret },
                        new() { Id = "f1", Label = "Continue as Isa", Passage = "The moment passes.", To = "x3" }] },
                new() { Id = "x3", Location = "Calle", ViewpointId = "i", ViewpointName = "Isa", Chapter = 2,
                    Title = "La calle", Passage = "Los tejados se tiñen de azul.", Ending = true }]
        };
        raw.Validate();
        var book = raw.WithVisibleActions([new("u6", "z3", Rescue, "t")]).WithProfileBaseline(
            [new("i", null, "resourcefulness", 1, 0, 25), new("i", "t", "protectiveness", 1, 0, 14)]);
        var edition = new PublishedBook(book, new(), new string('B', 64), new Dictionary<string, string>());
        var local = new Reader();
        var runner = new ReaderTurn(() => null, (b, s, _) => Task.FromResult(MenuComposer.Local(b, s)),
            (_, _, _) => null, conductReader: local);
        var state = edition.StartReading(null);
        var start = ReaderTurn.Open(edition, state, MenuComposer.Local(edition, state));
        Task<SavedRun> Choose(SavedRun from, string? action, string? words = null) =>
            runner.AdvanceAsync(edition, from, new(Guid.NewGuid(), from.State.Revision, action, false, null, null), words);
        static SavedRun Reload(SavedRun run) => JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;
        int? Skill(Reading current) => ProfileTimeline.Active(book, current, "i").Personal("resourcefulness");
        local.Result = [new("resourcefulness", 90, 92, Work)];
        var performed = Reload(await Choose(start, "w4"));
        var effect = Skill(performed.State);
        Check.That(local.Calls is [{ Actor: "Isa", Passage: Work, Target: null, Public: false }] &&
            effect is > 25 and < 90 && ProfileTimeline.RecentAssessments(book, performed.State) is
                [{ Kind: "decision", Status: "rated", Cues.Count: 1 }] &&
            ProfileTimeline.ObservedTraits(book, performed.State, "t", "i").Count == 0 &&
            Skill(ReaderLibrary.ForkSnapshot(performed, 0).State) == 25,
            "An evidenced decision nudges a private score only on the committed branch, with no inference on reload.");
        var edited = state with { ProfileEdits = [new("i", null, "resourcefulness", 1, 0, 99, true, EditRevision: 0)] };
        var typed = await Choose(ReaderTurn.Open(edition, edited, MenuComposer.Local(edition, edited)), null, "Reparar el fuelle");
        Check.That(Skill(typed.State) is < 99 and > 90 && local.Calls.Count == 2,
            "The same evidence weighs against a different prior through typed action resolution.");
        var changed = performed.State with { ProfileEdits = [new("i", null, "resourcefulness", 1, 0, 31, true, EditRevision: 1)] };
        Check.That(Skill(changed) == 31, "Subsequent private edits override the same-minute assessment.");

        local.Result = [new("protectiveness", 91, 87, Rescue), new("courage", 83, 81, Rescue)];
        var witnessed = Reload(await Choose(start, "z3"));
        var result = witnessed.State;
        Check.That(local.Calls[^1] == new ConductSample("Isa", "Teo", Rescue, true) &&
            ProfileTimeline.Perception(book, result, "t", "i", "protectiveness") is
                { Expressed: 91, Evidence: Rescue, Source: "witnessed" } &&
            ProfileTimeline.Perception(book, result, "l", "i", "protectiveness") == null &&
            ProfileTimeline.Perception(book, result, "l", "i", "courage") is { Expressed: 83 } &&
            ProfileTimeline.ObservedTraits(book, result, "o", "i").Count == 0 &&
            ProfileTimeline.Active(book, result, "i", "t").Directed("protectiveness") == 14 &&
            ProfileTimeline.ObservedTraits(raw, result, "t", "i").Count == 0 &&
            ProfileTimeline.ObservedTraits(book, result, "t", "i").Count == 2 &&
            !JsonSerializer.Serialize(local.Calls).Contains("moneda"),
            "A gesture reaches actual watchers without the actor's private thought. Only the recipient sees a directed attitude.");
        var missed = result with { CharacterMemories = result.CharacterMemories.Where(m => m.CharacterId != "t").ToList() };
        var wrong = result with { Turns = [result.Turns[0] with { Passage = Secret }] };
        var forged = result with { Turns = [result.Turns[0] with { ObservedConduct =
            result.Turns[0].ObservedConduct! with { Cues = [new("greed", 94, 92, Secret)] } }] };
        Check.That(ProfileTimeline.Perception(book, missed, "t", "i", "protectiveness") == null &&
            ProfileTimeline.RecentAssessments(book, wrong).Count == 0 && ProfileTimeline.RecentAssessments(book, forged).Count == 0,
            "A removed witness, a mismatched outcome and a citation of a hidden thought cannot support an impression.");
        await Choose(start, "f1");
        Check.That(local.Calls.Count == 3, "Navigation never invokes the local reader.");
        local.Result = [];
        var abstained = await Choose(start, "w4");
        local.Result = null;
        var unavailable = await Choose(start, "w4");
        Check.That(ProfileTimeline.RecentAssessments(book, abstained.State) is [{ Status: "insufficient" }] &&
            ProfileTimeline.RecentAssessments(book, unavailable.State) is [{ Status: "unavailable" }] &&
            Skill(abstained.State) == 25 && Skill(unavailable.State) == 25 &&
            unavailable.Moments[^1].Text == abstained.Moments[^1].Text,
            "A completed abstention and an unavailable analysis have different receipts and preserve the story.");
        Console.WriteLine("Passed private and witnessed conduct, typed actions, saved effects, evidence scope and fallback.");
    }
}
