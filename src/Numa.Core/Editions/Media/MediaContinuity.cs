namespace Numa.Core;

internal static class MediaContinuity
{
    // A brief pause can follow a pressured reply only when the viewpoint
    // actually heard it. Never read a later attitude or a bystander's thoughts.
    internal static bool AfterPressure(Scene scene,Reading state,string speaker)
    {
        if (state.Revision<2 || state.Turns.Count==0 || scene.Id!=state.SceneId ||
            speaker==scene.ViewpointId || scene.Interventions.Count!=0 || state.Branch!=null ||
            !CharacterReality.ActorPresent(scene,state,speaker) || CharacterReality.Masked(scene,state,speaker) ||
            !WorldRules.CanSense(scene,scene.ViewpointId,"hearing")) return false;
        var index=state.Revision-state.Turns[0].Revision;
        if (index<1 || index>=state.Turns.Count) return false;
        var current=state.Turns[index];
        var prior=state.Turns[index-1];
        if (current.Revision!=state.Revision || prior.Revision!=state.Revision-1 ||
            current.SceneId!=scene.Id || current.FromSceneId!=scene.Id || current.Minute!=state.Minute ||
            prior.SceneId!=scene.Id || prior.FromSceneId!=scene.Id || state.Minute-prior.Minute is <0 or >10 ||
            ActionTiming.WasInterrupted(prior)) return false;
        var reply=state.SocialHistory.TakeLast(128).LastOrDefault(c=>c.Revision==prior.Revision &&
            c.Kind=="exchange" && c.ActorId==speaker && c.SubjectId==scene.ViewpointId);
        return reply is { ProfileReaction.Pressure:true, Detail:{Length:>2} line, Speech:[var span] } &&
            reply.SceneId==scene.Id && reply.Minute==prior.Minute && span.CharacterId==speaker &&
            span.Start==0 && span.Length==line.Length && SpeechAttribution.IsQuotedLine(line) &&
            ExchangeReceipt.DirectDelivery(state.CharacterMemories,prior.Revision,scene.Id,prior.Minute,
                speaker,scene.ViewpointId,line[1..^1]);
    }
}
