using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio.Pages;

[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
[RequestSizeLimit(48*1024)]
public sealed class TreatmentsModel(StudioWorkspace workspace) : PageModel
{
    private LlamaTextClient? LocalDraft =>
        HttpContext.RequestServices.GetService<LlamaTextClient>() is { } local &&
        local.Configured(LocalTextTask.ConstrainedDraft) ? local : null;
    public bool UsesLocalDraft => LocalDraft != null;

    public StudioProject Project { get; private set; }=null!;
    public StudioDraft Draft { get; private set; }=null!;
    public AdaptedScene Scene { get; private set; }=null!;
    public int Index { get; private set; }
    public ApprovedTreatment[] Options { get; private set; }=[];
    public string? Message { get; private set; }
    public string? Error { get; private set; }
    public LiteraryTreatment? Proposed { get; private set; }
    [BindProperty] public string Kind { get; set; }="psychology";
    [BindProperty] public int Level { get; set; }=1;
    [BindProperty] public string Cue { get; set; }="";
    [BindProperty] public string Paragraph { get; set; }="";
    [BindProperty] public string? Preserve { get; set; }
    [BindProperty] public int Words { get; set; }=90;
    [BindProperty] public bool Permit { get; set; }
    [BindProperty] public string? Earlier { get; set; }
    [BindProperty] public int Citation { get; set; }
    [BindProperty] public int? Decision { get; set; }
    [BindProperty] public bool Reviewed { get; set; }
    [BindProperty] public string? Intent { get; set; }
    [BindProperty] public bool Send { get; set; }
    [BindProperty] public bool LocalOnly { get; set; }

    private bool Open(Guid id,int index)
    {
        if (!System.IO.File.Exists(System.IO.Path.Combine(workspace.Folder(id),"project.json"))) return false;
        Project=workspace.Project(id);
        if (Project.Draft==null) return false;
        Draft=workspace.Draft(Project);
        if (index<0 || index>=Draft.Scenes.Count) return false;
        Scene=Draft.Scenes[index];
        if (Scene.Viewpoint==FullBookCompiler.BaselineId || Scene.Evidence.Count==0) return false;
        Index=index;
        Options=(Draft.ApprovedTreatments ?? []).Where(t=>t.Viewpoint==Scene.Viewpoint && t.Order==Scene.Order).ToArray();
        return true;
    }

    public IActionResult OnGet(Guid id,int index,int? select)
    {
        if (!Open(id,index)) return NotFound();
        if (select is int i)
        {
            if (i<0 || i>=Options.Length) return BadRequest();
            var row=Options[i];
            var option=row.Treatment;
            (Kind,Level,Cue,Paragraph,Words,Permit,Preserve,Intent)=(option.Kind,option.Level,option.Cue,
                option.Paragraph,option.MaximumWords,option.AllowRephrasing,option.Preserve,row.Intent);
            Citation=Scene.Evidence.IndexOf(row.Evidence);
            Decision=row.Decision;
            Earlier=row.EarlierOrder==null ? null : $"{row.EarlierOrder}/{row.EarlierChoice}";
        }
        return Page();
    }

    internal ApprovedTreatment Bind(ImportedBook source)
    {
        if (Citation<0 || Citation>=Scene.Evidence.Count || string.IsNullOrWhiteSpace(Cue) || string.IsNullOrWhiteSpace(Paragraph))
            throw new InvalidDataException("Choose the evidence and supply a cue and a paragraph.");
        int? prior=null,choice=null;
        if (!string.IsNullOrWhiteSpace(Earlier))
        {
            if (Earlier.Split('/') is not [var a,var b] || !int.TryParse(a,out var n) || !int.TryParse(b,out var i))
                throw new InvalidDataException("Select the earlier decision again.");
            prior=n;
            choice=i;
        }
        var option=new LiteraryTreatment(Kind,Level,Cue.Trim(),Paragraph.Trim())
            {Preserve=string.IsNullOrWhiteSpace(Preserve) ? null : Preserve.Trim(),AllowRephrasing=Permit,MaximumWords=Words};
        return TreatmentReview.Bind(Draft,source,Scene,Scene.Evidence[Citation],option,Intent?.Trim(),prior,choice,Decision);
    }

    public async Task<IActionResult> OnPostAsync(Guid id,int index,string expected,string operation,CancellationToken token)
    {
        var confirmed = Send;
        ModelState.Remove(nameof(Send));
        Send = false;
        if (!Open(id,index)) return NotFound();
        if (expected!=Project.Draft) return ConflictResult();
        if (!ModelState.IsValid)
        {
            Error="Check the treatment fields and the selected decision.";
            return Page();
        }
        try
        {
            if (operation is not ("approve" or "withdraw" or "compare" or "propose") ||
                string.IsNullOrWhiteSpace(Kind) || !LiteraryTreatment.Kinds.ContainsKey(Kind) || Level is <1 or >3)
                return BadRequest();
            if (operation=="withdraw" && !Options.Any(t=>t.Treatment.Kind==Kind && t.Treatment.Level==Level))
                throw new InvalidDataException("Choose an existing treatment to withdraw.");
            var row=operation=="withdraw" ? null : Bind(StudioSections.Select(workspace.Source(id),Project.Sections));
            if (operation is "compare" or "propose")
            {
                Proposed=row!.Treatment;
                if (operation == "propose" && HttpContext.Features.Get<PersonalStudio>() is not null) return NotFound();
                if (operation=="propose")
                {
                    if (!confirmed || !Permit || Earlier!=null)
                        throw new InvalidDataException("Confirm the provider request and choose an unconditional paragraph approved for rephrasing.");
                    var local = LocalDraft;
                    if (LocalOnly && local == null)
                        throw new InvalidDataException("Local drafting is unavailable. Reload the page to review the provider before trying again.");
                    var writer=HttpContext.RequestServices.GetRequiredService<IStoryProvider>();
                    if (local != null)
                        writer = new LlamaWritingProvider(local, writer, studio: true, access: null);
                    var text=await TreatmentWriting.ProposeAsync(writer,writer,Scene.Passage,Proposed,token);
                    if (text==null) throw new InvalidDataException("The proposal was unavailable or failed review. Your wording is unchanged.");
                    Proposed=Proposed with {Paragraph=text};
                    Message="Reviewed suggestion only. Edit the working paragraph to keep any of its wording.";
                }
                else Message="Private preview. No change has been applied.";
                ModelState.Remove(nameof(Reviewed));
                Reviewed=false;
                return Page();
            }
            if (!Reviewed) throw new InvalidDataException("Review the selected wording and the effect on this viewpoint first.");
            await workspace.EditAsync(id,expected,d=>TreatmentReview.Change(d,Scene,Kind,Level,row),token,
                requireBuild:true,localBuild:true);
            return RedirectToPage("/Treatments",new {id,index});
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException or FormatException)
        {
            Error=ex.Message;
            return Page();
        }
    }

    private IActionResult ConflictResult()=>StatusCode(409,"The draft changed. Reopen this scene and compare again.");
}
