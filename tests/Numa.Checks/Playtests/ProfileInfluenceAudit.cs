using Numa.Core;
using System.Text.Json;

namespace Numa.Checks;

// A paired intervention, never a count of the keys in a rule table.
internal static class ProfileInfluenceAudit
{
    private sealed record Trial(string Reply, string Words, string Wording, string Priorities, int? Outlook,
        string Menu, Dictionary<string, int> Weights, string Eligible);
    private sealed record Outcome(string Trait, string Scope, bool Reply, bool Words, bool Wording, bool Priorities,
        bool Interpretation, bool Menu, string[] WeightedChoices, string Role);

    private static readonly string[] Choices =
    [
        "Confide in Liv", "Ask Liv for help", "Help Liv", "Challenge Liv", "Order Liv to wait",
        "Apologize to Liv", "Warn Liv about the storm", "Protect Liv", "Share the reward with Liv",
        "Tell Liv the truth", "Lie to Liv", "Cheat at cards", "Honour the promise", "Examine the map",
        "Verify the account", "Weigh the consequences", "Make a plan", "Take the risk", "Check the rope before climbing",
        "Cross the dangerous bridge", "Lift the heavy crate", "Keep rowing", "Run to the dock", "Rest", "Seek a promotion",
        "Keep the money", "Analyse the evidence", "Imagine another route", "Try again", "Take a deep breath"
    ];

    private static BookEdition Fixture(bool company)
    {
        var book = ProfileMemoryChecks.Room(company);
        foreach (var (index, label) in Choices.Index())
            book.Scenes[0].Actions.Add(new() { Id = $"test{index}", Label = label, Passage = "Sol considers the situation." });
        book.Facts.Add(new() { Id = "missing", Label = "The gate is unlocked.", Kind = "knowledge", ReaderVisible = true });
        book.Scenes[0].Actions.Add(new() { Id = "locked", Label = "Open the gate", Passage = "Sol passes.", Requires = ["missing"] });
        book.Validate();
        return book.WithProfileBaseline([]);
    }

    private static Trial Exercise(BookEdition book, ProfileCharacteristic trait, int level)
    {
        var start = StoryEngine.Start(book);
        var site = book.FindScene(start.SceneId)!;
        Reading Set(string actor, string other)
        {
            ProfilePoint Point(string key, int amount) => new(actor, ProfileCharacteristic.Find(key)!.Directed ? other : null,
                key, 1, 0, amount, true, EditRevision: 0);
            var points = new List<ProfilePoint> { Point(trait.Key, level) };
            string? companion = trait.Key switch
            {
                "cruelty" or "sadism" or "desireToInflictPain" => "lackOfCompassion",
                "humiliation" or "lackOfCompassion" => "cruelty",
                "attraction" => "jealousy",
                "prejudice" => "rivalry",
                "dependencyAwareness" => "dependence",
                "familiarity" => "trust",
                "forgiveness" => "resentment",
                "intelligence" or "wisdom" => "recklessness",
                _ => null
            };
            if (companion != null) points.Add(Point(companion, 90));
            return start with { ProfileEdits = points.ToArray() };
        }
        var state = Set("sol", "liv");
        // Accuracy alone must have no direction. Supply verified past
        // opportunities to confide in the same place with this listener.
        if (trait.Key == "predictability" && site.People.Count == 1)
            for (int i = 0; i < 4; i++)
                state = ProfileRelationshipChecks.Delivered(state, "I confess I lost the chart.", "Please go on.", "inviting");
        var speaker = Set("liv", "sol");
        var available = StoryEngine.Available(book, state);
        var ranking = ProfileChoiceRanking.For(book, site, state)!;
        var weights = available.ToDictionary(a => a.Id, a => ranking.Preference(a));
        Check.That(!weights.ContainsKey("locked") && ProfileTimeline.Active(book, state, "sol", "liv").Value(trait.Key) == level,
            "An isolated score is applied only within the currently eligible pool.");
        var menu = StoryEngine.Suggest(book, state);
        Check.That(menu.Count <= 4 && menu.All(a => weights.ContainsKey(a.Id)), "Only eligible proposals reach the reader.");
        var responses = new List<string>();
        var decisions = new List<string>();
        foreach (var question in new[] { "What about the winch?", "Can you help me?", "What would you pay?" })
        {
            var next = CharacterDialogue.Speak(book, speaker, "liv", question, null).State;
            var reply = SocialDynamics.Transcript(next);
            decisions.Add(reply?.Response ?? "silent");
            responses.Add(reply?.Detail ?? "");
        }
        var psychology = ProfileTimeline.Psychology(book, speaker, "liv", "sol");
        var wording = ProfileTimeline.NarrativeCadence(book, site, state,
            "Sol’s beauty, Sol’s femininity and Sol’s seductiveness. Sol’s body fat and Sol’s promiscuity. " +
            "Sol’s desire to dominate Liv is mentioned.", site.Actions.First(a => a.Label == "Help Liv"));
        const string slight = "You are beneath me.";
        var perception = CharacterDialogue.Speak(book, speaker, "liv", slight, null).State;
        perception.Turns[^1] = perception.Turns[^1] with
        {
            ObservedExchange = new("liv", "sol", [new("contempt", 70, 40, slight, false)])
        };
        perception = ProfileTimeline.RecordImpressions(book, speaker, perception);
        var impression = ProfileTimeline.Perception(book, perception, "liv", "sol") ??
            throw new InvalidOperationException("The listener missed the controlled delivery.");
        var pressured = ProfileTimeline.Reply(book, speaker, "liv", "sol", true, out _, "Will you answer?");
        decisions.Add(pressured?.ToString() ?? "none");
        return new(string.Join("|", decisions), string.Join("|", responses), wording.ToString(),
            string.Join("|", psychology.Motivations.Select(m => (m.Kind, m.Priority))),
            impression.Perceived,
            string.Join("|", menu.Select(m => m.Id)), weights, string.Join("|", available.Select(a => a.Id)));
    }

