namespace Numa.Core;

// The physical cue comes from the current passage. What the viewpoint
// thinks it means and how they feel about it belong to that viewpoint.
public sealed record SocialPerception(string PersonId,string Reaction,string Alternative)
{
    internal bool Valid(Scene scene,InteriorMoment moment) =>
        moment.EarlierSceneId==null && PersonId!=scene.ViewpointId && scene.People.Any(p=>p.Id==PersonId) &&
        PrivatePurpose.Line(Reaction,320) && PrivatePurpose.Line(Alternative,480) &&
        !Alternative.Equals(moment.Thought,StringComparison.OrdinalIgnoreCase) &&
        (moment.Kind=="study" || scene.World?.Social?.Attention?.Any(a=>a.ObserverId==PersonId &&
            a.SpeakerId==scene.ViewpointId && a.Focus=="open" && a.Evidence.Contains(moment.Cue,StringComparison.Ordinal))==true);

    internal bool Available(BookEdition book,Scene scene,Reading state,InteriorMoment moment)
    {
        if (!CharacterReality.ActorPresent(scene,state,PersonId) || CharacterReality.Masked(scene,state,PersonId) ||
            CharacterReality.Interrupted(state)) return false;
        var current=scene.At(state);
        return (moment.Kind=="watched" ? Attention.NoticesWatching(current,state,scene.ViewpointId,PersonId) :
                Attention.Sees(current,PersonId,scene.ViewpointId)) &&
            PassageSafety.AllowsSupplement(book,scene,state,Reaction+" "+Alternative);
    }
}
