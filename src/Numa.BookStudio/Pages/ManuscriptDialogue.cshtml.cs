using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Numa.Core;

namespace Numa.BookStudio.Pages;

[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ManuscriptDialogueModel(StudioWorkspace workspace) : PageModel
{
    private const int PageSize = 10;
    private ManuscriptDialogue review = null!;
    private ILookup<string, AdaptedScene> viewpoints = null!;
    internal static readonly (string Key, string Label, string Preview)[] Effects =
    [
        ("remember", "Remember the words", "The listener can recall the answer. Trust stays the same."),
        ("unheard", "Answer unheard", "The listener gains no memory of the answer and owes nothing."),
        ("support", "Support", "Trust and loyalty rise. The listener may offer help in return."),
        ("rebuff", "Rebuff", "Trust falls. Suspicion and resentment rise. The speaker can apologize later."),
        ("offer", "Make an offer", "The listener can accept or decline later. Use an explicit offer such as “I will check the gate within 20 minutes.”")
    ];

    internal int LaterScenes(ReplyOpportunity place, string viewer) =>
        viewpoints[viewer].Count(s => s.Chapter > place.Chapter && s.Participants.Any(p =>
            p.PersonId == (viewer == place.Speaker ? place.Respondent : place.Speaker) && p.CanConverse));
    public StudioProject Book { get; private set; } = null!;
    internal IReadOnlyList<DialogueEntry> Entries { get; private set; } = [];
    internal IReadOnlyDictionary<string,string> Names { get; private set; } = null!;
    public int Total { get; private set; }
    public int Explicit { get; private set; }
    public int Available { get; private set; }
    internal IReadOnlyDictionary<string, ApprovedReply> Approved { get; private set; } = null!;
    internal int Playable { get; private set; }
    internal ApprovedReply? Attempt { get; private set; }
    [BindProperty(SupportsGet = true)] public string? Saved { get; set; }
    public int Pages { get; private set; }
    public string? Error { get; private set; }
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    [BindProperty(SupportsGet = true)] public string? Kind { get; set; }
    [BindProperty(SupportsGet = true)] public string? Exchange { get; set; }
    [BindProperty(SupportsGet = true)] public int? Chapter { get; set; }
    [BindProperty(SupportsGet = true)] public int Number { get; set; } = 1;

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken token)
    {
        if (Q?.Length > 160 || Chapter is <= 0 || Exchange?.Length > 64 ||
            Kind is not (null or "" or "named" or "possible" or "scene" or "reply" or "approved" or "reviewed"))
            return BadRequest();
        if (await workspace.ReadReviewAsync(id, token) is not { } current) return NotFound();
        Book = current.Project;
        if (current.Draft is not { } draft) return RedirectToPage("/Project", new { id });
        review = new(draft, StudioSections.Select(current.Source, Book.Sections));
        Names = draft.Cast.ToDictionary(c => c.Id, c => c.Name);
        viewpoints = draft.Scenes.ToLookup(s => s.Viewpoint);
        Approved = (draft.ApprovedReplies ?? []).ToDictionary(a => a.Id);
        var term = Q?.Trim();
        bool Match(DialogueTurn turn) => string.IsNullOrEmpty(term) ||
            Names[turn.Actor!].Contains(term, StringComparison.OrdinalIgnoreCase) ||
            turn.Words.Contains(term, StringComparison.OrdinalIgnoreCase);
        var rows = new List<DialogueEntry>();
        Total = Explicit = Available = Playable = 0;
        Number = Math.Max(1, Number);
        foreach (var item in review.Scan(Chapter, token))
        {
            var reviewed = item.Pair.Opening.Cue == SpeakerCue.Reviewed;
            if (!Match(item.Pair.Opening) && !Match(item.Pair.Reply) ||
                Exchange != null && item.Reply.Opportunity?.Id != Exchange ||
                Kind == "reviewed" && !reviewed || Kind == "named" && !item.Pair.Explicit ||
                Kind == "possible" && (item.Pair.Explicit || reviewed) ||
                Kind == "scene" && item.Placements.Count == 0 ||
                Kind == "reply" && (item.Reply.Opportunity == null || item.BlockedBy != null) ||
                Kind == "approved" && (item.Reply.Opportunity == null || !Approved.ContainsKey(item.Reply.Opportunity.Id))) continue;
            if (Total / PageSize + 1 == Number) rows.Add(item);
            if (item.Pair.Explicit) Explicit++;
            if (item.Placements.Count != 0) Available++;
            if (item.Reply.Opportunity != null && item.BlockedBy == null) Playable++;
            Total++;
        }
        Pages = Math.Max(1, (Total + PageSize - 1) / PageSize);
        if (Number > Pages) return RedirectToPage("/ManuscriptDialogue", new { id, Q, Chapter, Kind, Exchange, Number = Pages });
        Entries = rows;
        return Page();
    }

    public async Task<IActionResult> OnPostReplyAsync(Guid id, string expected, string key, string fingerprint,
        string operation, string? label, string? words, bool confirmed, CancellationToken token,
        string? originalEffect = null, string? alternativeEffect = null)
    {
        Saved = null;
        if (!ModelState.IsValid || operation is not ("approve" or "withdraw") || !confirmed) return BadRequest();
        if (await OnGetAsync(id, token) is not PageResult || expected != Book.Draft ||
            Entries.SingleOrDefault(e => e.Reply.Opportunity?.Id == key && e.BlockedBy == null)?.Reply.Opportunity is not { } target ||
            fingerprint != target.Fingerprint || operation == "withdraw" && !Approved.ContainsKey(key))
            return StatusCode(409, "The draft or reply changed. Reopen the manuscript dialogue review.");
        var existing = Approved.GetValueOrDefault(key);
        var previous = existing == null ? new ReplyConsequences() : existing.Consequences ?? new("unheard", "unheard");
        Attempt = new(key, fingerprint, label ?? "", words ?? "")
            { Consequences = new(originalEffect ?? previous.Original, alternativeEffect ?? previous.Alternative) };
        try
        {
            await workspace.EditAsync(id, expected, draft => operation == "withdraw"
                ? ReplyScenes.Withdraw(draft, key)
                : ReplyScenes.Approve(draft, target, Attempt.Label, Attempt.Words, Attempt.Consequences), token, requireBuild: true);
            return RedirectToPage("/ManuscriptDialogue", new { id, Chapter, Q, Number, Exchange,
                Kind = operation == "withdraw" && Kind == "approved" ? "reply" : Kind, Saved = operation });
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException or InvalidDataException)
        {
            Error = ex.Message;
            return Page();
        }
    }

    public async Task<IActionResult> OnPostAsync(Guid id, string expected, string key, bool confirmed, CancellationToken token)
    {
        if (!ModelState.IsValid || !confirmed) return BadRequest();
        var result = await OnGetAsync(id, token);
        if (result is not PageResult) return StatusCode(409, "Reopen the manuscript dialogue review.");
        var matches = Entries.SelectMany(e => e.Placements).Where(p => p.Key == key).Take(2).ToArray();
        if (expected != Book.Draft || matches is not [var target])
            return StatusCode(409, "The draft or its evidence changed. Reopen the manuscript dialogue review.");
        try
        {
            await workspace.EditAsync(id, expected, _ => review.Confirm(target), token, requireBuild: true);
            return RedirectToPage("/Conversations", new { id, Chapter = target.Scene.Chapter,
                Q = Names[target.Local.Opening.Actor!], Saved = "pair" });
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException or InvalidDataException)
        {
            Error = ex.Message;
            return Page();
        }
    }
}
