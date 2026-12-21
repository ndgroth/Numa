using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ShelfComparisonChecks
{
    internal static void Run()
    {
        var empty = new PostgresReadingStore.PublicationBase(null, null);
        empty.Verify(null, null);
        Check.Throws<InvalidOperationException>(() => empty.Verify("1.0", "original"),
            "a competing first publication invalidates the empty shelf review");
        var reviewed = new PostgresReadingStore.PublicationBase("1.0", "original");
        reviewed.Verify("1.0", "original");
        Check.Throws<InvalidOperationException>(() => reviewed.Verify("1.1", "later"),
            "reject a competing release even when the candidate would still be newer");
        Check.Throws<InvalidOperationException>(() => reviewed.Verify("1.0", "different"),
            "the edition number alone cannot confirm the reviewed shelf contents");
        Check.Throws<InvalidOperationException>(() => reviewed.Verify(null, null),
            "a disappearing edition also invalidates a review");

        var hash = new string('a', 64);
        var sourceReceipt = JsonSerializer.SerializeToUtf8Bytes(new
            { bookId = "boat", edition = "3.0", manuscript = new { path = "source.md", sha256 = hash } });
        Check.That(ShelfComparison.ManuscriptHash(sourceReceipt, "boat", "3.0") == hash.ToUpperInvariant() &&
            ShelfComparison.ManuscriptHash(sourceReceipt, "boat", "2.9") == null &&
            ShelfComparison.ManuscriptHash(sourceReceipt, "ship", "3.0") == null,
            "The shelf reports the source manuscript only for the matching title and edition.");
        byte[] Receipt(int version, string source) =>
            JsonSerializer.SerializeToUtf8Bytes(new { formatVersion = version, sha256 = source, draft = "private" });
        Check.That(ShelfComparison.AdaptationHash(Receipt(1, hash)) == hash.ToUpperInvariant() &&
            ShelfComparison.AdaptationHash(Receipt(2, hash)) == null &&
            ShelfComparison.AdaptationHash(Receipt(1, new string('z', 64))) == null &&
            ShelfComparison.AdaptationHash(null) == null, "only show a valid source hash from a supported receipt");

        var before = Edition(false);
        var after = Edition(true);
        var originalBytes = JsonSerializer.SerializeToUtf8Bytes(before);
        var changes = ShelfChanges.Compare(before, after);
        Check.That(changes is { Preserved: 2, Modified: 1, Removed: 1, Added: 1 } &&
            changes.ChangedRoutes.SequenceEqual(["Ada", "Liv"]), "match by scene and action, including gates and delayed responses");
        Check.That(originalBytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(before)),
            "comparing decisions leaves the published book intact");
        Check.That(ShelfChanges.Compare(before, Edition(false)) is { Preserved: 4, ChangedRoutes.Count: 0 },
            "independently loaded, identical decisions are preserved");
        Check.That(ShelfChanges.Compare(null, after) is { Added: 4, Preserved: 0, Removed: 0 },
            "a first release has no earlier decisions to preserve");
        var scoped = Edition(false);
        before.Rules.Add(new() { Scenes = ["boat"], Action = new() { Id = "row", Label = "Row." } });
        scoped.Rules.Add(new() { Scenes = ["quay"], Action = new() { Id = "row", Label = "Row." } });
        var moved = ShelfChanges.Compare(before, scoped);
        Check.That(moved is { Modified: 1, Preserved: 4 } && moved.ChangedRoutes.SequenceEqual(["Ada", "Liv"]),
            "moving a shared action changes both affected routes without double counting it");
        Check.Throws<InvalidDataException>(() => ShelfChanges.Compare(before, new BookEdition { Id = "another" }),
            "an edition from a different title cannot stand in for the shelf");
    }

    private static BookEdition Edition(bool changed) => new()
    {
        Id = "crossing", Edition = changed ? "1.1" : "1.0",
        Scenes =
        [
            new() { Id = "quay", ViewpointId = "ada", ViewpointName = "Ada", Actions =
            [
                new() { Id = "wait", Label = "Wait." },
                new() { Id = "ask", Label = "Ask Liv.", Requires = changed ? ["met"] : [] },
                new() { Id = changed ? "cross" : "return", Label = "Go." },
                new() { Id = "switch-role-liv", Label = "Liv." }
            ] },
            new() { Id = "boat", ViewpointId = "liv", ViewpointName = "Liv",
                Actions = [new() { Id = "wait", Label = "Wait." }] }
        ],
        Responses = changed ? [new("answer", "liv", "ada", new("quay", "ask"), new("boat", "wait"), "Liv waves.", 1)] : []
    };
}
