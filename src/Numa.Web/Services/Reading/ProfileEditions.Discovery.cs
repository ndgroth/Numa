using System.Runtime.CompilerServices;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Web.Services;

internal enum DiscoveryOperation { Approve, Rename, Merge, Remove }

internal sealed record DiscoveryEdit(DiscoveryOperation Operation, string Label, string? Key = null,
    string? Destination = null, TraitProposal? Proposal = null, int? Value = null, IReadOnlySet<int>? Excluded = null);

internal sealed partial class ProfileEditions
{
    private readonly ConditionalWeakTable<BookEdition, DiscoveryView> discovered = new();
    internal bool CanDiscoverLocally(Editor editor) => editor.CanEstimate && local?.DiscoveryEnabled == true;

    // Entries are overlays tied to one published edition. A new approved
    // estimate replaces the cache key. Manual edits remain a higher layer.
    private sealed class DiscoveryView
    {
        private long revision = -1;
        private object? document;
        private BookEdition? result;
        private readonly object gate = new();

        internal BookEdition Attach(BookEdition book, ProfileCast cast, ProfileAuthorSettings settings)
        {
            lock (gate)
            {
                if (result != null && revision == settings.Revision &&
                    (revision >= 0 || ReferenceEquals(document, settings.Discoveries))) return result;
                var proposed = new List<ProfilePoint>();
                foreach (var trait in settings.Discoveries)
                foreach (var site in trait.Occurrences)
                {
                    if (book.FindScene(site.SceneId) is not { } scene) continue;
                    bool local = site.Situational || scene.ViewpointId != FullBookCompiler.BaselineId;
                    var quote = scene.Passage.Substring(site.Start, site.Length);
                    proposed.Add(new(site.ActorId, site.TargetId, trait.Key, scene.Chapter, site.Minute, site.Value, true,
                        "Approved discovery · " + quote, local ? scene.Id : null, scene.Chapter)
                        { SceneOnly = site.Situational });
                }

                // Preserve both the original evidence and its priority. Merging
                // with a known trait may fill gaps but cannot replace a score.
                var additions = cast.Project(proposed).Where(p =>
                    !book.ProfileBaseline[(p.ActorId, p.TargetId, p.CatalogTrait)].Any(q =>
                        q.Chapter == p.Chapter || q.Chapter < p.Chapter && q.ThroughChapter >= p.Chapter))
                    .DistinctBy(p => (p.ActorId, p.TargetId, p.Trait, p.Chapter, p.Minute, p.SceneId)).ToArray();
                var projected = additions.Length == 0 ? book :
                    book.WithProfileBaseline(book.ProfileBaseline.SelectMany(g => g).Concat(additions).ToArray());
                revision = settings.Revision;
                document = settings.Discoveries;
                return result = projected;
            }
        }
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
