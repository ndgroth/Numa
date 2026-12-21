using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Numa.BookStudio.Pages;

[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class RelationshipsModel(StudioWorkspace workspace) : PageModel
{
    private const int PageSize = 8;
    public StudioProject Book { get; private set; } = null!;
    public bool ShowFindings { get; private set; }
    public bool ShowIdentities { get; private set; }
    internal CastIdentityReview? Identities { get; private set; }
    internal IReadOnlyList<CastRoleBinding> Roles { get; private set; } = [];
    private IReadOnlyDictionary<string, CastPersonIdentity> people = new Dictionary<string, CastPersonIdentity>();
    internal string NameOf(string id) => people.GetValueOrDefault(id)?.Name ?? id;
    public int RecordCount { get; private set; }
    public int FindingCount { get; private set; }
    public string Query { get; private set; } = "";
    [BindProperty(SupportsGet = true, Name = nameof(Filters))] public RelationshipFilters Filters { get; set; } = new();
    public IReadOnlyList<string> Traits { get; private set; } = [];
    public IReadOnlyList<string> Ratings { get; private set; } = [];
    public int Batch { get; private set; }
    public int Batches { get; private set; }
    public int Matches { get; private set; }
    internal IReadOnlyList<(CastRelationship Record, int Index)> Records { get; private set; } = [];
    public IReadOnlyList<string> Findings { get; private set; } = [];

    internal static string TraitName(string key)
    {
        var words = System.Text.RegularExpressions.Regex.Replace(key, @"(?<=[a-z])([A-Z])",
            match => " " + match.Value.ToLowerInvariant());
        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    public IActionResult OnGet(Guid id, bool findings = false, string? q = null, int batch = 1, bool identities = false)
    {
        if (!System.IO.File.Exists(Path.Combine(workspace.Folder(id), "project.json")) ||
            workspace.Relationships(id) is not { } report) return NotFound();
        Book = workspace.Project(id);
        Identities = workspace.IdentityReview(Book);
        ShowFindings = findings;
        ShowIdentities = !findings && identities && Identities != null;
        RecordCount = report.Records.Count;
        FindingCount = report.Findings.Count + (Identities?.Findings.Count ?? 0);
        Query = q?.Trim() ?? "";
        if (Query.Length > 160 || !Filters.Valid(ModelState)) return BadRequest();
        bool Includes(string value) => value.Contains(Query, StringComparison.OrdinalIgnoreCase);
        if (findings)
        {
            Filters = new();
            Findings = PageOf(report.Findings.Concat(Identities?.Findings ?? []).Where(Includes));
        }
        else if (ShowIdentities && Identities is { } review)
        {
            Filters = new() { UnresolvedOnly = Filters.UnresolvedOnly };
            people = review.People.ToDictionary(p => p.ActorId, StringComparer.Ordinal);
            Roles = PageOf(review.Roles
                .Where(r => !Filters.UnresolvedOnly || r.ActorId == null && r.ByChapter is not { Count: > 0 })
                .Where(r => Includes(r.Name) || Includes(r.RoleId) || Includes(r.Status) ||
                r.ActorId != null && (Includes(r.ActorId) || Includes(NameOf(r.ActorId))) ||
                r.ByChapter?.Values.Any(a => Includes(a) || Includes(NameOf(a))) == true));
        }
        else
        {
            Traits = Suggestions(report.Records.SelectMany(r => r.Levels.Keys));
            if (Filters.ProfileTrait is { } trait)
                Ratings = Suggestions(report.Records.Where(r => r.Levels.ContainsKey(trait)).Select(r => r.Levels[trait]));
            Records = PageOf(report.Records.Select((record, index) => (record, index))
                .Where(r => Filters.Matches(r.record) && (Includes(r.record.Actor) || Includes(r.record.Subject))));
        }
        return Page();

        static string[] Suggestions(IEnumerable<string> values) =>
            values.Distinct(StringComparer.Ordinal).Take(128).Order(StringComparer.Ordinal).ToArray();

        IReadOnlyList<T> PageOf<T>(IEnumerable<T> results)
        {
            Matches = results.Count();
            Batches = Math.Max(1, (Matches + PageSize - 1) / PageSize);
            Batch = Math.Clamp(batch, 1, Batches);
            return results.Skip((Batch - 1) * PageSize).Take(PageSize).ToArray();
        }
    }
}
