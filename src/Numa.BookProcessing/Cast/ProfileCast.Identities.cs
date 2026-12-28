using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.BookStudio;

public sealed partial class ProfileCast
{
    private sealed record Corrections(int Version, string BookId, string Edition, Link[] Links);
    private sealed record Link(string RoleId, string Name, string ActorId, string Profile, Citation[] Citations);
    private sealed record Citation(int Chapter, string Scene, string Excerpt);

    // Only the linked author's explicit assignments fill gaps. A surname,
    // profession or other shared label never establishes identity on its own.
    private IEnumerable<(CastRoleBinding Role, int Chapter, ProfileCastPerson Owner)> VerifiedLinks(
        BookEdition book, byte[]? bytes, CastRoleBinding[] bindings, Dictionary<string, Entry> entries,
        CancellationToken token)
    {
        if (bytes is not { Length: > 0 and <= 2 * 1024 * 1024 }) yield break;
        Corrections? document;
        try
        {
            document = JsonSerializer.Deserialize<Corrections>(bytes, new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                AllowDuplicateProperties = false, MaxDepth = 12, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
            });
        }
        catch (JsonException) { yield break; }
        if (document is not { Version: 1, Links.Length: > 0 and <= 4096 } || document.BookId != book.Id ||
            document.Edition != book.Edition || document.Links.Sum(l => l?.Citations?.Length ?? 0) > 8192) yield break;

        var roles = bindings.Where(b => b is { ActorId: null, Status: "scoped" or "unmatched" })
            .ToDictionary(b => b.RoleId);
        var passages = book.Scenes.Where(s => s.ViewpointId == FullBookCompiler.BaselineId)
            .ToDictionary(s => s.Id);
        var present = new HashSet<(string Role, int Chapter)>();
        foreach (var scene in book.Scenes.Where(s => !s.Ending))
        {
            token.ThrowIfCancellationRequested();
            present.Add((scene.ViewpointId, scene.Chapter));
            foreach (var person in scene.People) present.Add((person.Id, scene.Chapter));
            foreach (var span in scene.Speech) present.Add((span.CharacterId, scene.Chapter));
        }

        // Two assignments to the same slot invalidate that slot, independent
        // of file order. Do not silently use the first or the last.
        var claims = document.Links.Where(l => l is { RoleId.Length: > 0, Citations: not null })
            .SelectMany(l => l.Citations.Where(c => c != null).Select(c => (Link: l, Citation: c)))
            .GroupBy(pair => (pair.Link.RoleId, pair.Citation.Chapter));
        int remaining = 64 * 1024 * 1024;
        foreach (var claim in claims)
        {
            token.ThrowIfCancellationRequested();
            if (claim.Count() != 1 || !roles.TryGetValue(claim.Key.RoleId, out var role)) continue;
            var (link, citation) = claim.Single();
            int chapter = citation.Chapter;
            if (chapter is < 1 or > 5000 || role.Name is not { Length: > 0 and <= 160 } ||
                link.Name != role.Name || blocked.Contains(role.Name) ||
                role.ByChapter?.ContainsKey(chapter) == true || !present.Contains((role.RoleId, chapter)) ||
                link.ActorId == null || ForActor(link.ActorId) is not { Path: not null } person ||
                !entries.TryGetValue(person.ActorId, out var entry) || entry.Name != person.Name ||
                entry.Profile != person.Path || link.Profile != person.Path ||
                names.GetValueOrDefault(role.Name) is { } known && known != person.Id ||
                localNames.TryGetValue(role.Name, out var local) && local.TryGetValue(chapter, out var assigned) &&
                    assigned != person.Id) continue;

            if (citation.Scene == null || !passages.TryGetValue(citation.Scene, out var scene) ||
                scene.Chapter != chapter || citation.Excerpt is not { Length: >= 20 and <= 240 } excerpt) continue;
            remaining -= scene.Passage.Length;
            if (remaining < 0) yield break;
            int first = scene.Passage.IndexOf(excerpt, StringComparison.Ordinal);
            if (first < 0 || scene.Passage.IndexOf(excerpt, first + 1, StringComparison.Ordinal) >= 0) continue;
            // Some roles are descriptions. A line explicitly attributed to
            // that role may use the speaker's full name in this occurrence.
            if (!ContainsLabel(scene.Passage, first, excerpt.Length, role.Name) &&
                !scene.Speech.Any(s => s.CharacterId == role.RoleId && s.Start >= first && s.Length > 0 &&
                    s.Start + s.Length <= first + excerpt.Length)) continue;
            yield return (role, chapter, person);
        }
    }

    private static bool ContainsLabel(string passage, int first, int length, string label)
    {
        int limit = first + length;
        while (first < limit)
        {
            int i = passage.IndexOf(label, first, limit - first, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return false;
            int end = i + label.Length;
            if ((i == 0 || !char.IsLetterOrDigit(passage[i - 1])) &&
                (end == passage.Length || !char.IsLetterOrDigit(passage[end]))) return true;
            first = i + 1;
        }
        return false;
    }
}
