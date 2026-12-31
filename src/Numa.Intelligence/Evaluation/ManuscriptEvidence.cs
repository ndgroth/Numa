using Numa.Core;

namespace Numa.Intelligence;

// Keep the compiler's authoring view aligned with the reader's identity,
// sentence and visibility boundaries. No new interpretation of story IDs.
internal static class ManuscriptEvidence
{
    internal static bool SameRole(BookEdition book,Scene source,Scene later) =>
        source.ViewpointId==later.ViewpointId && source.HistoryScope==later.HistoryScope &&
        book.ProfileIdentities.At(source.ViewpointId,null,source.Chapter)==
            book.ProfileIdentities.At(later.ViewpointId,null,later.Chapter);

    internal static bool IsAuthority(BookEdition book,Scene scene) =>
        scene.ViewpointId!="source-narrator" && !PovChoices.IsPicker(book,scene);

    // Manuscript-only arcs belong in the aggregate editorial measure. Neither
    // their titles nor their evidence become reader decisions or suggestions.
    internal static bool Continues(BookEdition book,StoryArc arc,CancellationToken token)
    {
        var first=new Dictionary<(string Role,string? History,ProfileOwners Identity),int>();
        foreach (var beat in arc.Beats)
        {
            token.ThrowIfCancellationRequested();
            // Multiple scenes can be alternative sites for a single beat.
            // Only compare with earlier beats before indexing this one.
            foreach (var id in beat.Scenes)
            {
                var scene=book.FindScene(id)!;
                if (first.TryGetValue(Key(scene),out var chapter) && chapter<scene.Chapter) return true;
            }
            foreach (var id in beat.Scenes)
            {
                var scene=book.FindScene(id)!;
                var key=Key(scene);
                first[key]=Math.Min(first.GetValueOrDefault(key,int.MaxValue),scene.Chapter);
            }
        }
        return false;

        (string,string?,ProfileOwners) Key(Scene scene)=>(scene.ViewpointId,scene.HistoryScope,
            book.ProfileIdentities.At(scene.ViewpointId,null,scene.Chapter));
    }

    internal static IEnumerable<(int Start,string Text)> Sentences(Scene scene) =>
        scene.Passage.Length>128*1024 ? [] : ReasoningQuestions.Sentences(scene.Passage).Take(256);

    internal static int Locate(string passage,string text) =>
        WorldStudy.FindPhrase(passage,text.TrimEnd('.'),StringComparison.OrdinalIgnoreCase);

    internal static IReadOnlyList<string> Removes(StoryAction action)=>action.EffectiveRemovals;
    internal static bool Interrupted(Turn turn)=>ActionTiming.WasInterrupted(turn);

    internal static bool RecordedResolution(Reading state,string role,string thread,string kind) =>
        state.ExperienceHistory.Any(e=>e.Revision==state.Revision && e.ActorId==role && e.Key==thread &&
            e.Narrative!=null && e.State==(kind=="abandon" ? "abandoned" : "resolved"));
}
