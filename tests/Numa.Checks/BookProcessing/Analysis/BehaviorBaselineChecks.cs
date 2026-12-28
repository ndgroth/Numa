using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class BehaviorBaselineChecks
{
    private sealed class PartialQuote : IExchangeReader
    {
        public Task<IReadOnlyList<ExpressedTrait>?> ReadAsync(string opening, string reply, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ExpressedTrait>?>([new("trust", 88, 90, "trust you", false)]);
    }

    private sealed class Files : IEditionEditorialFiles, IProfileEstimateStore
    {
        public Task<byte[]?> EditorialFileAsync(string bookId, string edition, string file, CancellationToken token) =>
            Task.FromResult<byte[]?>(null);

        public Task<IReadOnlyList<ProfileEstimateBatch>> LoadEstimatesAsync(PublishedBook book, string version,
            CancellationToken token) => Task.FromResult<IReadOnlyList<ProfileEstimateBatch>>(
            [
                new("f", null, 1, [new("f", null, "resourcefulness", 1, 0, 68, true,
                    "Ollama estimate · local · 68% · Mira repaired the sail with fishing line.", "t1", 1)]),
                new("f", null, 2, [new("f", null, "attention", 2, 0, 98, true,
                    "Ollama estimate · local · 98% · Mira counted the boxes.", "t2", 2)])
            ]);

        public Task<ProfileEstimateBatch> StoreEstimatesAsync(PublishedBook book, string version,
            ProfileEstimateBatch batch, CancellationToken token) => throw new InvalidOperationException();
    }

    private static BookEdition Fixture()
    {
        const string trust = "“I trust you.”";
        const string doubt = "“I don’t trust you.”";
        const string question = "“Where is the rope?”";
        const string answer = "“Here,”";
        const string first = "Mira said to Lio, " + trust + "\n" + question + " Mira asked.\n" +
            answer + " Mira replied.\nMira nodded to Lio.\nMira repaired the sail with fishing line.\n" +
            "Mira said to Bea, " + doubt + "\nMira might have helped Lio up.";
        const string third = "Mira said to Lio, " + doubt;
        static SpokenSpan Speech(string passage, string quote) =>
            new(passage.IndexOf(quote, StringComparison.Ordinal), quote.Length, "f");
        return new()
        {
            FormatVersion = BookEdition.DeliberationFormat, Id = "south-crossing", Edition = "1.2",
            Title = "The Crossing", Author = "Author", Description = "A coastal crossing.", Cover = "cover.png",
            StartScene = "t1", NarrativeStyle = new() { Tense = "Past", Perspective = "Third", Tone = "Quiet" },
            IncidentalPolicy = new(),
            Characters = [new() { Id = "f", Name = "Mira" }, new() { Id = "o", Name = "Lio" }, new() { Id = "b", Name = "Bea" }],
            Scenes = [
                new() { Id = "t1", Chapter = 1, Title = "Port", Location = "Dock", ViewpointId = "f", ViewpointName = "Mira",
                    Passage = first, Speech = [Speech(first, trust), Speech(first, question), Speech(first, answer), Speech(first, doubt)],
                    Actions = [
                        new() { Id = "i", Label = "Inspect the boxes", To = "t2", Passage = "Mira waved to Bea." },
                        new() { Id = "y", Label = "Board the ferry", To = "t3", Passage = "Mira helped Lio up." }
                    ] },
                new() { Id = "t2", Chapter = 2, Title = "Cargo", Location = "Dock", ViewpointId = "f", ViewpointName = "Mira",
                    Passage = "Mira counted the boxes.", Actions = [new() { Id = "n", Label = "Board now", Passage = "Mira boards.", To = "t3" }] },
                new() { Id = "t3", Chapter = 3, Title = "Deck", Location = "Ferry", ViewpointId = "f", ViewpointName = "Mira",
                    Passage = third, Speech = [Speech(third, doubt)], Actions = [
                        new() { Id = "v", Label = "Cross the bay", Passage = "Mira takes the tiller.", To = "t4" }] },
                new() { Id = "t4", Chapter = 4, Title = "Arrival", Location = "Pier", ViewpointId = "f", ViewpointName = "Mira",
                    Passage = "Mira reached the island.", Ending = true }
            ]
        };
    }

    private static Reading Observed(Reading reading) => reading with
    {
        Turns = [.. reading.Turns.SkipLast(1), reading.Turns[^1] with { ObservedPassage = true }]
    };

    internal static async Task RunAsync()
    {
        var source = Fixture();
        source.Validate();
        var files = new Files();
        var profiles = new ProfileEditions(files, estimates: files);
        var edition = new PublishedBook(source, new(), "crossing", new Dictionary<string, string>());
        var book = (await profiles.ForReadingAsync(edition, default)).Book;
        Check.That(!source.HasBehaviorEvidence("t1") && book.HasBehaviorEvidence("t1") &&
            book.ProfileBaseline.SelectMany(g => g).All(p => p.Evidence == null),
            "The reader keeps coordinates without exposing private profile notes or mutating the publication.");
        var start = StoryEngine.Start(book);
        var skip = StoryEngine.Apply(book, start, "y");
        var arrived = Observed(skip);
        var pair = ProfileTimeline.BehaviorBaseline(book, arrived, "f", "o");
        Check.That(ProfileTimeline.BehaviorBaseline(book, start, "f").Samples == 0 &&
            ProfileTimeline.BehaviorBaseline(book, skip, "f", "o").Typical("trust") == null &&
            pair.Typical("trust") == 75 && pair.Count("trust") == 1 && pair.Typical("kindness") == 70 &&
            pair.Typical("resourcefulness") == 68 && pair.Typical("attention") == null &&
            pair.SpeechSamples == 3 && pair.TypicalWords == 3 && pair.QuestionPercent == 33 &&
            pair.Evidence.Any(e => e.Kind == "gesture" && e.Public && e.Evidence == "Mira nodded to Lio.") &&
            pair.Evidence.Any(e => e.Kind == "reply") && pair.Evidence.All(e => e.Chapter == 1) &&
            !pair.Evidence.Any(e => e.Evidence.Contains("Bea") || e.Evidence.Contains("Ollama")),
            "Only completed actions and fully read passages count. Private ratings and speech require their own attribution.");
        Check.That(ProfileTimeline.BehaviorBaseline(book, arrived, "f", "b").Typical("trust") == 20 &&
            ProfileTimeline.BehaviorBaseline(book, arrived, "o", "f").Samples == 0 &&
            ReferenceEquals(pair, ProfileTimeline.BehaviorBaseline(book, arrived, "f", "o")),
            "Other recipients and reverse direction stay separate. Repeated lookups reuse the projection.");
        var disguised = book.WithReviewedContacts(new Dictionary<string, IReadOnlyList<ScenePerson>>
        {
            ["t3"] = [new() { Id = "o", Name = "The visitor", CanConverse = true, HearsSpeech = true }]
        });
        var failed = arrived with { Turns = [arrived.Turns[0] with { Passage = "The ferry did not sail." }] };
        Check.That(ProfileTimeline.BehaviorBaseline(disguised, arrived, "f", "o").Samples == 0 &&
            ProfileTimeline.BehaviorBaseline(book, failed, "f", "o").Typical("kindness") == null,
            "An unrecognised address cannot retrieve a prior relationship. An action ID alone cannot prove its outcome.");
        var finished = Observed(StoryEngine.Apply(book, arrived, "v"));
        var prior = ProfileTimeline.BehaviorBaseline(book, finished, "f", "o", beforeRevision: 2);
        var loaded = JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(finished))!;
        var history = ProfileTimeline.BehaviorBaseline(book, loaded, "f", "o");
        Check.That(prior.Typical("trust") == 75 && history.Count("trust") == 2 && history.Typical("trust") == 48 &&
            history.Deviation("trust", 20) == -28 && history.Deviation("greed", 30) == null &&
            ProfileTimeline.BehaviorBaseline(book, arrived, "f", "o").Count("trust") == 1,
            "Comparisons can exclude the latest cue. A reload retains history and a fork cannot inherit later observations.");
        var holders = book.WithProfileIdentities(new Dictionary<string, IReadOnlyDictionary<int, string>>
        {
            ["o"] = new Dictionary<int, string> { [1] = "first", [3] = "second", [4] = "second" }
        });
        Check.That(ProfileTimeline.BehaviorBaseline(holders, loaded, "f", "o").Typical("trust") == 20 &&
            ProfileTimeline.BehaviorBaseline(book, loaded with { Edition = "different" }, "f").Samples == 0,
            "A new holder of the same role cannot inherit an old relationship or another edition.");
        var harbour = ProfileMemoryChecks.Room();
        const string words = "I trust you with the boat.";
        var turn = CharacterDialogue.Speak(harbour, StoryEngine.Start(harbour), "liv", words, null).State;
        var assessed = await ExchangeAnalysis.ObserveAsync(harbour, turn, new PartialQuote(), default);
        var speaker = ProfileTimeline.BehaviorBaseline(harbour, assessed, "sol", "liv");
        Check.That(speaker.SpeechSamples == 1 && speaker.Samples == 1 && speaker.TypicalWords == 6 &&
            speaker.Typical("trust") == 88 && speaker.Evidence.All(e => e.Evidence == words),
            "The live line is counted once in full, even if an observation cites only two words.");
        Console.WriteLine("Passed behavior baselines, verified speech and actions, audience, role identity, timing and reload.");
    }
}