    internal static async Task RunAsync(string path)
    {
        var fixtures = new[] { Fixture(false), Fixture(true) };
        var results = new List<Outcome>();
        foreach (var trait in ProfileCharacteristic.Defaults)
        {
            bool reply = false, words = false, wording = false, motives = false, outlook = false, menu = false;
            var affected = new HashSet<string>();
            foreach (var book in fixtures)
            {
                var low = Exercise(book, trait, 10);
                var high = Exercise(book, trait, 90);
                Check.That(low.Eligible == high.Eligible, $"{trait.Label} did not create an unsupported option.");
                reply |= low.Reply != high.Reply;
                words |= low.Words != high.Words;
                wording |= low.Wording != high.Wording;
                motives |= low.Priorities != high.Priorities;
                outlook |= low.Outlook != high.Outlook;
                menu |= low.Menu != high.Menu;
                foreach (var (id, score) in high.Weights)
                    if (low.Weights[id] != score) affected.Add(book.Scenes[0].Actions.FirstOrDefault(a => a.Id == id)?.Label ?? "Available interaction");
            }
            results.Add(new(trait.Key, trait.Directed ? "directed" : "personal", reply, words, wording, motives,
                outlook, menu, affected.Order().ToArray(),
                reply || menu || outlook || affected.Count > 0 ? "response, interpretation or choices" :
                words || wording ? "wording" : motives ? "motivation" : "no difference in these cases"));
        }
        var report = new { version = 1, cases = "Private and public encounters on a fictional pier. Each pair compares 10% and 90% on a single trait. An interacting trait is held constant where applicable. The predictability case includes four matched earlier replies in private. The familiarity case holds trust at 90%. The pressure probe also tests the response rule directly. A null effect is limited to this fixture.",
            results, summaries = results.CountBy(r => r.Role).ToDictionary() };
        await File.WriteAllBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(report,
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
        Console.WriteLine($"Paired influence checks · {results.Count} traits · {results.Count(r => r.Reply)} responses · " +
            $"{results.Count(r => r.Words)} wordings · {results.Count(r => r.WeightedChoices.Length > 0)} choices · " +
            $"{results.Count(r => r.Priorities)} motivations · {results.Count(r => r.Interpretation)} perceptions.");
        Console.WriteLine("No difference in these cases · " + string.Join(", ", results.Where(r => r.Role.StartsWith("no ")).Select(r => r.Trait)));
    }
}
