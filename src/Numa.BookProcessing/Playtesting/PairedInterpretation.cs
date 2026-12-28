using Numa.Core;

namespace Numa.BookStudio;

// Juxtapose two published decisions even when the characters never meet.
// No facts, observations or permissions are carried from one trace to another.
internal sealed record InterpretationSite(string SceneId,string Quote,string ActionId)
{
    internal bool Valid(BookEdition book) =>
        StudioSource.Short(SceneId,200) && StudioSource.Short(ActionId,200) &&
        StudioSource.Short(Quote,240) && Quote.Length>=6 &&
        book.FindScene(SceneId) is { Ending:false } scene && !PovChoices.IsPicker(book,scene) &&
        scene.Passage.Contains(Quote,StringComparison.Ordinal) &&
        scene.Actions.Any(a=>a.Id==ActionId && RouteReview.IsSceneChoice(a) && !a.IsIncidental);
}
internal sealed record PairedInterpretation(string Title,InterpretationSite First,InterpretationSite Second,
    string Interpretation,string Alternative,string Question)
{
    internal bool Valid(BookEdition book)=>StudioSource.Short(Title,140) &&
        First!=null && Second!=null && First.SceneId!=Second.SceneId && First.Valid(book) && Second.Valid(book) &&
        StudioSource.Short(Interpretation,600) && StudioSource.Short(Alternative,600) &&
        Interpretation!=Alternative && StudioSource.Short(Question,400);
}
internal sealed record InterpretationTrace(string Viewpoint,int Chapter,string Quote,string Decision,
    string? Played,bool Suggested,string? Unverified="The route was not reached from an opening.")
{
    internal IReadOnlyList<LiteraryTreatment> Compared { get; init; }=[];
    internal bool InteriorAvailable { get; init; }
}

internal sealed partial class AgencyPlaytest
{
    internal InterpretationTrace Inspect(InterpretationSite site,CancellationToken token,ThemeAnnotation? note=null)
    {
        token.ThrowIfCancellationRequested();
        if (!site.Valid(book)) throw new InvalidDataException("This comparison needs a cited scene and decision.");
        var scene=book.FindScene(site.SceneId)!;
        var choice=scene.Actions.Single(a=>a.Id==site.ActionId);
        var result=new InterpretationTrace(scene.ViewpointName ?? "Viewpoint",scene.Chapter,site.Quote,choice.Label,null,false);
        foreach (var before in DecisionVisits(scene,choice,token))
        {
            token.ThrowIfCancellationRequested();
            var allowed=ReadingControls.AfterInterventions(scene,StoryEngine.Available(book,before));
            if (!allowed.Any(a=>a.Id==choice.Id))
            {
                result=result with {Unverified="The decision was unavailable on the paths tested."};
                continue;
            }
            if (!Offered(allowed,choice))
            {
                result=result with {Unverified="The wording did not uniquely select this decision."};
                continue;
            }
            if (!SceneContinuity.Passage(scene,before).Contains(site.Quote,StringComparison.Ordinal) ||
                !PassageSafety.Allows(book,scene,before,site.Quote))
            {
                result=result with {Unverified="The supporting quotation was not verified for this viewpoint."};
                continue;
            }
            var reloaded=ConfirmAction(book,scene,EditionPlaytest.Restore(before),choice,[],includeMenu:true);
            if (reloaded==null)
            {
                result=result with {Unverified="Could not confirm the same choice and result after reload."};
                continue;
            }
            return result with { Played=reloaded.Turns[^1].Passage,Unverified=null,
                Compared=note?.Site==site ? note.Treatments.Select(note.Bind)
                    .Where(t=>t.CanFollow(book,scene,reloaded)).ToArray() : [],
                InteriorAvailable=note?.Site==site && note.Interior is {} thought &&
                    thought.CanConsider(book,scene,before) && thought.CanConsider(book,scene,EditionPlaytest.Restore(before)),
                Suggested=StoryEngine.Suggest(book,before).Any(a=>a.Id==choice.Id && a.Label==choice.Label) };
        }
        return result;
    }
}
