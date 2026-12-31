using Numa.BookStudio;
using Numa.Core;

namespace Numa.Web.Services;

internal enum DiscoveryOperation { Approve, Rename, Merge, Remove }

internal sealed record DiscoveryEdit(DiscoveryOperation Operation, string Label, string? Key = null,
    string? Destination = null, TraitProposal? Proposal = null, int? Value = null, IReadOnlySet<int>? Excluded = null);

internal sealed partial class ProfileEditions
{
    private readonly SemaphoreSlim capacity = new(1, 1);
    internal bool CanDiscoverLocally(Editor editor) => editor.CanEstimate && local?.DiscoveryEnabled == true;

    internal async Task SaveAuthorAsync(PublishedBook edition, long revision, ProfilePoint edit, bool remove,
        CancellationToken token)
    {
        if (revision < 0 || edition.UploadStatus != null || authors == null)
            throw new InvalidOperationException("The author baseline is unavailable for this edition.");
        var book = await For(edition).LoadAsync(edition, files, token);
        var settings = await authors.LoadAuthorProfilesAsync(book, token);
        if (settings.Revision != revision)
            throw new InvalidOperationException("The author baseline changed. Reopen this profile.");
        var updated = CharacterProfileService.Adjust(settings.Points, ProfileTimeline.BindToSource(book.Book, edit), remove, ProfilePointValidator.AuthorLimit);
        if (!updated.SequenceEqual(settings.Points))
            await authors.SaveAuthorProfilesAsync(book, revision, updated, token);
    }

    internal async Task<string> EstimateAsync(PublishedBook edition, string actor, string? target, int chapter,
        CancellationToken token)
    {
        if (edition.UploadStatus != null || local?.Enabled != true || estimates == null)
            return "Local analysis is unavailable for this edition.";
        var source = For(edition);
        // Serialise inference, not reading loads or edits. Recheck the cache
        // after waiting so two open profiles do not start the same work.
        await capacity.WaitAsync(token);
        try
        {
            var editor = await OpenAsync(edition, token);
            if (!editor.CanEstimate) return "Local analysis is unavailable for this edition.";
            var book = editor.Edition;
            if (source.Cast.People.Any(p => p.Kind == "installation" &&
                source.Cast.IdFor(actor, chapter) == p.Id))
                return "This profile uses measured operations and attributed dialogue.";
            var batch = source.Find(source.Cast.IdFor(actor, chapter),
                target == null ? null : source.Cast.IdFor(target, chapter), chapter) ?? source.Find(actor, target, chapter);
            var review = "";
            if (batch == null)
            {
                var missing = LlamaProfileReader.Candidates(target)
                    .Where(key => !Established(book.Book, actor, target, chapter, key))
                    .ToArray();
                if (missing.Length == 0) return "All traits eligible for local analysis already have evidence here.";
                var result = await local.ReviewAsync(book.Book, actor, target, chapter, missing, token, source.Cast);
                if (result == null) return "Llama could not complete this analysis. Existing values are unchanged.";
                var proposed = result.Batch;
                if (result.Withheld.Count > 0)
                    review = " Held for review · " + string.Join(", ", result.Withheld.Take(4).Select(c =>
                        $"{ProfileCharacteristic.Find(c.Trait)?.Label ?? c.Trait} ({c.Reason}, {c.Confidence}% confidence)")) + ".";
                // Empty or absent passages do not use up the edition's finite cache.
                if (proposed.Points.Count == 0) return "No additional supported estimates for this chapter." + review;
                batch = await estimates.StoreEstimatesAsync(book, local.Version, proposed, token);
                await source.IncludeAsync(batch, token);
            }
            if (batch.Points.Count == 0) return $"Chapter {chapter} reviewed. No additional supported estimates.";
            return $"Chapter {chapter} · {batch.Points.Count} {(batch.Points.Count == 1 ? "estimate" : "estimates")} in the shared baseline." +
                review + ContinuityNote(book.Book, source.Cast, batch);
        }
        finally { capacity.Release(); }
    }

