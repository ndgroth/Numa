using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Numa.BookStudio;

// Source interpretations are private editorial evidence. Neither a period nor
// a rating is a public character fact or a story-engine permission.
internal sealed record InteractionPeriod(string Period, IReadOnlyDictionary<string, string> Levels,
    string Motive, string Response);

internal sealed record CastRelationship(string ActorId, string Actor, string? SubjectId, string Subject,
    string Period, int? FromChapter, int? ToChapter, IReadOnlyList<int> CitedChapters,
    IReadOnlyDictionary<string, string> Levels, string MotiveAndLimits, string Response,
    string SourcePath, string SourceSha256, string Section, string? EvidenceSection,
    string? RegisterPath, string? RegisterSha256)
{
    public InteractionPeriod? ConflictingRegisterEntry { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int[]? SelectedChapters { get; init; }
    internal bool Applies(int chapter) =>
        SelectedChapters is { } selected ? Array.BinarySearch(selected,chapter)>=0 :
        FromChapter is int start && ToChapter is int end ? chapter >= start && chapter <= end :
            Period.Equals("Level in the cited scenes", StringComparison.OrdinalIgnoreCase) && CitedChapters.Contains(chapter);
}

internal sealed record CastRelationshipReport(int Version, IReadOnlyList<CastRelationship> Records,
    IReadOnlyList<string> Findings)
{
    internal const string FileName = "cast-relationships.json";
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string,ProfileAspect[]>? Psychology { get; init; }
    private readonly ILookup<string, CastRelationship> byActor =
        Records.ToLookup(r => r.ActorId, StringComparer.Ordinal);
    internal IEnumerable<CastRelationship> ForActor(string id) => byActor[id];

    // Undated impressions apply only to cited scenes. An overlap is an
    // editorial question, never a choice made by file order.
    internal CastRelationship? RelationshipAt(string actorId, string subjectId, int chapter)
    {
        var candidates = byActor[actorId].Where(r => r.SubjectId == subjectId && r.Applies(chapter));
        return candidates.Take(2).ToArray() is [{ ConflictingRegisterEntry: null, CitedChapters.Count: > 0 } only] ? only : null;
    }
}

public sealed partial class StudioWorkspace
{
    internal CastRelationshipReport? Relationships(Guid id)
    {
        var path = FileIn(id, CastRelationshipReport.FileName);
        if (!File.Exists(path)) return null;
        var report = Read<CastRelationshipReport>(path);
        return report.Version == 1 ? report : throw new InvalidDataException("Unsupported cast relationship report.");
    }
}

public sealed partial class CastPackage
{
    private CastRelationshipReport relationships = null!;
    internal CastRelationshipReport Relationships => relationships;

    private static string ActorId(Person person) =>
        person.Entry.Origin?.Id ?? StudioSource.Key(person.Name).Replace(' ', '-');

    internal CastRelationship? RelationshipAt(string actorId, string subjectId, int chapter) =>
        relationships.RelationshipAt(actorId, subjectId, chapter);

    private void IndexRelationships(CancellationToken token)
    {
        var ids = new Dictionary<string, Person>(StringComparer.OrdinalIgnoreCase);
        var firstNames = people.ToLookup(person => StudioSource.Key(person.Name.Split(' ')[0]), StringComparer.Ordinal);
        foreach (var person in people)
        {
            person.Entry.Origin?.Validate();
            if (!ids.TryAdd(ActorId(person), person))
                throw new InvalidDataException($"Duplicate actor ID for {person.Name}.");
        }

        // Match only the private profile index. This never introduces a public
        // alias or establishes whether the viewpoint knows someone's identity.
        Person? Resolve(string subject)
        {
            var key = StudioSource.Key(subject);
            if (names.TryGetValue(key, out var exact)) return exact;
            if (ids.TryGetValue(subject, out var byId)) return byId;
            return firstNames[key].Take(2).ToArray() is [var match] ? match : null;
        }

        var records = new List<CastRelationship>();
        var findings = new List<string>();
        foreach (var person in people)
        {
            token.ThrowIfCancellationRequested();
            var origin = person.Entry.Origin;
            var profile = ProfileInteractions.Read(person.Text, person.Name, findings);
            var registered = origin?.Sections ?? [];
            if (profile.Count == 0 && registered.Count == 0) continue;
            var hash = Convert.ToHexString(SHA256.HashData(files[person.Entry.Profile]));
            string Key(InteractionSection section) => Resolve(section.Subject) is { } target
                ? ActorId(target) : "?" + StudioSource.Key(section.Subject);
            var fromProfile = profile.ToLookup(Key);
            var fromRegister = registered.ToLookup(Key);
            foreach (var key in fromProfile.Select(g => g.Key).Union(fromRegister.Select(g => g.Key)))
            {
                var written = fromProfile[key].ToArray();
                var indexed = fromRegister[key].ToArray();
                var section = written.FirstOrDefault() ?? indexed[0];
                var subject = Resolve(section.Subject);
                var label = $"{person.Name} toward {section.Subject}";
                if (subject == null) findings.Add($"{label} needs an unambiguous subject.");
                if (written.Length > 1 || indexed.Length > 1)
                    findings.Add($"{label} has repeated sections. Check for duplicate or incompatible periods.");
                var cited = section.Chapters.Length > 0 ? section.Chapters : indexed.FirstOrDefault()?.Chapters ?? [];
                if (written.Length > 0 && indexed.Length > 0 && section.Chapters.Length > 0 &&
                    !section.Chapters.SequenceEqual(indexed[0].Chapters))
                {
                    static string Only(int[] left,int[] right) => string.Join(", ",left.Except(right).Take(20).Select(n=>n.ToString()).DefaultIfEmpty("none"));
                    findings.Add($"{label} has different chapter citations in the profile and register. " +
                        $"Profile only ({Only(section.Chapters,indexed[0].Chapters)}). Register only ({Only(indexed[0].Chapters,section.Chapters)}).");
                }
                if (written.Length > 0 && indexed.Length == 0 && registered.Count > 0)
                    findings.Add($"{label} appears only in the profile. Check the register.");
                var source = written.SelectMany(s => s.Periods).ToLookup(p => p.Period, StringComparer.OrdinalIgnoreCase);
                var register = indexed.SelectMany(s => s.Periods).ToLookup(p => p.Period, StringComparer.OrdinalIgnoreCase);
                var covered = new HashSet<int>();
                foreach (var period in source.Select(g => g.Key).Union(register.Select(g => g.Key), StringComparer.OrdinalIgnoreCase))
                {
                    if (records.Count >= 2048) throw new InvalidDataException("Use up to 2,048 relationship periods.");
                    var text = source[period].FirstOrDefault();
                    var entry = register[period].FirstOrDefault();
                    if (source[period].Skip(1).Any() || register[period].Skip(1).Any())
                        throw new InvalidDataException($"A relationship period for {label} occurs more than once.");
                    var active = text ?? entry!;
                    var conflict = text != null && entry != null && !Equivalent(text, entry);
                    if (conflict || (written.Length > 0 && indexed.Length > 0 && (text == null || entry == null)))
                        findings.Add($"{label} differs between the profile and register for {period}.");
                    var (first, last) = Scope(period);
                    var selected = first == null ? ChapterList(period) : null;
                    if (selected != null || first.HasValue)
                    {
                        var overlap = false;
                        foreach (var n in selected ?? Enumerable.Range(first!.Value,last!.Value-first.Value+1))
                            overlap |= !covered.Add(n);
                        if (overlap)
                            findings.Add($"{label} has overlapping periods at {period}.");
                    }
                    else if (!period.Equals("Level in the cited scenes", StringComparison.OrdinalIgnoreCase))
                        findings.Add($"{label} needs a chapter scope for {period}.");
                    var evidence = cited.Where(n => selected != null ? Array.BinarySearch(selected,n)>=0 :
                        first == null || n >= first && n <= last).Distinct().Order().ToArray();
                    if (evidence.Length == 0) findings.Add($"{label} has no cited chapters for {period}.");
                    records.Add(new(ActorId(person), person.Name, subject is null ? null : ActorId(subject),
                        subject?.Name ?? section.Subject, period, first, last, evidence, active.Levels, active.Motive,
                        active.Response, origin?.ProfilePath ?? person.Entry.Profile, hash, section.Section,
                        section.EvidenceSection ?? indexed.FirstOrDefault()?.EvidenceSection,
                        origin?.RegisterPath, origin?.RegisterSha256)
                    {
                        ConflictingRegisterEntry = conflict ? entry : null, SelectedChapters = selected
                    });
                }
            }
        }
        var psychology=people.Where(p=>p.Entry.Origin?.Psychology!=null)
            .ToDictionary(p=>p.Name,p=>p.Entry.Origin!.Psychology!,StringComparer.Ordinal);
        relationships = new(1, records, findings) { Psychology=psychology.Count>0 ? psychology : null };
    }

    private static bool Equivalent(InteractionPeriod a, InteractionPeriod b) =>
        a.Motive == b.Motive && a.Response == b.Response && a.Levels.Count == b.Levels.Count &&
        a.Levels.All(pair => b.Levels.GetValueOrDefault(pair.Key) == pair.Value);

    private static (int? First, int? Last) Scope(string period)
    {
        var range = Regex.Match(period, @"^(?:Ch\.|Chapters?)\s*(\d{1,4})(?:\s*[-–—]\s*(\d{1,4}))?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
        if (!range.Success || !int.TryParse(range.Groups[1].Value, out var first)) return (null, null);
        var last = range.Groups[2].Success ? int.Parse(range.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) : first;
        return first > 0 && last >= first && last <= 5000 ? (first, last) : (null, null);
    }

    private static int[]? ChapterList(string period)
    {
        var prefix = Regex.Match(period, @"^(?:Ch\.|Chapters?)\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!prefix.Success) return null;
        var numbers = Regex.Split(prefix.Groups[1].Value, @"\s*(?:,\s*(?:and\s+)?|\s+and\s+|&)\s*",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (numbers.Length < 2) return null;
        var result = new SortedSet<int>();
        foreach (var value in numbers)
        {
            if (Scope("Ch. "+value) is not (int first,int last)) return null;
            for (var n=first; n<=last; n++) if (!result.Add(n)) return null;
        }
        return result.ToArray();
    }

    internal async Task WriteRelationshipsAsync(string directory, CancellationToken token)
    {
        if (relationships.Records.Count == 0 && relationships.Findings.Count == 0 && relationships.Psychology==null) return;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(relationships, StudioWorkspace.Json);
        if (bytes.Length > 8 * 1024 * 1024)
            throw new InvalidDataException("The private relationship report exceeds 8 MiB.");
        await File.WriteAllBytesAsync(Path.Combine(directory, CastRelationshipReport.FileName), bytes, token);
    }
}
