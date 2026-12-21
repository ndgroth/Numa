using Numa.Core;
using System.Text.Json;

namespace Numa.Checks;

internal static class EventAdvanceChecks
{
    private const string Evidence = "A single berth remains.";
    private const string Notice = "The clerk lifts the barrier.";

    private static BookEdition Edition(bool canSee = true, bool encounter = false, bool routine = false)
    {
        StoryEventRule Contest(string id, int priority) =>
            new(id, null, "kit", "pier", "Reserve the berth.")
            {
                OnEntry = ["pier"], Delay = 5, Contest = new("berth", priority), Evidence = Evidence
            };
        var rules = new List<StoryEventRule> { Contest("later", 0) };
        for (int i = 0; i < 128; i++)
            rules.Add(new("change-" + i, null, "kit", "pier", "Review the next arrival.")
            {
                OnEntry = ["pier"], Delay = 5,
                Discoveries = i == 64 ? [new("pier", Notice) { Sense = "sight", Interrupt = true }] : []
            });
        rules.Add(Contest("first", 99));
        rules.Add(new("bell", null, "kit", "pier", "Ring the departure bell.")
            { AfterEvent = "first", Delay = 2, Discoveries = [new("pier", "The bell rings.") { Sense = "hearing" }] });
        var book = new BookEdition
        {
            FormatVersion = 25, Id = "berth", Title = "The crossing", Author = "Author", Edition = "1.0",
            Description = "An evening departure.", Cover = "cover.png", StartScene = "pier", IncidentalPolicy = new(),
            NarrativeStyle = new() { Perspective = "First person", Tense = "Present", Tone = "Quiet" },
            EventRules = rules,
            Calendar = routine ? new()
            {
                Routines = [new("signal", "pier", 2, 0, "A horn sounds.", Evidence, "hearing", Interrupt: true)]
            } : null,
            Scenes = [new()
            {
                Id = "pier", Title = "At the pier", Location = "Pier", ViewpointName = "Jo", Passage = Evidence,
                People = [new() { Id = "kit", Name = "Kit", ObservesActions = true }],
                World = new()
                {
                    Senses = canSee ? ["sight", "hearing"] : ["hearing"],
                    Reality = encounter ? new()
                    {
                        Encounters = [new("call", "kit", "interrupt", "Kit calls to me.") { AfterMinutes = 3, Sense = "hearing" }]
                    } : null
                },
                Actions = [new() { Id = "work", Label = "Sort the manifests", Minutes = 10,
                    Timing = new("I lay the manifests aside."), Passage = "The manifests are in order." }]
            }]
        };
        book.Validate();
        return book;
    }

    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    private static void CheckTravel()
    {
        foreach (var book in new[] { Edition(), Edition(encounter: true), Edition(routine: true) })
        {
            var notice = book.EventRules.FindIndex(rule => rule.Discoveries.Any(d => d.Interrupt));
            book.EventRules[notice] = book.EventRules[notice] with
            {
                Evidence = Evidence, Witnesses = ["protagonist"],
                Reactions = [new("protagonist", "Kit helped the clerk.", Trust: 1)]
            };
            book.Facts.Add(new() { Id = "midway", Kind = "event", Label = "Halfway across the channel" });
            book.Scenes[0].Actions.AddRange([
                new() { Id = "sail", To = "island", Minutes = 10, Label = "Take the ferry", Passage = "I disembark." },
                new() { Id = "row", To = "island", Minutes = 10, Label = "Row across", Passage = "I pull ashore.",
                    Timing = new("I turn back.") { Phases = [new(6) { Add = ["midway"] }] } }
            ]);
            book.Scenes.Add(new()
            {
                Id = "island", Title = "The island", Location = "Island", ViewpointName = "Jo", Passage = "I reach the beach.",
                Actions = [new() { Id = "return", To = "pier", Minutes = 1, Label = "Return to the pier", Passage = "I step onto the pier." }]
            });
            var opening = StoryEngine.Start(book);
            foreach (var action in new[] { "sail", "row" })
            {
                var away = Reload(StoryEngine.Apply(book, opening, action));
                Check.That(away is { SceneId: "island", Minute: 10 } && away.Facts.Contains("midway") == (action == "row") &&
                    away.Events.Single(e => e.RuleId == "bell") is { Outcome: EventOutcome.Applied, ResolvedMinute: 7 } &&
                    away.CharacterMemories.Any(m => m.CharacterId == "kit" && m.Item == Notice) &&
                    !away.CharacterMemories.Any(m => m.CharacterId == "protagonist" && m.Kind == "event-observation") &&
                    SocialDynamics.Attitude(away, "protagonist", "kit").Trust == 0 &&
                    !CharacterReality.Interrupted(away) && away.ClockHistory.Count == 0,
                    "the pier keeps its own clock during both timed and ordinary travel without alerting the traveller");
                var returned = StoryEngine.Apply(book, away, "return");
                Check.That(returned.CharacterMemories.Single(m => m.CharacterId == "protagonist" && m.Item == Notice)
                        is { ObservedAt: 11 } && SocialDynamics.Attitude(returned, "protagonist", "kit").Trust == 0,
                    "returning discovers the result without a retroactive eyewitness reaction");
            }
            var stayed = StoryEngine.Apply(book, opening, "work");
            Check.That(stayed.Minute == (book.Calendar != null ? 2 : book.Scenes[0].World?.Reality != null ? 3 : 5) &&
                ActionTiming.WasInterrupted(stayed.Turns[^1]) &&
                SocialDynamics.Attitude(stayed, "protagonist", "kit").Trust == (stayed.Minute == 5 ? 1 : 0),
                "local routines, encounters and witnessed events still interrupt stationary work at their own times");
        }
    }

