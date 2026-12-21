using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Keep the comparison small. The private draft and the full shelf edition
// have no reason to follow the administrator to the approval form.
internal sealed record ShelfComparison(string Build, string? Edition, string? Digest, string? SourceSha256,
    string ProposedDigest, bool CanPublish, ShelfChanges Changes)
{
    internal string? ManuscriptSha256 { get; init; }
    private sealed record SourceIdentity(string? Sha256);
    private sealed record SourceReference(string? BookId, string? Edition, SourceIdentity? Manuscript);

    internal static string? ManuscriptHash(byte[]? manifest, string bookId, string edition)
    {
        if (manifest == null) return null;
        try
        {
            var source = JsonSerializer.Deserialize<SourceReference>(manifest, JsonSerializerOptions.Web);
            return source?.BookId == bookId && source.Edition == edition &&
                source.Manuscript?.Sha256 is { Length: 64 } hash && hash.All(char.IsAsciiHexDigit)
                ? hash.ToUpperInvariant() : null;
        }
        catch (JsonException) { return null; }
    }

    private sealed record Adaptation(int FormatVersion, string? Sha256);

    internal static string? AdaptationHash(byte[]? manifest)
    {
        if (manifest == null) return null;
        try
        {
            var source = JsonSerializer.Deserialize<Adaptation>(manifest, JsonSerializerOptions.Web);
            return source is { FormatVersion: 1, Sha256: { Length: 64 } hash } && hash.All(char.IsAsciiHexDigit)
                ? hash.ToUpperInvariant() : null;
        }
        catch (JsonException) { return null; } // Legacy editions may have no usable source receipt.
    }

    internal static PublishedBook? ReadCurrent(IReadOnlyList<StoredEdition> rows)
    {
        if (rows.Count == 0) return null;
        var stored = rows.Single();
        var catalog = new BookCatalog();
        catalog.Replace(rows);
        // An unlisted edition still occupies its version on the shelf.
        return catalog.Edition(stored.Id, stored.Edition);
    }
}

internal sealed record ShelfChanges(int Preserved, int Modified, int Removed, int Added,
    IReadOnlyList<string> ChangedRoutes)
{
    // Match decisions by viewpoint, scene and action. Reusing an ID or a label
    // does not preserve a choice whose conditions, cost or effects changed.
    internal static ShelfChanges Compare(BookEdition? current, BookEdition proposed, CancellationToken token = default)
    {
        if (current != null && current.Id != proposed.Id)
            throw new InvalidDataException("Choose two editions of the same book.");
        var before = Index(current);
        var after = Index(proposed);
        var routes = new Dictionary<string, string>(StringComparer.Ordinal);
        int preserved = 0, modified = 0, removed = 0, added = 0;
        foreach (var key in before.Keys.Union(after.Keys))
        {
            token.ThrowIfCancellationRequested();
            var old = before.GetValueOrDefault(key);
            var next = after.GetValueOrDefault(key);
            var scene = (next ?? old)!.Scene;
            if (old == null || next == null || !Equal(old, next))
                routes[scene.ViewpointId] = scene.ViewpointName ?? scene.ViewpointId;
            var previous = Choices(old?.Scene).ToDictionary(action => action.Id, StringComparer.Ordinal);
            foreach (var action in Choices(next?.Scene))
            {
                if (!previous.Remove(action.Id, out var original)) added++;
                else if (Equal(original, action)) preserved++;
                else modified++;
            }
            removed += previous.Count;
        }
        // A shared action can appear in many scenes. Count the decision once,
        // but flag every affected route, including the scope it just lost.
        var oldRules = Shared(current);
        foreach (var (id, rule) in Shared(proposed))
        {
            token.ThrowIfCancellationRequested();
            if (!oldRules.Remove(id, out var previous)) added++;
            else if (Equal(previous, rule)) { preserved++; continue; }
            else
            {
                modified++;
                Include(previous, before.Values);
            }
            Include(rule, after.Values);
        }
        foreach (var rule in oldRules.Values)
        {
            removed++;
            Include(rule, before.Values);
        }
        return new(preserved, modified, removed, added, routes.Values.Order(StringComparer.OrdinalIgnoreCase).ToArray());

        static Dictionary<string, ActionRule> Shared(BookEdition? book) =>
            (book?.Rules ?? []).Where(r => !ReadingControls.Utility(r.Action) && !r.Action.IsReaderControl)
                .ToDictionary(r => r.Action.Id, StringComparer.Ordinal);

        void Include(ActionRule rule, IEnumerable<RouteScene> scenes)
        {
            foreach (var route in scenes)
            {
                token.ThrowIfCancellationRequested();
                var scene = route.Scene;
                if (!routes.ContainsKey(scene.ViewpointId) && rule.AppliesTo(scene))
                    routes[scene.ViewpointId] = scene.ViewpointName ?? scene.ViewpointId;
            }
        }
    }

    private static bool Equal<T>(T left, T right) =>
        JsonSerializer.SerializeToUtf8Bytes(left).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(right));

    private static IEnumerable<StoryAction> Choices(Scene? scene) =>
        scene?.Actions.Where(action => !ReadingControls.Utility(action) && !action.IsReaderControl) ?? [];

    private sealed record RouteScene(Scene Scene, IEnumerable<CharacterResponse> Responses, IEnumerable<StoryEventRule> Events);

    private static Dictionary<(string Viewpoint, string Id), RouteScene> Index(BookEdition? book)
    {
        if (book == null) return [];
        var responses = (book.Responses ?? []).SelectMany(r =>
            new[] { r.Cause, r.Effect, r.Repair, r.Opportunity }.OfType<StoryTrigger>()
                .Select(t => t.SceneId).Distinct().Select(id => (id, r))).ToLookup(pair => pair.id, pair => pair.r);
        var events = book.EventRules.SelectMany(rule =>
            new[] { rule.SiteSceneId, rule.Trigger?.SceneId }.OfType<string>().Concat(rule.OnEntry)
                .Concat(rule.AlsoTriggeredBy.Concat(rule.ResetBy).Select(t => t.SceneId))
                .Concat(rule.Discoveries.Select(d => d.SceneId))
                .Distinct().Select(id => (id, rule))).ToLookup(pair => pair.id, pair => pair.rule);
        return book.Scenes.Where(s => !PovChoices.IsPicker(book, s)).ToDictionary(
            s => (s.ViewpointId, s.Id), s => new RouteScene(s, responses[s.Id], events[s.Id]));
    }
}
