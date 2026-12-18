using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Numa.BookStudio.Pages;

public sealed class EditModel(StudioWorkspace workspace) : PageModel
{
    public StudioProject Book { get; private set; } = null!;
    public StudioDraft Draft { get; private set; } = null!;
    public string Kind { get; private set; } = "";
    public int Index { get; private set; }
    public string? Error { get; private set; }
    public IActionResult OnGet(Guid id, string kind, int index = 0)
    {
        if (!System.IO.File.Exists(Path.Combine(workspace.Folder(id), "project.json"))) return NotFound();
        Book = workspace.Project(id);
        if (Book.Draft is null) return RedirectToPage("/Project", new { id });
        Draft = workspace.Draft(Book); Kind = kind; Index = index;
        if (kind != "setting" && !(kind == "cast" && index >= 0 && index < Draft.Cast.Count) && !(kind == "scene" && index >= 0 && index < Draft.Scenes.Count)) return NotFound();
        return Page();
    }
    public async Task<IActionResult> OnPostAsync(Guid id, string kind, int index, string expected, CancellationToken token)
    {
        var get = OnGet(id, kind, index);
        if (get is not PageResult) return get;
        var form = await Request.ReadFormAsync(token);
        string Field(string name, int max = 4000)
        {
            var value = form[name].ToString().Trim();
            if (value.Length > max) throw new InvalidDataException("A field exceeds its length limit.");
            return value;
        }
        List<string> Lines(string name) => Field(name).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        CitedEmotionalReaction? EditedReaction(CitedEmotionalReaction? old,int index)
        {
            if (old is null || Field($"removeReaction{index}")=="yes") return null;
            if (!form.ContainsKey($"contact{index}")) return old;
            return old with { Contact=Field($"contact{index}",350), Effect=old.Effect with
            {
                Emotion=Field($"emotion{index}",80), Memory=Field($"memory{index}",400),
                LaterBehavior=Field($"behavior{index}",400), FollowupLabel=Field($"follow{index}",160),
                FollowupPassage=Field($"followPassage{index}",900)
            } };
        }
        try
        {
            await workspace.EditAsync(id, expected, draft =>
            {
                if (kind == "setting") return draft with
                {
                    Setting = draft.Setting with
                    {
                        Period = Field("period"),
                        Place = Field("place"),
                        Constraints = Lines("constraints"),
                        ExcludedTerms = Lines("excluded")
                    }
                };
                if (kind == "cast")
                {
                    var role = Field("pickerRole", 110);
                    var adopt = form.ContainsKey("adoptIntro") ? draft.Cast[index].SuggestedIntroduction : null;
                    draft.Cast[index] = draft.Cast[index] with { PublicDescription = adopt?.Description ?? Field("description"),
                        PickerRole = adopt?.Role ?? (role.Length > 0 ? role : null), IntroductionReviewed = form.ContainsKey("reviewedIntro"),
                        SuggestedIntroduction = null,
                        Motivation = Field("motivation"), PrivateProfile = Field("profile") };
                    return draft;
                }
                var scene = draft.Scenes[index];
                var details = scene.Details.Select((v, i) => v with { Name = Field($"name{i}"), Description = Field($"detail{i}"), Basis = Field($"basis{i}") }).ToList();
                var choices = scene.Choices.Select((v, i) => v with
                {
                    Label = Field($"action{i}"),
                    Outcome = Field($"outcome{i}"),
                    Knowledge = Field($"knowledge{i}"),
                    EmotionalReaction = EditedReaction(v.EmotionalReaction,i),
                    RelationshipTo = Field($"to{i}") is { Length: > 0 } to ? to : null,
                    RelationshipState = Field($"stance{i}") is { Length: > 0 } stance ? stance : null,
                    CallbackLabel = Field($"callback{i}"),
                    CallbackOutcome = Field($"later{i}")
                }).ToList();
                draft.Scenes[index] = scene with
                {
                    Title = Field("title"),
                    Location = Field("location"),
                    Passage = Field("passage", 12000),
                    Traits = Lines("traits"),
                    Details = details,
                    Choices = choices,
                    InterventionAfter = Field("interventionAfter",160) is {Length:>0} paragraph ? paragraph : null,
                    InterventionQuote = Field("interventionQuote",350) is {Length:>0} anchor ? anchor : null,
                    Ambience = Field("ambience") is {Length:>0} cue ? cue : null,
                    ReviewFindings = Field("resolve") == "yes" && Field("review") != "ai" ? [] : scene.ReviewFindings
                };
                return draft;
            }, token, kind == "scene" && Field("review") == "ai" ? index : null);
            return RedirectToPage("/Project", new { id, scenePage = index / 10 + 1 });
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException or InvalidDataException)
        { Error = ex.Message; return Page(); }
    }
}