    internal static void Run()
    {
        CheckTravel();
        var book = Edition();
        var opening = StoryEngine.Start(book);
        var scene = book.FindScene("pier")!;
        Reading Wait(Reading state, int minutes) => PhysicalItems.Wait(book, state, $"wait {minutes} minutes")!.Value.State;

        // Suspend at two internal work limits, including a contest whose
        // earlier winner must still own the slot after resumption.
        var tick = new Turn { Revision = 1, Minute = 5, FromSceneId = scene.Id, SceneId = scene.Id, ActionId = "wait-in-place" };
        var candidate = opening with { Revision = 1, Minute = 5, Turns = [tick] };
        using var batches = StoryEvents.AdvanceBatches(book, scene, scene, candidate).GetEnumerator();
        for (int part = 0; part < 2; part++)
            Check.That(batches.MoveNext() && batches.Current is { Processed: StoryEvents.BatchLimit, Completed: null } &&
                opening.Events.All(e => e.Outcome == EventOutcome.Pending) && candidate.CharacterMemories.Count == 0,
                "a batch yields without mutating its parent or publishing an incomplete clock");
        Check.That(batches.MoveNext() && batches.Current is { Processed: 3, Completed: not null },
            "resume the final two entries and the new child without reprocessing earlier entries");
        var done = batches.Current.Completed!;
        Check.That(!batches.MoveNext() && done.Events.Count == 131 &&
            done.Events.Single(e => e.RuleId == "first") is { ResolutionOrder: 1, Outcome: EventOutcome.Applied } &&
            done.Events.Single(e => e.RuleId == "later") is { ResolutionOrder: 2, Outcome: EventOutcome.Cancelled } &&
            done.Events.Count(e => e.Outcome == EventOutcome.Pending) == 1, "same-minute contest order is stable");

        var stopped = Reload(StoryAudit.Check(book, opening, Wait(opening, 60)));
        var work = StoryEngine.Apply(book, opening, "work");
        Check.That(stopped.Minute == 5 && stopped.Turns.Count == 1 && work.Minute == 5 &&
            ActionTiming.WasInterrupted(work.Turns[^1]) &&
            stopped.CharacterMemories.Count(m => m.CharacterId == "protagonist" && m.Item == Notice) == 1 &&
            stopped.Events.Select(e => e.ResolutionOrder).SequenceEqual(done.Events.Select(e => e.ResolutionOrder)),
            "a newly visible choice stops an ordinary wait and a timed activity at the precise minute");
        var unchanged = JsonSerializer.SerializeToUtf8Bytes(stopped);
        _ = StoryEngine.Suggest(book, stopped);
        _ = StoryTime.Visible(book, scene, stopped).ToArray();
        var resumed = Reload(Wait(stopped, 3));
        var retry = Wait(Reload(stopped), 3);
        Check.That(unchanged.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(stopped)) &&
            resumed.Events.Single(e => e.RuleId == "bell") is { ResolvedMinute: 7, ResolutionOrder: 131 } &&
            JsonSerializer.Serialize(resumed.Events) == JsonSerializer.Serialize(retry.Events) &&
            StoryEvents.AtRevision(resumed, 0).All(e => e.ResolutionOrder == null && e.Outcome == EventOutcome.Pending) &&
            JsonSerializer.Serialize(StoryEvents.AtRevision(resumed, 1)) == JsonSerializer.Serialize(stopped.Events),
            "menus, save, reload, retries and earlier forks preserve the pending queue without duplicate effects");
        var blind = Edition(canSee: false);
        var missed = PhysicalItems.Wait(blind, StoryEngine.Start(blind), "wait 10 minutes")!.Value.State;
        Check.That(missed.Minute == 10 && !missed.CharacterMemories.Any(m => m.CharacterId == "protagonist" && m.Item == Notice),
            "a barrier the observer cannot see does not announce a choice or stop the wait");
        var call = Edition(encounter: true);
        var interrupted = PhysicalItems.Wait(call, StoryEngine.Start(call), "wait 10 minutes")!.Value.State;
        Check.That(interrupted.Minute == 3 && CharacterReality.Interrupted(interrupted) &&
            interrupted.Events.All(e => e.Outcome == EventOutcome.Pending), "a spoken interruption takes precedence over later work");
        Console.WriteLine("Passed bounded event processing, interrupted waits, same-minute ordering, fork and resume.");
    }
}
