using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.Core;

namespace Numa.BookStudio;

internal sealed record CastRoleBinding(string RoleId, string Name, string? ActorId, string Status,
    IReadOnlyDictionary<int, string>? ByChapter = null);
internal sealed record CastPersonIdentity(string ActorId, string Name, string[] Aliases, int? CardChapter);
internal sealed record CastDisclosure(string ObserverId, string ActorId, int? RecognitionChapter, int? AcknowledgementChapter);

// These are private baseline dates. An alternate reading still needs the
// corresponding encounter and evidence before an observer can act on it.
internal sealed record CastIdentityReview(int Version, IReadOnlyList<CastPersonIdentity> People,
    IReadOnlyList<CastRoleBinding> Roles, IReadOnlyList<CastDisclosure> Disclosures, IReadOnlyList<string> Findings)
{
    internal const string FileName = "cast-identity-review.json";
    private readonly Dictionary<string, CastRoleBinding> byRole = Roles.ToDictionary(r => r.RoleId, StringComparer.Ordinal);
    private readonly Dictionary<(string, string), CastDisclosure> byObserver =
        Disclosures.ToDictionary(d => (d.ObserverId, d.ActorId));

    internal string? ActorFor(string roleId, int chapter) =>
        chapter > 0 && byRole.TryGetValue(roleId, out var role)
            ? role.ActorId ?? role.ByChapter?.GetValueOrDefault(chapter) : null;

    internal bool Recognizes(string observerId, string actorId, int chapter) =>
        byObserver.GetValueOrDefault((observerId, actorId))?.RecognitionChapter is int first && chapter >= first;

    internal bool Acknowledged(string observerId, string actorId, int chapter) =>
        byObserver.GetValueOrDefault((observerId, actorId))?.AcknowledgementChapter is int first && chapter >= first;
}

public sealed partial class StudioWorkspace
{
    internal CastIdentityReview? IdentityReview(StudioProject project)
    {
        if (project.Build == null) return null;
        var path = Path.Combine(BuildPath(project), "authoring", CastIdentityReview.FileName);
        if (!File.Exists(path)) return null;
        var review = Read<CastIdentityReview>(path);
        return review.Version == 1 ? review : throw new InvalidDataException("Unsupported cast identity report.");
    }
}

public sealed partial class CastPackage
{
    internal CastIdentityReview ReviewIdentities(BookEdition book) => ReviewIdentities(book.Characters);

    private async Task WriteIdentityReviewAsync(string directory, JsonObject book, CancellationToken token)
    {
        var roles = book["characters"]!.AsArray().OfType<JsonObject>().Select(role => new StoryCharacter
        {
            Id = role["id"]!.GetValue<string>(), Name = role["name"]!.GetValue<string>(),
            Aliases = role["aliases"]?.AsArray().Select(alias => alias!.GetValue<string>()).ToList() ?? []
        });
        var bytes = JsonSerializer.SerializeToUtf8Bytes(ReviewIdentities(roles), StudioWorkspace.Json);
        if (bytes.Length > 8 * 1024 * 1024)
            throw new InvalidDataException("The private cast identity review exceeds 8 MiB.");
        await File.WriteAllBytesAsync(Path.Combine(directory, CastIdentityReview.FileName), bytes, token);
    }

    private CastIdentityReview ReviewIdentities(IEnumerable<StoryCharacter> roles)
    {
        var findings = new List<string>();
        var actors = people.Select(person => new CastPersonIdentity(ActorId(person), person.Name,
            (person.Entry.Aliases ?? []).Concat(person.Entry.Origin?.Identity?.EditorialAliases ?? [])
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), person.Entry.Origin?.Identity?.CardChapter)).ToArray();
        var byId = actors.ToDictionary(p => p.ActorId, StringComparer.Ordinal);
        var aliases = actors.SelectMany(p => p.Aliases.Prepend(p.Name).Select(a => (Key: StudioSource.Key(a), p.ActorId)))
            .ToLookup(pair => pair.Key, pair => pair.ActorId, StringComparer.Ordinal);
        var local = people.SelectMany(person => (person.Entry.Origin?.Identity?.Mentions ?? [])
                .Concat((person.Entry.ViewpointNamesByChapter ?? []).Select(pair => new ProfileMention(pair.Key, pair.Value)))
                .Select(m => (Key: StudioSource.Key(m.Text), Id: ActorId(person), m.Chapters)))
            .ToLookup(m => m.Key, StringComparer.Ordinal);

