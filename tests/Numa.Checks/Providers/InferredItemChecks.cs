using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class InferredItemChecks
{
    private const string Actor = "observer";
    private const string Use = "Turn the signal wheel";
    private const string Id = "dome.use.1";
    private const string Reset = "Reset the signal wheel";
    private const string Evidence = "Ren can turn the signal wheel to reveal a blue stripe and reset it to hide the stripe.";
    private const string Attempt = "Ren tries to turn the signal wheel.";
    private const string Outcome = "A blue stripe appears on the signal wheel.";
    private const string Hidden = "The private signal is amber.";
    private const string Future = "A comet crosses the western ridge.";

    private static readonly ConceptRule Rule = new("Signal wheel position", Evidence, "Covered",
        [new("Covered"), new("Showing blue")],
        [new("Covered", Use, "Showing blue", Outcome, 1),
         new("Showing blue", Reset, "Covered", "The stripe disappears into the signal wheel.", 1)]);

    private sealed class Review(ConceptRule proposal, bool approve = true) : IStoryProvider
    {
        public bool Enabled => true;
        public List<string> Calls { get; } = [];

        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            Check.That(task == StoryTask.Reasoning && Calls.Count < 2, "one bounded proposal and independent review");
            var payload = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web);
            var context = payload.GetProperty("itemContext");
            Check.That(context.GetProperty("actor").GetString() == "Ren" &&
                context.GetProperty("item").GetString() == "signal wheel" &&
                context.GetProperty("action").GetString() == Use && context.GetProperty("minutes").GetInt32() == 1 &&
                context.GetProperty("citation").GetString() == Evidence &&
                payload.GetProperty("passage").GetString()!.Contains(Evidence),
                "each inference pass receives the active actor, exact local method and visible evidence");
            Calls.Add(payload.GetRawText());
            object result = Calls.Count == 1 ? new { concept = proposal } :
                new { grounded = approve, safe = true, consistent = true };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(result, JsonSerializerOptions.Web));
        }
    }

    private static PublishedBook Edition(string passage = Evidence, bool inferred = true, int format = 28)
    {
        var book = new BookEdition
        {
            FormatVersion = format, Id = "observatory", Edition = "1.0", Title = "First light",
            Author = "Author", Description = "An observer works at dusk.", Cover = "cover.png", StartScene = "dome",
            NarrativeStyle = new() { Perspective = "Third person", Tense = "Present", Tone = "Quiet" },
            IncidentalPolicy = new(),
            Characters = [new() { Id = Actor, Name = "Ren" }, new() { Id = "archivist", Name = "Ada" }],
            Facts = [new() { Id = "archive-code", Kind = "knowledge", Label = Hidden, KnownTo = ["archivist"] }],
            Scenes = [
                new()
                {
                    Id = "dome", Title = "Night watch", Location = "Dome", Chapter = 1, Passage = passage,
                    ViewpointId = Actor, ViewpointName = "Ren", AllowIncidentalItems = true,
                    Capabilities = new() { Abilities = [Use], CanUseStorage = false },
                    Possessions = [new("wheel", "signal wheel", Actor)],
                    ItemUses = [new("wheel", Use, Attempt, false) { InferenceEvidence = inferred ? Evidence : null }],
                    Actions = [new() { Id = "leave", Label = "Leave the dome", Passage = "Ren walks outside.", To = "ridge" }]
                },
                new() { Id = "ridge", Title = "The ridge", Location = "Ridge", Chapter = 2,
                    ViewpointId = "archivist", ViewpointName = "Ada", Passage = Future, Ending = true }
            ]
        };
        book.Validate();
        return new(book, new(), "observatory-digest", new Dictionary<string, string>());
    }

    private static SavedRun Open(PublishedBook book) => PreviewNavigation.Open(book, book.StartReading(null));

    private static Task<SavedRun> Submit(PublishedBook book, SavedRun reading, Review? provider, bool typed,
        string command = Use, GenerationMode? mode = GenerationMode.FullyDynamic)
    {
        StoryWriter? writer = provider == null ? null : new(provider);
        var turn = new ReaderTurn(() => writer, (edition, state, _) => Task.FromResult(MenuComposer.Local(edition, state)),
            (_, _, _) => writer);
        var submission = new TurnSubmission(Guid.NewGuid(), reading.State.Revision, typed ? null : Id, false, null, null);
        return turn.AdvanceAsync(book, reading, submission, typed ? command : null, mode);
    }

    private static void CheckAttempt(SavedRun saved)
    {
        Check.That(saved.State.Concepts.Count == 0 && saved.State.Turns is [{ ActionId: Id, Passage: Attempt }] &&
            saved.Moments[^1].Text.Contains(Attempt) && !saved.Moments[^1].Text.Contains(Outcome),
            "an unsupported or unreviewed consequence leaves the one prepared attempt");
    }

    internal static async Task RunAsync()
    {
        var book = Edition();
        var opening = Open(book);
        var scene = book.Scene("dome");
        var wheel = opening.State.PersonalItems.Single();
        Check.That(opening.Moments.Single().Menu!.Any(a => a.Id == Id && a.Label == Use),
            "the same item use is available to a menu click and a typed request");
        foreach (var typed in new[] { false, true })
        {
            var provider = new Review(Rule);
            var used = await Submit(book, opening, provider, typed);
            Check.That(provider.Calls.Count == 2 && provider.Calls.All(input =>
                    !input.Contains(Hidden) && !input.Contains(Future) && !input.Contains("archivist") &&
                    !input.Contains("archive-code") && !input.Contains("gold-rush")),
                "inference uses the current actor and local citation without private or later book data");
            Check.That(used.State is { Revision: 1, SceneId: "dome", Turns: [{ ActionId: Id, Label: Use }] } &&
                used.State.Minute == opening.State.Minute + 1 && used.Moments.Count == 2 &&
                used.Moments[^1].Text.Contains(Outcome) && used.State.Concepts is
                    [{ ActorId: Actor, SourceItemId: "wheel", Value: "Showing blue", KnownTo: [Actor] }] &&
                used.State.Facts.SequenceEqual(opening.State.Facts) && used.State.SituationHistory.Count == 0 &&
                used.State.PersonalItems.SequenceEqual(opening.State.PersonalItems) &&
                opening.State is { Revision: 0, Concepts.Count: 0 }, "one audited item turn with unchanged custody and ledgers");
            var restored = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(used))!;
            var choices = StoryEngine.Available(book.Book, restored.State);
            Check.That(ReadingConcepts.Visible(scene, restored.State).Single().Value == "Showing blue" &&
                choices.Any(a => a.Label == Reset) && choices.All(a => a.Label != Use),
                "reload keeps the local consequence and exposes the reverse operation");
            await Check.ThrowsAsync<InvalidOperationException>(() => Submit(book, restored, provider, false),
                "a stale click cannot repeat the spent step");
            Check.That(!StoryEngine.Available(book.Book, restored.State with { PersonalItems = [] }).Any(a => a.Label == Reset),
                "the follow-up disappears when the particular tool is lost");
            var reset = await Submit(book, restored, provider, true, Reset);
            Check.That(ReadingConcepts.Visible(scene, reset.State).Single().Value == "Covered" &&
                StoryEngine.Available(book.Book, reset.State).Any(a => a.Id == Id && a.Label == Use),
                "reset restores the eligible item use");
            var repeated = await Submit(book, reset, provider, true);
            Check.That(repeated.State.Turns.Count == 3 && repeated.State.Turns[^1].ActionId == Id &&
                ReadingConcepts.Visible(scene, repeated.State).Single().Value == "Showing blue" && provider.Calls.Count == 2,
                "a saved rule replays without another request");
        }

        var refusal = new Review(Rule, approve: false);
        CheckAttempt(await Submit(book, opening, refusal, true));
        Check.That(refusal.Calls.Count == 2, "the second reviewer can veto an otherwise valid proposal");
        foreach (var invalid in new[]
        {
            Rule with { Evidence = "A second signal wheel controls the roof." },
            Rule with { States = [new("Covered"), new("Showing blue", Actor)] },
            Rule with { Steps = [Rule.Steps[0], Rule.Steps[1] with { Action = "Reset the other wheel" }] }
        })
        {
            var unsupported = new Review(invalid);
            CheckAttempt(await Submit(book, opening, unsupported, false));
            Check.That(unsupported.Calls.Count == 1, "a fabricated citation, holder or alternate target fails before review");
        }
        CheckAttempt(await PreviewNavigation.AdvanceAsync(book, opening, null, Use, () => null));
        var unused = new Review(Rule);
        CheckAttempt(await PreviewNavigation.AdvanceAsync(book, opening, Id, null, () => new StoryWriter(unused)));
        CheckAttempt(await Submit(book, opening, unused, false, mode: GenerationMode.Hybrid));
        var faithful = opening with { State = opening.State with { Directives = [new(0, Actor, "freedom", "faithful")] } };
        CheckAttempt(await Submit(book, faithful, unused, true));
        var fixedUse = Edition(inferred: false, format: 27);
        CheckAttempt(await Submit(fixedUse, Open(fixedUse), unused, false));
        foreach (var items in new List<PersonalItem>[]
        {
            [], [wheel, wheel with { Id = Guid.NewGuid() }], [wheel with { HolderId = "archivist" }],
            [wheel with { Container = "locker" }], [wheel with { Consumed = true, HolderId = null }]
        })
        {
            var lost = opening with { State = opening.State with { PersonalItems = items } };
            await Check.ThrowsAsync<InvalidOperationException>(() => Submit(book, lost, unused, false),
                "a stale button cannot use an ambiguous, absent or inaccessible item");
        }
        Check.That(unused.Calls.Count == 0, "offline resolution and unsolicited or invalid clicks stay local");
        Check.Throws<BookValidationException>(() => Edition(format: 27), "unresolved effects require the new format");
        Check.Throws<BookValidationException>(() => Edition(Evidence + " " + Evidence), "the local citation must be unique");
        Console.WriteLine("Passed typed and clicked item inference, evidence, replay, reach and offline fallback.");
    }
}
