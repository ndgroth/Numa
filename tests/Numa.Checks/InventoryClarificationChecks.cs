using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class InventoryClarificationChecks
{
    internal static async Task RunAsync()
    {
        await CheckInventory(true);
        await CheckInventory(false);
        Console.WriteLine("Passed bilingual recipient, item and storage questions, confirmed handoffs and container moves.");
    }

    private static async Task CheckInventory(bool french)
    {
        string L(string fr, string en) => french ? fr : en;
        var book = UnseenIntentHarbour.Edition(french);
        var scene = book.Scenes[0];
        var pocket = L("poche", "pocket");
        var bag = L("sac", "bag");
        scene.StorageLimits[pocket] = 1;
        scene.People.Add(new() { Id = "eli", Name = "Eli", Agency = new("decline", "decline") });
        var edition = new PublishedBook(book, new(), "inventory", new Dictionary<string, string>());
        var start = PreviewNavigation.Open(edition, StoryEngine.Start(book));
        Task<SavedRun> Submit(SavedRun from, string text) => PreviewNavigation.AdvanceAsync(edition, from, null, text, () => null);
        async Task<IReadOnlyList<string>> Offered(SavedRun from, string text)
        {
            var before = JsonSerializer.SerializeToUtf8Bytes(from);
            try { await Submit(from, text); }
            catch (ClarificationNeeded query)
            {
                Check.That(before.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(from)) &&
                    query.Options.Count is >= 1 and <= 4 && (!french || query.Options.All(label =>
                        !label.StartsWith("Give ") && !label.StartsWith("Put ") && !label.StartsWith("Offer "))),
                    $"A question about '{text}' has localized choices and leaves the parent untouched.");
                return query.Options;
            }
            throw new InvalidDataException($"The reader acted without confirmation on '{text}'.");
        }

        var ribbon = await Submit(start, L("Prendre le ruban", "Take the ribbon"));
        var recipients = await Offered(ribbon, L("Je lui donne le ruban.", "Give her the ribbon."));
        Check.That((await Submit(ribbon, recipients.Single(s => s.Contains("Ada")))).State.PersonalItems.Single().HolderId == "ada",
            "confirming the recipient transfers exactly one item");
        if (french)
        {
            var imperative = await Offered(ribbon, "Donne-lui le ruban.");
            var declined = await Submit(ribbon, imperative.Single(s => s.Contains("Eli")));
            Check.That(imperative.SequenceEqual(recipients) &&
                declined.State.PersonalItems.Single().HolderId == scene.ViewpointId,
                "recipient questions include an offer without predicting or overriding the recipient's reply");
        }

        var destinations = await Offered(ribbon, L("Je range le ruban.", "I put the ribbon away."));
        Check.That(destinations.Count == 2, "both personal storage places are available");
        await Check.ThrowsAsync<InvalidOperationException>(() => Submit(start, destinations[0]),
            "a quoted storage option cannot silently acquire an unheld item");
        var stored = await Submit(ribbon, destinations.Single(s => s.Contains(bag)));
        var moved = await Submit(stored, L("Déplace le ruban de mon sac à ma poche.", "Move the ribbon from my bag to my pocket."));
        var item = moved.State.PersonalItems.Single();
        Check.That(item.Id == ribbon.State.PersonalItems.Single().Id && item.Container == pocket &&
            stored.State.PersonalItems.Single().Container == bag && moved.State.Revision == stored.State.Revision + 1,
            "an explicit storage move preserves identity and changes only the new reading");
        await Check.ThrowsAsync<InvalidOperationException>(() => Submit(moved,
            L("Déplace le ruban de mon sac à ma poche.", "Move the ribbon from my bag to my pocket.")),
            "a stale source cannot withdraw or duplicate an item");

        var pair = await Submit(ribbon, L("Prendre le sifflet", "Take the whistle"));
        var gifts = await Offered(pair, L("Donne-le à Nina.", "Give it to Nina."));
        var selected = gifts.Single(s => s.Contains(L("sifflet", "whistle")));
        var gifted = await Submit(pair, selected);
        var restored = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(gifted))!;
        Check.That(restored.Moments[^1].Title == selected && restored.State.Turns[^1].Label == selected,
            "a confirmed handoff retains the displayed wording in the journal and turn after reload");
        Check.That(gifts.Count == 2 && gifts.All(s => s.Contains("Nina")) &&
            gifted.State.PersonalItems.Single(i => i.HolderId == "nina").SourceId == "whistle",
            "clarifying an item preserves the named recipient");
        var choices = await Offered(pair, L("Range-le dans ma poche.", "Put it in my pocket."));
        var full = await Submit(pair, choices.Single(s => s.Contains(L("sifflet", "whistle"))));
        var remaining = await Offered(full, L("Je range le ruban.", "I put the ribbon away."));
        Check.That(choices.Count == 2 && remaining.Single().Contains(bag), "a full pocket disappears from storage suggestions");
        var packed = await Submit(full, remaining.Single());
        await Check.ThrowsAsync<InvalidOperationException>(() => Submit(packed,
            L("Déplace le ruban de mon sac à ma poche.", "Move the ribbon from my bag to my pocket.")),
            "a storage move must also fit in the destination");
    }
}
