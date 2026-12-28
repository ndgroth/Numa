using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace Numa.BookStudio.Pages;

[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ResponseModel(StudioWorkspace workspace) : PageModel
{
    private const int Limit = 160;
    public StudioProject Book { get; private set; } = null!;
    internal CastRelationship Profile { get; private set; } = null!;
    internal IReadOnlyList<ApprovedResponse> Approvals { get; private set; } = [];
    private IReadOnlyList<ResponseSite> sites = [];
    private ResponseReview review = null!;
    public int Entry { get; private set; }
    public int? Effect { get; private set; }
    public bool CanSee { get; private set; }
    public bool CanSpeak { get; private set; }
    public IReadOnlyList<StudioEvidence> Observations { get; private set; } = [];
    public int ApprovalPages { get; private set; }
    public string? Error { get; private set; }
    public string? Excerpt { get; private set; }
    public string? Outcome { get; private set; }
    public IReadOnlyList<SelectListItem> Effects { get; private set; } = [];
    public IReadOnlyList<SelectListItem> Causes { get; private set; } = [];
    public IReadOnlyList<SelectListItem> Repairs { get; private set; } = [];
    public IReadOnlyList<SelectListItem> ExpectationSites { get; private set; } = [];
    public IReadOnlyList<SelectListItem> AttentionSites { get; private set; } = [];
    public IReadOnlyList<(string Title,string Outcome)> AttentionOutcomes { get; private set; } = [];
    public IReadOnlyList<SelectListItem> ResponseObservers { get; private set; } = [];
    public bool CanConceal => ResponseObservers.Count>0 && ExpectationSites.Count>=2;
    public IReadOnlyList<(string Title,string Outcome)> SignalOutcomes { get; private set; } = [];
    public IReadOnlyList<SelectListItem> Opportunities { get; private set; } = [];
    public bool Limited { get; private set; }
    public IReadOnlyList<SelectListItem> Traits { get; private set; } = [];

    [BindProperty(SupportsGet = true)] public string? Chapters { get; set; }
    [BindProperty(SupportsGet = true, Name = nameof(Filters))] public RelationshipFilters Filters { get; set; } = new();
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    [BindProperty(SupportsGet = true)] public int Batch { get; set; } = 1;
    [BindProperty(SupportsGet = true)] public int PageNumber { get; set; } = 1;
    [BindProperty] public int? Cause { get; set; }
    [BindProperty] public int? Observation { get; set; }
    [BindProperty] public int? Repair { get; set; }
    [BindProperty] public int? Opportunity { get; set; }
    [BindProperty] public int? ExpiresMinutes { get; set; }
    [BindProperty] public bool Spoken { get; set; }
    [BindProperty] public bool FavorsTrust { get; set; }
    [BindProperty] public string? WitnessId { get; set; }
    [BindProperty] public int? RecallOrder { get; set; }
    [BindProperty] public string? RecallCue { get; set; }
    [BindProperty] public string? RecallLabel { get; set; }
    [BindProperty] public string? RecallPassage { get; set; }
    [BindProperty] public int RecallMinutes { get; set; }
    [BindProperty] public ResponseDevelopmentForm Development { get; set; } = new();
    public IReadOnlyList<SelectListItem> Encounters { get; private set; } = [];
    public IReadOnlyList<SelectListItem> LaterObservers { get; private set; } = [];
    public IReadOnlyList<SelectListItem> AudienceMembers { get; private set; } = [];
    public IReadOnlyList<SelectListItem> MotiveReferences { get; private set; } = [];
    public IReadOnlyList<SelectListItem> LaterScenes { get; private set; }=[];
    public IReadOnlyList<SelectListItem> Witnesses { get; private set; } = [];
    [BindProperty] public string? Trait { get; set; }
    [BindProperty] public string? Passage { get; set; }

    public IActionResult OnGet(Guid id, int entry, int? effect = null)
    {
        if (Q?.Length > 160 || Chapters?.Length > 160 || !Filters.Valid(ModelState)) return BadRequest();
        if (!System.IO.File.Exists(Path.Combine(workspace.Folder(id), "project.json")) ||
            workspace.Relationships(id) is not { } report || entry < 0 || entry >= report.Records.Count)
            return NotFound();
        Book = workspace.Project(id);
        Profile = report.Records[entry];
        Entry = entry;
        if (Book.Draft == null || Profile.SubjectId == null || Profile.SubjectId == Profile.ActorId ||
            Profile.ConflictingRegisterEntry != null) return RedirectToPage("/Relationships", Filters.WithFilters(new { id, Q, Batch }));
        var draft = workspace.Draft(Book);
        const int pageSize = 8;
        var approvals = draft.ApprovedResponses.Where(r => r.ActorId == Profile.ActorId && r.SubjectId == Profile.SubjectId &&
            r.Period == Profile.Period && r.SourceSha256 == Profile.SourceSha256).Reverse().ToArray();
        ApprovalPages = Math.Max(1, (approvals.Length + pageSize - 1) / pageSize);
        PageNumber = Math.Clamp(PageNumber, 1, ApprovalPages);
        Approvals = approvals.Skip((PageNumber - 1) * pageSize).Take(pageSize).ToArray();
        Traits = Profile.Levels.Where(p => ResponseReview.Strength(p.Value) > 0)
            .Select(p => new SelectListItem($"{RelationshipsModel.TraitName(p.Key)} · {p.Value}", p.Key)).ToArray();
        review = new(report);
        sites = review.Sites(draft, Profile);
        var chapters = (Chapters ?? "").Split([',', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(n => int.TryParse(n, out var chapter) ? chapter : -1).ToHashSet();
        if (chapters.Any(c => c < 1))
        {
            Error = "Enter chapter numbers separated by commas.";
            return Page();
        }
        var indices = Enumerable.Range(0, sites.Count)
            .Where(i => chapters.Count == 0 || chapters.Contains(sites[i].Chapter)).ToArray();
        var effects = indices.Where(i => sites[i].InPeriod).ToArray();
        if (effects.Length == 0) return Page();
        if (effect.HasValue && !effects.Take(Limit).Contains(effect.Value)) return BadRequest();
        var selected = effect ?? effects[0];
        Effect = selected;
        var site = sites[selected];
        var route = draft.Scenes.Where(s => s.Viewpoint == site.SubjectRole).ToDictionary(s => s.Order);
        var scene = route[site.Order];
        var later = route.Values.Where(s => s.Order > site.Order && s.Present.Contains(site.ActorRole))
            .OrderBy(s=>s.Order).Take(Limit).ToArray();
        var observing = later.SelectMany(s=>s.Participants).Where(p=>p.ObservesActions && p.PersonId!=site.ActorRole)
            .Select(p=>p.PersonId).ToHashSet();
        LaterObservers = draft.Cast.Where(c=>observing.Contains(c.Id)).Select(c=>new SelectListItem(c.Name,c.Id)).ToList();
        var audience=later.SelectMany(s=>s.Participants).Where(p=>p.PersonId!=site.ActorRole &&
            p.PersonId!=site.SubjectRole && p.Evidence.Count>0).Select(p=>p.PersonId).ToHashSet();
        AudienceMembers=draft.Cast.Where(c=>audience.Contains(c.Id)).OrderBy(c=>c.Name)
            .Select(c=>new SelectListItem(c.Name,c.Id)).ToList();
        MotiveReferences = LaterObservers.Concat(draft.Facts.Where(f=>f.KnownTo.Contains(site.ActorRole) ||
                f.Relationship?.From==site.ActorRole).Select(f=>new SelectListItem(f.Label,f.Id)))
            .Concat(draft.Situations.Where(a=>a.SubjectId==site.ActorRole || a.CounterpartyId==site.ActorRole)
                .Select(a=>new SelectListItem(a.Label,a.Id)))
            .Concat(later.SelectMany(s=>s.Possessions).Select(i=>new SelectListItem(i.Name,i.Id)))
            .Concat(later.SelectMany(s=>s.World?.Development ?? []).Where(t=>t.Rule.ActorId==site.ActorRole)
                .Select(t=>new SelectListItem("Personal experience",t.Rule.Key)))
            .DistinctBy(item=>item.Value).Take(320).ToArray();
        Encounters = route.Values.Where(s => s.Order > site.Order && s.Chapter > site.Chapter &&
                s.Present.Contains(site.ActorRole) && draft.CastIdentities?.ActorFor(s.Viewpoint,s.Chapter) == Profile.SubjectId &&
                draft.CastIdentities.ActorFor(site.ActorRole,s.Chapter) == Profile.ActorId &&
                report.RelationshipAt(Profile.ActorId,Profile.SubjectId,s.Chapter) != null)
            .OrderBy(s=>s.Order).Take(Limit)
            .Select(s=>new SelectListItem($"Ch. {s.Chapter} · {s.Title}",s.Order.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            .ToArray();
        LaterScenes=route.Values.Where(s=>s.Order>site.Order && s.Chapter>site.Chapter &&
                s.InterventionAfter==null && s.InterventionQuote==null &&
                draft.CastIdentities?.ActorFor(s.Viewpoint,s.Chapter)==Profile.SubjectId)
            .OrderBy(s=>s.Order).Take(Limit)
            .Select(s=>new SelectListItem($"Ch. {s.Chapter} · {s.Title}",s.Order.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            .ToArray();
        var observers=route.Values.Where(s=>s.Order<=site.Order).SelectMany(s=>s.Participants)
            .Where(p=>p.ObservesActions && p.PersonId!=site.ActorRole && p.PersonId!=site.SubjectRole)
            .Select(p=>p.PersonId).ToHashSet(StringComparer.Ordinal);
        Witnesses=draft.Cast.Where(c=>observers.Contains(c.Id)).OrderBy(c=>c.Name)
            .Select(c=>new SelectListItem(c.Name,c.Id)).ToArray();
        ResponseObservers=Witnesses.Where(w=>scene.Participants.Any(p=>p.ObservesActions && p.PersonId==w.Value)).ToArray();
        var actor = scene.Participants.FirstOrDefault(p => p.PersonId == site.ActorRole);
        CanSee = actor?.ObservesActions == true;
        if (actor == null)
            Observations = scene.Evidence.Where(e => !string.IsNullOrWhiteSpace(e.Quote)).Take(12).ToArray();
        CanSpeak = actor?.CanConverse == true;
        Excerpt = scene.Passage.Length > 800
            ? scene.Passage[..(char.IsHighSurrogate(scene.Passage[799]) ? 799 : 800)] + "…" : scene.Passage;
        Outcome = scene.Choices[site.Choice - 1].Outcome;
        var roles = draft.Cast.ToDictionary(c => c.Id, c => c.Name);
        var sameRoute = indices.Where(i => i != selected && sites[i].ActorRole == site.ActorRole &&
            sites[i].SubjectRole == site.SubjectRole).ToArray();
        Effects = Options(effects, true);
        var observable = sameRoute.Where(i => route[sites[i].Order].Participants.Any(p =>
            p.PersonId == site.ActorRole && p.ObservesActions)).ToArray();
        Causes = Options(observable.Where(i => sites[i].CanPrecede(site)));
        Repairs = Options(observable);
        var signals=observable.Where(i=>sites[i].Order>site.Order &&
            route[sites[i].Order].Choices[sites[i].Choice-1] is {Participation:null,Account:null,Quiet:false}).ToArray();
        ExpectationSites=Options(signals);
        var sensory=sameRoute.Where(i=>sites[i].Order>site.Order &&
            route[sites[i].Order].Participants.Any(p=>p.PersonId==site.ActorRole && p.Evidence.Count>0) &&
            route[sites[i].Order].Choices[sites[i].Choice-1] is {Participation:null,Account:null,Quiet:false}).ToArray();
        AttentionSites=Options(sensory);
        AttentionOutcomes=sensory.Take(Limit).Select((i,n)=>(AttentionSites[n].Text,
            route[sites[i].Order].Choices[sites[i].Choice-1].Outcome)).ToArray();
        SignalOutcomes=signals.Take(Limit).Select((i,n)=>(ExpectationSites[n].Text,
            route[sites[i].Order].Choices[sites[i].Choice-1].Outcome)).ToArray();
        Opportunities = Options(sameRoute.Where(i => site.CanPrecede(sites[i])));
        return Page();

        List<SelectListItem> Options(IEnumerable<int> candidates, bool includeRoles = false)
        {
            var options = new List<SelectListItem>();
            foreach (var i in candidates)
            {
                if (options.Count == Limit) { Limited = true; break; }
                var item = sites[i];
                var route = includeRoles ? $"{roles[item.SubjectRole]} · {roles[item.ActorRole]} · " : "";
                options.Add(new($"{route}Ch. {item.Chapter} · {item.Title} · {item.Label}",
                    i.ToString(System.Globalization.CultureInfo.InvariantCulture), i == selected));
            }
            return options;
        }
    }

    public async Task<IActionResult> OnPostAsync(Guid id, int entry, int? effect, string expected, string sourceHash,
        string operation, string? responseId, CancellationToken token)
    {
        var current = OnGet(id, entry, effect);
        if (current is not PageResult || Error != null) return current;
        if (expected != Book.Draft || sourceHash != ResponseReview.Hash(Profile))
            return StatusCode(409, "The draft or profile changed. Open the latest relationship review before editing.");
        if (!ModelState.IsValid) { Error = "Check your selections and enter whole minutes for the time limit."; return Page(); }
        ResponseSite? Choice(int? index) => index is null ? null :
            index >= 0 && index < sites.Count ? sites[index.Value] : throw new InvalidDataException("Choose a listed action.");
        try
        {
            await workspace.EditAsync(id, expected, draft =>
            {
                if (operation == "withdraw" && Approvals.Any(a => a.Id == responseId))
                    return draft with { ApprovedResponses = draft.ApprovedResponses.Where(a => a.Id != responseId).ToArray() };
                if (operation != "approve" || Choice(effect) is not { } target ||
                    string.IsNullOrWhiteSpace(Trait) || string.IsNullOrWhiteSpace(Passage))
                    throw new InvalidDataException("Choose a trait and write the response the reader will see.");
                if (Observation != null && (Observation < 0 || Observation >= Observations.Count || Cause != null))
                    throw new InvalidDataException("Select the cited observation or an earlier action as the cause.");
                if (RecallOrder==null && (RecallCue!=null || RecallPassage!=null || RecallLabel!=null || RecallMinutes!=0))
                    throw new InvalidDataException("Choose a later scene for the recollection.");
                return review.Approve(draft, Profile, Choice(Cause) ?? target, target,
                    Choice(Repair), Choice(Opportunity), Trait, Passage.Trim(), ExpiresMinutes, Spoken, FavorsTrust,
                    Observation is int index ? Observations[index] : null, witnessId:WitnessId,
                    recall:RecallOrder is int order ? new(order,RecallCue?.Trim() ?? "",RecallLabel?.Trim() ?? "",
                        RecallPassage?.Trim() ?? "",RecallMinutes) : null, development:Development.Plan(Choice));
            }, token);
            return RedirectToPage("/Response", Filters.WithFilters(new { id, entry, effect, Chapters, Q, Batch,
                PageNumber = operation == "withdraw" ? PageNumber : 1 }));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException or InvalidDataException)
        {
            Error = ex.Message;
            return Page();
        }
    }
}
