using System.Text;
using System.Text.Json;
using Numa.Core;

namespace Numa.BookStudio;

public sealed partial class ProfileCast
{
    private sealed record Mention(string Text, string Kind, int[] Chapters);
    private sealed record Entry(string Id, string Name, string Profile, string Kind, Mention[]? Mentions);
    private sealed record Group(Entry[] Characters);
    private sealed record Register(int Version, Group[] Groups);

    internal static ProfileCast Create(BookEdition book, CastIdentityReview identities,
        CastRelationshipReport? report = null, IReadOnlyList<AuthoredReview.SuppliedCharacter>? profiles = null,
        byte[]? register = null, CancellationToken token = default, byte[]? identityEvidence = null)
    {
        if (identities is not { Version: 1, Roles.Count: <= 4096, People.Count: > 0 and <= 4096 }) return Empty;
        var cast = new ProfileCast();
        var published = (profiles ?? []).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
        var entries = Entries(register);
        var roles = book.Characters.Where(c => c.Id != FullBookCompiler.BaselineId).ToDictionary(c => c.Id);
        var chapters = book.Scenes.Select(s => s.Chapter).Where(n => n is > 0 and <= 5000).ToHashSet();
        var appearances = book.Scenes.SelectMany(s => s.People.Select(p => p.Id)
            .Concat(s.Speech.Select(line => line.CharacterId)).Append(s.ViewpointId).Distinct()
            .Select(id => (id, s.Chapter))).ToLookup(p => p.id, p => p.Chapter);
        var use = book.Scenes.CountBy(s => s.ViewpointId).ToDictionary();
        var used = appearances.Select(g => g.Key).Concat(roles.Keys).ToHashSet();
        var persons = identities.People.Where(p => p is { Name.Length: > 0 and <= 160, ActorId.Length: > 0 and <= 200 } &&
                !p.Name.Any(char.IsControl) && !p.ActorId.Any(char.IsControl))
            .GroupBy(p => p.ActorId).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
        var bindings = identities.Roles.Where(r => roles.TryGetValue(r.RoleId, out var role) && role.Name == r.Name).ToArray();
        var global = bindings.Where(r => r is { Status: "bound", ActorId: not null, ByChapter: null })
            .ToLookup(r => r.ActorId!, r => r.RoleId);
        var scopes = new Dictionary<(string, int), List<string>>();
        var labels = new Dictionary<(string, int), List<string>>();
        var dates = new Dictionary<string, SortedSet<int>>();
        var people = new List<ProfileCastPerson>();
        foreach (var actor in persons.Values)
        {
            token.ThrowIfCancellationRequested();
            var matches = global[actor.ActorId].OrderByDescending(role => use.GetValueOrDefault(role))
                .ThenBy(role => role, StringComparer.Ordinal).ToArray();
            var id = matches.Length > 0 ? matches[0] : PrivateId(actor.ActorId, used);
            foreach (var role in matches) cast.canonical[role] = id;
            if (!used.Contains(actor.ActorId)) cast.canonical[actor.ActorId] = id;
            cast.stableRoles[id] = matches;
            dates[id] = new(matches.SelectMany(role => appearances[role]).Where(chapters.Contains));
            var source = published.GetValueOrDefault(actor.Name);
            var path = ProfilePath(source?.Profile);
            var entry = entries.GetValueOrDefault(actor.ActorId);
            if (path == null || entry == null || entry.Profile != path || entry.Name != actor.Name) entry = null;
            var terms = (actor.Aliases ?? []).Concat(source?.Aliases ?? []).Concat(matches.SelectMany(role =>
                roles[role].Aliases.Prepend(roles[role].Name))).Prepend(actor.Name).Where(ValidName)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(96).ToArray();
            foreach (var name in terms)
                if (!cast.names.TryAdd(name, id) && cast.names[name] != id) cast.names[name] = null;
            foreach (var mention in entry?.Mentions?.Take(256) ?? [])
                if (mention is { Kind: "linked" or "narrative-reference", Chapters.Length: > 0 and <= 5000 } &&
                    ValidName(mention.Text))
                    foreach (var n in mention.Chapters.Where(chapters.Contains)) LocalName(id, n, mention.Text);
            if (source?.BehaviourProfile is { ValueKind: JsonValueKind.Object } behaviour &&
                behaviour.TryGetProperty("chapters", out var cited) && cited.ValueKind == JsonValueKind.Array)
                foreach (var number in cited.EnumerateArray().Take(5000))
                    if (number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out int n) && chapters.Contains(n))
                        dates[id].Add(n);
            if (report != null)
                foreach (var interval in report.ForActor(actor.ActorId).Where(r => r.Actor == actor.Name &&
                    r.ConflictingRegisterEntry == null))
                    dates[id].UnionWith(interval.CitedChapters.Where(chapters.Contains));
            var person = new ProfileCastPerson(id, actor.ActorId, actor.Name, terms, [], path,
                entry?.Kind is { Length: > 0 and <= 60 } kind ? kind : "person");
            people.Add(person);
            cast.byActor.Add(actor.ActorId, person);
        }

