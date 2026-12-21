using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Numa.BookStudio.Pages;

[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ParticipationModel(StudioWorkspace workspace) : PageModel
{
    private const int PageSize = 12;
    public StudioProject Book { get; private set; } = null!;
    internal StudioDraft Draft { get; private set; } = null!;
    internal IReadOnlyList<ParticipationChange> Rows { get; private set; } = [];
    internal IReadOnlyDictionary<string,string> Names { get; private set; } = null!;
    internal IReadOnlyList<(string Id, string Label)> Viewpoints { get; private set; } = [];
    public int Proposed { get; private set; }
    public int Imported { get; private set; }
    public int NewPairs { get; private set; }
    public int Total { get; private set; }
    public int Pages { get; private set; }
    public string? Error { get; private set; }
    private ParticipationImport analysis = null!;
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    [BindProperty(SupportsGet = true)] public int? Chapter { get; set; }
    [BindProperty(SupportsGet = true)] public string? Capability { get; set; }
    [BindProperty(SupportsGet = true)] public string? Viewpoint { get; set; }
    [BindProperty(SupportsGet = true)] public string? Presence { get; set; }
    [BindProperty(SupportsGet = true)] public string? Evidence { get; set; }
    [BindProperty(SupportsGet = true)] public int Number { get; set; } = 1;
    [BindProperty(SupportsGet = true)] public bool Applied { get; set; }
    [BindProperty] public string[] Selected { get; set; } = [];

    internal Dictionary<string, string> Filters()
    {
        var routes = new Dictionary<string, string>();
        if (Q != null) routes["q"] = Q;
        if (Chapter != null) routes["chapter"] = Chapter.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (Capability != null) routes["capability"] = Capability;
        if (Viewpoint != null) routes["viewpoint"] = Viewpoint;
        if (Presence != null) routes["presence"] = Presence;
        if (Evidence != null) routes["evidence"] = Evidence;
        return routes;
    }

    private bool MatchesRole(ParticipationChange change)
    {
        if (Viewpoint != null && Viewpoint != change.Viewpoint ||
            Presence != null && (Presence == "new") != change.AddPresence) return false;
        var role = change.Role;
        if (Evidence == "signal" ? !role.ImportedRole!.FromSignal :
            Evidence != null && (Evidence == "exchange") != role.ImportedRole!.FromExchange) return false;
        return Capability switch
        {
            "speaker" => role.CanConverse,
            "listener" => role.HearsSpeech,
            "witness" => role.ObservesActions,
            "present" => !role.CanConverse && !role.HearsSpeech && !role.ObservesActions,
            _ => true
        };
    }

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken token)
    {
        if (!ModelState.IsValid || Q?.Length > 160 || Chapter is <= 0 || Viewpoint?.Length > 160 ||
            Capability is not (null or "speaker" or "listener" or "witness" or "present") ||
            Presence is not (null or "new" or "existing") || Evidence is not (null or "scene" or "exchange" or "signal"))
            return BadRequest();
        if (await workspace.ReadReviewAsync(id, token) is not { } review) return NotFound();
        Book = review.Project;
        if (review.Draft == null) return RedirectToPage("/Project", new { id });
        Draft = review.Draft;
        var source = StudioSections.Select(review.Source, Book.Sections);
        Names = Draft.Cast.ToDictionary(c => c.Id, c => c.Name);
        Viewpoints = Draft.Scenes.Select(s => s.Viewpoint).Distinct()
            .Where(id => id != FullBookCompiler.BaselineId && Names.ContainsKey(id))
            .GroupBy(id => Names[id], StringComparer.OrdinalIgnoreCase)
            .SelectMany(group => group.Select(id => (Id: id, Label: group.Count() > 1 ? $"{Names[id]} · {id}" : Names[id])))
            .OrderBy(v => v.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
        if (Viewpoint != null && !Viewpoints.Any(v => v.Id == Viewpoint)) return BadRequest();
        analysis = new ParticipationImport(Draft, source);
        var changes = analysis.Find(token);
        var imported = Draft.Scenes.SelectMany((scene, index) => scene.Participants.Where(p => p.ImportedRole != null)
            .Select(p => new ParticipationChange(index, scene.Viewpoint, scene.Order, scene.Chapter,
                Names.GetValueOrDefault(p.PersonId, p.PersonId), p.ImportedRole!.AddedPresence, p, source.Sha256))).ToArray();
        Imported = imported.Length;
        Proposed = changes.Count;
        if (Proposed > 0)
        {
            var scan = new ConversationReview(source);
            NewPairs = scan.Scan(analysis.Apply(changes), includeGaps: false).Sites.Count -
                scan.Scan(Draft, includeGaps: false).Sites.Count;
        }
        bool Match(string? name) => string.IsNullOrWhiteSpace(Q) ||
            name?.Contains(Q.Trim(), StringComparison.OrdinalIgnoreCase) == true;
        var filtered = (Applied ? imported : changes)
            .Where(MatchesRole)
            .Where(c => (Chapter == null || c.Chapter == Chapter) && (Match(c.Name) ||
                Match(Names.GetValueOrDefault(c.Viewpoint)) || Match(Draft.Scenes[c.SceneIndex].Title)))
            .OrderBy(c => c.Chapter).ThenBy(c => c.SceneIndex).ThenBy(c => c.Name, StringComparer.Ordinal).ToArray();
        Total = filtered.Length;
        Pages = Math.Max(1, (Total + PageSize - 1) / PageSize);
        Number = Math.Clamp(Number, 1, Pages);
        Rows = filtered.Skip((Number - 1) * PageSize).Take(PageSize).ToArray();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(Guid id, string expected, CancellationToken token)
    {
        if (Applied || Selected.Length > PageSize || !ModelState.IsValid ||
            Selected.Distinct().Count() != Selected.Length) return BadRequest();
        var result = await OnGetAsync(id, token);
        if (result is not PageResult) return result;
        if (Selected.Length == 0) { Error = "Select at least one role on this page."; return Page(); }
        var choices = Rows.Where(r => Selected.Contains(r.Key)).ToArray();
        if (expected != Book.Draft || choices.Length != Selected.Length)
            return StatusCode(409, "The draft or participation evidence changed. Reopen this review.");
        try
        {
            await workspace.EditAsync(id, expected, _ => analysis.Apply(choices), token, requireBuild: true);
            return RedirectToPage("/Participation", new { id, Applied = true, Chapter, Q, Capability, Viewpoint, Presence, Evidence });
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException or InvalidDataException)
        {
            Error = ex.Message;
            return Page();
        }
    }
}
