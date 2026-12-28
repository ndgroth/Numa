using System.Text;
using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ProfileVoiceChecks
{
    private const string Question = "Can you hear the bell?";
    private const string Hidden = "The folded note in the watchmaker’s pocket.";

    private sealed class Writer : IStoryProvider
    {
        public bool Enabled => true;
        internal List<(string Instruction, string Payload)> Calls { get; } = [];

        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((instruction, JsonSerializer.Serialize(input, JsonSerializerOptions.Web)));
            return Task.FromResult<JsonElement?>(null);
        }
    }

    internal static (BookEdition Book, Reading State) Crossing(params string[] lines) =>
        Tagged(lines.Select(line => ("Liv said to Sol, ", line, "")).ToArray());

    private static (BookEdition Book, Reading State) Tagged(params (string Before, string Words, string After)[] lines)
    {
        var speech = new List<SpokenSpan>();
        var passage = new StringBuilder("Sol nodded.\nSol nodded twice.\nLiv interrupted Sol.\nLiv interrupted.\n");
        foreach (var (before, words, after) in lines)
        {
            passage.Append(before);
            speech.Add(new(passage.Length, words.Length + 2, "liv"));
            passage.Append('“').Append(words).Append('”').Append(after).Append('\n');
        }
        static ScenePerson Liv() => new()
        {
            Id = "liv", Name = "Liv", CanConverse = true, HearsSpeech = true, SubjectName = "Sol"
        };
        var book = new BookEdition
        {
            Id = "moorings", Edition = "2", FormatVersion = 6, Title = "The Moorings", Author = "Author",
            StartScene = "day", Cover = "cover.png", Description = "Two mornings at the harbour.",
            IncidentalPolicy = new(), NarrativeStyle = new() { Tense = "Past", Perspective = "Third", Tone = "Quiet" },
            Characters = [new() { Id = "sol", Name = "Sol" }, new() { Id = "liv", Name = "Liv" }],
            Scenes = [
                new() { Id = "day", Chapter = 1, ViewpointId = "sol", ViewpointName = "Sol", Title = "Dock",
                    Location = "Pier", Passage = passage.ToString().TrimEnd(), Speech = speech, People = [Liv()],
                    Actions = [new() { Id = "k", Label = "Cross the yard", Passage = "Sol crossed the yard.", To = "boat" }] },
                new() { Id = "boat", Chapter = 2, ViewpointId = "sol", ViewpointName = "Sol", Title = "Bell",
                    Location = "Deck", Passage = "The bell hung from a hook.", People = [Liv()],
                    Actions = [new() { Id = "j", Label = "Go ashore", Passage = "Sol went ashore.", To = "end" }] },
                new() { Id = "end", Chapter = 3, ViewpointId = "sol", ViewpointName = "Sol", Title = "Pier",
                    Location = "Pier", Passage = "Sol stopped by the gate.", Ending = true }
            ]
        };
        var start = StoryEngine.Start(book);
        book = book.WithBehaviorPatterns(ProfileConduct.Patterns(book, ProfileCast.Empty, default));
        var crossed = StoryEngine.Apply(book, start, "k");
        return (book, crossed with { Turns = [crossed.Turns[0] with { ObservedPassage = true }] });
    }

    internal static async Task RunAsync()
    {
        var formal = Crossing("Please, fetch the azimuth.", "May I see the tally?", "No, thank you.", "No, thank you, sir.");
        var relaxed = Crossing("Well, I’ve found it.", "So, we’ve got time?", "No. Leave it there.", "No. I won’t.");
        var first = ProfileTimeline.Voice(formal.Book, formal.State, "liv", "sol");
        var second = ProfileTimeline.Voice(relaxed.Book, relaxed.State, "liv", "sol");
        Check.That(first is { SpeechSamples: 4, Refusals: 2, TypicalWords: 4, Interruptions: 2 } &&
            second is { SpeechSamples: 4, Refusals: 2, TypicalWords: 4 } &&
            first.Style(false).HasFlag(ProfileCadence.FormalVoice | ProfileCadence.PoliteNo) &&
            second.Style(false).HasFlag(ProfileCadence.ContractedVoice | ProfileCadence.FirmNo) &&
            !first.Patterns.SequenceEqual(second.Patterns),
            "Equal-length speech can differ in register, punctuation, address and the way a refusal is stated.");
        var missed = formal.State with { Turns = [formal.State.Turns[0] with { ObservedPassage = false }] };
        var masked = formal.Book.WithReviewedContacts(new Dictionary<string, IReadOnlyList<ScenePerson>>
        {
            ["boat"] = [new() { Id = "liv", Name = "The guide", HearsSpeech = true, CanConverse = true }]
        });
        Check.That(ProfileTimeline.Voice(formal.Book, missed, "liv", "sol").SpeechSamples == 0 &&
            ProfileTimeline.Voice(masked, formal.State, "liv", "sol").SpeechSamples == 0 &&
            ProfileTimeline.Voice(formal.Book, formal.State, "liv", "unrelated").Refusals == 0 &&
            ProfileTimeline.Voice(formal.Book, formal.State, "sol", "liv").GestureSamples == 2,
            "Unseen or concealed lines do not teach a voice. Gestures and directed lines stay with their own speaker.");
        var invitation = new ProfilePoint("liv", "sol", "kindness", 2, 0, 94, true, Hidden);
        static Reading Ask((BookEdition Book, Reading State) route, ProfilePoint intent) =>
            CharacterDialogue.Speak(route.Book, route.State with { ProfileEdits = [intent] }, "liv", Question, null).State;
        var reserved = Ask(formal, invitation);
        var casual = Ask(relaxed, invitation);
        Check.That(SocialDynamics.Transcript(reserved) is { Response: "inviting", Detail: { } a } &&
            SocialDynamics.Transcript(casual) is { Response: "inviting", Detail: { } b } && a != b &&
            !a.Contains("azimuth") && !b.Contains("found it") && reserved.Facts.SequenceEqual(casual.Facts) &&
            SocialDynamics.Transcript(JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(reserved))!)?.Detail == a,
            "Offline invitations change wording without reusing earlier details or altering the saved decision.");
        var refusal = invitation with { Trait = "dismissiveness" };
        Check.That(SocialDynamics.Transcript(Ask(formal, refusal)) is { Response: "refused", Detail: { } polite } &&
            SocialDynamics.Transcript(Ask(relaxed, refusal)) is { Response: "refused", Detail: { } firm } &&
            polite != firm && polite.Contains("No") && firm.Contains("No"),
            "The same established refusal remains a refusal in both registers.");
        var lead = Crossing("So, what happened?", "So, is that all?", "So, we try again?");
        var prompt = SocialDynamics.Transcript(Ask(lead, invitation));
        Check.That(prompt is { Response: "inviting", Detail: { } connective } && connective.Contains("So,") &&
            !connective.Contains("what happened") && !connective.Contains("try again"),
            "A repeated opening can change local vocabulary without quoting any earlier assertion.");
        await Privacy(formal.Book, formal.State, invitation);
        Audiences();
        var dry = Tagged(("Liv said dryly, ", "Another fine forecast.", ""),
            ("", "That was prompt,", " Liv replied dryly."));
        var playful = Tagged(("Liv joked, ", "The planks can swim.", ""),
            ("", "Still counting the buoys?", " Liv teased Sol."));
        var ironic = Tagged(("Liv said sarcastically, ", "Excellent seamanship.", ""),
            ("", "A splendid landing,", " Liv remarked with irony."));
        var uncertain = Tagged(("Liv joked, ", "A splendid landing.", ""),
            ("Liv joked, ", "A splendid landing!", ""),
            ("Liv did not joke, ", "Another fine forecast.", ""),
            ("Sol joked, ", "At least it floats.", ""),
            ("Liv might have joked, ", "What a day!", ""),
            ("Liv joked with Someone, ", "The planks can swim.", ""));
        static ProfileCadence Tone((BookEdition Book, Reading State) route) =>
            ProfileTimeline.Voice(route.Book, route.State, "liv", "sol").Style(false) & ProfileCadence.Tone;
        Check.That(Tone(dry) == ProfileCadence.Dry && Tone(playful) == ProfileCadence.Playful &&
            Tone(ironic) == ProfileCadence.Ironic && Tone(uncertain) == 0 &&
            Tone(Crossing("Perfect!", "Wonderful!", "Very funny!")) == 0 &&
            ProfileTimeline.Voice(playful.Book, playful.State, "liv", "sol").Patterns.Any(p => p.Contains("teases")) &&
            (ProfileTimeline.Voice(playful.Book, playful.State, "liv", "someone").Style(false) & ProfileCadence.Tone) == 0,
            "Delivery requires distinct, corroborated speaker tags. A name mismatch, negation, punctuation or a different listener cannot supply them.");
        var explanatory = Crossing("I came because the boat was late.", "I left because the wind changed.",
            "The wind has dropped, which means we can row.");
        var hedging = Crossing("Perhaps the fog will lift.", "I suppose the wind might change.", "It seems the tide is turning.");
        var detailed = Crossing("Unusual fluctuations require immediate attention from experienced harbour officials.",
            "Accurate measurements provide sufficient information for subsequent navigation decisions.",
            "Additional precautions during winter crossings prevent unnecessary delays in departure.");
        Check.That(ProfileTimeline.Voice(explanatory.Book, explanatory.State, "liv", "sol")
                is { ExplanationPercent: 100, MedianWordLength: > 0 } &&
            ProfileTimeline.Voice(hedging.Book, hedging.State, "liv", "sol").QualificationPercent == 100 &&
            ProfileTimeline.Voice(detailed.Book, detailed.State, "liv", "sol").Style(false).HasFlag(ProfileCadence.Elaborate),
            "Only distinct attributed lines teach explanatory structures, qualifications or elaborate diction.");
        var directive = Crossing("Show me the inventory.", "Pass me the scale.", "Hand me my gloves.");
        var statements = Crossing("Now, the motor is quiet.", "Now, the latch is down.", "Now, the room is empty.");
        var clarification = invitation with { TargetId = null, Trait = "fear" };
        Structure(directive, statements, invitation, clarification);
        Sweep([formal, relaxed, lead, dry, playful, ironic, explanatory, hedging, detailed, directive, statements],
            [invitation, clarification, refusal]);
        Console.WriteLine("Passed learned delivery, verified gestures, audience, refusal and voice privacy checks.");
    }

    private static void Structure((BookEdition Book, Reading State) directive,
        (BookEdition Book, Reading State) statements, ProfilePoint invitation, ProfilePoint clarification)
    {
        var reasons = Crossing("I taped the seam, which is why the case stayed dry.",
            "The tank was empty. That’s why I opened the reserve.", "For that reason I waited outside.");
        var questions = Crossing("Was it because the lock jammed?", "Is that why you left?", "Because the light failed?");
        Check.That(ProfileTimeline.Voice(reasons.Book, reasons.State, "liv", "sol").ExplanationPercent == 100 &&
            ProfileTimeline.Voice(questions.Book, questions.State, "liv", "sol").ExplanationPercent == 0,
            "Several constructions can give a reason. Asking about a possible cause does not establish that habit.");

        static string Reply((BookEdition Book, Reading State) route, ProfilePoint intent)
        {
            var before = route.State with { ProfileEdits = [intent] };
            var after = CharacterDialogue.Speak(route.Book, before, "liv", "Is it nearly time?", null).State;
            return SocialDynamics.Transcript(after)?.Detail ?? "";
        }
        var command = Reply(directive, invitation);
        var request = Reply(directive, clarification);
        var statement = Reply(statements, invitation);
        Check.That(command.StartsWith("“Tell me ", StringComparison.Ordinal) && command.Count(c => c == '.') == 1 &&
            request.StartsWith("“Tell me, ", StringComparison.Ordinal) && request.Contains('?') &&
            statement.StartsWith("“Now, ", StringComparison.Ordinal) && !statement.Contains('?') &&
            Reply(statements, clarification).Contains('?'),
            "A compact directive can ask for more detail. A habitual opener keeps the speaker’s statement or question form.");
        foreach (var intent in new[] { invitation, clarification })
        {
            var reply = Reply(reasons, intent);
            Check.That(reply.Contains("because") && !reply.Contains("seam") && !reply.Contains("reserve") &&
                !reply.Contains(Hidden) && !reply.Contains("Liv") && !reply.Contains("Sol"),
                "The speaker can give a conversational reason without inventing a cause in the story.");
        }
    }

    private static void Sweep((BookEdition Book, Reading State)[] voices, ProfilePoint[] dispositions)
    {
        string[] questions = [Question, "Did you see the boat?", "Is the tide turning?"];
        var learned = new HashSet<string>();
        var untrained = new HashSet<string>();
        int pairs = 0, changed = 0;
        foreach (var (book, state) in voices)
        foreach (var question in questions)
        foreach (var intent in dispositions)
        {
            var before = state with { ProfileEdits = [intent] };
            var unseen = before with { Turns = [before.Turns.Single() with { ObservedPassage = false }] };
            var control = SocialDynamics.Transcript(CharacterDialogue.Speak(book, unseen, "liv", question, null).State);
            var trial = CharacterDialogue.Speak(book, before, "liv", question, null).State;
            var answer = SocialDynamics.Transcript(trial);
            var reload = JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(trial))!;
            var repeat = JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(before))!;
            var replay = SocialDynamics.Transcript(CharacterDialogue.Speak(book, repeat, "liv", question, null).State);
            var tone = ProfileTimeline.Voice(book, state, "liv", "sol").Style(false) & ProfileCadence.Tone;
            Check.That(control?.Detail != null && answer?.Detail != null &&
                answer.Response == (intent.Trait switch { "kindness" => "inviting", "fear" => "clarifying", _ => "refused" }) &&
                control.Response == answer.Response && replay?.Detail == answer.Detail &&
                (tone == 0 || answer.Response != "refused" || answer.Detail == control.Detail) &&
                SocialDynamics.Transcript(reload)?.Detail == answer.Detail &&
                !answer.Detail.Contains(Hidden) && !answer.Detail.Contains("94%") &&
                !ProfileTimeline.BehaviorBaseline(book, state, "liv", "sol").Evidence.Any(e =>
                    e.Kind is "speech" or "question" or "reply" && answer.Detail.Contains(e.Evidence, StringComparison.Ordinal)),
                "The matched voice trial preserves the response, excludes earlier lines and survives reload before and after the choice.");
            pairs++;
            if (answer!.Detail != control!.Detail) changed++;
            learned.Add(answer!.Detail!);
            untrained.Add(control!.Detail!);
        }
        Check.That(changed > 0 && learned.Count > untrained.Count,
            "The controlled fixture must distinguish at least some equally situated voices.");
        Console.WriteLine($"Voice fixture only · {voices.Length} voices × {questions.Length} questions × {dispositions.Length} dispositions · " +
            $"{changed}/{pairs} matched replies changed · {learned.Count} distinct lines with history and {untrained.Count} without.");
    }

    private static async Task Privacy(BookEdition book, Reading state, ProfilePoint intent)
    {
        var spoken = CharacterDialogue.Speak(book, state, "liv", Question, null).State with { ProfileEdits = [intent] };
        var scene = book.FindScene(state.SceneId)!;
        var author = new Writer();
        var published = new PublishedBook(book, new(), "voice-digest", new Dictionary<string, string>());
        await new StoryWriter(author).ReplyAsync(published, spoken, scene.People.Single(), Question);
        Check.That(author.Calls.Count > 0 && author.Calls.Any(c => c.Instruction.Contains("courteous full forms")) &&
            author.Calls.All(c => new[] { "azimuth", "tally", Hidden, "94%", "kindness" }
                .All(word => !c.Instruction.Contains(word) && !c.Payload.Contains(word))),
            "Provider guidance receives a closed wording suggestion without dialogue samples, evidence or private scores.");
        var faithful = spoken with { Directives = [new(0, "sol", "freedom", "faithful")] };
        Check.That(ProfileTimeline.ReplyCadence(book, scene, faithful, "liv") == ProfileCadence.Original &&
            ProfileTimeline.NarrativeCadence(book, scene, spoken, "Sol nodded.") == ProfileCadence.FamiliarMovement &&
            ProfileTimeline.NarrativeCadence(book, scene, spoken, "Sol waited. Liv nodded.") == ProfileCadence.Original &&
            ProfileTimeline.NarrativeCadence(book, scene, spoken, "Liv nodded.") == ProfileCadence.Original,
            "Authored mode is unchanged. A familiar movement can be emphasized only when already attributed to the actor.");
    }

    private static void Audiences()
    {
        static BehaviorEvidence Heard(string words, bool company, int revision) => new(1, "a", "speech", words)
            { Public = true, Revision = revision, InCompany = company };
        var baseline = new BehaviorBaseline([
            Heard("May I speak first?", true, 1), Heard("Please, come in.", true, 2),
            Heard("Sir, what happened?", true, 3), Heard("Well, it’s a long story.", false, 4),
            Heard("So, we’ll wait here.", false, 5), Heard("Now, I’ll tell you.", false, 6)
        ]);
        Check.That(baseline.Voice.Style(true).HasFlag(ProfileCadence.FormalVoice) &&
            !baseline.Voice.Style(true).HasFlag(ProfileCadence.ContractedVoice) &&
            baseline.Voice.Style(false).HasFlag(ProfileCadence.ContractedVoice) &&
            !baseline.Voice.Style(false).HasFlag(ProfileCadence.FormalVoice),
            "Private diction and forms of public address do not cross audiences.");
        var instructions = new BehaviorBaseline([
            Heard("Give me the log.", false, 1), Heard("Tell me what happened!", false, 2),
            Heard("You must be tired.", false, 3), Heard("No, the boat arrived yesterday.", false, 4)
        ]);
        Check.That(instructions.Voice is { Directives: 2, Refusals: 0 } &&
            instructions.Voice.Style(false).HasFlag(ProfileCadence.Imperative),
            "Giving instructions is distinct from speculation. Answering a factual question need not be a refusal.");
    }
}