    private static bool Established(BookEdition book, string actor, string? target, int chapter, string trait)
    {
        var key = (actor, target, trait);
        var baseline = book.ProfileBaseline[key];
        if (baseline.Any(p => p.Chapter == chapter || p.Chapter < chapter && p.ThroughChapter >= chapter)) return true;
        var manual = book.ProfileAuthors[key];
        if (manual.Any(p => p.Chapter == chapter)) return true;
        var prior = manual.LastOrDefault(p => p.Chapter < chapter && p.Duration != ProfileDuration.ChapterOnly);
        return prior != null && (prior.Duration == ProfileDuration.FromHere ||
            !baseline.Any(p => p.Chapter > prior.Chapter && p.Chapter < chapter));
    }

    // Editorial diagnostics only. A neighbouring score never reaches the
    // model, changes an estimate or becomes knowledge in an earlier chapter.
    private static string ContinuityNote(BookEdition book, ProfileCast cast, ProfileEstimateBatch batch)
    {
        var checks = new List<string>();
        foreach (var point in batch.Points)
        {
            if (point.SceneId != null || ProfileCharacteristic.Find(point.Trait) is not { } trait ||
                trait.Layer == ProfileLayer.Emotion) continue;
            var key = (point.ActorId, point.TargetId, point.Trait);
            foreach (int chapter in new[] { point.Chapter - 1, point.Chapter + 1 })
            {
                if (cast.IdFor(point.ActorId, chapter) != cast.IdFor(point.ActorId, point.Chapter) ||
                    point.TargetId is { } target && cast.IdFor(target, chapter) != cast.IdFor(target, point.Chapter)) continue;
                var neighbor = book.ProfileAuthors[key].LastOrDefault(p => p.Chapter == chapter) ??
                    book.ProfileBaseline[key].LastOrDefault(p => p.Chapter == chapter && p.SceneId == null);
                if (neighbor == null || Math.Abs(neighbor.Value - point.Value) < 35) continue;
                checks.Add($"{trait.Label} (Ch. {chapter})");
                break;
            }
            if (checks.Count == 3) break;
        }
        return checks.Count == 0 ? "" : " Review differences of at least 35 points against " +
            string.Join(", ", checks) + ".";
    }

    internal async Task<(DiscoveryScan Scan, bool Local)> DiscoverAsync(Editor editor, string actor, bool useLocal,
        CancellationToken token)
    {
        if (editor.Cast.People.Any(p => p.Id == actor && p.Kind != "person"))
            throw new InvalidOperationException("Choose a person for trait discovery.");
        var scan = TraitDiscovery.Scan(editor.Edition.Book, editor.Cast, actor, token);
        if (!useLocal || !editor.CanEstimate || local == null || scan.Sample.Count < 2) return (scan, false);
        await capacity.WaitAsync(token);
        try
        {
            var extra = await local.DiscoverAsync(scan, token);
            if (extra == null) return (scan, false);
            var all = scan.Proposals.Concat(extra).DistinctBy(p => p.Label, StringComparer.OrdinalIgnoreCase).ToArray();
            return (scan with { Proposals = all }, true);
        }
        finally { capacity.Release(); }
    }

    internal async Task SaveDiscoveryAsync(Editor editor, long expected, DiscoveryEdit edit, CancellationToken token)
    {
        if (expected < 0 || editor.AuthorRevision != expected || authors is not IProfileDiscoveryStore store ||
            editor.Edition.UploadStatus != null)
            throw new InvalidOperationException("The author register changed or is read-only. Reopen this review.");
        var next = EditDiscoveries(editor.Edition.Book, editor.Discoveries, edit);
        await store.SaveDiscoveriesAsync(editor.Edition, expected, next, token);
    }

