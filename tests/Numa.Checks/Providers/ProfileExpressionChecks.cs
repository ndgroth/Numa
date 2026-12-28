using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ProfileExpressionChecks
{
    private const string Secret = "The unsent dossier in a different chapter.";
    private const string Question = "Can you hear the bell?";

    private sealed class Writer : IStoryProvider
    {
        public bool Enabled => true;
        internal List<(StoryTask Task, string Instruction, string Payload)> Calls { get; } = [];

        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((task, instruction, JsonSerializer.Serialize(input, JsonSerializerOptions.Web)));
            return Task.FromResult<JsonElement?>(null);
        }

        public Task<bool> ExpansionReadyAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<JsonElement?> AskExpansionAsync(StoryTask task, string instruction, object input, JsonElement schema,
            int maxTokens, CancellationToken cancellationToken = default)
        {
            Calls.Add((task, instruction, JsonSerializer.Serialize(input, JsonSerializerOptions.Web)));
            if (task == StoryTask.Prose) return Task.FromResult<JsonElement?>(null);
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(schema.GetProperty("required")
                .EnumerateArray().ToDictionary(p => p.GetString()!, _ => true)));
        }
    }

    internal static async Task RunAsync()
    {
        Check.That(LiteraryReview.ClaimsPriorExchange("I understand. You've mentioned that before.") &&
            LiteraryReview.ClaimsPriorExchange("We already discussed the route.") &&
            !LiteraryReview.ClaimsPriorExchange("Have you mentioned that before?") &&
            !LiteraryReview.ClaimsPriorExchange("You said that in your question."),
            "An assertion about an earlier encounter requires evidence. An open question does not.");
        Check.That(StoryWriter.AddressesSelf("What did you mean, Echo?", "Echo", "Ari") &&
            StoryWriter.AddressesSelf("Echo, what did you mean?", "Echo", "Ari") &&
            !StoryWriter.AddressesSelf("I'm Echo. What did you mean, Ari?", "Echo", "Ari"),
            "The addressee cannot use their own name to address the person who just spoke.");
        const string visible = "A brass caliper lay on the workbench.";
        const string actionWithMeans = "Morgan used the brass caliper to measure the gap.";
        Check.That(!SentenceRepair.PreservesMeans(visible, actionWithMeans, "Morgan measured the gap.") &&
            SentenceRepair.PreservesMeans(visible, actionWithMeans, "With the caliper Morgan measured the gap.") &&
            SentenceRepair.PreservesMeans(visible, "Morgan used the pause to breathe.", "Morgan took a breath."),
            "A repeated instrument in an approved action must survive a rewrite. A reference to a pause is not a tool.");
        var book = CommunicationChecks.Book();
        var dock = book.Scenes[0];
        dock.People.RemoveAll(p => p.Id != "echo");
        var assistance = new StoryAction { Id = "w4", Label = "Help Echo", Passage = "Ari steadied the ladder for Echo." };
        dock.Actions.Add(assistance);
        var state = StoryEngine.Start(book);
        var edition = new PublishedBook(book, new(), "landing", new Dictionary<string, string>());
        var echo = dock.People.Single();
        var actor = dock.ViewpointId;
        var point = new ProfilePoint(echo.Id, actor, "kindness", dock.Chapter, 0, 94, true, Secret);
        await NarrativeRelationship(edition, state, assistance, point);
        Reading Tune(ProfilePoint p) => state with { ProfileEdits = [p] };
        Reading Ask(Reading initial) => CharacterDialogue.Speak(book, initial, echo.Id, Question, null).State;
        var appearance = Tune(point with { ActorId = actor, TargetId = null, Trait = "beauty" });
        var preference = Tune(point with { ActorId = actor, TargetId = echo.Id, Trait = "femdom" });
        const string attributed = "Ari's beauty was the subject of the portrait.";
        const string directed = "Ari's interest in female dominance with Echo was mentioned in the account.";
        Check.That(ProfileTimeline.NarrativeCadence(book, dock, appearance, attributed) == ProfileCadence.Descriptive &&
            ProfileTimeline.NarrativeCadence(book, dock, appearance, "Echo's beauty drew attention.") == ProfileCadence.Original &&
            ProfileTimeline.NarrativeCadence(book, dock, preference, directed) == ProfileCadence.Descriptive &&
            ProfileTimeline.NarrativeCadence(book, dock, preference, directed.Replace("Echo", "Kit")) == ProfileCadence.Original &&
            ProfileTimeline.NarrativeCadence(book, dock, preference, attributed) == ProfileCadence.Original &&
            ProfileTimeline.Reply(book, appearance, echo.Id, actor, false) == null &&
            ProfileTimeline.Reply(book, preference, echo.Id, actor, false) == null,
            "An explicitly attributed description can carry emphasis only for its own subject and named relationship.");

        var listening = Ask(Tune(point));
        var ordinary = Ask(Tune(point with { Trait = "trust" }));
        var replay = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(listening))!;
        Check.That(SocialDynamics.Transcript(listening) is { Response: "inviting", Detail: { } line } &&
            SocialDynamics.Transcript(ordinary) is { Response: "inviting", Detail: { } neutral } &&
            line != neutral && SocialDynamics.Transcript(replay)?.Detail == line &&
            listening.CharacterMemories.Any(m => m.Kind == "heard-from" && m.CharacterId == actor &&
                line.Contains(m.Item, StringComparison.Ordinal)) &&
            listening.Facts.SequenceEqual(ordinary.Facts) && !line.Contains(Secret) && !line.Contains("94"),
            "The same invitation has different local wording, saved verbatim in the exchange and the listener's memory.");

        var delivered = Ask(state);
        Reading Heard(ProfilePoint p) => delivered with { ProfileEdits = [p] };
        var privateState = Heard(point);
        var company = CommunicationChecks.Book();
        var audience = CharacterDialogue.Speak(company, StoryEngine.Start(company), echo.Id, Question, null)
            .State with { ProfileEdits = [point] };
        Check.That(ProfileTimeline.ReplyCadence(book, dock, Tune(point), echo.Id) == ProfileCadence.Original,
            "The speaker's delivery cannot be sampled before a question reaches them.");
        Check.That(ProfileTimeline.ReplyCadence(book, dock, privateState, echo.Id) == ProfileCadence.Conversational,
            "The known listener can have a recognizable personal delivery.");
        Check.That(ProfileTimeline.ReplyCadence(company, company.Scenes[0], audience, echo.Id) == ProfileCadence.Original,
            "A private delivery cue cannot cross a bystander.");
        Check.That(ProfileTimeline.ReplyCadence(book, dock, Heard(point with { Minute = 1 }), echo.Id) == ProfileCadence.Original,
            "A sudden future change never affects the current delivery.");
        Check.That(ProfileTimeline.ReplyCadence(book, dock, Heard(point with { TargetId = "watch" }), echo.Id) == ProfileCadence.Original &&
            ProfileTimeline.ReplyCadence(book, dock, privateState, "absent") == ProfileCadence.Original,
            "Absent partners and unrelated targets have no delivery cue.");
        Check.That(ProfileTimeline.ReplyCadence(book, dock, privateState with
                { Directives = [new(0, actor, "freedom", "faithful")] }, echo.Id) == ProfileCadence.Original,
            "Faithful mode ignores private delivery cues.");
        Combinations(book, state, delivered, dock, point);

        var pain = point with { ActorId = actor, TargetId = null, Trait = "pain", Value = 90, Minute = 10 };
        var changing = book.WithProfileBaseline([pain, pain with { Minute = 30, Value = 0, Step = false }]);
        ProfileCadence At(int minute) => ProfileTimeline.NarrativeCadence(changing, dock, state with
            { Minute = state.Minute + minute });
        Check.That(At(9) == ProfileCadence.Original && At(10) == ProfileCadence.Measured &&
            At(20) == ProfileCadence.Original,
            "The same scene changes pace at an abrupt event and recovers as the score eases within the chapter.");

        var provider = new Writer();
        var writer = new StoryWriter(provider);
        var designated = Tune(point with { ActorId = actor, TargetId = null, Trait = "recklessness" });
        var other = Tune(point with { ActorId = actor, TargetId = null, Trait = "greed" });
        var action = dock.Actions.Single(a => a.Id == "later");
        var approved = action.Passage;
        await writer.NarrateAsync(edition, state, action, null, "");
        await writer.NarrateAsync(edition, designated, action, null, "");
        await writer.NarrateAsync(edition, other, action, null, "");
        Check.That(provider.Calls.Count == 3 && provider.Calls.All(c => c.Task == StoryTask.Prose) &&
            provider.Calls.Select(c => c.Instruction).Distinct().Count() == 3 &&
            provider.Calls.Select(c => c.Payload).Distinct().Count() == 1 && action.Passage == approved,
            "Two outlooks affect the drafting instructions only, never the source text or approved outcome.");

        await writer.ReplyAsync(edition, delivered, echo, Question);
        await writer.ReplyAsync(edition, privateState, echo, Question);
        Check.That(provider.Calls.Count == 5 && provider.Calls[^1].Instruction != provider.Calls[^2].Instruction &&
            provider.Calls[^1].Payload == provider.Calls[^2].Payload,
            "A listener can phrase a reply differently without disclosing any more evidence.");
        await Expansion(provider);
        Check.That(provider.Calls.All(c => !RevealsProfile(c.Instruction) && !RevealsProfile(c.Payload)),
            "Profile evidence, scores and trait names stay out of provider requests.");
        await ProfileProseTrial.OfflineAsync();
        Console.WriteLine("Passed local dialogue, wording privacy, prose rhythm and independent expansion assessment.");
    }

    private static async Task NarrativeRelationship(PublishedBook edition, Reading state, StoryAction action, ProfilePoint incoming)
    {
        var dock = edition.Book.Scenes[0];
        var outward = incoming with { ActorId = incoming.TargetId!, TargetId = incoming.ActorId };
        Reading With(ProfilePoint point) => state with { ProfileEdits = [point] };
        var warm = With(outward);
        var guarded = With(outward with { Trait = "suspicion" });
        var bystander = CommunicationChecks.Book();
        var publicState = StoryEngine.Start(bystander) with { ProfileEdits = [outward] };
        var disabled = state with { ProfileInfluences = [new(outward.ActorId, outward.TargetId, true)] };
        Check.That(ProfileTimeline.NarrativeCadence(edition.Book, dock, warm, action: action) == ProfileCadence.Conversational &&
            ProfileTimeline.NarrativeCadence(edition.Book, dock, guarded, action: action) == ProfileCadence.Guarded &&
            ProfileTimeline.NarrativeCadence(edition.Book, dock, With(incoming), action: action) == ProfileCadence.Original &&
            ProfileTimeline.NarrativeCadence(edition.Book, dock, warm, action: dock.Actions[0]) == ProfileCadence.Original &&
            ProfileTimeline.NarrativeCadence(bystander, bystander.Scenes[0], publicState, action: action) == ProfileCadence.Original &&
            ProfileTimeline.NarrativeCadence(edition.Book.WithProfileBaseline([outward]), dock, disabled, action: action) == ProfileCadence.Original,
            "Only the viewpoint's own relationship with the identified recipient shapes a private action.");
        var provider = new Writer();
        var writer = new StoryWriter(provider);
        foreach (var reading in new[] { state, With(incoming), warm, guarded })
            await writer.NarrateAsync(edition, reading, action, null, "");
        Check.That(provider.Calls.Count == 4 && provider.Calls[0].Instruction == provider.Calls[1].Instruction &&
            provider.Calls.Select(c => c.Instruction).Distinct().Count() == 3 &&
            provider.Calls.Select(c => c.Payload).Distinct().Count() == 1 &&
            provider.Calls.All(c => !RevealsProfile(c.Instruction) && !RevealsProfile(c.Payload)),
            "The same action can change emphasis without forwarding relationship data or changing the approved result.");
        var brief = new NarrationPlan("brief", 5, 420, new("ordinary", 0, null, []));
        var compressed = brief with { Voice = brief.Voice with { Techniques = new Dictionary<string, string>
            { ["pace"] = "compressed" } } };
        Check.That(StoryWriter.Phrasing(ProfileCadence.Measured, plan: brief).Contains("one quietly balanced clause") &&
            StoryWriter.Phrasing(ProfileCadence.Measured, plan: compressed).Length == 0 &&
            !StoryWriter.Phrasing(ProfileCadence.Measured, dialogue: true).Contains("sentence"),
            "A compact action or fixed pace cannot inherit a long sentence instruction.");
    }

    private static void Combinations(BookEdition book, Reading state, Reading delivered, Scene dock, ProfilePoint basis)
    {
        ProfilePoint Personal(string key, int score = 90) => basis with { TargetId = null, Trait = key, Value = score };
        ProfilePoint Towards(string key) => basis with { Trait = key };
        ProfileCadence Style(params ProfilePoint[] points) => ProfileTimeline.ReplyCadence(book, dock,
            delivered with { ProfileEdits = points }, basis.ActorId);
        SocialChange? Answer(params ProfilePoint[] points) => SocialDynamics.Transcript(CharacterDialogue.Speak(book,
            state with { ProfileEdits = points }, basis.ActorId, Question, null).State);
        var refusals = new[]
        {
            Answer(Towards("contempt"), Personal("intelligence")),
            Answer(Personal("anger")),
            Answer(Towards("contempt"), Personal("selfControl"))
        };
        Check.That(refusals.All(a => a is { Response: "refused", Detail: { } line } &&
                line.StartsWith("“No", StringComparison.Ordinal) && !RevealsProfile(line)) &&
            refusals.DistinctBy(a => a?.Detail).Count() == refusals.Length,
            "Precision, anger and restraint produce three distinct refusals without weakening any boundary.");
        Check.That(Answer(Towards("contempt"), Towards("manipulation")) is
            { Response: "clarifying", Detail: { } probe } && probe.Contains("if I may ask", StringComparison.Ordinal),
            "A listener can turn a question back courteously without identifying the underlying motive.");

        Check.That(Style(Towards("jealousy"), Towards("affection")) ==
                (ProfileCadence.Measured | ProfileCadence.Contrasting) &&
            Style(Personal("grief"), Personal("hope")) == (ProfileCadence.Measured | ProfileCadence.Contrasting) &&
            Style(Personal("ambition"), Personal("recklessness")) == (ProfileCadence.Brisk | ProfileCadence.Purposeful) &&
            Style(Personal("resourcefulness")) == ProfileCadence.Precise &&
            Style(Personal("vanity")) == ProfileCadence.Polished &&
            Style(Towards("deception")) == ProfileCadence.Indirect &&
            Style(Personal("mischief", 67)) == ProfileCadence.Original &&
            Style(Personal("mischief", 67), Personal("imagination", 69)) == ProfileCadence.Light &&
            Style(Personal("beauty"), Personal("femininity"), Personal("seductiveness"),
                Personal("promiscuity")) == ProfileCadence.Original,
            "Pace and emphasis combine independently. Conflicting feelings preserve ambiguity and appearance supplies no disposition.");
    }

    private static bool RevealsProfile(string text)
    {
        // Full words only: the existing agreement checks use “agreed”.
        var words = " " + StoryEngine.NormalizeWords(text) + " ";
        return text.Contains(Secret, StringComparison.Ordinal) || text.Contains("94%", StringComparison.Ordinal) ||
            new[] { " kindness ", " greed ", " recklessness " }.Any(words.Contains);
    }

    private static async Task Expansion(Writer provider)
    {
        var edition = ExpansionReviewChecks.Fixture();
        var state = StoryEngine.Start(edition.Book);
        var scene = edition.Scene(state.SceneId);
        var target = new ExpansionTarget(scene, scene.Expansion!, null, scene.Passage, scene.Passage.Length);
        var writer = new StoryWriter(provider);
        int first = provider.Calls.Count;
        await writer.ExpandAsync(edition, state, target, default);
        var tuned = state with
        {
            ProfileEdits = [new(scene.ViewpointId, null, "attention", scene.Chapter, 0, 94, true, Secret)]
        };
        await writer.ExpandAsync(edition, tuned, target, default);
        var calls = provider.Calls.Skip(first).ToArray();
        Check.That(calls.Length == 4 && calls[0].Task == StoryTask.Reasoning && calls[0] == calls[2] &&
            calls[1].Task == StoryTask.Prose && calls[1].Instruction != calls[3].Instruction &&
            calls[1].Payload == calls[3].Payload,
            "Only the composition step after a positive suitability decision receives a rhythm cue.");
    }
}
