using Numa.Core;

namespace Numa.Web.Services;

// Retain physical changes made in this exact room. A return does not
// restart the earlier voices, weather, music or one-shot effects.
internal static class RoomContinuity
{
    internal static IEnumerable<string> EarlierVisit(BookEdition book,SavedRun reading,int entry)
    {
        var state=reading.State;
        var now=reading.Moments[^1];
        if (entry<2 || state.Branch!=null || ReadingWorld.Position(state)>=0 ||
            now.Detour!=null || now.SceneId!=state.SceneId || now.Minute!=state.Minute ||
            book.FindScene(state.SceneId) is not { Interventions.Count:0 } room ||
            now.ViewpointId!=room.ViewpointId || room.ViewpointId=="source-narrator") yield break;
        var day=Math.Max(1,book.Calendar?.MinutesPerDay ?? 1440);
        bool away=false;
        for (int i=entry;i>0 && entry-i<48;i--)
        {
            if (RecordedTurn.At(book,reading,i) is not { SameViewpoint:true,Elapsed:not null } step ||
                step.Before.ViewpointId!=now.ViewpointId || step.After.ViewpointId!=now.ViewpointId ||
                step.Origin.ViewpointId!=now.ViewpointId || step.Origin.HistoryScope!=room.HistoryScope ||
                step.Destination.HistoryScope!=room.HistoryScope || step.Origin.Interventions.Count!=0 ||
                step.Before is not { Detour:null,ReadThrough:null,Narration:null } ||
                step.After is not { Detour:null,ReadThrough:null,Narration:null } ||
                step.After.Minute!=step.Turn.Minute || step.After.Minute>state.Minute ||
                step.After.Minute/day!=state.Minute/day ||
                book.ProfileIdentities.At(room.ViewpointId,null,step.Origin.Chapter)!=
                    book.ProfileIdentities.At(room.ViewpointId,null,room.Chapter)) yield break;
            if (step.Origin.Id!=room.Id) { away=true; continue; }
            if (!away || step.Destination.Id!=room.Id || step.After.Location!=now.Location ||
                step.Before.Location!=now.Location || step.After.Source!="authored" ||
                step.Turn.Attempt?.Result is "failure" or "partial" || ActionTiming.WasInterrupted(step.Turn) ||
                step.Turn.Passage.Length is 0 or > 2048 ||
                RecordedTurn.AuthoredAction(book,room,step.Turn.ActionId)?.Passage!=step.Turn.Passage ||
                !step.After.JournalText.StartsWith(step.Turn.Passage,StringComparison.Ordinal)) continue;
            yield return step.Turn.Passage;
        }
    }

    internal static string? Light(BookEdition book,SavedRun reading,int entry)
    {
        foreach (var words in EarlierVisit(book,reading,entry))
        {
            var light=ManuscriptLighting.PageCues(words).LastOrDefault(c=>c.Lighting.Light!=null).Lighting?.Light;
            if (light!=null) return light is "warm" or "dark" or "candle" or "neutral" ? light : null;
        }
        return null;
    }
}
