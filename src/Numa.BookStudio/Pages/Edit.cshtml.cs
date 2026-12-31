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
        bool enhanced = Request.Headers.Accept == "application/json";
        IActionResult Report(string message)
        {
            if (enhanced) return new JsonResult(new { error = message }) { StatusCode = 422 };
            Error = message;
            return Page();
        }
        var form = await Request.ReadFormAsync(token);
        string Field(string name, int max = 4000)
        {
            var value = form[name].ToString().Trim();
            if (value.Length > max) throw new InvalidDataException("A field exceeds its length limit.");
            return value;
        }
        List<string> Lines(string name) => Field(name).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        Numa.Core.ContentNotice? Notice(Numa.Core.ContentNotice? current)
        {
            if (!form.ContainsKey("noticeText")) return current;
            var text=Field("noticeText",180);
            int Level(string axis) => int.TryParse(Field(axis,1),out var n) && n is >=0 and <=3
                ? n : throw new InvalidDataException("Choose a level for each content notice setting.");
            var notice=new Numa.Core.ContentNotice(text,Level("noticeIntensity"),Level("noticeLanguage"),Level("noticeDetail"))
            {
                AdultsOnly=form["noticeAdults"]=="yes",
                Violence=form.ContainsKey("noticeViolence") ? Level("noticeViolence") : 0,
                SexualContent=form.ContainsKey("noticeSex") ? Level("noticeSex") : 0,
                Summary=Field("noticeSummary",600) is {Length:>0} brief ? brief : null
            };
            if (text.Length==0 && notice is {Intensity:0,Language:0,Detail:0,RequiresThematicFormat:false}) return null;
            if (!notice.Valid) throw new InvalidDataException("Supply a single line of public guidance or clear the notice settings.");
            return notice;
        }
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
            bool expansion=kind=="scene" && Field("expansion.mode") is "approve" or "withdraw";
            bool exchange=kind=="scene" && (Field("exchange.mode").Length>0 || VoiceEdit.Editing(form) ||
                VoiceEdit.Affects(Draft,Draft.Scenes[index]) ||
                ExchangeEdit.Affects(Draft,Draft.Scenes[index]));
            bool hearing=kind=="scene" && (Field("hearing.mode").Length>0 ||
                Draft.Scenes[index].Choices.Any(c=>c.Hearing!=null));
            bool articleAttention=kind=="scene" && Field("articleEdit")=="yes" &&
                (Field("articleRule")=="attention" || Field("articleGroup").Length>0 || Field("articlePull").Length>0);
            bool privateDecision=kind=="scene" && (Field("audience.apply")=="yes" ||
                Field("inner.kind").Length>0 || Field("inner.act").Length>0 ||
                Field("inner.source").Length>0 || Field("inner.choice").Length>0 ||
                Draft.PrivateDecisions?.Any(p=>p.Order==Draft.Scenes[index].Order && p.Viewpoint==Draft.Scenes[index].Viewpoint)==true);
            bool localBuild=expansion || exchange || privateDecision || hearing || articleAttention;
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
                var choices = scene.Choices.Select((v, i) => ParticipationEdit.Apply(scene,v with
                {
                    Label = Field($"action{i}"),
                    Outcome = Field($"outcome{i}"),
                    Knowledge = Field($"knowledge{i}"),
                    EmotionalReaction = EditedReaction(v.EmotionalReaction,i),
                    RelationshipTo = Field($"to{i}") is { Length: > 0 } to ? to : null,
                    RelationshipState = Field($"stance{i}") is { Length: > 0 } stance ? stance : null,
                    CallbackLabel = Field($"callback{i}"),
                    CallbackOutcome = Field($"later{i}")
                },i,form)).ToList();
                ParticipationEdit.Append(scene,choices,form);
                draft.Scenes[index] = scene with
                {
                    Title = Field("title"),
                    ContentNotice = Notice(scene.ContentNotice),
                    Direction = SceneDirectionEdit.Read(scene with {Choices=choices},form,Field("passage",12000),draft),
                    World = WardrobeEdit.Apply(scene,form),
                    Location = Field("location"),
                    Passage = Field("passage", 12000),
                    Traits = Lines("traits"),
                    Details = details,
                    Choices = choices,
                    Speech = ParticipationEdit.Speech(scene,choices,form),
                    InterventionAfter = Field("interventionAfter",160) is {Length:>0} paragraph ? paragraph : null,
                    InterventionQuote = Field("interventionQuote",350) is {Length:>0} anchor ? anchor : null,
                    Ambience = Field("ambience") is {Length:>0} cue ? cue : null,
                    ReviewFindings = Field("resolve") == "yes" && Field("review") != "ai" ? [] : scene.ReviewFindings
                };
                draft.Scenes[index]=SceneAudienceEdit.Apply(draft,draft.Scenes[index],form);
                if (hearing) draft.Scenes[index]=HearingEdit.Apply(draft.Scenes[index],draft.Cast,form);
                if (privateDecision) draft=PrivateDecisionEdit.Apply(draft,index,form);
                if (exchange) draft=VoiceEdit.Apply(ExchangeEdit.Apply(draft,index,form),index,form);
                return expansion ? ExpansionEdit.Apply(draft,StudioSections.Select(workspace.Source(id),Book.Sections),index,form) : draft;
            }, token, kind == "scene" && Field("review") == "ai" && !expansion && !exchange ? index : null,
                requireBuild:localBuild, localBuild:localBuild);
            var route = new { id, scenePage = kind == "scene" ? index / 10 + 1 : 1 };
            var fragment = $"edit-{kind}-{index}";
            if (enhanced) return new JsonResult(new { location = Url.Page("/Project", null, route, null, null, fragment) });
            return RedirectToPage("/Project", null, route, fragment);
        }
        catch (HttpRequestException)
        {
            return Report("The review service is unreachable. Check the saved draft before trying again.");
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException or InvalidDataException)
        { return Report(ex.Message); }
    }
}
