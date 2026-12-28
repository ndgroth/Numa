using Numa.Core;

namespace Numa.BookStudio;

// Kept only in the Studio draft. Anchoring to the episode's original evidence
// prevents a copied brief quietly following a different scene after a revision.
public sealed record EditorialDirection(StudioEvidence Evidence,SceneDirection Style,
    IReadOnlyDictionary<string,string> Notes)
{
    public ReturnPlan? Revisit { get; init; }
    public static IReadOnlyList<string> Fields { get; }=Array.AsReadOnly<string>(
        ["Principal motivation","Secondary motivation","Conflicting feelings","Private intention",
         "Public behaviour","Authority and limits","People present","Material and position",
         "Earlier experience","Immediate consequence","Later consequence","Alternative explanation"]);

    internal bool Valid(AdaptedScene scene) => Evidence!=null && scene.Evidence.Contains(Evidence) &&
        Style is { Return:null } && Style.Valid(scene.Passage) && Notes!=null && Notes.Count<=Fields.Count &&
        Notes.All(n=>Fields.Contains(n.Key) && StudioSource.Short(n.Value,600));

    internal SceneDirection Publish(AdaptedScene current,AdaptedScene[] route,int currentIndex)
    {
        if (!Valid(current)) throw new InvalidDataException("A scene direction lost its supporting evidence.");
        if (Revisit==null) return Style;
        int index=Array.FindIndex(route,s=>s.Order==Revisit.EarlierOrder);
        if (index<0 || !Revisit.Matches(route[index],current))
            throw new InvalidDataException("Review the earlier choice and the reflection after changing these scenes.");
        var id=EditionCompiler.RouteSceneId(current.Viewpoint,index);
        var later=EditionCompiler.RouteSceneId(current.Viewpoint,currentIndex);
        return Style with { Return=new(new(id,EditionCompiler.RouteChoiceId(id,Revisit.EarlierChoice+1)),
            EditionCompiler.RouteChoiceId(later,Revisit.LaterChoice+1),Revisit.Reflection,Revisit.Techniques) };
    }
}

public sealed record ReturnPlan(int EarlierOrder,int EarlierChoice,int LaterChoice,string Reflection,
    IReadOnlyDictionary<string,string> Techniques,string Anchor)
{
    internal static string Fingerprint(AdaptedScene scene,int choice) => ManuscriptCast.Hash(new
    {
        scene.Viewpoint,scene.Order,scene.Chapter,scene.Passage,scene.Evidence,
        scene.Choices[choice].Label,scene.Choices[choice].Outcome
    });

    internal bool Matches(AdaptedScene earlier,AdaptedScene current) =>
        earlier.Order==EarlierOrder && earlier.Order<current.Order && earlier.Viewpoint==current.Viewpoint &&
        earlier.Chapter<current.Chapter && earlier.Evidence.Count>0 && EarlierChoice>=0 && LaterChoice>=0 &&
        earlier.Choices.Count>EarlierChoice && current.Choices.Count>LaterChoice &&
        current.Choices[LaterChoice] is {Participation:null,ParticipationRequires:null,Inspection:null,Discretion:null} &&
        NarrativeReturn.ValidReflection(Reflection,Techniques) &&
        Anchor==Fingerprint(earlier,EarlierChoice)+Fingerprint(current,LaterChoice);
}
