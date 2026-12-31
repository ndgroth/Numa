using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Numa.BookStudio;

internal sealed record ChapterNotes(int Chapter, string? Title, string? Time, string? Baseline, string? MaxCanKnow,
    string? AuthorableVariation, string? Source, IReadOnlyList<int>? RelatedChapters, IReadOnlyList<string>? Cast, string? Status,
    string? Label = null);

internal sealed partial class AuthoredReview(Func<string,CancellationToken,Task<byte[]?>> read)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { AllowDuplicateProperties = false };

    private sealed record ArcFile(string? Edition, IReadOnlyList<ChapterNotes> Chapters);
    internal sealed record SourceFile(string Path, string Sha256);
    internal sealed record CastReference(string Id, string Profile, IReadOnlyList<SourceFile> Portraits);
    internal sealed record References(string Edition, string BookId, SourceFile Manuscript, IReadOnlyList<CastReference> Cast);
    internal sealed record SuppliedCharacter(string Name, string Profile, string[]? Aliases, string[] Roles)
    {
        public JsonElement? BehaviourProfile { get; init; }
    }
    private sealed record CastArchive(int Version, Dictionary<string,string> Files, SuppliedCharacter[] Characters);
    private CastArchive? archive;
    internal IReadOnlyList<SuppliedCharacter> Profiles => archive?.Characters ?? [];

    internal async Task<string?> ProfileAsync(string name, CancellationToken token)
    {
        var person = Profiles.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (person == null || archive?.Files.GetValueOrDefault(person.Profile) is not { } file ||
            !file.EndsWith(".md", StringComparison.Ordinal)) return null;
        var bytes = await read("authoring/cast/" + file, token);
        if (bytes == null || file != "cast-" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + ".md") return null;
        return Encoding.UTF8.GetString(bytes);
    }

    internal string? NotesEdition { get; private set; }
    internal IReadOnlyList<ChapterNotes> Chapters { get; private set; } = [];
    internal References? Manifest { get; private set; }
    internal bool ManuscriptMatches { get; private set; }
    internal IReadOnlyDictionary<string, string> CastNames { get; private set; } = new Dictionary<string, string>();
    internal List<string> Findings { get; } = [];

    internal async Task LoadAsync(string edition, string bookId, bool loadCast, CancellationToken token)
    {
        var arc = await ReadAsync<ArcFile>("arc.json", token);
        if (arc is not null)
        {
            NotesEdition = arc.Edition;
            if (NotesEdition != edition)
                Findings.Add($"Chapter notes declare edition {NotesEdition ?? "unknown"}. The playable package is {edition}.");
            if (arc.Chapters is null || arc.Chapters.Any(c => c is null || c.Chapter < 0) ||
                arc.Chapters.Select(c => c.Chapter).Distinct().Count() != arc.Chapters.Count)
                Findings.Add("arc.json needs a list of chapters with unique, nonnegative numbers.");
            else
                Chapters = arc.Chapters.OrderBy(c => c.Chapter).ToArray();
        }

        if (loadCast && await ReadAsync<CastArchive>("authoring/cast.json", token) is
            { Version: 1, Characters.Length: <= 512, Files: not null } supplied &&
            supplied.Characters.All(c => c is { Name.Length: > 0, Profile.Length: > 0, Roles: not null }))
            archive = supplied;
        Manifest = await ReadAsync<References>("references.json", token);
        if (Manifest is not { } references) return;
        if (references.BookId != bookId)
        {
            Findings.Add("The source manifest names a different book.");
            Manifest = null;
            return;
        }
        if (references.Edition != edition)
            Findings.Add($"The source manifest declares edition {references.Edition}. The playable package is {edition}.");
        if (!loadCast) return;
        try
        {
            if (await read("cast.md",token) is not { } index) return;
            CastNames = CastLinks().Matches(Encoding.UTF8.GetString(index))
                .GroupBy(match => match.Groups["id"].Value, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First().Groups["name"].Value, StringComparer.Ordinal);
        }
        catch (System.Data.Common.DbException)
        {
            Findings.Add("The cast index could not be read.");
        }
    }

    internal async Task<(string Title, string Text)?> ReadChapterAsync(int chapter, CancellationToken token)
    {
        var text = await ReadManuscriptAsync(token);
        if (text is null) return null;
        var manuscript = Encoding.UTF8.GetString(text);
        var headings = Headings().Matches(manuscript);
        var label = Chapters.FirstOrDefault(c => c.Chapter == chapter)?.Label ?? chapter.ToString();
        for (var index = 0; index < headings.Count; index++)
        {
            var heading = headings[index];
            if (heading.Groups["number"].Value != label) continue;
            var end = index + 1 < headings.Count ? headings[index + 1].Index : manuscript.Length;
            return (heading.Groups["title"].Value.Trim(), manuscript[(heading.Index + heading.Length)..end].Trim());
        }
        return null;
    }

    internal async Task<byte[]?> ReadManuscriptAsync(CancellationToken token)
    {
        if (Manifest?.Manuscript is not { } source) return null;
        try
        {
            if (await read("manuscript.md",token) is not { } bytes)
            {
                Findings.Add("This edition has no stored manuscript snapshot.");
                return null;
            }
            ManuscriptMatches = Convert.ToHexString(SHA256.HashData(bytes)).Equals(source.Sha256, StringComparison.OrdinalIgnoreCase);
            if (!ManuscriptMatches)
                Findings.Add("The stored manuscript differs from the SHA-256 recorded in references.json.");
            return bytes;
        }
        catch (System.Data.Common.DbException)
        {
            Findings.Add("The referenced manuscript could not be opened.");
            return null;
        }
    }

    private async Task<T?> ReadAsync<T>(string name, CancellationToken token, int maximumBytes = int.MaxValue) where T : class
    {
        try
        {
            return await read(name,token) is { } content && content.Length <= maximumBytes
                ? JsonSerializer.Deserialize<T>(content,Json) : null;
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or JsonException)
        {
            Findings.Add($"{name} could not be read. {ex.Message}");
            return null;
        }
    }

    internal int? ChapterOf(string? reference)
    {
        if (reference is null) return null;
        var match = ChapterLink().Match(reference);
        var label = match.Groups["number"].Value;
        return Chapters.FirstOrDefault(c => label.Equals(c.Label,StringComparison.OrdinalIgnoreCase))?.Chapter ??
            (int.TryParse(label, out var chapter) ? chapter : null);
    }

    [GeneratedRegex(@"^### Chapter (?<number>\d+[A-Z]?):[ \t]*(?<title>[^\r\n]+)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Headings();

    [GeneratedRegex(@"#chapter-(?<number>\d+[a-z]?)(?:-|\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ChapterLink();

    [GeneratedRegex(@"\[(?<name>[^\]\r\n]+)\]\((?<id>[a-zA-Z0-9_/-]+)/profile\.md[)]", RegexOptions.CultureInvariant)]
    private static partial Regex CastLinks();
}
