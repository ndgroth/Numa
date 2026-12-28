using Numa.Core;
using System.Text.Json;

namespace Numa.Checks;

internal static class ProfileRelationshipChecks
{
    internal static void Run()
    {
        Predictions();
        Relationships();
        Planning();
        Console.WriteLine("Passed observer-specific prediction, relationship graph, correction, deadline and later initiative checks.");
    }

    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    private static void Predictions()
    {
        var book = ProfileMemoryChecks.Room(true).WithProfileBaseline([]);
        var start = StoryEngine.Start(book);
        Reading Say(Reading state, string words) => CharacterDialogue.Speak(book, state, "liv", words, null).State;
        var once = Say(start, "Thanks.");
        var twice = Say(once, "Thank you.");
        var routine = Say(twice, "Merci.");
        var usual = Say(routine, "Thank you.");
        var unusual = Say(usual, "I refuse.");
        var restored = Reload(unusual);
        var aside = Say(restored, "There is a bridge.");
        var ambiguous = Say(Say(start, "There is a bridge."), "There is a stream.");
        var forecast = ProfileTimeline.Forecasts(book, twice, "liv", "sol");
        Check.That(ProfileTimeline.Forecasts(book, once, "liv", "sol").Count == 0 &&
            forecast.Any(f => f.Expected == "Thanks" && f.Samples == 2) &&
            ProfileTimeline.Expectations(book, restored, "liv", "sol").Count == 0 &&
            ProfileTimeline.Forecasts(book, restored, "liv", "sol").Count == 0 &&
            ProfileTimeline.Forecasts(book, restored, "kim", "sol").Count == 0 &&
            !ProfileTimeline.Episodes(book, restored, "liv", "sol").Any(e => e.Kind == "surprise"),
            "A repeated opening is a habit. A refusal without a matching prompt is not a failed prediction.");
        int? Metric(Reading state, string key) => ProfileTimeline.Active(book, state, "liv", "sol").Directed(key);
        Check.That(Metric(start, "familiarity") == null && Metric(once, "familiarity") < Metric(usual, "familiarity") &&
            Metric(restored, "predictability") == null &&
            ProfileTimeline.Intentions(book, restored, "liv", "sol").Any(p => p.Kind == "respect" && p.Status == "pending") &&
            SocialDynamics.Transcript(StoryEngine.Apply(book, restored, "b7")) == null,
            "Repeated openings cannot grant certainty or an opportunity to press a refusal.");
        Check.That(ProfileTimeline.Intentions(book, aside, "liv", "sol")
                .All(p => p.Kind != "reciprocate" || p.Status == "abandoned") &&
            ProfileTimeline.Forecasts(book, ambiguous, "liv", "sol").Count == 0 &&
            ProfileTimeline.Expectations(book, aside, "liv", "sol").Count == 0,
            "Unclassified statements do not create predictions, trigger surprises or reopen abandoned plans.");
        ContextualReplies();
    }

    // Matched dialogue receipts let us control the response independently
    // of the current selection rule. Both speakers and both listeners must
    // have the complete delivery that a replay would require.
    internal static Reading Delivered(Reading prior, string opening, string words, string response, bool company = false)
    {
        int revision = prior.Revision + 1;
        string id = prior.SceneId;
        var state = prior with
        {
            Revision = revision, Minute = prior.Minute + 1,
            Turns = [..prior.Turns, new() { SceneId = id, FromSceneId = id, Revision = revision,
                Minute = prior.Minute + 1, ActionId = "speech", Passage = "“" + opening + "”",
                Speech = [new(0, opening.Length + 2, "sol")] }],
            SocialHistory = [..prior.SocialHistory, new(revision, id, "conversation", "liv", "sol", "exchange")
            {
                Minute = prior.Minute + 1, Detail = "“" + words + "”", Response = response,
                Speech = [new(0, words.Length + 2, "liv")]
            }],
            CharacterMemories = [..prior.CharacterMemories,
                new("sol", "liv", "said-to", opening, id, revision),
                new("liv", "sol", "heard-from", opening, id, revision),
                new("liv", "sol", "said-to", words, id, revision),
                new("sol", "liv", "heard-from", words, id, revision)]
        };
        if (company) state.CharacterMemories.Add(new("kim", "sol", "overheard-speech", opening, id, revision));
        return state;
    }

