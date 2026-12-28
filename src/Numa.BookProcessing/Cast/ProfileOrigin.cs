using System.Text.Json;
using System.Text.RegularExpressions;

namespace Numa.BookStudio;

// In a project the cast files use project-relative paths. A standalone cast
// ZIP has no register, so its original ZIP path identifies the profile.
internal sealed record ProfileOrigin(string Id, string ProfilePath, string? RegisterPath, string? RegisterSha256,
    IReadOnlyList<InteractionSection> Sections)
{
    public ProfileIdentity? Identity { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ProfileAspect[]? Psychology { get; init; }

    internal static ProfileOrigin FromRegister(JsonElement person, string name, string profile,
        BookProjectReference register, IReadOnlyDictionary<int, string> chapters)
    {
        var id = person.TryGetProperty("id", out var key) ? key.GetString() : null;
        var sections = new List<InteractionSection>();
        var origin = new ProfileOrigin(id ?? StudioSource.Key(name).Replace(' ', '-'), profile, register.Path, register.Sha256, sections)
        {
            Identity = ProfileIdentity.FromRegister(person, chapters)
        };
        if (!person.TryGetProperty("behaviourProfile", out var behaviour) &&
            !person.TryGetProperty("behaviorProfile", out behaviour)) return origin;
        if (behaviour.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Check the behaviour register for {name}.");
        string? evidence = null;
        if (behaviour.TryGetProperty("path", out var path))
        {
            var fields = path.GetString()?.Split('#', 2);
            if (fields is not { Length: > 0 } || !profile.Equals(fields[0], StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"The behaviour register for {name} refers to another profile.");
            if (fields.Length == 2) evidence = fields[1];
        }
        var citations = behaviour.TryGetProperty("chapters", out var numbers)
            ? numbers.EnumerateArray().Select(c => c.GetInt32()).Distinct().Order().ToArray() : [];
        if (citations.Any(c => !chapters.ContainsKey(c)))
            throw new InvalidDataException($"The behaviour register for {name} cites an unknown chapter.");
        foreach (var field in behaviour.EnumerateObject())
        {
            const string prefix = "toward";
            if (!field.Name.StartsWith(prefix, StringComparison.Ordinal) || field.Name.Length == prefix.Length) continue;
            var subject = Regex.Replace(field.Name[prefix.Length..], @"(?<=[a-z])(?=[A-Z])", " ").Trim();
            var periods = field.Value.Deserialize<InteractionPeriod[]>(StudioWorkspace.Json)
                ?? throw new InvalidDataException($"Check the relationship periods for {name}.");
            sections.Add(new(subject, "interaction-with-" + StudioSource.Key(subject).Replace(' ', '-'), evidence, citations, periods));
        }
        return origin with { Psychology=ProfileAspect.Read(behaviour) };
    }

    internal void Validate()
    {
        Identity?.Validate();
        BookProjectFiles.CheckPath(ProfilePath);
        if (RegisterPath != null) BookProjectFiles.CheckPath(RegisterPath);
        if (Psychology is { } notes && (notes.Length>64 || notes.Any(n=>n==null || !n.Valid)) ||
            !StudioSource.Short(Id, 120) || Id.Any(char.IsControl) || StudioSource.Key(Id).Length == 0 ||
            (RegisterPath is null) != (RegisterSha256 is null) ||
            RegisterSha256 is not null && (RegisterSha256.Length != 64 || !RegisterSha256.All(char.IsAsciiHexDigit)) ||
            Sections.Count > 32 || Sections.Any(section => section is null ||
                !StudioSource.Short(section.Subject, 120) || StudioSource.Key(section.Subject).Length == 0 ||
                !StudioSource.Short(section.Section, 160) || section.EvidenceSection is { Length: > 160 } ||
                section.Chapters.Length > 5000 || section.Chapters.Any(n => n is < 1 or > 5000) ||
                section.Periods.Count is < 1 or > 32 || section.Periods.Any(period => period is null ||
                    !StudioSource.Short(period.Period, 120) || !StudioSource.Short(period.Motive, 4096) ||
                    !StudioSource.Short(period.Response, 4096) || period.Levels.Count is < 1 or > 64 ||
                    period.Levels.Any(p => !StudioSource.Short(p.Key, 120) || !StudioSource.Short(p.Value, 80)))))
            throw new InvalidDataException($"Invalid cast evidence for {ProfilePath}.");
    }
}

// Open vocabulary. A target can be another cast ID or an author-defined action.
internal sealed record ProfileAspect(string Name,string? Target,string Text)
{
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool Valid => StudioSource.Short(Name,120) && (Target==null || StudioSource.Short(Target,120)) &&
        StudioSource.Short(Text,4096);
    internal static ProfileAspect[]? Read(JsonElement profile)
    {
        if (profile.ValueKind!=JsonValueKind.Object || !profile.TryGetProperty("psychology",out var notes) ||
            notes.ValueKind!=JsonValueKind.Object) return null;
        var result=new List<ProfileAspect>();
        void Add(string name,string? target,JsonElement value)
        {
            if (value.ValueKind!=JsonValueKind.String) return;
            var note=new ProfileAspect(name,target,value.GetString()!);
            if (note.Valid && result.Count<64) result.Add(note);
        }
        foreach (var field in notes.EnumerateObject())
            if (field.Value.ValueKind==JsonValueKind.Object)
                foreach (var detail in field.Value.EnumerateObject()) Add(field.Name,detail.Name,detail.Value);
            else Add(field.Name,null,field.Value);
        return result.Count==0 ? null : result.ToArray();
    }
}