        foreach (var binding in bindings)
        {
            token.ThrowIfCancellationRequested();
            if (binding.Status is "ambiguous" or "quarantined") cast.blocked.Add(binding.Name);
            if (binding is not { Status: "scoped", ActorId: null, ByChapter: { } byChapter }) continue;
            cast.scoped[binding.RoleId] = [];
            foreach (var (n, actor) in byChapter)
                if (chapters.Contains(n) && cast.ForActor(actor) is { } person) Assign(binding, n, person);
        }
        foreach (var (role, chapter, owner) in cast.VerifiedLinks(book, identityEvidence, bindings, entries, token))
            Assign(role, chapter, owner);

        // Keep unresolved dates separate even for a label that has no
        // approved owner yet. Stable roles need no entry in this index.
        cast.ChapterIdentities = bindings.Where(r => cast.IsScoped(r.RoleId) ||
                r.Status is "ambiguous" or "quarantined")
            .ToDictionary(r => r.RoleId, r => (IReadOnlyDictionary<int, string>)
                (cast.scoped.GetValueOrDefault(r.RoleId) ?? []).AsReadOnly()).AsReadOnly();

        foreach (var (key, group) in scopes) cast.localRoles[key] = group.ToArray();
        foreach (var group in scopes.Keys.GroupBy(k => k.Item1))
            cast.roleChapters[group.Key] = group.Select(k => k.Item2).Order().ToArray();
        foreach (var (key, words) in labels) cast.extraNames[key] = words.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        // A linked occurrence of an already unique, stable name does not
        // restrict all its other occurrences to that chapter.
        foreach (var (name, local) in cast.localNames.ToArray())
            if (cast.names.GetValueOrDefault(name) is { } id && local.Values.All(value => value == id))
                cast.localNames.Remove(name);
        cast.People = people.Select(p => p with
        {
            Aliases = p.Aliases.Where(s => !s.Equals(p.Name, StringComparison.OrdinalIgnoreCase) &&
                cast.ResolveName(s, -1) == p.Id).ToArray(),
            Chapters = dates[p.Id].ToArray()
        }).ToArray();
        foreach (var p in cast.People) cast.byId[p.Id] = cast.byActor[p.ActorId] = p;
        return cast;

        void Assign(CastRoleBinding role, int chapter, ProfileCastPerson person)
        {
            if (!cast.scoped.TryGetValue(role.RoleId, out var assignments)) cast.scoped[role.RoleId] = assignments = [];
            assignments.Add(chapter, person.Id);
            var key = (person.Id, chapter);
            if (!scopes.TryGetValue(key, out var group)) scopes[key] = group = [];
            group.Add(role.RoleId);
            LocalName(person.Id, chapter, role.Name);
        }

        void LocalName(string id, int chapter, string name)
        {
            dates[id].Add(chapter);
            if (!ValidName(name)) return;
            if (!cast.localNames.TryGetValue(name, out var local)) cast.localNames[name] = local = [];
            if (!local.TryAdd(chapter, id) && local[chapter] != id) local[chapter] = null;
            var key = (id, chapter);
            if (!labels.TryGetValue(key, out var words)) labels[key] = words = [];
            words.Add(name);
        }
    }

    private static bool ValidName(string name) =>
        name is { Length: > 0 and <= 160 } && !name.Any(char.IsControl) && FullBookCompiler.PossibleName(name);

    private static string PrivateId(string actorId, HashSet<string> used)
    {
        string key = "profile-" + (actorId.Length <= 120 && actorId.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            ? actorId : Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(actorId))));
        for (int i = 0; ; i++)
        {
            var candidate = i == 0 ? key : key + "-" + i;
            if (used.Add(candidate)) return candidate;
        }
    }

    private static string? ProfilePath(string? path)
    {
        if (path == null || !path.EndsWith(".md", StringComparison.Ordinal)) return null;
        try { BookProjectFiles.CheckPath(path); }
        catch (InvalidDataException) { return null; }
        return path.StartsWith("cast/", StringComparison.Ordinal) ? path : "cast/" + path;
    }

    private static Dictionary<string, Entry> Entries(byte[]? bytes)
    {
        if (bytes is not { Length: > 0 and <= 8 * 1024 * 1024 }) return [];
        try
        {
            var index = JsonSerializer.Deserialize<Register>(bytes, new JsonSerializerOptions(JsonSerializerDefaults.Web)
                { AllowDuplicateProperties = false, MaxDepth = 32 });
            if (index is not { Version: 1, Groups.Length: <= 512 }) return [];
            return index.Groups.Where(g => g is { Characters.Length: <= 4096 }).SelectMany(g => g.Characters)
                .Where(e => e?.Id != null).Take(4096).GroupBy(e => e.Id).Where(g => g.Count() == 1)
                .ToDictionary(g => g.Key, g => g.Single());
        }
        catch (JsonException) { return []; }
    }
}