    private static void ContextualReplies()
    {
        var book = ProfileMemoryChecks.Room();
        var actions = book.Scenes[0].Actions;
        actions.Add(new() { Id = "tell", Label = "Confide in Liv", Passage = "Sol speaks." });
        actions.Add(new() { Id = "other", Label = "Confide in Liv about the bell", Passage = "Sol speaks." });
        actions.Add(new() { Id = "lift", Label = "Help Liv", Passage = "Sol helps." });
        actions.Add(new() { Id = "ask", Label = "Ask Liv for help", Passage = "Sol asks." });
        book = book.WithProfileBaseline([]);
        var start = StoryEngine.Start(book);
        const string privateTopic = "I confess I lost the chart.";
        static Reading Support(Reading s) => Delivered(s, privateTopic, "Please go on.", "inviting");
        static Reading Hostile(Reading s) => Delivered(s, privateTopic, "You idiot.", "challenge");
        var twice = Support(Support(start));
        var consistent = Support(Support(twice));
        var hostile = Hostile(Hostile(Hostile(Hostile(start))));
        var outlier = Reload(Delivered(consistent, privateTopic, "What happened?", "clarify"));
        var unrelated = Delivered(consistent, "I confess I lost the bell.", "What happened?", "clarify");
        var highStakes = Delivered(consistent, "I will hurt you.", "What happened?", "clarify");
        var prior = ProfileTimeline.Expectations(book, consistent, "sol", "liv");
        var audit = ProfileTimeline.Expectations(book, outlier, "sol", "liv");
        int? Accuracy(Reading s) => ProfileTimeline.Active(book, s, "sol", "liv").Directed("predictability");
        Check.That(prior is [{ Expected: "Support", Actual: "Support", Surprise: 0 }, { Surprise: 0 }] &&
            audit.First() is { Samples: 4, Expected: "Support", Actual: "Question", Surprise: >= 70, Significance: > 0 } &&
            audit.Skip(1).SequenceEqual(prior) && Accuracy(consistent) == 100 && Accuracy(hostile) == 100 &&
            Accuracy(outlier) == 67 && ProfileTimeline.Episodes(book, outlier, "sol", "liv").Any(e => e.Kind == "surprise") &&
            ProfileTimeline.Objectives(book, outlier, "sol", "liv")
                .Any(g => g.Kind == "reconsider" && g.FromRevision == outlier.Revision),
            "Only the earlier replies can predict an answer. A real exception changes accuracy and can prompt reconsideration.");
        var missing = outlier with { CharacterMemories = outlier.CharacterMemories
            .Where(m => m.Revision != outlier.Revision || m.Kind != "heard-from").ToList() };
        var otherRoom = ProfileMemoryChecks.Room(true).WithProfileBaseline([]);
        var publicAnswer = Delivered(consistent, privateTopic, "What happened?", "clarify", company: true);
        Check.That(new[] { missing, unrelated, highStakes }.All(s =>
                ProfileTimeline.Expectations(book, s, "sol", "liv").SequenceEqual(prior)) &&
            ProfileTimeline.Expectations(otherRoom, publicAnswer, "sol", "liv").SequenceEqual(prior) &&
            ProfileTimeline.Expectations(book, outlier with { SceneId = "end" }, "sol", "liv").Count == 0 &&
            ProfileTimeline.Expectations(book, outlier, "liv", "sol").Count == 0 &&
            !JsonSerializer.Serialize(audit).Contains("chart", StringComparison.Ordinal),
            "A different topic, audience, threat, missing delivery, detached scene or reversed direction cannot test this forecast.");

        ProfileAnticipation? Feeling(Reading s) => ProfileTimeline.Anticipation(book, s, "sol", "liv");
        Check.That(Feeling(twice) is { Emotion: "hope", Samples: 2, Intensity: > 0 } &&
            Feeling(consistent) == Feeling(Reload(consistent)) && Feeling(hostile) is { Emotion: "anxiety", Samples: 4 } &&
            Feeling(hostile with { Minute = hostile.Minute + 15 })?.Intensity < Feeling(hostile)?.Intensity &&
            Feeling(hostile with { Minute = hostile.Minute + 30 }) == null &&
            Feeling(hostile with { ProfileInfluences = [new("sol", "liv", true)] }) == null &&
            Feeling(hostile with { Directives = [new(0, "sol", "freedom", "faithful")] }) == null &&
            Feeling(unrelated) == null && Feeling(outlier) == null &&
            ProfileTimeline.Active(book, consistent, "sol").Personal("hope") == null,
            "Anticipation follows current evidence, fades after a pause and never creates its own evidence.");

        ChoicePreference Explain(Reading s, string action) => ProfileTimeline.ExplainChoice(book, s, action)!;
        bool Contributes(Reading s, string action, string trait, int sign) =>
            Explain(s, action).Contributions.Any(c => c.Trait == trait && Math.Sign(c.Adjustment) == sign);
        Reading Edit(params (string Key, int Score)[] values) => start with
        {
            ProfileEdits = values.Select(v => new ProfilePoint("sol", "liv", v.Key, 1, 0, v.Score, true)).ToArray()
        };
        Check.That(Contributes(consistent, "tell", "predictability", 1) &&
            Contributes(hostile, "tell", "predictability", -1) &&
            Explain(consistent, "other").Contributions.All(c => c.Trait != "predictability") &&
            Explain(Edit(("predictability", 100)), "tell").Contributions.All(c => c.Trait != "predictability"),
            "Reliable hostility discourages disclosure. Reliability alone and a prediction about another subject carry no vote.");
        Check.That(Contributes(Edit(("emotionalInvestment", 90)), "lift", "emotionalInvestment", 1) &&
            Explain(Edit(("affection", 90), ("loyalty", 90)), "lift")
                .Contributions.All(c => c.Trait != "emotionalInvestment") &&
            Contributes(Edit(("dependence", 70), ("dependencyAwareness", 90)), "ask", "dependencyAwareness", 1) &&
            Explain(Edit(("dependencyAwareness", 90)), "ask").Contributions.All(c => c.Trait != "dependencyAwareness"),
            "Independent investment can matter to an offer of help. Recognizing reliance requires actual dependence.");
    }

