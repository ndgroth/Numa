using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SharedAutonomyChecks
{
    internal static async Task RunAsync()
    {
        var story = Handoff();
        CheckReadiness(story);
        foreach (var synchronized in new[] { false, true })
        {
            var start = SharedReading.Start(story, synchronized);
            var sign = new SharedCommand(SharedMove.Choose, 0, 0, 0) { ExpectedSeat = 0, ExpectedSeatVersion = 0 };
            var load = new SharedCommand(SharedMove.Choose, 0, 0, 0) { ExpectedSeat = 1, ExpectedSeatVersion = 0 };
            var solo = start.Apply(story, 0, sign, [1, 2]);
            Check.That(solo.Section == 1 && solo.Facts is ["handoff"] &&
                solo.Journal.Single() is { Choices: [0, 0, 1], UnclaimedSeats: [1, 2] } decision &&
                decision.ChoiceFor(0) == 0 && decision.ChoiceFor(1) == null && decision.ChoiceFor(2) == null,
                "Only open roles use the first choice or the author's explicit override. Their actions carry no reader attribution.");

            var pending = Reload(start.Apply(story, 0, sign, [2]));
            Check.That(pending.Section == 0 && pending.Journal.Length == 0 && pending.Facts == null,
                "The route waits for a claimed role even when its first choice would release the van.");
            Check.Throws<InvalidOperationException>(() => pending.Apply(story, 1, load, [0, 2]),
                "An inconsistent roster cannot replace a submitted vote with the role default.");
            var missing = pending with { Positions = [new(0, true), new(), new()] };
            Check.Throws<InvalidOperationException>(() => missing.Apply(story, 1, load, [2]),
                "An incomplete saved decision cannot silently select a fallback outcome.");
            var withdrawn = Reload(pending.Apply(story, 0, new(SharedMove.Withdraw, 0, 0)
                { ExpectedSeat = 0, ExpectedSeatVersion = 1 }, [2]));
            Check.Throws<InvalidOperationException>(() => withdrawn.Apply(story, 0, sign, [2]),
                "A delayed submission cannot restore a withdrawn decision on the same page.");
            var changed = withdrawn.Apply(story, 1, load, [2]).Apply(story, 0,
                sign with { ExpectedSeatVersion = withdrawn.SeatVersion(0), Choice = 1 }, [2]);
            Check.That(changed.Section == 2 && changed.Journal.Single().ChoiceFor(0) == 1,
                "A replacement vote belongs to its reader and can change the outcome.");
            var room = new SharedRoom(Guid.NewGuid(), "dispatch", "1", story.Fingerprint, 0,
                false, synchronized, 0, start, [2], true, false);
            await MessageRetriesAsync(story, room);
            await SimultaneousAsync(story, room);
            await RosterChangeAsync(story, room with { OpenSeats = [1, 2] });
        }
    }

    private static async Task MessageRetriesAsync(PairedStory story, SharedRoom room)
    {
        var chat = new SharedCommand(SharedMove.Message, 0, 0, Text: "  Hold the parcel.  ", MessageId: Guid.NewGuid());
        var sent = Reload(room.State!.Apply(story, 0, chat, [2]));
        var retry = chat with { Text = "Hold the parcel." };
        Check.That(sent.Lines is [{ Text: "Hold the parcel." }] && ReferenceEquals(sent, sent.Apply(story, 0, retry, [2])),
            "A repeated chat message with the same trimmed text leaves the saved reading untouched.");
        int attempts = 0;
        await SharedLibrary.SubmitAsync(room, story, retry, () => Task.FromResult(room with { State = sent, Revision = 1 }),
            (_, _, _) => Task.FromResult(++attempts > 1), default);
        Check.That(attempts == 1, "A concurrent send of the same message needs no second save after reload.");

        Check.Throws<InvalidOperationException>(() => sent.Apply(story, 0, retry with { Text = "Load the parcel." }, [2]),
            "An old message ID cannot acknowledge different text.");
        Check.Throws<InvalidOperationException>(() => sent.Apply(story, 0, retry with { InCharacter = true }, [2]),
            "Chat and speech cannot share a message ID.");
        var ending = sent.Apply(story, 0, new(SharedMove.Choose, 0, 0, 0), [1, 2]);
        Check.Throws<InvalidOperationException>(() => ending.Apply(story, 0, retry with { Section = ending.Section }, [1, 2]),
            "A new section cannot reuse a retained message ID.");

        var switched = sent.SwitchRole(story, 0, 2, [2]);
        Check.Throws<InvalidOperationException>(() => switched.Apply(story, 2, retry, [0]),
            "A message cannot follow its sender into another role.");
        var replacement = Reload(switched.SwitchRole(story, 1, 0, [0]));
        Check.Throws<InvalidOperationException>(() => replacement.Apply(story, 0, retry, [1]),
            "The same role with a new reader cannot acknowledge its predecessor’s message.");
        var speech = retry with { InCharacter = true, MessageId = Guid.NewGuid() };
        var spoken = Reload(replacement.Apply(story, 0, speech, [1]));
        Check.That(ReferenceEquals(spoken, spoken.Apply(story, 0, speech, [1])),
            "The role’s current reader can retry their own speech after a save.");
        Check.Throws<InvalidOperationException>(() => spoken.Apply(story, 0, speech, [1, 2]),
            "A repeated speech command still needs a listener.");

        var recent = spoken;
        for (int i = 0; i < 99; i++)
            recent = recent.Apply(story, 0, retry with { MessageId = Guid.NewGuid() }, [1]);
        Check.That(recent.Lines.Length == 100 && recent.Lines[0].Id == speech.MessageId,
            "Only the latest hundred shared messages are retained for replay.");
    }

    private static void CheckReadiness(PairedStory original)
    {
        var sections = original.Sections.Select(section => section with
        {
            Views = [.. section.Views, new(["I watch from the door."], [])]
        }).ToArray();
        // The witness observes this choice but decides what happens after a handoff.
        sections[1] = sections[1] with
        {
            Views = [.. sections[1].Views[..3], new(["I can still signal the driver."], ["Signal", "Wait"])],
            Rules = [new(2) { Choices = [new(3, 0)] }, new(3)]
        };
        var story = original with
        {
            Roles = [.. original.Roles, "witness"],
            Sections = [.. sections, new("On the road", sections[2].Views.Select(_ =>
                new RolePassage(["The van disappears."], [])).ToArray(), [])]
        };
        story.Validate(new BookEdition { Characters = story.Roles.Select(id => new StoryCharacter { Id = id, Name = id }).ToList() });
        var card = new SharedBook("dispatch", story.Title, "1", story.Title, story.Roles, "", story.Fingerprint, story.Roles, 1);
        SharedView View(SharedReading state, int seat) => SharedLibrary.CurrentView(
            new(Guid.NewGuid(), card.Id, card.Edition, story.Fingerprint, seat, false, false, 0, state, [2, 3], false, false),
            card, story, null);
        var start = SharedReading.Start(story, false);
        var pending = start.Apply(story, 0, new(SharedMove.Choose, 0, 0, 0), [2, 3]);
        var first = View(pending, 0);
        var second = View(pending, 1);
        Check.That(View(start, 1).AvailableRoles is [2, 3] && first.AvailableRoles.Length == 0 &&
            second.OpenSeats is [2, 3] && second.AvailableRoles is [2],
            "a ready reader cannot change role, and a pending group decision excludes the vacant observer role");
        Check.Throws<InvalidOperationException>(() => pending.SwitchRole(story, 1, 3, second.OpenSeats),
            "a direct request cannot bypass the pending decision");
        var changed = pending.SwitchRole(story, 1, 2, second.OpenSeats);
        Check.That(changed.Positions[0] == pending.Positions[0] && changed.Positions[2] == new ReadingPosition(),
            "another deciding role remains available without disturbing a submitted choice");
        var withdrawn = pending.Apply(story, 0, first.Command(SharedMove.Withdraw), first.OpenSeats);
        Check.That(View(withdrawn, 1).AvailableRoles is [2, 3], "withdrawal restores the available observer role");
        var ending = pending.Apply(story, 1, second.Command(SharedMove.Choose, 1), second.OpenSeats);
        Check.That(View(ending, 1) is { Ending: true, AvailableRoles.Length: 0 }, "an ending offers no switches");
    }

    private static async Task SimultaneousAsync(PairedStory story, SharedRoom initial)
    {
        // Both readers start with revision zero. The same retry loop used by
        // the page must reload the winner's vote before applying the other.
        var current = initial;
        var gate = new object();
        int conflicts = 0;
        async Task<bool> Save(SharedRoom prior, SharedReading next, bool finished)
        {
            await Task.Yield();
            lock (gate)
            {
                if (prior.Revision != current.Revision) { conflicts++; return false; }
                current = current with { State = Reload(next), Revision = current.Revision + 1, Finished = finished };
                return true;
            }
        }
        Task Submit(int seat) => SharedLibrary.SubmitAsync(initial with { Seat = seat }, story,
            new(SharedMove.Choose, 0, 0, 0), () =>
            {
                lock (gate) return Task.FromResult(current with { Seat = seat });
            }, Save, default);
        await Task.WhenAll(Submit(0), Submit(1));
        Check.That(conflicts == 1 && current is { Revision: 2, Finished: true, State: { Section: 1,
            Journal: [{ Choices: [0, 0, 1] }], Facts: ["handoff"] } },
            "Overlapping votes cause one retry and one handoff.");
        await Check.ThrowsAsync<InvalidOperationException>(() => Submit(0),
            "A retried vote from a completed section cannot cause a second handoff.");
        Check.That(current.Revision == 2 && initial.State is { Journal.Length: 0, Facts: null } &&
            initial.State.Positions.All(p => !p.Ready), "Replay leaves the original reading unchanged.");
    }

    private static async Task RosterChangeAsync(PairedStory story, SharedRoom initial)
    {
        var joined = initial with { Revision = 1, OpenSeats = [2] };
        SharedReading? saved = null;
        await SharedLibrary.SubmitAsync(initial, story, new(SharedMove.Choose, 0, 0, 0),
            () => Task.FromResult(joined), (prior, next, finished) =>
            {
                if (prior.Revision == 0)
                {
                    Check.That(finished && next.Section == 1, "The original roster would complete the handoff.");
                    return Task.FromResult(false);
                }
                saved = next;
                return Task.FromResult(true);
            }, default);
        Check.That(saved is { Section: 0, Journal.Length: 0, Facts: null } &&
            saved.Apply(story, 1, new(SharedMove.Choose, 0, 0, 1), [2]).Section == 2,
            "A late claim cancels the tentative automatic outcome and lets the new reader hold the van.");
        var switched = initial with { Seat = 2, OpenSeats = [0, 1], Revision = 1,
            State = initial.State!.SwitchRole(story, 0, 2, initial.OpenSeats) };
        int attempts = 0;
        await Check.ThrowsAsync<InvalidOperationException>(() => SharedLibrary.SubmitAsync(initial, story,
            new(SharedMove.Choose, 0, 0, 0), () => Task.FromResult(switched),
            (_, _, _) => Task.FromResult(++attempts > 1), default),
            "A retry after a role switch cannot apply the old reader's decision to their new character.");
        await Check.ThrowsAsync<KeyNotFoundException>(() => SharedLibrary.SubmitAsync(initial, story,
            new(SharedMove.Choose, 0, 0, 0), () => Task.FromResult(initial with { Id = Guid.NewGuid() }),
            (_, _, _) => Task.FromResult(false), default),
            "An identical route in a different room cannot receive the retry.");
    }

    private static SharedReading Reload(SharedReading state) =>
        JsonSerializer.Deserialize<SharedReading>(JsonSerializer.SerializeToUtf8Bytes(state, JsonSerializerOptions.Web),
            JsonSerializerOptions.Web)!;

    private static PairedStory Handoff()
    {
        string[] roles = ["clerk", "porter", "driver"];
        SharedSection End(string title) => new(title, roles.Select(_ => new RolePassage([title], [])).ToArray(), []);
        var story = new PairedStory(2, "Dispatch", "Fixture", roles,
        [
            new("Loading bay", [
                new(["The consignment needs a signature."], ["Sign", "Refuse"]),
                new(["The parcel is beside the van."], ["Load the parcel", "Hold the parcel"]),
                new(["The clock strikes six."], ["Leave", "Wait for the parcel"]) { UnclaimedChoice = 1 }
            ], [])
            {
                Rules = [new(1) { Choices = [new(0, 0), new(1, 0), new(2, 1)], Add = ["handoff"] }, new(2)]
            },
            End("The parcel leaves on the van."), End("The parcel stays behind.")
        ]) { GroupFacts = ["handoff"] };
        story.Validate(new BookEdition { Characters = roles.Select(id => new StoryCharacter { Id = id, Name = id }).ToList() });
        return story;
    }
}
