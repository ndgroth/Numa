using Numa.Core;

namespace Numa.Web.Services;

// No event names, current secret deadlines, private actors or future passages
// enter this profile. A change of viewpoint starts a fresh local rhythm.
public sealed record NarrativeRhythm(string Pace, int TargetWords, int DialogueWords, string Direction, string? Cadence)
{
    public static NarrativeRhythm For(BookEdition book, Scene scene, Reading state)
    {
        var recent = state.Turns.TakeLast(6).Reverse().TakeWhile(t=>
            book.FindScene(t.FromSceneId)?.ViewpointId==scene.ViewpointId &&
            book.FindScene(t.SceneId)?.ViewpointId==scene.ViewpointId).ToArray();
        var due=StoryTime.DecisionMinute(book,scene,state);
        var urgent = due-state.Minute<=15 || recent.FirstOrDefault()?.Attempt?.Result is "partial" or "failure" ||
            state.Branch==null && scene.Actions.Any(a=>StoryEvents.IsTimely(book,scene,state,a));
        var dialogue = recent.Take(4).Count(t=>t.ActionId=="speak-to-character" || t.Speech?.Count>0);
        var lingering = recent.Take(4).Count(t=>t.ActionId is "survey-scene" or "observe-surroundings" or "wait-in-place" ||
            book.FindScene(t.FromSceneId)?.Actions.Any(a=>a.Id==t.ActionId && a.Quiet)==true);
        var moving = recent.Take(3).Count(t=>t.FromSceneId!=t.SceneId);
        var cadence = book.NarrativeStyle?.Voice?.Rhythm;
        // Adapt the length to the prose actually read. Source cuts can hide the
        // rest of a paragraph, so omit the book sample for those encounters.
        var sample = scene.Interventions.Count>0 || state.Branch!=null ? "" : scene.Passage[..Math.Min(scene.Passage.Length,1200)];
        var words = sample.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Length;
        var sentences = Math.Max(1,sample.Count(c=>c is '.' or '!' or '?' or '。' or '？' or '！'));
        var length = sample.Length==0 ? 16 : Math.Clamp(words/sentences,9,24);
        var pattern=ReaderPattern.Learn(book,state);
        if (pattern.Decisions>=ReaderPattern.MinimumDecisions || state.Preference is not (ReaderPreference.Standard or ReaderPreference.Adaptive))
        {
            if (pattern.Pace=="reflective") length+=3;
            if (pattern.Pace=="brisk") length=Math.Max(8,length-4);
            if ((state.Preference==ReaderPreference.Conversation ||
                pattern.Decisions>0 && pattern.Dialogue*3>=pattern.Decisions) && dialogue==1) dialogue++;
        }
        if (urgent) return new("urgent",2*length,12,"Keep tension in immediate action. Stop before any unearned resolution.",cadence);
        if(state.ExperienceHistory.TakeLast(12).Any(e=>e.ActorId==scene.ViewpointId && e.Revision==state.Revision &&
            e.Narrative is { VisibleToReader:true,Automatic:false } && e.State is "resolved" or "abandoned" or "expired"))
            return new("aftermath",5*length,18,"Give the known consequence space before a new subject. Do not invent a reaction.",cadence);
        if (dialogue>=2) return new("exchange",3*length,22,"Leave room for an answer. Keep description brief between lines.",cadence);
        if(due!=null && lingering>=2)
            return new("compressed",length,12,"Condense routine to its observable result. A future commitment remains unresolved.",cadence);
        if (lingering>=2) return new("observant",6*length,32,"Allow a closer sensory detail and an unhurried pause without forcing a discovery.",cadence);
        if (moving>=2) return new("brisk",2*length,16,"Move directly through the transition. Skip repeated description.",cadence);
        return new("steady",4*length,28,"Keep the balance of action, dialogue and description in the passage.",cadence);
    }
}