    private static void Relationships()
    {
        static ProfilePoint Link(string trait, int value, int chapter = 1) =>
            new("liv", "sol", trait, chapter, 0, value, true);
        var book = ProfileMemoryChecks.Room().WithProfileBaseline([
            Link("authority", 90), Link("submissiveness", 10), Link("dependence", 81), Link("affection", 81),
            Link("trust", 30), Link("trust", 50, 2), Link("respect", 70), Link("loyalty", 89),
            new("sol", "liv", "trust", 1, 0, 12, true)
        ]).WithAuthorProfiles([Link("trust", 40)]);
        var state = StoryEngine.Start(book);
        var profile = ProfileTimeline.Active(book, state, "liv", "sol");
        Check.That(profile.Directed("emotionalDependence") == 81 && profile.Directed("powerImbalance") == 90 &&
            profile.Directed("emotionalInvestment") == 85 && profile.Directed("vulnerability") == 49 &&
            profile.Directed("perceivedAuthority") == null && profile.Directed("dependencyAwareness") == null &&
            profile.Directed("leverage") == null && profile.Directed("intimidation") == null &&
            profile.Directed("idealization") == null && profile.Directed("emotionalSafety") == null,
            "Relationship measures need their own evidence. Dependence alone cannot establish insight, power or safety.");
        var edited = state with { ProfileEdits = [Link("trust", 75), Link("powerImbalance", 0)] };
        var levels = ProfileTimeline.Graph(book, edited, "liv", "trust", 1, 0);
        Check.That(levels.Single(p => p.ActorId == "liv") is
                { Manuscript: 30, Author: 40, Actual: 75, Expressed: null, Perceived: null } &&
            levels.Single(p => p.ActorId == "sol").Actual == 12 &&
            ProfileTimeline.Graph(book, edited, "liv", "powerImbalance", 1, 0) is [{ Actual: 0 }] &&
            ProfileTimeline.Graph(book, edited, "liv", "trust", 1, 0, new HashSet<string> { "kim" }).Count == 0 &&
            ProfileTimeline.Graph(book, state, "liv", "powerImbalance", 1, 0) is [{ Actual: 90, Reason: not null }] &&
            ProfileTimeline.Graph(book, state, "liv", "trust", 2, 0).Single(p => p.ActorId == "liv").Change == 10,
            "Graph edges preserve direction, all three score sources, explicit zero, scope and changes.");
        const string statement = "I am in charge, and I rely on you.";
        var speech = CharacterDialogue.Speak(book, state, "liv", statement, null).State;
        speech.Turns[^1] = speech.Turns[^1] with
        {
            ObservedExchange = new("liv", "sol", [
                new("authority", 70, 91, statement, false),
                new("dependence", 75, 91, statement, false)])
        };
        var heard = Reload(speech);
        var afterward = ProfileTimeline.Active(book, heard, "liv", "sol");
        Check.That(afterward.Directed("perceivedAuthority") == 70 && afterward.Directed("leverage") == 75 &&
            ProfileTimeline.Active(book, heard, "sol", "liv").Directed("dependencyAwareness") == 75 &&
            ProfileTimeline.Graph(book, heard, "liv", "dependence", 1, 0)
                .Single(p => p.ActorId == "sol") is { Actual: null, Expressed: 75, Perceived: 75 },
            "An observation can change a listener's assessment and remains separate from the other person's actual state.");
        var partial = Reload(speech);
        partial.Turns[^1] = partial.Turns[^1] with
        {
            ObservedExchange = new("liv", "sol", [new("dependence", 75, 91, "rely on you", false)])
        };
        Check.That(ProfileTimeline.Active(book, partial, "sol", "liv").Directed("dependencyAwareness") == null,
            "A partial quote about reliance cannot establish an admission.");
        var tension = state;
        const string demand = "I will hurt you.";
        for (int i = 0; i < 2; i++)
        {
            tension = CharacterDialogue.Speak(book, tension, "liv", demand, null).State;
            tension.Turns[^1] = tension.Turns[^1] with
            {
                ObservedExchange = new("liv", "sol", [new("coerciveness", 85, 40, demand, false)])
            };
            tension = Reload(tension);
        }
        var wary = ProfileTimeline.Active(book, tension, "liv", "sol");
        Check.That(wary.Directed("intimidation") is > 0 and <= 85 &&
            wary.Directed("emotionalSafety") is < 55 && wary.Directed("idealization") != null,
            "Repeated adverse conduct can reduce felt safety. Discounting it and yielding have separate requirements.");
    }

