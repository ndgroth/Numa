using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class EmotionalContinuityChecks
{
    internal static void Run()
    {
        var sting = new EmotionalEffect("lin", "Embarrassed around Ari.", "I asked for a moment and Ari spoke over me.",
            "Lin waited until Ari had finished before venturing a word.", "Give Lin the floor", "Ari waited. Lin finished the sentence.")
        { FollowupAliases = ["let Lin finish"] };
        var relief = new EmotionalEffect("lin", "Relieved around Ari.", "Ari came back to hear the question.",
            "Lin drew a chair up beside Ari.", "Invite Lin to continue", "Lin pulled the chair a little nearer.");
        var ari = new ScenePerson { Id = "ari", Name = "Ari" };
        var lin = new ScenePerson { Id = "lin", Name = "Lin", SubjectName = "Ari" };
        StoryAction Move(string id, string scene) => new() { Id = id, Label = id, Passage = "Time passed.", To = scene };
        var first = new Scene
        {
            Id = "desk",
            Title = "The desk",
            Chapter = 1,
            Location = "Desk",
            PlaceId = "desk",
            ViewpointId = "ari",
            ViewpointName = "Ari",
            People = [lin],
            Passage = "Lin raised a hand.",
            Actions = [
                new() { Id="interrupt",Label="Interrupt Lin",Passage="Ari cut in.",EmotionalEffect=sting },
                Move("switch","opposite"),Move("leave","hall"),Move("wait-one-day","tomorrow")]
        };
        var other = new Scene
        {
            Id = "opposite",
            Title = "Across the desk",
            Chapter = 1,
            Location = "The same desk",
            PlaceId = "desk",
            ViewpointId = "lin",
            ViewpointName = "Lin",
            People = [ari],
            Passage = "Ari had the floor.",
            Actions = [Move("turn-back", "desk"), Move("follow-sam", "visitor")]
        };
        var visitor = new Scene
        {
            Id = "visitor",
            Title = "Sam's visit",
            Chapter = 2,
            Location = "Desk",
            ViewpointId = "sam",
            ViewpointName = "Sam",
            People = [lin],
            Passage = "The benches were occupied.",
            Actions = [Move("wait-outside", "hall")]
        };
        var hall = new Scene
        {
            Id = "hall",
            Title = "Outside",
            Chapter = 1,
            Location = "Hall",
            ViewpointId = "ari",
            ViewpointName = "Ari",
            Passage = "The door shut.",
            Actions = [Move("return", "desk")]
        };
        var tomorrow = new Scene
        {
            Id = "tomorrow",
            Title = "The next day",
            Chapter = 2,
            Location = "Desk",
            PlaceId = "desk",
            ViewpointId = "ari",
            ViewpointName = "Ari",
            People = [lin],
            Passage = "The next morning came.",
            Actions = [Move("finish", "end")]
        };
        var book = new BookEdition
        {
            Id = "waiting",
            Edition = "1.0",
            Title = "Waiting",
            Author = "Writer",
            Description = "Two clerks take a turn.",
            Cover = "cover.jpg",
            StartScene = "desk",
            Scenes = [first,other,visitor,hall,tomorrow,
                new() {Id="end",Title="Home",Location="The office",Passage="The day ended.",Ending=true}],
            Rules = [new() { Scenes = ["desk"], Action = new() { Id = "amend", Label = "Hear Lin out", Passage = "Ari asked again.", EmotionalEffect = relief } }]
        };

        var beginning = StoryEngine.Start(book);
        Reading Act(Reading state, string action) => StoryEngine.Apply(book, state, action);
        var before = Act(beginning, "interrupt");
        var onTheOtherSide = Act(before, "switch");
        var asVisitor = Act(onTheOtherSide, "follow-sam");
        Check.That(before.Minute == beginning.Minute && before.SceneId == beginning.SceneId &&
            before.CharacterMemories.Single() is { CharacterId: "lin", SubjectId: "ari", Emotion: "Embarrassed around Ari." },
            "a quiet social event can change another character without advancing the clock or chapter");
        Check.That(!IncidentalActions.MemoriesFor(first, before).Contains(sting.Memory) &&
            IncidentalActions.MemoriesFor(other, onTheOtherSide).Contains(sting.Memory) &&
            IncidentalActions.TraitsFor(other, onTheOtherSide).Contains(sting.Emotion) &&
            !IncidentalActions.MemoriesFor(visitor, asVisitor).Contains(sting.Memory) &&
            !EmotionalContinuity.ObservableBehavior(book, visitor, asVisitor).Any(), "only the recipient can recall the private reaction");
        var sameEncounter = Act(onTheOtherSide, "turn-back");
        Check.That(StoryEngine.ResolveCustom(book, sameEncounter, "let Lin finish") is null &&
            !EmotionalContinuity.ObservableBehavior(book, first, sameEncounter).Any(), "a viewpoint switch in the same encounter cannot earn a reunion");
        var reunion = Act(Act(before, "leave"), "return");
        Check.That(EmotionalContinuity.ObservableBehavior(book, first, reunion).Single() == sting.LaterBehavior &&
            StoryEngine.Suggest(book, reunion).Any(a => a.Label == sting.FollowupLabel), "a reunion offers an outward cue and a matching response");
        var followup = StoryEngine.Available(book, reunion).Single(a => a.IsEmotionalFollowup);
        foreach (var (observer, subject, mode, name) in new[]
                 { ("ari", "lin", "uncertain", "Lin"), ("lin", "ari", "mistaken", "Ari") })
        {
            var identity = new CharacterExperience(reunion.Revision, reunion.Minute, first.Id, observer,
                subject, "identity", mode, "The visitor") { SubjectId = subject };
            var hidden = reunion with { ExperienceHistory = [..reunion.ExperienceHistory, identity] };
            Check.That(!EmotionalContinuity.ObservableBehavior(book, first.At(hidden), hidden).Any() &&
                !StoryEngine.Suggest(book, hidden).Any(a => a.IsEmotionalFollowup) &&
                StoryEngine.ResolveCustom(book, hidden, "let Lin finish") == null,
                "a reunion cannot disclose an identity or presume recognition by the other person");
            Check.Throws<InvalidOperationException>(() => Act(hidden, followup.Id),
                "a previously available response cannot force an unrecognized reunion");
            var asLin = Act(hidden, "switch");
            Check.That(StoryEngine.ViewpointTraits(book, other.At(asLin), asLin).Contains(sting.Emotion) == (observer == "ari"),
                "Lin's private feeling depends on whether Lin recognizes Ari, independently of Ari's recognition");
            var restored = hidden with
            {
                ExperienceHistory = [..hidden.ExperienceHistory, identity with { State = "recognized", Detail = name }]
            };
            var recognized = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(restored))!;
            Check.That(EmotionalContinuity.ObservableBehavior(book, first.At(recognized), recognized).Single() == sting.LaterBehavior &&
                StoryEngine.ResolveCustom(book, recognized, "let Lin finish") == followup.Id &&
                Act(recognized, followup.Id).CharacterMemories.Single().FollowedUp,
                "recognition after reload restores the pending response without creating a second memory");
        }
        var reopened = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(reunion))!;
        var settled = Act(reopened, StoryEngine.ResolveCustom(book, reopened, "let Lin finish")!);
        Check.That(settled.Turns[^1].Passage == sting.FollowupPassage && settled.CharacterMemories.Single().FollowedUp &&
            StoryEngine.ResolveCustom(book, Act(settled, "wait-one-day"), sting.FollowupLabel) == null,
            "reloading preserves a follow-up that the reader can take exactly once");
        var amended = Act(reunion, "amend");
        var after = Act(amended, "wait-one-day");
        Check.That(after.CharacterMemories.Count == 2 && !EmotionalContinuity.ObservableBehavior(book, first, amended).Any() &&
            EmotionalContinuity.ObservableBehavior(book, tomorrow, after).Single() == relief.LaterBehavior &&
            StoryEngine.ResolveCustom(book, after, sting.FollowupLabel) == null, "a new response supersedes the older one while preserving both memories");
        Check.That(EmotionalContinuity.ObservableBehavior(book, tomorrow, Act(before, "wait-one-day")).Single() == sting.LaterBehavior &&
            !EmotionalContinuity.ObservableBehavior(book, tomorrow, Act(beginning, "wait-one-day")).Any(),
            "two alternate readings and the skipped interaction have distinct consequences");

        var pending = before.CharacterMemories.Single();
        Reading WithLater(Reading state) => state with
        {
            CharacterMemories = [.. state.CharacterMemories,
                pending with { Revision = state.Revision + 1, Emotion = relief.Emotion, TriggerActionId = "amend" },
                pending with { ReceivedAt = state.Minute + 1, Emotion = relief.Emotion, TriggerActionId = "amend" },
                pending with { ConceptOrigin = 999, Emotion = relief.Emotion, TriggerActionId = "amend" }]
        };
        Check.That(IncidentalActions.TraitsFor(other, WithLater(onTheOtherSide)).Single() == sting.Emotion &&
            EmotionalContinuity.ObservableBehavior(book, first, WithLater(reunion)).Single() == sting.LaterBehavior &&
            StoryEngine.ResolveCustom(book, WithLater(reunion), "let Lin finish") == followup.Id &&
            Act(WithLater(reunion), followup.Id).CharacterMemories.Single(m => m.FollowedUp).Item == sting.Memory,
            "future or lost memories cannot suppress an active feeling, its public cue or response");
        var finished = Act(Act(Act(amended, "leave"), "return"), $"emotional-followup-{amended.Revision}");
        var restoredLin = Act(JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(finished))!, "switch");
        Check.That(!IncidentalActions.TraitsFor(other, restoredLin).Any() &&
            IncidentalActions.MemoriesFor(other, restoredLin).Contains(sting.Memory) &&
            IncidentalActions.MemoriesFor(other, restoredLin).Contains(relief.Memory),
            "resolution preserves both private memories without leaving either as an active feeling");
        var premature = before with { Turns = [..before.Turns, reunion.Turns[1]] };
        Check.That(!EmotionalContinuity.ObservableBehavior(book, first, premature).Any(),
            "a future journey cannot establish a reunion before anyone has left");
        CheckReturn(sting);

        book.Rules[0].Scenes.Add("hall");
        Check.Throws<BookValidationException>(book.Validate, "an edition-wide rule cannot affect a person absent at one of its applicable sites");
        book.Rules[0].Scenes.Remove("hall");
        first.Actions.Add(new StoryAction
        {
            Id = "missing-target",
            Label = "Address a stranger",
            Passage = "A voice.",
            EmotionalEffect = sting with { CharacterId = "elsewhere" }
        });
        Check.Throws<BookValidationException>(book.Validate, "a local choice cannot assign a private emotion to an absent person");
    }

    private static void CheckReturn(EmotionalEffect sting)
    {
        const string spoken = "Let her finish.";
        StoryAction Trigger(string id, EmotionalEffect effect) =>
            new() { Id = id, Label = id, Passage = "Ari interrupted.", EmotionalEffect = effect };
        var desk = new Scene
        {
            Id = "desk", Title = "The desk", Location = "Office", ViewpointId = "ari", ViewpointName = "Ari",
            Passage = "The meeting began.",
            People = [new() { Id = "lin", Name = "Lin", SubjectName = "Ari" }, new() { Id = "sam", Name = "Sam" }],
            World = new() { Reality = new() { Encounters = [
                new("break", "lin", "exit", "Lin leaves.") { ActionId = "pause" },
                new("back", "lin", "enter", "Lin returns.") { ActionId = "resume" },
                new("away", "sam", "exit", "Sam leaves.") { ActionId = "dismiss" }] } },
            Actions = [
                Trigger("speak", sting with { FollowupPassage = spoken, FollowupSpeech = [new(0, spoken.Length, "sam")] }),
                Trigger("private-cue", sting with { LaterBehavior = sting.Emotion }),
                Trigger("private-name", sting with { FollowupLabel = sting.Memory }),
                Trigger("private-alias", sting with { FollowupAliases = [sting.Emotion] }),
                Trigger("private-line", sting with { FollowupPassage = sting.Memory }),
                new() { Id = "pause", Label = "Pause", Passage = "The meeting stops." },
                new() { Id = "resume", Label = "Resume", Passage = "The meeting resumes." },
                new() { Id = "dismiss", Label = "Dismiss Sam", Passage = "The door closes." },
                new() { Id = "finish", Label = "Finish", Passage = "The meeting ends.", To = "end" }]
        };
        var book = new BookEdition
        {
            Id = "return", Title = "A return", Edition = "1.0", Description = "A meeting.", Author = "Writer",
            FormatVersion = 12, Cover = "cover.jpg", StartScene = desk.Id, IncidentalPolicy = new(),
            NarrativeStyle = new() { Tense = "Present", Perspective = "Third person", Tone = "Quiet" },
            Scenes = [desk, new() { Id = "end", Title = "Home", Location = "Home", ViewpointId = "ari",
                ViewpointName = "Ari", Passage = "Ari returns home.", Ending = true }]
        };
        var start = StoryEngine.Start(book);
        Reading Act(Reading state, string action) => StoryEngine.Apply(book, state, action);
        bool Offered(Reading state) => StoryEngine.Available(book, state).Any(c => c.IsEmotionalFollowup);
        var seated = Act(start, "speak");
        var away = Act(seated, "pause");
        var back = Act(away, "resume");
        var entrance = back.ExperienceHistory.Last(e => e.State == "enter");
        Check.That(!Offered(seated) && !Offered(away) && Offered(back) &&
            EmotionalContinuity.ObservableBehavior(book, desk, back).Single() == sting.LaterBehavior &&
            !CharacterReality.ActorPresent(desk, away with { ExperienceHistory = [..away.ExperienceHistory, entrance] }, "lin") &&
            !CharacterReality.ActorPresent(desk, away with { ExperienceHistory = [..away.ExperienceHistory,
                entrance with { Revision = away.Revision, Minute = away.Minute + 1 }] }, "lin"),
            "a real departure and return in the same room count, while future cast movement cannot supply a missing participant");
        var masked = new CharacterExperience(back.Revision, back.Minute, desk.Id, "ari", "sam", "identity",
            "uncertain", "The visitor") { SubjectId = "sam" };
        var left = Act(back, "dismiss");
        Check.That(!Offered(left) && !Offered(back with { ExperienceHistory = [..back.ExperienceHistory, masked] }) &&
            StoryEngine.ResolveCustom(book, left, "let Lin finish") == null &&
            EmotionalContinuity.ObservableBehavior(book, desk, left).Single() == sting.LaterBehavior,
            "an absent or masked third speaker cannot deliver the follow-up, while Lin's visible gesture remains");
        foreach (var id in new[] { "private-cue", "private-name", "private-alias", "private-line" })
        {
            var reunion = Act(Act(Act(start, id), "pause"), "resume");
            var older = reunion with { CharacterMemories = [..reunion.CharacterMemories,
                ..Enumerable.Range(0, 50).Select(n => new CharacterMemory("sam", "ari", "observed-detail", $"Detail {n}", desk.Id, reunion.Revision))] };
            Check.That(Offered(older) == (id == "private-cue") &&
                EmotionalContinuity.ObservableBehavior(book, desk, older).Any() == (id != "private-cue"),
                "old private lines stay out of public behavior, labels, aliases and follow-up prose");
        }
    }
}
