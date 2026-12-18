using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class ReplyConsequenceChecks
{
    private static void MultipleReplies(string root)
    {
        const string reunion = "Morgan, Kit and Avery gathered by the bridge.";
        string[] lines = [
            "Morgan rang the bell. Kit and Avery looked up.",
            "“Can you help?” Morgan asked.", "“I will check the gate within 20 minutes,” Kit replied.",
            "“What about the lantern?” Morgan asked.", "“I will light the lantern within 50 minutes,” Avery replied.",
            "“Am I alone?” Morgan asked.", "“You have my support,” Kit replied.",
            "“Will you stay?” Morgan asked.", "“I will stay with you,” Kit replied.",
            "“Is it cold?” Morgan asked.", "“It is snowing,” Kit replied. The water rose."];
        var source = new ImportedBook("bridge.md", "bridge", 1,
            [new(1, "The bell", lines.Select((line, i) => new SourceParagraph($"b{i}", 1, 1, line)).ToList()),
             new(2, "The bridge", [new("reunion", 1, 1, reunion)])], []);
        var draft = FullBookCompiler.CreateDraft(source, new("The bridge", "Writer", "", ["Kit", "Morgan", "Avery"]));
        string Id(string name) => draft.Cast.Single(c => c.Name == name).Id;
        var (viewer, kit, avery) = (Id("Morgan"), Id("Kit"), Id("Avery"));
        var cue = new StudioEvidence("reunion", reunion);
        var scenes = draft.Scenes.Where(s => s.Viewpoint == FullBookCompiler.BaselineId).ToList();
        SceneParticipant Present(string id) => new(id, true, null, [cue]) { HearsSpeech = true, CanConverse = true };
        scenes.Add(new(200, 2, viewer, "The bridge", "The gate", reunion, [kit, avery], [], [cue], [],
            [new("Check the gate", "The latch held.", "", null, null, "", ""),
             new("Leave the lock", "They walked away.", "", null, null, "", "")])
            { Participants = [Present(kit), Present(avery)] });
        draft = draft with { Scenes = scenes };
        string[] effects = ["offer", "offer", "support", "support", "remember"];
        var places = new ManuscriptDialogue(draft, source).Scan().Select(r => r.Reply.Opportunity)
            .OfType<ReplyOpportunity>().Where(p => p.Speaker == viewer).OrderBy(p => p.Start).ToArray();
        Check.That(places.Length == effects.Length, "discover all five independent answers");
        foreach (var (index, place) in places.Index())
            draft = ReplyScenes.Approve(draft, place, "Ask for time", "Give me a moment,", new(effects[index], "remember"));
        var path = Path.Combine(root, "multiple");
        EditionCompiler.Write(path, "bridge", "1.0", "The bridge", "Writer", draft, source,
            draft.Scenes.Select(s => s.Viewpoint).Distinct().ToArray());
        var edition = BookCatalog.LoadEditionFolder(path).Edition;
        var book = edition.Book;
        var state = edition.StartReading("as-source-narrator");
        var replies = book.Scenes.Where(s => s.ReplyReturn != null).OrderBy(s => s.SourceEntryOffset).ToArray();
        foreach (var reply in replies)
        {
            var open = StoryEngine.Apply(book, state, reply.ReplyReturn!.EntryAction, reply.SourceEntryOffset);
            state = StoryEngine.Apply(book, open, reply.Actions[0].Id);
        }
        var meeting = Meet(edition, state, viewer);
        StoryAction[] Actions(Reading reading) => StoryEngine.Available(book, reading).Where(a => a.IsReplyFollowUp).ToArray();
        static bool Decision(StoryAction action) => action.Id.EndsWith(".accept") || action.Id.EndsWith(".decline");
        var options = Actions(meeting);
        var menu = StoryEngine.Suggest(book, meeting);
        Check.That(options.Count(Decision) == 4 && options.DistinctBy(a => a.Label).Count() == options.Length &&
            options.Single(a => a.Id.EndsWith(".reciprocate")).Id.Contains(replies[3].Actions[0].Id) &&
            menu.Count <= 4 && menu.Any(a => a.To != meeting.SceneId) && menu.Where(Decision).ToArray() is
                [{ ReplyRecipientId: var first }, { ReplyRecipientId: var second }] && first == kit && second == kit,
            "keep the urgent offer together alongside a way forward, with other effects still available");
        var refused = Reload(StoryEngine.Apply(book, meeting, menu.Single(a => a.Id.EndsWith(".decline")).Id));
        Check.That(StoryEngine.Suggest(book, refused).Where(Decision).Select(a => a.ReplyRecipientId)
            .SequenceEqual([avery, avery]) && Actions(refused).Count(Decision) == 2,
            "the next offer comes forward without reopening the declined offer");
        var newer = options.Single(a => a.Id.EndsWith(".reciprocate"));
        var handled = Reload(StoryEngine.Apply(book, meeting, newer.Id));
        var missing = meeting with { CharacterMemories = meeting.CharacterMemories
            .Where(m => m.TriggerActionId != replies[3].Actions[0].Id || m.CharacterId != viewer).ToList() };
        foreach (var prior in new[] { handled, missing })
        {
            var action = Actions(prior).Single(a => a.Id.EndsWith(".reciprocate"));
            Check.That(action.Id.Contains(replies[2].Actions[0].Id) && action.ReplyRecipientId == kit,
                "a newer neutral, handled or forgotten line cannot hide an independent earlier gesture");
            Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book, prior, newer.Id), "reject stale follow-up");
        }
        Console.WriteLine("Passed overlapping commitments, crowded menus, neutral replies and independent follow-ups.");
    }
}
