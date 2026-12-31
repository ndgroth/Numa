using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ContinuityHistoryChecks
{
    internal static async Task RunAsync()
    {
        const string passage = "Avi found the brass compass missing from the locker.";
        const string early = "Lock away the brass compass";
        const string outcome = "Avi locked the brass compass in the locker.";
        const string skipped = "Sell the brass compass";
        const string later = "Check the brass compass inventory";
        const int distance = 61;
        var book = new BookEdition
        {
            Id = "logbook", Edition = "1.0", Title = "Logbook", Description = "A watch at sea.",
            FormatVersion = BookEdition.DeliberationFormat, Cover = "cover.png", Author = "Fixture",
            StartScene = "site0", Characters = [new() { Id = "watch", Name = "Avi" }],
            NarrativeStyle = new() { Tense = "Past", Perspective = "Third", Tone = "Quiet" },
            IncidentalPolicy = new()
        };
        for (int i = 0; i <= distance; i++)
        {
            var scene = new Scene
            {
                Id = $"site{i}", Title = $"Watch {i}", Location = "Ship", ViewpointId = "watch",
                ViewpointName = "Avi", Chapter = i == distance ? 40 : i / 2 + 1,
                Passage = i == distance ? passage : $"The tide turned at station {i}.", Ending = i == distance
            };
            if (!scene.Ending) scene.Actions.Add(new()
            {
                Id = $"move{i}", Label = i == 0 ? early : i == distance - 1 ? later : $"Count the gulls at station {i}",
                Passage = i == 0 ? outcome : i == distance - 1 ? "Avi checked the brass compass inventory." :
                    $"Avi counted gulls by marker {i}.", To = $"site{i + 1}"
            });
            book.Scenes.Add(scene);
        }
        var first = book.Scenes[0];
        first.Actions.AddRange([
            new() { Id = "a", Label = skipped, Passage = "The collector offered a ruby.", To = "site1" },
            new() { Id = "b", Label = later, Passage = "An assistant produced a secret ledger.", To = "site1" },
            new() { Id = "c", Label = "Destroy the brass compass", Passage = "The case shattered.", To = "site1" }
        ]);
        book.Validate();
        var edition = new PublishedBook(book, new(), new string('A', 64), new Dictionary<string, string>());
        var engine = new ReaderTurn(() => null, (b, state, _) => Task.FromResult(MenuComposer.Local(b, state)),
            (_, _, _) => null);
        var save = ReaderTurn.Open(edition, edition.StartReading(null), first.Actions.Take(3).Select(ChoiceCard.From).ToList());
        for (int i = 0; i < distance; i++)
            save = await engine.AdvanceAsync(edition, save, new(Guid.NewGuid(), i, $"move{i}", false, null, null), null);
        var events = ContinuityHistory.Match(edition, save, passage);
        Check.That(events is [{ Number:1, Chapter:1, Chosen:early, Outcome:outcome, NotChosen:[skipped] },
                { Number:2, Chosen:later, NotChosen.Length:0 }],
            "Lost a distant decision, included unrelated history or described a later choice as still skipped.");
        var json = JsonSerializer.SerializeToUtf8Bytes(events, JsonSerializerOptions.Web);
        Check.That(json.Length <= 6500 && !System.Text.Encoding.UTF8.GetString(json).Contains("collector"),
            "Continuity disclosed an unchosen consequence or exceeded its evidence budget.");

        SavedRun ChangeFirst(Turn turn) => save with { State = save.State with { Turns = [turn, ..save.State.Turns.Skip(1)] } };
        var initial = save.State.Turns[0];
        foreach (var invalid in new[] { initial with { Attempt = new("case", "lid", "failure", 10, 98, null) },
            initial with { Audit = new("someone-else", [], null) }, initial with { Passage = "An undelivered compass outcome." } })
            Check.That(ContinuityHistory.Match(edition, ChangeFirst(invalid), passage) is [{ Chosen:later }],
                "A failed, foreign or unpublished outcome became correction evidence.");
        var unoffered = ChangeFirst(initial with { Offered = [initial.ActionId] });
        Check.That(ContinuityHistory.Match(edition, unoffered, passage)[0].NotChosen.Length == 0 &&
            ContinuityHistory.Match(edition, save with { EditionDigest = "other" }, passage).Count == 0 &&
            ContinuityHistory.Match(edition, save, "Avi found").Count == 0 &&
            ContinuityHistory.Match(edition, save, "A new scene.").Count == 0,
            "A different source or an invisible menu was accepted.");
        const string crowded = passage + " The log recorded gulls by each marker at the station.";
        var observed = save with { Moments = [..save.Moments.SkipLast(1),save.Moments[^1] with { Text = crowded }] };
        var bounded = ContinuityHistory.Match(edition, observed, crowded);
        Check.That(bounded.Count is >= 20 and <= 32 && bounded[0].Chosen == early &&
            bounded.Select(e => e.Number).SequenceEqual(Enumerable.Range(1, bounded.Count)) &&
            JsonSerializer.SerializeToUtf8Bytes(bounded, JsonSerializerOptions.Web).Length <= 6500,
            "Recent recurring wording displaced the important distant decision or exceeded the provider budget.");
    }
}