    internal static IReadOnlyList<ApprovedTrait> EditDiscoveries(BookEdition book,
        IReadOnlyList<ApprovedTrait> current, DiscoveryEdit edit)
    {
        var items = current.ToList();
        var original = items.Find(t => t.Key == edit.Key);
        if (edit.Operation != DiscoveryOperation.Approve && original == null)
            throw new InvalidOperationException("Select an approved characteristic.");
        if (original != null) items.Remove(original);
        if (edit.Operation == DiscoveryOperation.Remove) return items.AsReadOnly();
        string label = edit.Label.Trim();
        if (!ProfilePointValidator.ValidTraitLabel(label))
            throw new InvalidOperationException("Use a short name with letters, numbers, spaces, apostrophes or hyphens.");
        ApprovedTrait source;
        if (edit.Operation == DiscoveryOperation.Approve)
        {
            if (edit.Key != null || edit.Proposal is not { Evidence.Count: >= 2 and <= 10 } candidate)
                throw new InvalidOperationException("Choose evidence from the current proposal.");
            var chosen = candidate.Evidence.Where((_, i) => edit.Excluded?.Contains(i) != true).ToArray();
            if (edit.Value is not int score || score is < 0 or > 100 || chosen.Select(e => e.Text)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2)
                throw new InvalidOperationException("Choose a percentage and at least two distinct passages.");
            foreach (var clue in chosen)
            {
                if (book.FindScene(clue.SceneId) is not { } scene || scene.Chapter != clue.Chapter ||
                    clue.Start < 0 || clue.Start > scene.Passage.Length - clue.Text.Length ||
                    !scene.Passage.AsSpan(clue.Start, clue.Text.Length).SequenceEqual(clue.Text))
                    throw new InvalidOperationException("The cited passage has changed. Scan this publication again.");
            }
            source = new(1, NewKey(label), label, chosen.Select(e => e.Cite(score)).ToArray());
        }
        else source = original! with { Label = label };

        if (edit.Destination != null)
        {
            if (edit.Operation == DiscoveryOperation.Rename || edit.Destination == edit.Key)
                throw new InvalidOperationException("Choose another characteristic to merge into.");
            if (items.Find(t => t.Key == edit.Destination) is { } destination)
            {
                items.Remove(destination);
                source = destination with
                {
                    Occurrences = destination.Occurrences.Concat(source.Occurrences)
                        .DistinctBy(o => (o.ActorId, o.TargetId, o.SceneId, o.Start)).ToArray()
                };
            }
            else if (ProfileCharacteristic.Find(edit.Destination) is { } known && known.Key == edit.Destination)
                source = source with { Key = known.Key, Label = known.Label };
            else throw new InvalidOperationException("This merge destination is unavailable.");
        }
        else if (edit.Operation == DiscoveryOperation.Merge)
            throw new InvalidOperationException("Choose a characteristic to merge into.");
        if (items.Any(t => t.Label.Equals(source.Label, StringComparison.OrdinalIgnoreCase)) ||
            ProfileCharacteristic.Find(source.Label) is { } existing && existing.Key != source.Key)
            throw new InvalidOperationException("That name is already in use. Choose a merge destination or a different name.");
        items.Add(source);
        new ProfilePointValidator(book).ValidateDiscoveries(items);
        return items.AsReadOnly();

        string NewKey(string name)
        {
            var parts = name.Split([' ', '-', '\'', '’'], StringSplitOptions.RemoveEmptyEntries);
            string key = string.Concat(parts.Select((s, i) => (i == 0 ? char.ToLowerInvariant(s[0]) :
                char.ToUpperInvariant(s[0])) + s[1..]));
            if (ProfileCharacteristic.ValidKey(key) && ProfileCharacteristic.Find(key) == null &&
                !items.Any(t => t.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) &&
                !book.ProfileAuthors.Concat(book.ProfileBaseline).Any(g => g.Key.Trait == key)) return key;
            return "custom" + Guid.NewGuid().ToString("N");
        }
    }
}
