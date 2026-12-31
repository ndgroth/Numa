using Numa.Core;

namespace Numa.BookStudio;

public sealed record ProfileAnalysisResult(ProfileCast Cast, IReadOnlyList<ProfilePoint> Points);
public sealed record ProfileCastPerson(string Id, string ActorId, string Name, IReadOnlyList<string> Aliases,
    IReadOnlyList<int> Chapters, string? Path, string Kind = "person");

// Private authoring identities. No new story character, playable alias, known
// name, or disclosure is installed in the edition by this index.
public sealed partial class ProfileCast
{
    public static ProfileCast Empty { get; } = new();
    public IReadOnlyList<ProfileCastPerson> People { get; private set; } = [];
    public IReadOnlyDictionary<string, IReadOnlyDictionary<int, string>> ChapterIdentities { get; private set; }
        = new Dictionary<string, IReadOnlyDictionary<int, string>>();

    private readonly Dictionary<string, ProfileCastPerson> byActor = new();
    private readonly Dictionary<string, ProfileCastPerson> byId = new();
    private readonly Dictionary<string, string> canonical = new();
    private readonly Dictionary<string, string[]> stableRoles = new();
    private readonly Dictionary<string, Dictionary<int, string>> scoped = new();
    private readonly Dictionary<(string Id, int Chapter), string[]> localRoles = new();
    private readonly Dictionary<string, int[]> roleChapters = new();
    private readonly Dictionary<string, string?> names = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<int, string?>> localNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Id, int Chapter), string[]> extraNames = new();
    private readonly HashSet<string> blocked = new(StringComparer.OrdinalIgnoreCase);

    private ProfileCast() { }

    internal ProfileCastPerson? ForActor(string actorId) => byActor.GetValueOrDefault(actorId);
    internal bool IsScoped(string roleId) => scoped.ContainsKey(roleId);

    public string IdFor(string roleId, int chapter) =>
        scoped.TryGetValue(roleId, out var changes) ? changes.GetValueOrDefault(chapter, roleId) :
        canonical.GetValueOrDefault(roleId, roleId);

    public IReadOnlyList<string> RolesFor(string id, int chapter)
    {
        var owner = IdFor(id, chapter);
        if (!stableRoles.TryGetValue(owner, out var roles)) return IsScoped(id) ? [] : [id];
        return localRoles.TryGetValue((owner, chapter), out var local) ? [.. roles, .. local] : roles;
    }

    public IReadOnlyList<string> NamesFor(string id, int chapter)
    {
        var owner = IdFor(id, chapter);
        if (!byId.TryGetValue(owner, out var person)) return [];
        return person.Aliases.Prepend(person.Name).Concat(extraNames.GetValueOrDefault((owner, chapter)) ?? [])
            .Where(s => ResolveName(s, chapter) == owner).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal bool RegisteredName(string name) =>
        names.ContainsKey(name) || localNames.ContainsKey(name) || blocked.Contains(name);

    internal string? ResolveName(string name, int chapter)
    {
        if (blocked.Contains(name)) return null;
        if (localNames.TryGetValue(name, out var dates)) return dates.GetValueOrDefault(chapter);
        return names.GetValueOrDefault(name);
    }

    // Both endpoints can change identity. Never extend a point observed via a
    // chapter-local role to the next person holding that role. For an explicit
    // interval, only emit dated aliases at chapters covered by that interval.
    public IReadOnlyList<ProfilePoint> Project(IEnumerable<ProfilePoint> points)
    {
        if (People.Count == 0) return points as IReadOnlyList<ProfilePoint> ?? points.ToArray();
        var mapped = new Dictionary<(string, string?, string, int, int, string?), ProfilePoint>();
        foreach (var point in points)
        {
            var actor = IdFor(point.ActorId, point.Chapter);
            var target = point.TargetId == null ? null : IdFor(point.TargetId, point.Chapter);
            if (actor == target) continue;
            bool local = IsScoped(point.ActorId) || point.TargetId != null && IsScoped(point.TargetId);
            Emit(point.Chapter);
            if (!local && point.ThroughChapter is int end && end > point.Chapter)
            {
                var chapters = roleChapters.GetValueOrDefault(actor) ?? [];
                var partners = target == null ? [] : roleChapters.GetValueOrDefault(target) ?? [];
                foreach (var n in chapters.Union(partners))
                    if (n > point.Chapter && n <= end) Emit(n);
            }

            void Emit(int chapter)
            {
                var actors = Aliases(actor, chapter);
                IEnumerable<string?> partners = target == null ? [null] : Aliases(target, chapter).Cast<string?>();
                foreach (var from in actors)
                foreach (var to in partners)
                {
                    if (from == to) continue;
                    bool bounded = local || IsScoped(from) || to != null && IsScoped(to);
                    if (!bounded && chapter != point.Chapter) continue;
                    int minute = chapter == point.Chapter ? point.Minute : 0;
                    var value = point with
                    {
                        ActorId = from, TargetId = to, Chapter = chapter, Minute = minute,
                        ThroughChapter = bounded ? chapter : point.ThroughChapter, Step = bounded || point.Step,
                        IsObservation = !bounded && point.IsObservation
                    };
                    var slot = (from, to, point.Trait, chapter, minute, point.SceneId);
                    if (from == point.ActorId && to == point.TargetId) mapped[slot] = value;
                    else mapped.TryAdd(slot, value);
                }
            }
        }
        return mapped.Values.OrderBy(p => p.Chapter).ThenBy(p => p.Minute).ToArray();
    }

    private IEnumerable<string> Aliases(string id, int chapter)
    {
        yield return id;
        foreach (var role in RolesFor(id, chapter))
            if (role != id) yield return role;
    }
}
