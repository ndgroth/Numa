using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SocialEncounterGoldChecks
{
    private const string Max = "cast-9baf3a40312f";
    private const string Karla = "cast-1cfcffbd0d05";

    public static void Run(PublishedBook book)
    {
        var edition = book.Book;
        var narrator = book.StartReading("as-source-narrator");
        var alternate = book.StartReading("as-" + Karla);
        CheckMenu(narrator);
        CheckMenu(alternate);
        Check.That(book.Scene(alternate.SceneId).ViewpointId == Karla &&
            StoryEngine.Available(edition, narrator).All(a => a.Interaction == null),
            "Karla has an independent opening and the narrator cannot initiate a social encounter");

        // Replay the actual appointment and the witnessed promise. The chapter
        // planner also follows the interleaved scenes in the current manuscript.
        var route = ChapterReplay.Plan(edition, 91, Max, book.StartReading, default)
            ?? throw new InvalidOperationException("The appointment chapter is unreachable.");
        var appointment = Play(book.StartReading(route.ScenarioId), [.. route.Actions]);
        var clinic = Play(appointment, "map-keane.check-rota", "map-keane.cross-out-promise",
            "map-keane.request-help", "map-keane.outbound", "map-keane.wait");
        var delayed = PhysicalItems.Wait(edition, clinic, "wait 10 minutes")
            ?? throw new InvalidOperationException("Max cannot wait for the collection at the clinic.");
        var evening = Play(delayed.State, "map-keane.return", "map-keane.finish-late", "map-keane.after-supper");
        var broken = Play(evening, "map-keane.leave-linen", "map-keane.next-morning");
        var repaired = Play(evening, "map-keane.finish-linen", "map-keane.next-morning");
        Check.That(broken.SceneId == "map-keane.breakfast" && repaired.SceneId == broken.SceneId &&
            broken.Minute == repaired.Minute && SocialDynamics.Attitude(broken, Karla, Max).Trust == -1 &&
            SocialDynamics.Attitude(repaired, Karla, Max).Trust == 0,
            "two equal-length evenings reach the same breakfast with different trust in Max");

        Check.That(StoryEngine.Available(edition,broken).Single(a => a.Interaction?.Target == Karla).Label ==
            StoryEngine.Available(edition,repaired).Single(a => a.Interaction?.Target == Karla).Label,
            "Karla's private trust cannot give away her answer before Max asks");
        var refusal = Ask(broken, "Guarded", "map-keane.page-refused");
        var reply = Ask(repaired, "Ask", "map-keane.ferry-page");
        Check.That(refusal != reply && StoryEngine.Available(edition, broken).Any(a => a.Interaction?.Target == Karla),
            "Karla responds differently after Max repairs the promise and a separate branch remains untouched");

        Reading Play(Reading state, params string[] actions)
        {
            foreach (var id in actions) state = StoryEngine.Apply(edition, state, id);
            return EditionPlaytest.Restore(state);
        }

        void CheckMenu(Reading state)
        {
            var available = StoryEngine.Available(edition, state);
            var menu = StoryEngine.Suggest(edition, state);
            Check.That(menu.Count is > 0 and <= 4 && menu.DistinctBy(a => a.Id).Count() == menu.Count &&
                menu.All(a => available.Any(choice => choice.Id == a.Id)) &&
                available.Count(a => a.Interaction != null) <= 4,
                "the live menu is bounded, distinct and drawn from eligible actions");
        }

        string Ask(Reading before, string expectedResponse, string expectedPageEvent)
        {
            CheckMenu(before);
            var available = StoryEngine.Available(edition,before);
            var opener = available.Single(a => a.Interaction?.Target == Karla);
            var menu = MenuComposer.Local(book,before);
            var scene = book.Scene(before.SceneId).At(before);
            var related = ReaderSubjects.AdditionalChoices(edition,scene,before,available,menu);
            var contact = new DialoguePartner(Karla,scene.People.Single(p => p.Id == Karla).Name,[]);
            Check.That(menu.Concat(related).Any(c => c.Id == opener.Id &&
                ReaderSubjects.MatchesContact(c,contact,[contact],speechOnly:true)),
                "Max can find the question in Karla's conversation choices even at a crowded breakfast");
            Check.That(opener.Interaction is { Mode.Signal: false } &&
                StoryEngine.ResolveCustom(edition, before, opener.Label) == opener.Id,
                "selecting Karla and typing the offered opener resolve the same action");
            var after = Play(before, opener.Id);
            var transcript = SocialDynamics.Transcript(after);
            var heard = after.CharacterMemories.FindLast(m => m.Revision == after.Revision &&
                m.CharacterId == Max && m.SubjectId == Karla && m.Kind == "heard-from");
            Check.That(after.SceneId == before.SceneId && after.Revision == before.Revision + 1 &&
                transcript is { ActorId: Karla, SubjectId: Max, Detail.Length: > 0 } &&
                transcript.Response == expectedResponse && heard is { Item.Length: > 0 } &&
                transcript.Detail.Contains(heard.Item, StringComparison.Ordinal) &&
                StoryEngine.Available(edition, after).All(a => a.Interaction?.Target != Karla),
                $"a single local exchange records Karla's {expectedResponse} response and retires the opener across reload");
            Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(edition, after, opener.Id),
                "a stale social choice cannot restart the same breakfast exchange");
            var later = Play(after, "map-keane.ask-for-paper", "map-keane.clear-table");
            Check.That(later.Events.Where(e => e.Outcome == EventOutcome.Applied &&
                e.RuleId is "map-keane.page-refused" or "map-keane.ferry-page").Single().RuleId == expectedPageEvent,
                "the local exchange leaves the newspaper request and its authored consequence intact");
            return transcript!.Detail!;
        }
    }
}
