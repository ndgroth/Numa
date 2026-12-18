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
}
