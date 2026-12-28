namespace Numa.Core;

// The impression belongs to the viewpoint. It is the impression they intend
// to leave. No observer learns it simply because a plan was made.
public sealed record PrivatePurpose(string ActionId,string Cue,string Impression)
{
    internal static bool Line(string? s,int limit) => s is {Length:>=6} && s.Length<=limit &&
        s.Trim()==s && !s.Any(char.IsControl);

    internal bool Valid(Scene scene,InteriorMoment moment)
    {
        if (!Line(Cue,220) || !Line(Impression,360) || !Line(moment.Desire,240) ||
            string.Equals(Impression,moment.Desire,StringComparison.OrdinalIgnoreCase) ||
            moment.EarlierSceneId!=null || scene.Actions.FirstOrDefault(a=>a.Id==ActionId) is not
                { Participation:null,ParticipationRequires:null,Inspection:null,Timing:null,Discretion:null,
                  AfterInterior:null,Account:null,Message:null,Quiet:false,Speech.Count:0 } action ||
            action.IsIncidental || action.Audible || action.WitnessSummary!=Cue || ReadingControls.Utility(action) ||
            !action.Passage.Contains(Cue,StringComparison.Ordinal))
            return false;
        return !new[]{scene.Passage,action.Label,action.Passage,action.WitnessSummary}.OfType<string>()
            .Any(s=>s.Contains(moment.Desire!,StringComparison.OrdinalIgnoreCase));
    }

    // Only the first traversal of the intended scene counts. A later visit
    // cannot retroactively turn an abandoned plan into a deliberate signal.
    internal int? Execution(BookEdition book,Reading state,Turn intention,int through,int minute)
    {
        if (intention.Revision<1 || through-intention.Revision>4096 || through>state.Turns.Count ||
            !book.ScenesById.TryGetValue(intention.FromSceneId,out var origin) ||
            origin.Interior?.Purpose!=this) return null;
        var action=origin.Actions.Single(a=>a.Id==ActionId);
        int previous=intention.Minute;
        for (int i=intention.Revision;i<through;i++)
        {
            var step=state.Turns[i];
            if (step.Revision!=i+1 || step.Minute<previous || step.Minute>minute || step.FromSceneId!=origin.Id)
                return null;
            if (step.ActionId==ActionId)
                return PersonalSignal.Performed(origin,action,step) && step.Interior==null ? step.Revision : null;
            if (step.SceneId!=origin.Id) return null;
            previous=step.Minute;
        }
        return null;
    }
}

public sealed record SuspectedDiscovery(string PersonId,string Alternative)
{
    internal bool Valid(Scene scene,Scene earlier,InteriorMoment moment) =>
        earlier.Chapter<scene.Chapter && earlier.Interior?.Purpose!=null &&
        !string.IsNullOrWhiteSpace(PersonId) && PersonId!=scene.ViewpointId &&
        scene.People.Any(p=>p.Id==PersonId) && earlier.People.Any(p=>p.Id==PersonId) &&
        PrivatePurpose.Line(Alternative,480) && !Alternative.Equals(moment.Thought,StringComparison.OrdinalIgnoreCase);

    // Check what the viewpoint could perceive now, never the other person's
    // memory, belief or ability to see the earlier gesture.
    internal bool Perceived(BookEdition book,Scene scene,Reading state) =>
        CharacterReality.ActorPresent(scene,state,PersonId) && !CharacterReality.Masked(scene,state,PersonId) &&
        Attention.Sees(scene.At(state),PersonId,scene.ViewpointId) &&
        PassageSafety.AllowsSupplement(book,scene,state,Alternative);
}