    private static void Planning()
    {
        var book = ProfileMemoryChecks.Room(true);
        foreach (var (id, chapter) in new[] { ("market", 3), ("garden", 12) })
        {
            book.Scenes[0].Actions.Add(new() { Id = "to-" + id, Label = $"Go to the {id}",
                Passage = $"Sol arrives at the {id}.", Minutes = chapter == 12 ? 12 * 1440 : 0, To = id });
            book.Scenes.Add(new() { Id = id, Title = "Meeting", Chapter = chapter, Location = id,
                ViewpointId = "sol", ViewpointName = "Sol", Passage = "Liv and Sol meet in private.",
                People = [new() { Id = "liv", Name = "Liv", CanConverse = true, HearsSpeech = true,
                    SubjectName = "Sol", ObservesActions = true }],
                Actions = [new() { Id = "pause-" + id, Label = "Wait a moment", Passage = "Sol waits.", Minutes = 1 },
                    new() { Id = "finish-" + id, Label = "Leave", Passage = "Sol leaves.", To = "end" }]
            });
        }
        book = book.WithProfileBaseline([]);
        var start = StoryEngine.Start(book);
        var witnessed = StoryEngine.Apply(book, start, "q7");
        IReadOnlyList<ProfileIntention> Plans(Reading state) =>
            ProfileTimeline.Intentions(book, state, "liv", "sol");
        Check.That(Plans(start).Count == 0 && Plans(witnessed) is [{ Status: "pending", OriginRevision: 1 }] &&
            SocialDynamics.Transcript(witnessed) == null, "A pending concern waits while another person is present.");
        var meeting = Reload(StoryEngine.Apply(book, Reload(witnessed), "to-market"));
        var expired = StoryEngine.Apply(book, witnessed, "to-garden");
        var skipped = StoryEngine.Apply(book, start, "to-market");
        Check.That(SocialDynamics.Transcript(meeting) is
                { Response: "initiative", ProfileReaction: { Objective: "verify", EpisodeRevision: 1 } } &&
            Plans(meeting) is [{ Status: "fulfilled", Kind: "verify" }] &&
            SocialDynamics.Transcript(StoryEngine.Apply(book, meeting, "pause-market")) == null &&
            Plans(expired) is [{ Status: "expired" }] && SocialDynamics.Transcript(expired) == null &&
            Plans(skipped).Count == 0 && SocialDynamics.Transcript(skipped) == null &&
            Plans(witnessed) is [{ Status: "pending" }],
            "A later private meeting can complete one attributed intention without reviving an expired or skipped plan.");
        var pressure = CharacterDialogue.Speak(book, start, "liv", "I will hurt you.", null).State;
        var settled = CharacterDialogue.Speak(book, pressure, "liv", "I take that back.", null).State;
        Check.That(Plans(settled).Any(p => p.Kind == "limit" && p.Status == "abandoned") &&
            Plans(settled with { Directives = [new(0, "sol", "freedom", "faithful")] }).Count == 0,
            "An explicit withdrawal can cancel an intention. Faithful mode does not initiate a pursuit.");
    }
}
