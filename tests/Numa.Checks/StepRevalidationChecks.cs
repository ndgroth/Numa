using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class StepRevalidationChecks
{
    private const string Ask = "Ask her about the letter";

    private static BookEdition Edition() => new()
    {
        FormatVersion = 25, Id = "shift", Edition = "1.0", Title = "The change of shift",
        Description = "Two clerks take turns at the counter.", StartScene = "desk", Cover = "cover.png", Author = "Author",
        NarrativeStyle = new() { Perspective = "First person", Tense = "Present", Tone = "Quiet" },
        IncidentalPolicy = new(),
        Facts = [new() { Id = "sealed", Kind = "event", Label = "The letter was sealed." }],
        Scenes = [
            new()
            {
                Id = "desk", Title = "The counter", Location = "Station", ViewpointName = "Jo",
                Passage = "The clerk stands behind the counter. The letter lies open.",
                People = [new() { Id = "ren", Name = "Ren", CanConverse = true, HearsSpeech = true },
                    new() { Id = "lea", Name = "Lea", CanConverse = true, HearsSpeech = true }],
                World = new() { Reality = new() { Encounters = [
                    new("leave", "ren", "exit", "Ren goes outside.") { ActionId = "change" },
                    new("enter", "lea", "enter", "Lea takes the next shift.") { ActionId = "change" },
                    new("interject", "ren", "interrupt", "Ren interrupts.") { ActionId = "bell" }
                ] } },
                Actions = [
                    new() { Id = "clock", Label = "Check the clock", Passage = "It is nearly noon.", Minutes = 1 },
                    new() { Id = "change", Label = "Change shifts", Passage = "I hear the door swing shut.", Minutes = 2 },
                    new() { Id = "bell", Label = "Ring the bell", Passage = "The bell rings.", Minutes = 1 },
                    new() { Id = "ask", Label = Ask, Aliases = ["Parle-lui de la lettre"], Passage = "I ask about it." },
                    new() { Id = "seal", Label = "Seal the letter", Passage = "I press the flap down.", Add = ["sealed"] },
                    new() { Id = "read", Label = "Read the letter", Passage = "I read the date.", Forbids = ["sealed"] },
                    new() { Id = "switch", Label = "Follow the clerk", Passage = "The counter recedes.", To = "yard" }
                ]
            },
            new()
            {
                Id = "yard", Title = "Outside", Location = "Yard", ViewpointId = "ren", ViewpointName = "Ren",
                Passage = "The clock is visible from outside.",
                Actions = [new() { Id = "clock", Label = "Check the clock", Passage = "Noon.", To = "home" }]
            },
            new() { Id = "home", Title = "Home", Location = "House", ViewpointId = "ren", ViewpointName = "Ren",
                Passage = "The shift has ended.", Ending = true }
        ]
    };

    public static async Task RunAsync()
    {
        var book = Edition();
        var reading = StoryEngine.Start(book);
        var edition = new PublishedBook(book, new(), "example", new Dictionary<string, string>());
        var start = PreviewNavigation.Open(edition, reading);
        static SavedRun Reload(SavedRun saved) => JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;
        Task<SavedRun> Submit(SavedRun saved, string request) =>
            PreviewNavigation.AdvanceAsync(edition, saved, null, request, () => null);

        var pending = Reload(await Submit(start, $"Check the clock then {Ask}"));
        var plan = pending.Moments[^1].Sequence!;
        Check.That(plan is { Completed: 1, Next: Ask } && pending.State.Minute == 1 &&
            (await Submit(pending, Ask)).Moments[^1].Sequence is { Completed: 2, Next: null },
            "An unchanged listener allows exactly one explicitly confirmed step after reload.");
        var changed = Reload(await Submit(pending, "Change shifts"));
        Check.That(StoryEngine.ResolveCustom(book, changed.State, Ask) == "ask" &&
            changed.Moments[^1].Sequence is { Completed: 1, Stopped: not null, Next: null },
            "An eligible phrase cannot silently refer to a different clerk after a side action.");
        Check.Throws<InvalidOperationException>(() => ActionSequence.Begin(book, changed.State, Ask, plan),
            "A stale confirmation cannot choose the replacement listener.");
        var french = await Submit(start, "Change shifts puis Parle-lui de la lettre");
        Check.That(french.Moments[^1].Sequence is { Stopped: not null, Next: null } && french.State.Revision == 1,
            "The same listener check applies to a French pronoun in a pending step.");

        var alarm = Reload(await Submit(start, "Ring the bell then Check the clock"));
        Check.That(CharacterReality.Interrupted(alarm.State) && alarm.State.Minute == 1 &&
            alarm.Moments[^1].Sequence is { Completed: 1, Stopped: not null, Next: null },
            "A visible interruption holds the sequence even when the next action remains eligible.");
        var alarmBetween = await Submit(pending, "Ring the bell");
        Check.That(alarmBetween.Moments[^1].Sequence is { Completed: 1, Stopped: not null, Next: null },
            "An interruption during a side action holds the current step without consuming it.");
        var switched = await Submit(start, "Follow the clerk then Check the clock");
        Check.That(switched.Moments[^1].Sequence is { Remaining.Count: 0, Stopped: not null, Next: null },
            "Switching viewpoint discards a pending step even when both characters can perform it.");
        var prior = ActionSequence.Begin(book, reading, "Check the clock then Check the clock", null);
        Check.Throws<InvalidOperationException>(() => ActionSequence.Begin(book, switched.State, "Check the clock", prior),
            "A stale plan cannot be replayed as a different actor.");
        var sealedLetter = await Submit(start, "Seal the letter then Read the letter");
        Check.That(sealedLetter.Moments[^1].Sequence is { Completed: 1, Next: null, Stopped: not null } &&
            sealedLetter.State.Facts.Contains("sealed"), "Recheck eligibility after the first step changes a prerequisite.");
        var paraphrase = await Submit(start, "Seal the letter then read what is on the letter");
        Check.That(paraphrase.Moments[^1].Sequence is { Completed: 1, Next: null, Stopped: not null },
            "The same eligibility change holds a paraphrased command.");
        var delay = Reload(await Submit(start, "Check the clock puis attendre deux minutes"));
        Check.That(delay.State.Minute == 1 && delay.Moments[^1].Sequence?.Next == "attendre deux minutes" &&
            (await Submit(delay, "attendre deux minutes")).State.Minute == 3,
            "A later wait in the reader's words spends time only on explicit confirmation.");

        var original = JsonSerializer.SerializeToUtf8Bytes(start);
        foreach (var request in new[] {
            "Check the clock then forge an admission ticket",
            "Check the clock puis contrefaire le billet",
            "Check the clock then Read the letter then forge an admission ticket",
            "Check the clock then if Ren is alone then Read the letter",
            "Check the clock puis si Ren est seule puis Read the letter",
            "Check the clock then Read the letter without touching it",
            "Check the clock puis lire la lettre sans la toucher" })
            await Check.ThrowsAsync<InvalidOperationException>(() => Submit(start, request),
                "A plan cannot commit a prefix with an unsupported step, condition or exclusion: " + request);
        Check.That(original.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(start)),
            "A rejected request cannot spend time, change the letter or enqueue an incomplete plan.");
        Console.WriteLine("Passed step confirmation, changed listeners, interruptions, viewpoint switches and restrictions.");
    }
}
