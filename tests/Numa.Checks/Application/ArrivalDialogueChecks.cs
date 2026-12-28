using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ArrivalDialogueChecks
{
    private const string Opening = "Liv and Sol meet on the upper deck.";
    private const string Greeting = "“The lamp is green.”";

    private static PublishedBook Edition(bool linked)
    {
        var book = ProfileMemoryChecks.Room();
        book.Scenes[0].Actions.Add(new() { Id = "carry", Label = "Continue as Sol", Passage = "The moment passes.",
            To = "deck", Minutes = 10 });
        book.Scenes.Add(new()
        {
            Id = "deck", Chapter = 3, ViewpointId = "sol", ViewpointName = "Sol", Location = "Deck", Title = "The signal",
            Passage = Opening + "\n\n" + Greeting, Speech = [new(Opening.Length + 2, Greeting.Length, "liv")],
            People = [new() { Id = "liv", Name = "Liv", CanConverse = true, HearsSpeech = true,
                SubjectName = "Sol", Portrait = "deck-portrait.png" }],
            Actions = [new() { Id = "sit", Label = linked ? "Inspect the signal" : "Wait a moment", Passage = linked ? "Sol watches." : "Sol waits.", Minutes = 2 }]
        });
        if (linked)
            book.Scenes[0].Actions.Add(new() { Id = "full", Label = "Read the signal", Passage = "The signal comes into view.", To = "section" });
        if (linked)
            book.Scenes.Add(new()
            {
                Id = "section", Chapter = 3, ViewpointId = "source-narrator", ViewpointName = "The complete book",
                Location = "Deck", Title = "The signal", Passage = Opening + "\n\n" + Greeting + "\n\nThe boat leaves.",
                Actions = [new() { Id = "enter-deck", Label = "Read as Sol", Passage = "Sol arrives.", To = "deck" }]
            });
        return new(book.WithProfileBaseline([]), new WorldGuide(), "arrival", new Dictionary<string, string>());
    }

    private static SavedRun Reload(SavedRun run) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;

    internal static async Task RunAsync()
    {
        var reader = new ReaderTurn(() => null, (edition, state, _) => Task.FromResult(MenuComposer.Local(edition, state)),
            (_, _, _) => null);
        async Task<SavedRun> Arrive(PublishedBook edition, bool pending)
        {
            var state = StoryEngine.Start(edition.Book);
            if (pending) state = ProfileRelationshipChecks.Delivered(state, "What about the chart?", "Which chart?", "clarifying");
            var run = ReaderTurn.Open(edition, state, MenuComposer.Local(edition, state));
            return await reader.AdvanceAsync(edition, run, new(default, state.Revision, "carry", false, null, null), null);
        }

        var standalone = Edition(false);
        var arriving = await Arrive(standalone, true);
        Check.That(SocialDynamics.Transcript(arriving.State) is { Response: "initiative", ProfileReaction.EpisodeRevision: 1 },
            "A real continuation can deliver a ready plan on arrival.");
        Verify(standalone, arriving);
        var block = PassageLayout.Current(standalone.Book, arriving);
        Check.That(block.Count(b => b.Speaker == "Liv" && b.Portrait == "deck-portrait.png") == 2 &&
            block.Any(b => b.Text == Greeting && b.TextStart == Opening.Length + 2) &&
            arriving.Moments[^1].Text.StartsWith(Opening + "\n\n" + Greeting + "\n\n", StringComparison.Ordinal),
            "The original quote and the new line use the new scene's speaker and portrait after the navigation receipt is removed.");
        var loaded = Reload(arriving);
        var later = await reader.AdvanceAsync(standalone, loaded, new(default, loaded.State.Revision, "sit", false, null, null), null);
        Check.That(SocialDynamics.Transcript(later.State) == null &&
            PassageLayout.At(standalone.Book, Reload(later), arriving.Moments.Count - 1).SequenceEqual(block),
            "Reload and another turn leave the saved arrival unchanged and the fulfilled plan silent.");
        var ordinary = await Arrive(standalone, false);
        Check.That(SocialDynamics.Transcript(ordinary.State) == null && ordinary.Moments[^1].Text == Opening + "\n\n" + Greeting,
            "An ordinary arrival keeps the exact opening without an unsolicited prompt.");
        var linked = Edition(true);
        var excerpt = await Arrive(linked, true);
        Check.That(SocialDynamics.Transcript(excerpt.State) == null && excerpt.Moments[^1].Narration?.SceneId == "section" &&
            excerpt.Moments[^1].Text == linked.Scene("section").Passage,
            "An unmodified linked chapter retains its entire approved excerpt and no appended conversation.");
        var option = StoryEngine.Available(linked.Book, excerpt.State).Single(a => a.PauseFor != null);
        Check.That(StoryEngine.ResolveCustom(linked.Book, excerpt.State, option.Label) == option.Id &&
            excerpt.Moments[^1].Menu!.Any(c => c.Id == option.Id) && excerpt.Moments[^1].Menu!.Count <= 4,
            "The same opportunity must be eligible from the public menu and as custom input.");
        var heard = await reader.AdvanceAsync(linked, Reload(excerpt),
            new(default, excerpt.State.Revision, option.Id, false, null, null), null);
        Check.That(SocialDynamics.Transcript(heard.State) is { Response: "initiative", ProfileReaction.Objective: "resume" } &&
            ProfileTimeline.Opportunities(linked.Book, Reload(heard).State, "liv", "sol").Any(o => o.Status == "delivered") &&
            StoryEngine.Available(linked.Book, heard.State).All(a => a.PauseFor == null) &&
            StoryEngine.Available(linked.Book, (await Arrive(linked, false)).State).All(a => a.PauseFor == null),
            "A reader can yield the floor once after the linked passage, only with a real earlier question.");
        var guarded = excerpt.State with { Directives = [new(excerpt.State.Revision, "sol", "freedom", "faithful")] };
        Check.That(StoryEngine.Available(linked.Book, guarded).All(a => a.PauseFor == null),
            "Faithful mode cannot offer a new interaction.");
        Console.WriteLine("Passed standalone arrival, preserved links, voluntary pause, attribution and journal replay.");
    }

    // Exercise the same presentation path on every qualifying published
    // journey. A successful social receipt alone cannot prove visibility.
    internal static void Verify(PublishedBook edition, SavedRun run)
    {
        var state = run.State;
        if (state.Turns.LastOrDefault() is not { } turn || turn.FromSceneId == turn.SceneId ||
            SocialDynamics.Transcript(state) is not { Response: "initiative", Detail: { } line } receipt ||
            edition.Scene(turn.FromSceneId).Actions.Find(a => a.Id == turn.ActionId) is not { } link ||
            !ReadingControls.Continue(link)) return;
        var scene = edition.Scene(turn.SceneId).At(state);
        var moment = run.Moments[^1];
        var active = DialogueCast.For(edition.Book, scene, moment.GeneratedSpeech).Single(p => p.Id == receipt.ActorId);
        var portrait = DialogueCast.Portrait(scene, state, active.Id, active.Portrait);
        var blocks = PassageLayout.Current(edition.Book, run);
        int start = moment.Text.Length - line.Length;
        Check.That(ExchangeReceipt.Received(state, receipt) && moment.Narration == null &&
            moment.Text.EndsWith("\n\n" + line, StringComparison.Ordinal) &&
            moment.GeneratedSpeech is [.., var spoken] && spoken.Start == start && spoken.CharacterId == receipt.ActorId &&
            spoken.Length == line.Length && blocks.Any(b => b.TextStart == start && b.Speaker == active.Name &&
                b.Portrait == portrait && b.Text == line && b.VoicedLength == line.Length),
            "A delivered initiative must appear at its saved offset under the destination's attributed speaker.");
        var restored = Reload(run);
        Check.That(restored.Moments[^1].Text == moment.Text && restored.Moments[^1].HasSameSavedMenu(moment) &&
            PassageLayout.Current(edition.Book, restored).SequenceEqual(blocks),
            "The saved arrival, words, menu, speaker and portrait must be stable on reload.");
    }
}