        CastRoleBinding Bind(StoryCharacter role)
        {
            var key = StudioSource.Key(role.Name);
            if (!aliases.Contains(key) && key.Split(' ', 2) is [var word, var remainder] &&
                word is "whenever" or "when" or "while" or "unless" or "before" or "after" or "until" &&
                aliases.Contains(remainder))
                return new(role.Id, role.Name, null, "quarantined");

            var labels = role.Aliases.Select(StudioSource.Key).Prepend(key).Distinct(StringComparer.Ordinal).ToArray();
            var global = labels.SelectMany(label => aliases[label]).ToHashSet(StringComparer.Ordinal);
            if (byId.ContainsKey(role.Id)) global.Add(role.Id);
            var candidates = labels.SelectMany(label => local[label]).ToArray();
            if (global.Count > 1 || global.Count == 1 && candidates.Any(m => !global.Contains(m.Id)))
                return new(role.Id, role.Name, null, "ambiguous");
            if (global.Count == 1) return new(role.Id, role.Name, global.Single(), "bound");
            if (candidates.Length == 0) return new(role.Id, role.Name, null, "unmatched");

            var scoped = new Dictionary<int, string>();
            var ambiguous = new HashSet<int>();
            foreach (var mention in candidates)
                foreach (var chapter in mention.Chapters)
                    if (!scoped.TryAdd(chapter, mention.Id) && scoped[chapter] != mention.Id) ambiguous.Add(chapter);
            foreach (var chapter in ambiguous) scoped.Remove(chapter);
            if (scoped.Count == 0) return new(role.Id, role.Name, null, "ambiguous");
            if (ambiguous.Count != 0) findings.Add($"{role.Name} has {ambiguous.Count} ambiguous chapters left unbound.");
            return new(role.Id, role.Name, null, "scoped", scoped);
        }

        var bindings = roles.Where(r => r.Id != FullBookCompiler.BaselineId).Select(Bind).ToArray();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var binding in bindings)
        {
            if (binding.ActorId != null) used.Add(binding.ActorId);
            else if (binding.ByChapter != null) used.UnionWith(binding.ByChapter.Values);
            else findings.Add($"{binding.Name} ({binding.RoleId}) is {binding.Status}. Review the source before binding.");
        }
        foreach (var actor in actors.Where(actor => !used.Contains(actor.ActorId)))
            findings.Add($"{actor.Name} has no compiled role.");

        string? Resolve(string name) => aliases[StudioSource.Key(name)].Distinct().Take(2).ToArray()
            is [var actor] ? actor : null;
        var disclosures = new List<CastDisclosure>();
        foreach (var person in people)
        {
            var id = ActorId(person);
            foreach (var group in (person.Entry.Origin?.Identity?.Disclosures ?? []).GroupBy(d => Resolve(d.Observer)))
            {
                var privateDates = group.Where(d => d.Recipient == null).Select(d => d.Chapter).Distinct().ToArray();
                var shared = group.Where(d => d.Recipient != null).ToArray();
                if (group.Key == null || shared.Any(d => Resolve(d.Recipient!) != id) ||
                    privateDates.Length > 1 || shared.Length > 1 ||
                    privateDates.Length == 1 && shared.Length == 1 && shared[0].Chapter < privateDates[0])
                {
                    findings.Add($"Review the observer, recipient or dates for {person.Name} before using this disclosure.");
                    continue;
                }
                disclosures.Add(new(group.Key, id, privateDates.Length == 0 ? null : privateDates[0], shared.FirstOrDefault()?.Chapter));
            }
        }
        return new(1, actors, bindings, disclosures, findings);
    }
}
