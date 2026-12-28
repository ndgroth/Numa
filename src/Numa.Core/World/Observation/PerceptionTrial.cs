namespace Numa.Core;

public sealed record PerceptionTrial(bool SawGesture,bool HeardWords);

public sealed partial class Scene
{
    // Test a proposed listener against a real visit without giving the
    // character a memory or adding a participant to the validated scene.
    public PerceptionTrial? RehearseListener(BookEdition book,Reading state,StoryAction action,string personId,
        string source,string quotation,string? gesture)
    {
        if (book.FindScene(Id)!=this || state.BookId!=book.Id || state.Edition!=book.Edition ||
            state.Turns.Count!=state.Revision || state.SceneId!=Id || state.Branch!=null ||
            ReadingWorld.Position(state)>=0 || state.Revision==int.MaxValue ||
            personId==ViewpointId || book.CastById?.GetValueOrDefault(personId) is not {} person ||
            !Actions.Contains(action) || action.Participation!=null || action.Timing!=null || action.Quiet ||
            action.Inspection!=null || action.Discretion!=null || action.Message!=null || action.Account!=null ||
            action.IsIncidental || ReadingControls.Utility(action) || Interventions.Count!=0 ||
            string.IsNullOrWhiteSpace(source) || !SceneContinuity.Passage(this,state).Contains(source,StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(quotation) || action.Speech.FirstOrDefault(s=>s.CharacterId==ViewpointId &&
                s.Length==quotation.Length && action.Passage.AsSpan(s.Start,s.Length).SequenceEqual(quotation))
                is not {} spoken) return null;

        var local=People.FirstOrDefault(p=>p.Id==personId);
        var projected=(Scene)MemberwiseClone();
        projected.currentPeople=[..People.Where(p=>p.Id!=personId),new ScenePerson
        {
            Id=personId,Name=local?.Name ?? person.Name,SubjectName=local?.SubjectName ?? ViewpointName,
            HearsSpeech=true,ObservesActions=gesture!=null || local?.ObservesActions==true
        }];
        var view=projected.At(state);
        if (!CharacterReality.ActorPresent(view,state,personId) || CharacterReality.Masked(view,state,personId))
            return null;
        var line=new ActionLine(ViewpointId,quotation,new(personId,source))
            { Delivery=spoken.Delivery };
        var hearing=new ActionHearing([line]) {Sight=gesture};
        var cast=DialogueCast.Candidates(book,view,DialogueCast.For(book,view));
        if (hearing.Problem(ViewpointId,action.Id,Passage,action.Passage,cast,World?.Reality)!=null ||
            !hearing.Eligible(view,state)) return null;
        var observations=new List<CharacterMemory>();
        hearing.Witness(view,state,action,state.Revision+1,observations);
        bool Receives(string kind,string? text)=>text!=null && observations.Any(m=>m.CharacterId==personId &&
            m.SubjectId==ViewpointId && m.SceneId==Id && m.Kind==kind && m.Item==text && m.TriggerActionId==action.Id);
        return new(Receives("witnessed-action",gesture),Receives("heard-from",line.Words));
    }
}
