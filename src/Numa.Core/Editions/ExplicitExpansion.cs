using System.Text.Json.Serialization;

namespace Numa.Core;

// Each line is a verbatim citation. No instructions, private interpretation
// or generated wording belong in this contract.
public sealed record ExplicitExpansion(string Cue, string PartnerId, string ViewpointEvidence, string PartnerEvidence,
    [property:JsonRequired] bool AdultsVerified, [property:JsonRequired] bool VoluntaryVerified);

public sealed partial class Scene
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ExplicitExpansion? Expansion { get; init; }
}

public sealed partial class StoryAction
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ExplicitExpansion? Expansion { get; init; }
}

public static partial class ExpansionRules
{
    public static bool Reviewable(Scene scene) =>
        !scene.Ending && scene.ViewpointId!="source-narrator" && scene.HistoryScope==null &&
        scene.Interventions.Count==0 && scene.ReplyReturn==null &&
        scene.Arrivals.Count==0 && scene.LocationClaims.Count==0 && scene.SituationClaims.Count==0 &&
        scene.Direction?.Return==null && scene.Direction?.Techniques.GetValueOrDefault("detail")!="authored only";

    private static bool Unique(string text,string? cue,int minimum=6) =>
        cue is { Length:<=240 } && cue.Length>=minimum && cue==cue.Trim() &&
        cue.Any(char.IsLetter) && !cue.Any(c=>char.IsControl(c) || c is '\u2028' or '\u2029') &&
        text.IndexOf(cue,StringComparison.Ordinal) is var i && i>=0 && i==text.LastIndexOf(cue,StringComparison.Ordinal);

    private static bool Anchor(string passage,string cue)
    {
        if (!Unique(passage,cue)) return false;
        int start=passage.IndexOf(cue,StringComparison.Ordinal);
        return !SpeechAttribution.QuotationRanges(passage).Any(q=>q.Start.Value<start+cue.Length && q.End.Value>start);
    }

    private static bool Line(string text,List<SpokenSpan> speech,string? words,string speaker) =>
        Unique(text,words,3) && SpeechAttribution.IsQuotedLine(words!) &&
        speech.Any(s=>s.CharacterId==speaker && s.Start==text.IndexOf(words!,StringComparison.Ordinal) &&
            s.Length==words!.Length);

    private static bool Before(string passage,string words,string cue) =>
        passage.IndexOf(words,StringComparison.Ordinal)+words.Length<=passage.IndexOf(cue,StringComparison.Ordinal);

    private static bool Approved(BookEdition book, Scene scene, StoryAction? action, ExplicitExpansion approval)
    {
        if (book.FormatVersion < BookEdition.ExpansionFormat || !Reviewable(scene) || PovChoices.IsPicker(book,scene) ||
            !approval.AdultsVerified || !approval.VoluntaryVerified || string.IsNullOrWhiteSpace(approval.PartnerId) ||
            approval.PartnerId==scene.ViewpointId || !book.CastById!.ContainsKey(scene.ViewpointId) ||
            !book.CastById.ContainsKey(approval.PartnerId) ||
            !scene.People.Any(p=>p.Id==approval.PartnerId && p.CanConverse && !string.IsNullOrWhiteSpace(p.Name)) ||
            !Anchor(action?.Passage ?? scene.Passage,approval.Cue) ||
            approval.ViewpointEvidence==approval.PartnerEvidence) return false;

        if (action == null)
            return Line(scene.Passage,scene.Speech,approval.ViewpointEvidence,scene.ViewpointId) &&
                Line(scene.Passage,scene.Speech,approval.PartnerEvidence,approval.PartnerId) &&
                Before(scene.Passage,approval.ViewpointEvidence,approval.Cue) &&
                Before(scene.Passage,approval.PartnerEvidence,approval.Cue);

        if (action.Participation is not { Kind:"voluntary", Stage:not null, PartnerEvidence:{ } words } step ||
            step.Scope.PartnerId!=approval.PartnerId || !Before(action.Passage,words,approval.Cue) ||
            action.Timing!=null || action.Discretion!=null || action.Inspection!=null ||
            action.To is { } destination && book.FindScene(destination)?.ViewpointId!=scene.ViewpointId) return false;
        return scene.Actions.Any(a=>a.Participation is { Kind:"agreed", Roles.Intimate:true } agreement &&
            agreement.Scope==step.Scope && agreement.Evidence==approval.ViewpointEvidence &&
            agreement.PartnerEvidence==approval.PartnerEvidence &&
            Line(a.Passage,a.Speech,approval.ViewpointEvidence,scene.ViewpointId) &&
            Line(a.Passage,a.Speech,approval.PartnerEvidence,approval.PartnerId));
    }

    internal static void Validate(BookEdition book)
    {
        if (book.Rules.Any(r=>r.Action.Expansion!=null))
            throw new BookValidationException("A prose expansion must belong to one reviewed encounter.");
        book.HasExpansions=false;
        foreach (var scene in book.Scenes)
        {
            if (scene.Expansion is { } approval && !Approved(book,scene,null,approval))
                throw new BookValidationException($"'{scene.Id}' needs an unchanged character passage and two verified adult statements before the expansion.");
            book.HasExpansions |= scene.Expansion != null;
            foreach (var action in scene.Actions)
            {
                if (action.Expansion is not { } step) continue;
                if (!Approved(book,scene,action,step))
                    throw new BookValidationException($"'{action.Id}' needs a verified, voluntary adult stage with its own narrative cue.");
                book.HasExpansions=true;
            }
        }
    }
}
