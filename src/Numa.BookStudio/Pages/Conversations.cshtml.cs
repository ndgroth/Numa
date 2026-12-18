using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Numa.BookStudio.Pages;

internal sealed record ConversationEntry(ConversationSite? Site, ConversationGap? Gap, ApprovedConversation? Approval)
{
    internal AdaptedScene Scene => Site?.Scene ?? Gap!.Scene;
    internal string Key => Site?.Id ?? Gap!.Id;
    internal string Kind => Gap != null ? "evidence" : Approval != null ? "approved" : Site!.Lines != null ? "source" : "write";
}

public sealed class ConversationForm
{
    public string? Actor { get; set; }
    public string? Citation { get; set; }
    public bool Confirmed { get; set; }
    public string? Topic { get; set; }
    public int Minutes { get; set; } = 2;
    public string? Opening { get; set; }
    public string? Reply { get; set; }
    public string? OpeningIntent { get; set; }
    public string? ReplyIntent { get; set; }
    public string? OpeningDelivery { get; set; }
    public string? ReplyDelivery { get; set; }
}

[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ConversationsModel(StudioWorkspace workspace) : PageModel
{
    public StudioProject Book { get; private set; } = null!;
    internal IReadOnlyList<ConversationEntry> Entries { get; private set; } = [];
    internal IReadOnlyDictionary<string, string> Names { get; private set; } = null!;
    public int Total { get; private set; }
    public int Gaps { get; private set; }
    public int Suggested { get; private set; }
    internal int Ready { get; private set; }
    internal int Approved { get; private set; }
    internal int Pages { get; private set; }
    internal string? Failed { get; private set; }
    public string? Error { get; private set; }
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    [BindProperty(SupportsGet = true)] public int? Chapter { get; set; }
    [BindProperty(SupportsGet = true)] public string? Kind { get; set; }
    [BindProperty(SupportsGet = true)] public int Number { get; set; } = 1;
    [BindProperty(SupportsGet = true)] public string? Saved { get; set; }
    [BindProperty] public ConversationForm Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken token)
    {
        if (Q?.Length > 160 || Chapter is <= 0 ||
            Kind is not (null or "" or "approved" or "evidence" or "source" or "write")) return BadRequest();
        if (await workspace.ReadReviewAsync(id, token) is not { } review) return NotFound();
        Book = review.Project;
        if (review.Draft is not { } draft) return RedirectToPage("/Project", new { id });
        var source = StudioSections.Select(review.Source, Book.Sections);
        var scan = new ConversationReview(source).Scan(draft);
        Names = draft.Cast.ToDictionary(c => c.Id, c => c.Name);
        var approved = (draft.ApprovedConversations ?? []).ToDictionary(a => a.Id);
        Approved = approved.Count;
        Gaps = scan.Gaps.Count;
        Suggested = scan.Gaps.Count(g => g.Suggestion != null);
        Ready = scan.Sites.Count;
        var entries = scan.Sites.Select(s => new ConversationEntry(s, null, approved.GetValueOrDefault(s.Id)))
            .Concat(scan.Gaps.Select(g => new ConversationEntry(null, g, null)))
            .Where(item => (Chapter == null || item.Scene.Chapter == Chapter) &&
                (string.IsNullOrEmpty(Kind) || item.Kind == Kind) && Matches(item)).ToArray();
        const int size = 6;
        Total = entries.Length;
        Pages = Math.Max(1, (Total + size - 1) / size);
        Number = Math.Clamp(Number, 1, Pages);
        Entries = entries.Skip((Number - 1) * size).Take(size).ToArray();
        return Page();
    }

    private bool Matches(ConversationEntry entry)
    {
        if (string.IsNullOrWhiteSpace(Q)) return true;
        var term = Q.Trim();
        bool Match(string? s) => s?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;
        var scene = entry.Scene;
        return Match(scene.Title) || Match(scene.Location) || Match(entry.Approval?.Topic) ||
            Match(Names.GetValueOrDefault(scene.Viewpoint)) || (entry.Site is { } site
                ? Match(site.First.Name) || Match(site.Second.Name)
                : scene.Present.Any(p => Match(Names.GetValueOrDefault(p))));
    }

    public async Task<IActionResult> OnPostAsync(Guid id, string expected, string key, string operation,
        string? fingerprint, CancellationToken token)
    {
        Saved = null;
        var page = await OnGetAsync(id, token);
        if (page is not PageResult) return page;
        var entry = Entries.FirstOrDefault(e => e.Key == key);
        if (expected != Book.Draft || entry == null || entry.Site?.Fingerprint != fingerprint)
            return StatusCode(409, "The draft or its evidence changed. Open the latest conversation review.");
        Failed = key;
        try
        {
            if (operation != "withdraw" && !ModelState.IsValid)
                throw new InvalidDataException("Check the fields and enter whole story minutes.");
            await workspace.EditAsync(id, expected, draft =>
            {
                if (operation == "confirm" && entry.Gap != null && Input.Confirmed)
                    return ConversationReview.ConfirmSpeaker(draft, entry.Gap, Input.Actor ?? "", Input.Citation?.Trim() ?? "");
                if (operation == "withdraw" && entry.Approval != null)
                    return ConversationReview.Withdraw(draft, entry.Approval.Id);
                if (operation != "approve" || entry.Site is not { } site ||
                    Input.Actor != site.First.Id && Input.Actor != site.Second.Id)
                    throw new InvalidDataException("Select the speaker and confirm the evidence before saving.");
                var other = Input.Actor == site.First.Id ? site.Second.Id : site.First.Id;
                return ConversationReview.Approve(draft, site, Input.Topic ?? "", Input.Minutes,
                    new(Input.Actor, Input.Opening ?? "", Input.OpeningDelivery ?? "say", Input.OpeningIntent),
                    new(other, Input.Reply ?? "", Input.ReplyDelivery ?? "say", Input.ReplyIntent));
            }, token, requireBuild: true);
            return RedirectToPage("/Conversations", new { id, Q, Chapter, Kind = operation == "confirm" ? null : Kind,
                Number, Saved = operation });
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException or InvalidDataException)
        {
            Error = ex.Message;
            return Page();
        }
    }
}
