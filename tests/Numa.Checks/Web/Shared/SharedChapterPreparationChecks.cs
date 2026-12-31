using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SharedChapterPreparationChecks
{
    private static PublishedBook Edition()
    {
        string[] roles = ["keeper", "pilot", "runner"];
        var book = new BookEdition { Id = "relay", Edition = "1.0",
            Characters = roles.Select(id => new StoryCharacter { Id = id, Name = id }).ToList() };
        SharedSection End(string title) => new(title,
            roles.Select(name => new RolePassage([$"{title}\n\nPrivate view for {name}."], [])).ToArray(), []);
        var story = new PairedStory(2, "Watch", "Fixture", roles,
        [
            new("Yard", [
                new(["The keeper waits."], ["Sign", "Decline"]),
                new(["The pilot checks the tide."], ["Load", "Stay"]),
                new(["The courier arrives."], ["Return", "Wait"]) { UnclaimedChoice = 1 }
            ], [])
            {
                Rules = [new(1) { Choices = [new(0,0), new(1,0), new(2,1)], Add = ["clearance"] }, new(1)]
            },
            new("Harbour", [
                new(["The gate is ahead."], ["Open", "Wait"]),
                new(["The channel narrows."], ["Proceed", "Stop"]),
                new(["The courier sits."], [])
            ], [])
            {
                Rules = [new(2) { Requires = ["clearance"], Choices = [new(0,0), new(1,0)] }, new(3)]
            },
            End("Open water."), End("At the quay.")
        ]) { GroupFacts = ["clearance"] };
        story.Validate(book);
        return new(book, new(), new string('C', 64), new Dictionary<string, string>())
            { Metadata = new() { PairedStories = [story] } };
    }

    internal static async Task RunAsync()
    {
        var book = Edition();
        var story = book.SharedStories.Single();
        var id = Guid.NewGuid();
        int[] open = [2];
        SharedReading Choose(SharedReading state, int seat, int choice) =>
            state.Apply(story, seat, new(SharedMove.Choose, state.Section, 0, choice), open);
        var start = SharedReading.Start(story, false);
        var cleared = Choose(Choose(start, 0, 0), 1, 0);
        var pending = Choose(cleared, 0, 0);
        var committed = Choose(pending, 1, 0);
        var original = JsonSerializer.Serialize(pending);
        using var preparation = new SharedChapterPreparation();
        SharedChapterOpening? Observe(SharedReading state, long revision, int seat = 0, string owner = "one",
            Guid? room = null, CancellationToken token = default) =>
            preparation.Observe(owner, room ?? id, revision, seat, open, book, story, state, token);
        async Task Begin(SharedReading source, CancellationToken token = default)
        {
            Check.That(Observe(source, 12, token:token) == null, "A discussion revealed an unconfirmed opening.");
            await preparation.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            Check.That(Observe(source, 12, token:token) == null, "A completed job revealed a future page before confirmation.");
        }

        await Begin(pending);
        var page = Observe(committed, 13);
        var own = story.Sections[2].Views[0].Pages[0];
        var other = story.Sections[2].Views[1].Pages[0];
        Check.That(committed.Section == 2 && original == JsonSerializer.Serialize(pending) &&
            page?.ForPage(own) is { } blocks && blocks.SequenceEqual(CorrespondenceLayout.Page(own)) &&
            page.ForPage(other) == null && page.ForPage(story.Sections[3].Views[0].Pages[0]) == null,
            "The prepared opening changed a vote, disclosed another seat or bypassed the committed outcome.");
        var refused = Choose(Choose(start, 0, 1), 1, 0);
        var alternative = Choose(refused, 0, 0);
        await Begin(alternative);
        Check.That(Observe(Choose(alternative, 1, 0), 13)?.ForPage(story.Sections[3].Views[0].Pages[0]) != null,
            "The result ignored the actual group history.");
        await Begin(alternative);
        Check.That(Observe(committed, 13) == null, "An outcome requiring an unearned fact was accepted.");
        await Begin(pending);
        Check.That(Observe(committed, 14) == null, "A skipped room revision reused an old opening.");
        await Begin(pending);
        Check.That(Observe(committed, 13, owner:"another") == null, "A different owner inherited prepared work.");
        await Begin(pending);
        Check.That(Observe(committed, 13, room:Guid.NewGuid()) == null, "A different room inherited prepared work.");
        await Begin(pending);
        Check.That(Observe(committed, 13, seat:1) == null, "A different seat inherited prepared work.");
        await Begin(pending);
        Check.That(Observe(committed with { Readers = [1, 0, 2] }, 13) == null,
            "A reassigned reader inherited the previous occupant's page.");
        await Begin(pending);
        Check.That(Observe(committed with { SeatVersions = [1, 0, 0] }, 13) == null,
            "A stale seat version published an opening.");
        await Begin(pending);
        var replacement = book with { Digest = new string('D', 64) };
        Check.That(preparation.Observe("one", id, 13, 0, open, replacement, story, committed, default) == null,
            "A replacement edition reused the previous publication's page.");
        await Begin(pending);
        Check.That(Observe(committed with { Facts = [] }, 13) == null,
            "The committed room facts must agree with the exact source transition.");
        await Begin(pending);
        var withdrawn = pending.Apply(story, 0, new(SharedMove.Withdraw, 1, 0), open);
        Check.That(Observe(withdrawn, 13) == null, "A withdrawal displayed an uncommitted opening.");
        await preparation.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        preparation.Clear();
        using var stop = new CancellationTokenSource();
        await Begin(pending, stop.Token);
        stop.Cancel();
        Check.That(Observe(committed, 13) == null, "A cancelled visit published stale work.");

        await ChaptersAsync();
    }

    private static async Task ChaptersAsync()
    {
        const string left = "Ada said, “Here.”";
        const string right = "Ben said, “Wait.”";
        const string next = "At dawn, the rain stopped.\n\nThe ferry pulled away.";
        var source = new BookEdition { Id = "ferry", Edition = "1.0", Title = "The ferry", StartScene = "choose-viewpoint" };
        var opening = new Scene { Id = source.StartScene, Passage = "Choose a role." };
        var chapter = new Scene
        {
            Id = "landing", Chapter = 1, Title = "Landing", ViewpointId = "source-narrator",
            Passage = left + "\n\n" + right, Speech = [new(10,7,"ada"), new(left.Length + 12,7,"ben")],
            Actions = [new() { Id = "sail", To = "crossing", Minutes = 10 }]
        };
        source.Scenes.AddRange([opening, chapter, new() { Id = "crossing", Chapter = 2,
            Title = "Crossing", ViewpointId = "source-narrator", Passage = next, Ending = true }]);
        foreach (var (actor, name, line) in new[] { ("source-narrator","Narrator",""), ("ada","Ada",left), ("ben","Ben",right) })
        {
            string role = line.Length == 0 ? chapter.Id : "start-" + actor;
            source.Characters.Add(new() { Id = actor, Name = name });
            source.Scenarios.Add(new() { Id = "as-" + actor, Scene = role, Title = name, StartMinute = 360 });
            opening.Actions.Add(new() { Id = "follow-" + actor, To = role, Label = name });
            if (role == chapter.Id) continue;
            chapter.Actions.Add(new() { Id = "enter-" + role, To = role, Label = name });
            source.Scenes.Add(new() { Id = role, Chapter = 1, ViewpointId = actor, Passage = line });
        }
        var edition = new PublishedBook(source, new(), new string('B',64), new Dictionary<string,string>());
        var story = edition.SharedStories.Single();
        var here = SharedReading.Start(story, true).Apply(story, 0, new(SharedMove.Next,0,0));
        using var preparation = new SharedChapterPreparation();
        var room = Guid.NewGuid();
        Check.That(story.IsChapterReading && preparation.Observe("pilot",room,8,1,[],edition,story,here,default) == null,
            "A generated chapter leaked before all readers were ready.");
        await preparation.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        var arrived = here.Apply(story, 1, new(SharedMove.Next,0,0));
        var prepared = preparation.Observe("pilot",room,9,1,[],edition,story,arrived,default)?.Conditions
            ?? throw new InvalidOperationException("The generated chapter was not prepared.");
        var cues = prepared.Cues(next, []);
        var ordinary = ChapterConditions.For(edition, story.Sections[arrived.Section])!;
        Check.That(ReferenceEquals(cues, prepared.Cues(next, [])) && cues.SequenceEqual(ordinary.Cues(next, [])) &&
            !ReferenceEquals(cues, prepared.Cues(right, [])) && !ReferenceEquals(cues, prepared.Cues(next, [left])),
            "A different role or page must recompute ambient conditions from its own passage.");
    }
}
