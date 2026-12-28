using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Numa.BookStudio.Pages;

[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class SpeakerAssignmentsModel(StudioWorkspace workspace) : PageModel
{
    private const int PageSize = 5;
    private SpeakerReview review = null!;
    private readonly Dictionary<int, string[]> lists = [];
    public StudioProject Book { get; private set; } = null!;
    internal List<SpeakerQuestion> Rows { get; } = [];
    internal Dictionary<string, SpeakerOpinion> Opinions { get; } = [];
    internal bool LocalReview => workspace.LocalSpeakerReview;
    internal string? Requested { get; private set; }
    internal IReadOnlyDictionary<string, string> Names { get; private set; } = null!;
    internal HashSet<string> Approved { get; private set; } = [];
    internal string? Failed { get; private set; }
    internal string? First { get; private set; }
    internal string? Second { get; private set; }
    public string? Error { get; private set; }
    public bool Complete { get; private set; }
    public int Total { get; private set; }
    public int Pending { get; private set; }
    public int Questions { get; private set; }
    public int Supported { get; private set; }
    public int Possible { get; private set; }
    public int Conflicts { get; private set; }
    public int Eligible { get; private set; }
    public int Confirmed { get; private set; }
    public int Pages => Math.Max(1, (Total + PageSize - 1) / PageSize);
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    [BindProperty(SupportsGet = true)] public string? Kind { get; set; }
    [BindProperty(SupportsGet = true)] public int? Chapter { get; set; }
    [BindProperty(SupportsGet = true)] public int Number { get; set; } = 1;
    [BindProperty(SupportsGet = true)] public string? Exchange { get; set; }
    [BindProperty(SupportsGet = true)] public bool Removed { get; set; }
    [BindProperty(SupportsGet = true)] public int? Accepted { get; set; }

    internal string[] Choices(int chapter)
    {
        if (lists.TryGetValue(chapter, out var ids)) return ids;
        return lists[chapter] = Names.Keys.Where(id => review.Eligible(chapter, id))
            .OrderBy(id => Names[id], StringComparer.OrdinalIgnoreCase).ThenBy(id => id, StringComparer.Ordinal).ToArray();
    }

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken token)
    {
        if (!ModelState.IsValid || Q?.Length > 160 || Chapter is <= 0 || Exchange?.Length > 64 ||
            Kind is not (null or "" or "all" or "one" or "neither" or "beat" or "question" or "confirmed" or
                "supported" or "possible" or "conflict" or "manual" or "second")) return BadRequest();
        if (await workspace.ReadReviewAsync(id, token) is not { } current) return NotFound();
        Book = current.Project;
        if (current.Draft is not { } draft) return RedirectToPage("/Project", new { id });
        Complete = draft.IncludesCompleteSource;
        review = new(draft, StudioSections.Select(current.Source, Book.Sections));
        Names = draft.Cast.ToDictionary(c => c.Id, c => c.Name);
        Approved = (draft.ApprovedReplies ?? []).Select(r => r.Id).ToHashSet();
        Rows.Clear();
        Opinions.Clear();
        Requested = null;
        lists.Clear();
        Number = Math.Max(1, Number);
        Total = Pending = Confirmed = Questions = 0;
        Supported = Possible = Conflicts = Eligible = 0;
        var term = Q?.Trim();
        bool Match(string? s) => s?.Contains(term!, StringComparison.OrdinalIgnoreCase) == true;
        bool Actor(string? actor) => actor != null && Match(Names.GetValueOrDefault(actor));
        foreach (var row in review.Advise(Chapter, token))
        {
            var pair = row.Pair;
            if (Exchange != null && row.Position.Id != Exchange ||
                !string.IsNullOrEmpty(term) && !Match(pair.Opening.Words) && !Match(pair.Reply.Words) &&
                !Match(row.Between) && !Actor(pair.Opening.Actor) && !Actor(pair.Reply.Actor) &&
                !Actor(row.Advice.First) && !Actor(row.Advice.Second) &&
                !Actor(row.Saved?.Speaker) && !Actor(row.Saved?.Respondent)) continue;
            if (row.Saved == null)
            {
                Pending++;
                if (row.Advice.Review != null) Eligible++;
                if (row.IsQuestion) Questions++;
                if (row.Advice.Strength == SpeakerStrength.Supported) Supported++;
                if (row.Advice.Strength == SpeakerStrength.Possible) Possible++;
                if (row.Advice.Strength == SpeakerStrength.Conflict) Conflicts++;
            }
            else Confirmed++;
            if (Kind == "confirmed" && row.Saved == null ||
                Kind is not ("all" or "confirmed") && row.Saved != null ||
                Kind == "one" && pair.Opening.Explicit == pair.Reply.Explicit ||
                Kind == "neither" && (pair.Opening.Explicit || pair.Reply.Explicit) ||
                Kind == "question" && !row.IsQuestion ||
                Kind == "supported" && row.Advice.Strength != SpeakerStrength.Supported ||
                Kind == "possible" && row.Advice.Strength != SpeakerStrength.Possible ||
                Kind == "conflict" && row.Advice.Strength != SpeakerStrength.Conflict ||
                Kind == "manual" && row.Advice.Strength != SpeakerStrength.Manual ||
                Kind == "second" && row.Advice.Review == null ||
                Kind == "beat" && !row.HasBeat) continue;
            if (Total / PageSize + 1 == Number) Rows.Add(row);
            Total++;
        }
        if (Number > Pages) return RedirectToPage("/SpeakerAssignments", new { id, Chapter, Kind, Q, Exchange, Accepted, Number = Pages });
        foreach (var row in Rows.Where(r => r.Saved == null && r.Advice.Review != null))
            if (await workspace.SpeakerOpinionAsync(Book, row, request: false, token) is { } saved)
                Opinions[row.Key] = saved;
        return Page();
    }

    public async Task<IActionResult> OnPostOpinionAsync(Guid id, string expected, string key, CancellationToken token,
        bool localOnly = false)
    {
        if (!ModelState.IsValid) return BadRequest();
        if (await OnGetAsync(id, token) is not PageResult || expected != Book.Draft ||
            Rows.SingleOrDefault(r => r.Key == key && r.Saved == null && r.Advice.Review != null &&
                !Approved.Contains(r.Position.Id)) is not { } target)
            return StatusCode(409, "The draft or passage changed. Reopen the speaker review.");
        Requested = key;
        try
        {
            if (await workspace.SpeakerOpinionAsync(Book, target, request: true, token, localOnly) is { } opinion)
            {
                Opinions[key] = opinion;
                return Page();
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or
            UnauthorizedAccessException or TimeoutException or System.Data.Common.DbException or
            OperationCanceledException && !token.IsCancellationRequested)
        {
            token.ThrowIfCancellationRequested();
        }
        Error = "No verified AI opinion is available. You can still check the source and choose the speakers yourself.";
        return Page();
    }

    public async Task<IActionResult> OnPostUseOpinionAsync(Guid id, string expected, string key, string decision,
        bool confirmed, CancellationToken token)
    {
        if (!ModelState.IsValid || !confirmed) return BadRequest();
        if (await OnGetAsync(id, token) is not PageResult || expected != Book.Draft ||
            Rows.SingleOrDefault(r => r.Key == key && r.Saved == null) is not { } target ||
            !Opinions.TryGetValue(key, out var opinion) || opinion.Key != decision ||
            opinion.Suggestion is not { First: { } actor, Second: { } respondent })
            return StatusCode(409, "The draft or second opinion changed. Check both speakers again.");
        return await SaveAsync(id, expected, target, actor, respondent, false, token);
    }

    public async Task<IActionResult> OnPostBatchAsync(Guid id, string expected, string[]? selections, bool confirmed,
        CancellationToken token)
    {
        if (!ModelState.IsValid || !confirmed || selections is { Length: > PageSize } ||
            selections != null && selections.Distinct().Count() != selections.Length) return BadRequest();
        if (await OnGetAsync(id, token) is not PageResult || expected != Book.Draft)
            return StatusCode(409, "The draft changed. Reopen the speaker review.");
        if (selections is not { Length: > 0 })
        {
            Error = "Select at least one pair to confirm.";
            return Page();
        }
        var chosen = Rows.Where(r => r.CanSelect && selections.Contains(r.AdviceKey)).ToArray();
        if (chosen.Length != selections.Length)
            return StatusCode(409, "A suggestion changed or is no longer on this page. Review the selected speakers again.");
        try
        {
            var updated = review.ConfirmSelected(chosen);
            await workspace.EditAsync(id, expected, draft => draft with { SpeakerReviews = updated.SpeakerReviews },
                token, requireBuild: true, localBuild: true);
            return RedirectToPage("/SpeakerAssignments", new { id, Chapter, Kind, Q, Number, Accepted = chosen.Length });
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException or InvalidDataException)
        {
            Error = $"No assignments were saved. {ex.Message}";
            return Page();
        }
    }

    public async Task<IActionResult> OnPostAsync(Guid id, string expected, string key, string operation,
        string? speaker, string? respondent, bool confirmed, CancellationToken token)
    {
        if (!ModelState.IsValid || operation is not ("confirm" or "withdraw") || !confirmed) return BadRequest();
        if (await OnGetAsync(id, token) is not PageResult || expected != Book.Draft ||
            Rows.SingleOrDefault(r => r.Key == key) is not { } target ||
            operation == "withdraw" && target.Saved == null)
            return StatusCode(409, "The draft or passage changed. Reopen the speaker review.");
        return await SaveAsync(id, expected, target, speaker, respondent, operation == "withdraw", token);
    }

    private async Task<IActionResult> SaveAsync(Guid id, string expected, SpeakerQuestion target,
        string? speaker, string? respondent, bool withdraw, CancellationToken token)
    {
        try
        {
            var updated = review.Edit(target, speaker, respondent, withdraw);
            await workspace.EditAsync(id, expected, draft => draft with { SpeakerReviews = updated.SpeakerReviews },
                token, requireBuild: true, localBuild: true);
            if (withdraw)
                return RedirectToPage("/SpeakerAssignments", new { id, Chapter = target.Pair.Chapter,
                    Exchange = target.Position.Id, Removed = true });
            return RedirectToPage("/ManuscriptDialogue", new { id, Chapter = target.Pair.Chapter,
                Exchange = target.Position.Id, Kind = "reviewed", Saved = "speakers" });
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException or InvalidDataException)
        {
            Failed = target.Key;
            First = speaker;
            Second = respondent;
            Error = ex.Message;
            return Page();
        }
    }
}
