using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CharacterConsistencyChecks
{
    private const string Private = "The later private appointment in the far harbour.";
    private const string Promise = "I promise to bring the private ledger tonight.";

    private sealed class Drafts(params string[] replies) : IStoryProvider
    {
        public bool Enabled => true;
        internal readonly List<(StoryTask Task, string Instructions, JsonElement Data)> Calls = [];
        private int index;

        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            var data = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web);
            Calls.Add((task, instruction, data));
            if (task == StoryTask.Prose)
            {
                string draft = replies[Math.Min(index++, replies.Length - 1)];
                return Task.FromResult<JsonElement?>(data.TryGetProperty("approvedOutcome", out _)
                    ? JsonSerializer.SerializeToElement(new { passage = draft }) : JsonSerializer.SerializeToElement(new { reply = draft }));
            }
            return Task.FromResult<JsonElement?>(data.TryGetProperty("candidatePassage", out _)
                ? JsonSerializer.SerializeToElement(new { outcome = true, disclosure = true, continuity = true,
                    literary = new { voice = true, emotion = true, specificity = true, dialogue = true } })
                : JsonSerializer.SerializeToElement(new { approved = true }));
        }
    }

    internal static async Task RunAsync()
    {
        await Narration();
        await Dialogue();
        await LearnedDelivery();
        Masking();
        VoiceChanges();
        Console.WriteLine("Passed viewpoint selection, restricted evidence, character consistency, local repair and fallback.");
    }

    private static async Task Narration()
    {
        var book = ProfileMemoryChecks.Room();
        var action = new StoryAction { Id = "fold", Label = "Fold the chart", Passage = "Sol folds the chart carefully." };
        book.Scenes[0].Actions.Add(action);
        var start = StoryEngine.Start(book);
        var edition = new PublishedBook(book, new(), "pier", new Dictionary<string, string>());
        Reading Attention(int value) => start with { ProfileEdits = [
            new("sol", null, "attention", 1, 0, value, true, Private),
            new("sol", null, "deduction", 1, 0, value, true, Private)] };
        const string rewrite = "Carefully, Sol folds the chart.";
        const string invention = "Sol folds the chart. She knew that the watch had ended.";
        var model = new Drafts(invention, rewrite);
        var trace = new List<WritingDiagnostic>();
        var writer = new StoryWriter(model, diagnostics: trace.Add);
        var answer = await writer.NarrateAsync(edition, Attention(96), action, null, Private);
        Check.That(answer == rewrite && model.Calls.Count == 3 && trace is
                [{ Stage: "character", Reason: "knowledge", Final: false }, { Stage: "accepted" }] &&
            model.Calls[0].Instructions.Contains("place the clue") &&
            model.Calls[1].Instructions.Contains("Omit new insights") &&
            model.Calls[0].Data.GetRawText() == model.Calls[1].Data.GetRawText() &&
            model.Calls.All(c => !(c.Instructions + c.Data.GetRawText()).Contains(Private) &&
                !(c.Instructions + c.Data.GetRawText()).Contains("watch had ended")),
            "An unsupported insight is rejected locally. A single repair uses identical evidence and receives independent review.");
        var fail = new Drafts("Sol promises to return.", "Sol suddenly trusted everyone.");
        var invalid = await new StoryWriter(fail).NarrateAsync(edition, Attention(10), action, null, Private);
        Check.That(invalid == null && fail.Calls.Count == 2 && fail.Calls.All(c => c.Task == StoryTask.Prose) &&
            fail.Calls[0].Instructions.Contains("Omit optional background") &&
            fail.Calls[0].Data.GetRawText() == model.Calls[0].Data.GetRawText(),
            "Two inconsistent drafts fall back to the authored passage. Viewpoint changes do not expand the evidence.");
        Check.That(CharacterConsistency.Prose("She changed her mind.", "She changed her mind.") == null &&
            CharacterConsistency.Prose("She changed her mind.", action.Passage) == "character-shift" &&
            CharacterConsistency.Prose("Je te promets de partir.", action.Passage) == "commitment" &&
            CharacterConsistency.Prose("Sol secretly wanted the chart.", action.Passage) == "knowledge" &&
            ProfileTimeline.WritingView(book, book.Scenes[0], Attention(96) with
                { Directives = [new(0, "sol", "freedom", "faithful")] }) == default,
            "An authored change stays possible. An unauthorized commitment, reversal or unobserved motive is blocked.");
    }

    private static async Task Dialogue()
    {
        var book = CommunicationChecks.Book();
        var dock = book.Scenes[0];
        dock.People.RemoveAll(p => p.Id != "echo");
        var start = StoryEngine.Start(book);
        var echo = dock.People.Single();
        var edition = new PublishedBook(book, new(), "landing", new Dictionary<string, string>());
        var moment = new Moment(dock.Title, dock.Id, dock.Location, dock.Chapter, start.Minute, start.Facts,
            dock.Passage, null, null, "authored", ViewpointId: dock.ViewpointId);
        const string question = "Which part should I describe?";
        const string line = "What did you see?";
        Task<(StoryAction Action, Reading State)> Speak(Drafts? draft) => ReaderActions.SpeakAsync(edition,
            new(start, edition.Digest, [moment], []), echo.Id, question, () => draft == null ? null : new StoryWriter(draft));
        var repeat = new Drafts(line + " " + line);
        var corrected = await Speak(repeat);
        Check.That(corrected.Action.HasGeneratedReply && repeat.Calls.Count == 2 &&
            repeat.Calls[1].Data.GetProperty("proposedReply").GetString() == line &&
            corrected.State.Turns.Single().Passage == $"“{question}”\n\n“{line}”" &&
            corrected.State.CharacterMemories.Any(m => m.Kind == "heard-from" && m.SubjectId == echo.Id && m.Item == line),
            "Only the repaired question reaches the critic, displayed passage and received memory.");
        var ordinary = await Speak(null);
        foreach (var bad in new[] { Promise, "I already know your secret.", "You promised to do this.", "I trust you completely." })
        {
            var proposed = new Drafts(bad);
            var rejected = await Speak(proposed);
            Check.That(proposed.Calls.Count == 1 && !rejected.Action.HasGeneratedReply &&
                rejected.Action.Passage == ordinary.Action.Passage &&
                rejected.State.CharacterMemories.All(m => m.Item != bad),
                "A permissive critic cannot override the local check or publish the rejected draft.");
        }
    }

    private static async Task LearnedDelivery()
    {
        const string example = "Before sunrise, who laid the lapis compass on the varnished bench?";
        const string prompt = "Can you hear the bell?";
        var layered = ProfileVoiceChecks.Crossing(example,
            "At noon, who carried the brass dividers away?", "This evening, what became of the ebony rule?");
        var shortLines = ProfileVoiceChecks.Crossing("Which path?", "How far?", "Why now?");
        static (PublishedBook Edition, Reading State) Pending((BookEdition Book, Reading State) setup)
        {
            var pending = CharacterDialogue.Speak(setup.Book, setup.State, "liv", prompt, null).State with
            { ProfileEdits = [new("liv", null, "attention", 2, 0, 50, true, Private)] };
            return (new(setup.Book, new(), "voice-study", new Dictionary<string, string>()), pending);
        }
        var first = Pending(layered);
        var second = Pending(shortLines);
        static Task<string?> Ask((PublishedBook Edition, Reading State) pair, Drafts model) =>
            new StoryWriter(model).ReplyAsync(pair.Edition, pair.State, pair.Edition.Scene(pair.State.SceneId).People.Single(), prompt);

        const string reply = "Which bell do you mean?";
        var openingBeat = new Drafts(reply);
        var fragment = new Drafts(reply);
        Check.That(await Ask(first, openingBeat) == reply && await Ask(second, fragment) == reply &&
            openingBeat.Calls.Count == 2 && fragment.Calls.Count == 2 &&
            openingBeat.Calls[0].Instructions.Contains("short opening beat") &&
            fragment.Calls[0].Instructions.Contains("elliptical phrase") &&
            openingBeat.Calls[1].Instructions == fragment.Calls[1].Instructions &&
            openingBeat.Calls.Concat(fragment.Calls).All(c =>
                !new[] { "lapis", "varnished", "dividers", Private }.Any(term =>
                    (c.Instructions + c.Data.GetRawText()).Contains(term, StringComparison.OrdinalIgnoreCase))),
            "Two voices receive different structural guidance. Their earlier lines, names within samples and private scores stay local.");

        var copied = new Drafts(example);
        Check.That(await Ask(first, copied) == null && copied.Calls.Count == 1,
            "A model cannot use an earlier manuscript line as a new reply, even with a permissive reviewer.");

        static BehaviorEvidence Line(string text, int turn, bool company) => new(1, "hall", "speech", text)
            { Public = true, InCompany = company, Revision = turn };
        var evidence = new BehaviorBaseline([
            Line("May I speak first?", 1, true), Line("Please record this.", 2, true), Line("May I continue?", 3, true),
            Line("Well, I've found it.", 4, false), Line("So, I'll wait here.", 5, false), Line("Now, we're ready.", 6, false),
            Line("Tell them the private code.", 7, true) with { Public = false },
            Line("May I continue?", 8, true), Line("Please sign here.", 9, false) with { Kind = "dialogue" }
        ]);
        var publicly = ProfileTimeline.SpokenDelivery(evidence, true);
        var privately = ProfileTimeline.SpokenDelivery(evidence, false);
        Check.That(publicly is { Register: SpokenRegister.Courteous, Samples: 3 } &&
            privately is { Register: SpokenRegister.Contracted, Samples: 3 } &&
            !StoryWriter.SpokenStyleDirections(default(ProfileWritingView) with { Speech = publicly })
                .Contains("contractions", StringComparison.Ordinal),
            "Only distinct complete lines from an appropriate audience can establish diction.");
        var limited = StoryWriter.SpokenStyleDirections(default(ProfileWritingView) with
            { Speech = privately with { Shape = LineShape.Paired } }, singleClause: true);
        Check.That(!limited.Contains("parallel") && !limited.Contains("opening beat"),
            "A fixed one-clause refusal cannot acquire another phrase merely to imitate a rhythm.");
    }

    private static void VoiceChanges()
    {
        var book = ProfileMemoryChecks.Room(true).WithProfileBaseline([]);
        const string repeated = "Where did you first see the light above the bay?";
        var stated = ProfileRelationshipChecks.Delivered(StoryEngine.Start(book), "And now?", repeated, "clarifying");
        var later = StoryEngine.Apply(book, stated, "b7");
        var scene = book.Scenes[0];
        string? CheckVoice(string query, string line, ProfileWritingView view) =>
            CharacterConsistency.Dialogue(book, scene, later, "kim", query, line, view);
        var concise = default(ProfileWritingView) with { TypicalWords = 4 };
        const string longLine = "First tell me what kind of light you saw and how bright it was when the last of the fog " +
            "had begun to clear from the bay on the other side of the pier.";
        Check.That(CheckVoice("And the shore?", repeated, default) == "repetition" &&
            CheckVoice("Could you repeat that?", repeated, default) == null &&
            CheckVoice("And the shore?", longLine, concise) == "voice" &&
            CheckVoice("And the shore?", longLine, concise with { ChangedSituation = true }) == null &&
            CheckVoice("I insist.", "I will not do that.", concise) == null,
            "An abrupt shift or borrowed voice needs a reason. A repeat request, changed situation or refusal may supply one.");
    }

    private static void Masking()
    {
        var book = ProfileMemoryChecks.Room().WithProfileBaseline([new("liv", "sol", "contempt", 1, 0, 94, true, Private)]);
        var start = StoryEngine.Start(book);
        const string intent = "I intend to sound gracious.";
        var earlier = ProfileRelationshipChecks.Delivered(start, "How will you answer?", intent, "acknowledged");
        earlier.Turns[^1] = earlier.Turns[^1] with
        {
            ObservedExchange = new("liv", "sol", [new("contempt", 8, 92, intent) { SpeakerView = "intended" }])
        };
        const string prompt = "What do you make of this?";
        var attempted = CharacterDialogue.Speak(book, earlier, "liv", prompt, null).State;
        // Hold the opening at the point where a composer can still
        // supply a reply, before any local fallback has been delivered.
        var privateAnswer = attempted with
        {
            SocialHistory = [..earlier.SocialHistory],
            CharacterMemories = attempted.CharacterMemories.Where(m => m.Revision < attempted.Revision ||
                m.Item == prompt).ToList()
        };
        var view = ProfileTimeline.WritingView(book, book.Scenes[0], privateAnswer, "liv");
        string? CheckLine(string line, ProfileWritingView lens) =>
            CharacterConsistency.Dialogue(book, book.Scenes[0], privateAnswer, "liv", prompt, line, lens);
        const string warm = "My dearest friend, what happened?";
        Check.That(view is { Distant: true, RestrainedDisplay: true } &&
            CheckLine(warm, view with { RestrainedDisplay = false }) == "character-shift" &&
            CheckLine(warm, view) == null && CheckLine(Promise, view) == "commitment" &&
            !StoryWriter.ViewpointPhrasing(view, true).Contains(intent),
            "A declared presentation can explain tone. It cannot authorize promises or reveal the private explanation.");
    }
}
