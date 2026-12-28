using Numa.Core;

namespace Numa.BookStudio;

public sealed record ApprovedTreatment(string Viewpoint,int Order,StudioEvidence Evidence,
    string SourceHash,string Fingerprint,LiteraryTreatment Treatment)
{
    public int? EarlierOrder { get; init; }
    public int? EarlierChoice { get; init; }
    public string? Intent { get; init; }
    public int? Decision { get; init; }
}

internal static class TreatmentReview
{
    private static string Fingerprint(AdaptedScene scene,LiteraryTreatment treatment,StudioEvidence evidence,
        string? earlier,string? intent,int? decision)=>ManuscriptCast.Hash(new {scene.Viewpoint,scene.Order,scene.Chapter,decision,
            scene.Passage,scene.Present,scene.Participants,scene.Speech,scene.Direction,scene.Choices,
            scene.ContentNotice,scene.InterventionAfter,scene.InterventionQuote,treatment,evidence,earlier,intent});

    internal static ApprovedTreatment Bind(StudioDraft draft,ImportedBook source,AdaptedScene scene,
        StudioEvidence evidence,LiteraryTreatment treatment,string? intent,int? order,int? choice,int? decision=null)
    {
        if (treatment.AfterAction!=null || decision is int which &&
            (which<0 || which>=scene.Choices.Count || treatment.AllowRephrasing || order!=null || treatment.Kind=="intimacy" ||
            scene.Choices[which] is not {Participation:null,ParticipationRequires:null,Inspection:null,Discretion:null,Timing:null}))
            throw new InvalidDataException("A choice treatment needs a fixed, ordinary outcome. Leave live wording and the earlier requirement off.");
        if (scene.Viewpoint==FullBookCompiler.BaselineId || !scene.Evidence.Contains(evidence) ||
            !source.Chapters.Any(c=>c.Number==scene.Chapter && c.Paragraphs.Any(p=>
                p.Id==evidence.ParagraphId && !string.IsNullOrWhiteSpace(evidence.Quote) &&
                EditionCompiler.NormalizeSourceText(p.Text).Contains(EditionCompiler.NormalizeSourceText(evidence.Quote),
                    StringComparison.Ordinal))) || treatment.Earlier!=null ||
            !treatment.Valid(decision is int atDecision ? scene.Choices[atDecision].Outcome : scene.Passage) ||
            intent is {Length:>480} || scene.InterventionAfter!=null ||
            scene.Direction?.Style.Techniques.GetValueOrDefault("detail")=="authored only")
            throw new InvalidDataException("Check the source, unique cue, approved detail and word limit. Keep the optional paragraph in indirect prose.");
        string? from=null;
        if (order!=null || choice!=null)
        {
            if (draft.Scenes.FirstOrDefault(s=>s.Viewpoint==scene.Viewpoint && s.Order==order) is not {} prior ||
                prior.Order>=scene.Order || prior.Chapter>=scene.Chapter || prior.Evidence.Count==0 ||
                choice is not int at || at<0 || at>=prior.Choices.Count)
                throw new InvalidDataException("Select a decision from an earlier chapter on this character’s route.");
            from=ReturnPlan.Fingerprint(prior,at);
        }
        return new(scene.Viewpoint,scene.Order,evidence,source.Sha256,Fingerprint(scene,treatment,evidence,from,intent,decision),
            treatment){EarlierOrder=order,EarlierChoice=choice,Intent=intent,Decision=decision};
    }

    internal static StudioDraft Change(StudioDraft draft,AdaptedScene scene,string kind,int level,ApprovedTreatment? entry)
    {
        var rows=(draft.ApprovedTreatments ?? []).Where(r=>r.Viewpoint!=scene.Viewpoint || r.Order!=scene.Order ||
            r.Treatment.Kind!=kind || r.Treatment.Level!=level).ToList();
        if (entry!=null) rows.Add(entry);
        return draft with {ApprovedTreatments=rows.Count==0 ? null : rows};
    }

    internal static void Validate(StudioDraft draft,ImportedBook source)
    {
        if (draft.ApprovedTreatments is not {} rows) return;
        if (rows.Count is 0 or >4096 || rows.Any(r=>r==null || r.Treatment==null || r.Evidence==null) ||
            rows.DistinctBy(r=>(r.Viewpoint,r.Order,r.Treatment.Kind,r.Treatment.Level)).Count()!=rows.Count)
            throw new InvalidDataException("Check missing or duplicate literary treatments.");
        var scenes=draft.Scenes.ToLookup(s=>(s.Viewpoint,s.Order));
        foreach (var row in rows)
        {
            if (row.SourceHash!=source.Sha256 || scenes[(row.Viewpoint,row.Order)].ToArray() is not [var site] ||
                row!=Bind(draft,source,site,row.Evidence,row.Treatment,row.Intent,row.EarlierOrder,row.EarlierChoice,row.Decision))
                throw new InvalidDataException("A treatment no longer matches the source or its earlier decision. Review or withdraw it.");
        }
    }

    internal static LiteraryTreatment[]? Publish(AdaptedScene[] route,IEnumerable<ApprovedTreatment> entries)
    {
        var result=new List<LiteraryTreatment>();
        foreach (var row in entries)
        {
            var treatment=row.Treatment;
            if (row.Decision is int which)
            {
                var location=Array.FindIndex(route,s=>s.Order==row.Order);
                if (location<0 || route[location].Choices.Count<=which)
                    throw new InvalidDataException("The selected outcome is no longer available.");
                var scene=EditionCompiler.RouteSceneId(row.Viewpoint,location);
                treatment=treatment with {AfterAction=EditionCompiler.RouteChoiceId(scene,which+1)};
            }
            if (row.EarlierOrder is int earlier && row.EarlierChoice is int index)
            {
                var location=Array.FindIndex(route,s=>s.Order==earlier);
                if (location<0 || route[location].Choices.Count<=index)
                    throw new InvalidDataException("A literary treatment lost its earlier decision.");
                var scene=EditionCompiler.RouteSceneId(row.Viewpoint,location);
                treatment=treatment with {Earlier=new(scene,EditionCompiler.RouteChoiceId(scene,index+1))};
            }
            result.Add(treatment);
        }
        return result.Count==0 ? null : result.ToArray();
    }
}
