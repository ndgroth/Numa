using Numa.Core;

namespace Numa.BookStudio;

// The original citation and evidence fingerprint never leave the authoring
// workspace. Only explicitly verified quotations travel with the edition.
public sealed record ApprovedExpansion(string Viewpoint,int Order,int? Choice,StudioEvidence Evidence,
    string SourceHash,string Fingerprint,ExplicitExpansion Approval);

internal static class ExpansionReview
{
    private const int Limit=512;

    private static string Fingerprint(StudioDraft draft,AdaptedScene scene,ExplicitExpansion approval) =>
        ManuscriptCast.Hash(new { scene.Viewpoint,scene.Order,scene.Chapter,scene.Title,scene.Location,
            scene.Passage,scene.Evidence,scene.Present,scene.Participants,scene.Speech,scene.Direction,
            scene.InterventionAfter,scene.InterventionQuote,scene.Choices,approval,
            people=draft.Cast.Where(c=>c.Id==scene.Viewpoint || c.Id==approval.PartnerId)
                .Select(c=>new { c.Id,c.Name,c.Evidence,c.Aliases,c.Communication }) });

    internal static StudioDraft Apply(StudioDraft draft,ImportedBook source,int sceneIndex,int? choice,
        StudioEvidence? evidence,ExplicitExpansion? approval)
    {
        var scene=draft.Scenes[sceneIndex];
        var kept=(draft.ApprovedExpansions ?? []).Where(a=>a.Viewpoint!=scene.Viewpoint ||
            a.Order!=scene.Order || a.Choice!=choice).ToList();
        if (approval != null)
        {
            if (evidence==null || !scene.Evidence.Contains(evidence) || kept.Count>=Limit ||
                !approval.AdultsVerified || !approval.VoluntaryVerified || !scene.Present.Contains(approval.PartnerId) ||
                approval.PartnerId==scene.Viewpoint || scene.Viewpoint==FullBookCompiler.BaselineId ||
                !source.Chapters.Any(c=>c.Number==scene.Chapter && c.Paragraphs.Any(p=>
                    p.Id==evidence.ParagraphId && EditionCompiler.NormalizeSourceText(p.Text)
                        .Contains(EditionCompiler.NormalizeSourceText(evidence.Quote),StringComparison.Ordinal))))
                throw new InvalidDataException("Cite this chapter and confirm two named adults and voluntary participation.");
            if (choice is int position && (position<1 || position>scene.Choices.Count ||
                scene.Choices[position-1].Participation is not { Kind:"voluntary",Stage:not null }))
                throw new InvalidDataException("Choose a reviewed voluntary stage.");
            kept.Add(new(scene.Viewpoint,scene.Order,choice,evidence,source.Sha256,
                Fingerprint(draft,scene,approval),approval));
        }
        return draft with {ApprovedExpansions=kept.Count==0 ? null : kept};
    }

    internal static void Validate(StudioDraft draft,ImportedBook source)
    {
        if (draft.ApprovedExpansions is not { } rows) return;
        if (rows.Count is 0 or >Limit || rows.Any(a=>a==null || a.Approval==null || a.Evidence==null) ||
            rows.DistinctBy(a=>(a.Viewpoint,a.Order,a.Choice)).Count()!=rows.Count)
            throw new InvalidDataException("Check for missing, repeated or excessive expansion reviews.");
        var index=draft.Scenes.ToLookup(s=>(s.Viewpoint,s.Order));
        foreach (var row in rows)
        {
            if (index[(row.Viewpoint,row.Order)].ToArray() is not [var site] ||
                row.SourceHash!=source.Sha256 || !site.Evidence.Contains(row.Evidence) ||
                row.Choice is int choice && (choice<1 || choice>site.Choices.Count) ||
                row.Fingerprint!=Fingerprint(draft,site,row.Approval))
                throw new InvalidDataException("The source, speakers or wording changed. Withdraw the expansion or review the current passage again.");
        }
    }
}
