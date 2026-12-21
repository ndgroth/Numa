using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class MatchedHistoryChecks
{
    internal static async Task RunAsync()
    {
        CheckReadingTransitions();
        await VisibleConsequencesAsync();
        var parcel = AutonomousStory.Edition(false);
        var access = await MatchedHistory.CompareAsync(parcel, null, ["chart", "blue"], ["chart", "yellow"],
            ["quay", "decline", "keep"], opportunity: "ship");
        Check.That(access.Reloaded && access.FirstVisible is { Step: 2, Chapter: 3, Differences: ["access"] } &&
            access.Opportunity is { ActionId: "ship", Branch: "control", Step: 2, Applied: true, Rejected: true } &&
            access.Steps[^1].Differences.Length == 0 && access.Reconvergence.Contains("step 3"),
            "The label chosen two steps earlier controls dispatch. Trying the shipment leaves both readings free to return home.");
        var destination = await MatchedHistory.CompareAsync(parcel, null,
            ["chart", "blue", "quay", "decline", "ship"],
            ["chart", "yellow", "quay", "decline", "tow"], []);
        Check.That(destination.Reloaded && destination.FirstVisible is { Step: 0, Differences: ["destination"] },
            "The two parcels reach different endings.");

        var letters = Letters();
        const string next = "role.clerk.next";
        var repaired = await MatchedHistory.CompareAsync(letters, null, ["promise"], ["decline"], [next, "repair"]);
        Check.That(repaired.Reloaded && repaired.FirstVisible is { Step: 1, Chapter: 3, Differences: ["wording"] } &&
            repaired.Steps[^1].Differences.Length == 0 && repaired.Reconvergence.Contains("step 2"),
            "A chapter control reaches a different reply after a promise. Returning the letter repairs the breach.");
        var knowledge = await MatchedHistory.CompareAsync(letters, null, ["decline"], ["inspect"], [next]);
        Check.That(knowledge.FirstVisible is { Step: 0, Differences: ["knowledge"] } &&
            knowledge.Steps[^1].Differences.SequenceEqual(["knowledge"]),
            "An observed seal remains known on one route through a shared passage.");
        var hidden = await MatchedHistory.CompareAsync(letters, null, ["decline"], ["wait"], [next]);
        Check.That(hidden.FirstVisible == null && hidden.Opportunity == null && hidden.Reloaded,
            "Neither the immediate response nor an undisclosed event counts as a later effect.");
        var report = JsonSerializer.Serialize(new[] { repaired, knowledge, hidden });
        Check.That(!report.Contains("unobserved") && !report.Contains("seal") && !report.Contains("letter"),
            "A comparison reports the kind of change without exporting story text, private evidence or memories.");
        await Check.ThrowsAsync<InvalidOperationException>(() => MatchedHistory.CompareAsync(parcel, null,
            ["chart", "blue"], ["chart", "yellow"], ["quay", "decline", "ship"]),
            "A shared continuation cannot silently substitute a different action on the blocked route.");
        await Check.ThrowsAsync<ArgumentException>(() => MatchedHistory.CompareAsync(letters, null, [], [],
            Enumerable.Repeat(next, 321).ToArray()), "Oversized matched routes are rejected before replay.");
        await Check.ThrowsAsync<OperationCanceledException>(() => MatchedHistory.CompareAsync(letters, null,
            ["promise"], ["decline"], [next], new CancellationToken(true)), "Cancelled comparisons do no work.");

        var package = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(letters.Book, JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray());
        var review = new EditionReanalysis(package.Book, package.Guide);
        await review.CheckHistoriesAsync(letters, default);
        var paired = JsonSerializer.SerializeToElement(review.Report(package, package, 0), JsonSerializerOptions.Web)
            .GetProperty("historyReview").GetProperty("matchedHistories");
        Check.That(paired.GetProperty("reserved").GetInt32() <= paired.GetProperty("budget").GetInt32() &&
            paired.GetProperty("pairs").EnumerateArray().Any(pair =>
                pair.GetProperty("matched").EnumerateArray().Any(action => action.GetString() == next) &&
                pair.GetProperty("comparison").GetProperty("reloaded").GetBoolean() &&
                pair.GetProperty("comparison").GetProperty("firstVisible") is { ValueKind: JsonValueKind.Object } first &&
                first.GetProperty("differences")[0].GetString() == "wording"),
            "Studio records the first visible change after a replayed chapter turn within the comparison budget.");
    }

    private static async Task VisibleConsequencesAsync()
    {
        var book = SocialDynamicsChecks.Edition(23);
        book.Facts.Add(new() { Id = "token", Kind = "item", ReaderVisible = true, Label = "A brass token", KnownTo = ["ori"] });
        book.Facts.Add(new() { Id = "hidden", Kind = "item", ReaderVisible = true, Label = "A private token", KnownTo = ["tam"] });
        book.Scenes[0].Actions.AddRange([
            new() { Id = "claim", Label = "Claim the token", Passage = "Ori takes it.", Add = ["token"] },
            new() { Id = "aside", Label = "Step aside", Passage = "Ori steps aside.", Add = ["hidden"] },
            new() { Id = "pause", Label = "Pause here", Passage = "Ori pauses." }
        ]);
        book.Validate();
        var edition = new PublishedBook(book, new WorldGuide(), "checks", new Dictionary<string, string>());
        async Task Compare(string action, string category)
        {
            var result = await MatchedHistory.CompareAsync(edition, null, ["study", "pause"], ["study", action], ["time"]);
            Check.That(result.Reloaded && result.Steps.All(s => s.Differences.Contains(category)),
                $"the shared turn preserves a visible difference in {category}");
            var json = JsonSerializer.Serialize(result);
            Check.That(!json.Contains("token") && !json.Contains("steady") && !json.Contains("Movement"),
                "comparison reports omit narrative labels and private causes");
        }
        await Compare("help", "social context");
        await Compare("recover", "conditions");
        await Compare("lose", "development");
        await Compare("claim", "possessions");
        var unseen = await MatchedHistory.CompareAsync(edition, null, ["study","pause"], ["study","aside"], ["time"]);
        Check.That(unseen.Steps.All(s => !s.Differences.Contains("possessions")),
            "a receipt known only to another character cannot change visible inventory");
        Console.WriteLine("Passed visible social, development, condition and inventory comparisons.");
    }

    private static void CheckReadingTransitions()
    {
        var book = Letters();
        var state = StoryEngine.Apply(book.Book, StoryEngine.Start(book.Book), "decline");
        var passage = book.Scene("hall").Passage;
        const string marker = "The account continues.";
        var opening = new Moment("Reading", "hall", "Hall", 2, 0, [], marker + "\n\n" + passage, null, null, "authored");
        var control = new StoryAction { Id = "role.guide.next", Label = "Continue reading", To = "hall", Passage = marker };
        Check.That(CharacterReading.Open(book, state, opening, control).Text == passage &&
            CharacterReading.Open(book, state, opening).Text == opening.Text,
            "A navigation receipt is removed only when attached to a chapter control.");

        var courier = new ScenePerson { Id = "mei", Name = "Mei" };
        var scene = new Scene { Id = "port", ViewpointId = "pilot", People = [courier] };
        foreach (var (name, phrase) in new[] { ("chart", "the chart"), ("her coat", "her coat"),
            ("the keys", "the keys"), ("an envelope", "an envelope"), ("a ticket", "a ticket") })
        {
            var item = new PersonalItem(Guid.NewGuid(), name, "pilot", scene.Id);
            var transfer = IncidentalActions.Transfers(new BookEdition(), scene,
                state with { SceneId = scene.Id, PersonalItems = [item] }).Single();
            Check.That(transfer.Label == $"Give {phrase} to Mei" && transfer.Passage.Contains(phrase, StringComparison.Ordinal) &&
                IncidentalActions.HandoffLabel(item with { LentBy = courier.Id }, courier, false) == $"Return {phrase} to Mei",
                "A carried object's determiner appears exactly once in the command and its result.");
        }
    }

    private static PublishedBook Letters()
    {
        var book = new BookEdition
        {
            Id="letters", Edition="1.0", Title="The correspondence", Author="Fixture", Description="A promise.",
            FormatVersion=12, Cover="cover.png", StartScene="desk", IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present", Perspective="First person", Tone="Plain" },
            Facts=[
                new() { Id="promised", Kind="event", Label="I promised to carry the letter.", ReaderVisible=true },
                new() { Id="seal", Kind="knowledge", Label="The seal is cracked.", ReaderVisible=true },
                new() { Id="unobserved", Kind="event", Label="An unobserved visitor left.", ReaderVisible=false }
            ],
            Scenes=[
                new() { Id="desk", Title="Post", Location="Office", Chapter=1, ViewpointName="Camille",
                    Passage="The clerk wants me to carry a letter with a wax seal.",
                    Actions=[
                        new() { Id="promise", Label="Promise to carry it", Passage="I give my word.", To="hall", Add=["promised"] },
                        new() { Id="decline", Label="Decline the request", Passage="I shake my head.", To="hall" },
                        new() { Id="inspect", Label="Inspect the seal", Passage="I find a crack.", To="hall", Add=["seal"] },
                        new() { Id="wait", Label="Wait in the hall", Passage="I take a seat.", To="hall", Add=["unobserved"] }
                    ] },
                new() { Id="hall", Title="Waiting", Location="Hall", Chapter=2, ViewpointName="Camille",
                    Passage="I hear the clerk coming.",
                    Actions=[new() { Id="role.clerk.next", Label="Continue as Camille", Passage="The moment passes.", To="reply" }] },
                new() { Id="reply", Title="The reply", Location="Hall", Chapter=3, ViewpointName="Camille",
                    Passage="The clerk holds out a hand for the letter.",
                    Arrivals=[new() { Requires=["promised"], Passage="The clerk asks why I broke my word." }],
                    Actions=[new() { Id="repair", Label="Return the letter", Passage="I hand it back.", To="home", Remove=["promised"] }] },
                new() { Id="home", Title="Dusk", Location="Street", Chapter=4, ViewpointName="Camille",
                    Passage="The clerk locks the office behind us.", Ending=true }
            ]
        };
        book.Validate();
        return new(book, new WorldGuide(), "synthetic-letters", new Dictionary<string, string>());
    }
}
