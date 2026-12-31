using Numa.Core;

namespace Numa.Intelligence;

public enum NarrativeThreadState { Introduced, Developing, Dormant, Resurfacing, Resolved }

public sealed record NarrativeThread(string Kind, string Label, NarrativeThreadState State, int IntroducedAt,
    int LastChangedAt, int Developments, bool Missed)
{
    public bool Open => State != NarrativeThreadState.Resolved;
    public string? Development { get; init; }
}

// Rebuild from confirmed receipts, including on a fork. Internal keys group
// related events but neither they nor a possible future consequence leave here.
internal static class NarrativeThreads
{
    private const int ReceiptLimit = 512, ResultLimit = 16, QuietTurns = 6;

    private sealed record Update(string Kind, string Key, int Revision, string Label, string? Detail,
        bool Closed = false, bool Missed = false);

    internal static IReadOnlyList<NarrativeThread> Snapshot(BookEdition book, Scene scene, Reading state)
    {
        if (state.BookId != book.Id || state.Edition != book.Edition || state.SceneId != scene.Id ||
            !ReferenceEquals(book.FindScene(scene.Id),scene.Canonical) || state.Branch != null ||
            ReadingWorld.Position(state) >= 0 || scene.Interventions.Count != 0 ||
            !scene.Ending && !ReaderIntentions.Available(scene,state) ||
            state.Revision < 0 || state.Turns.Count > state.Revision ||
            state.Revision > 0 && (state.Turns.LastOrDefault() is not { } last || last.Revision != state.Revision ||
                last.SceneId != scene.Id || last.Minute != state.Minute || last.ActionId == "reader-detour")) return [];
        var identity = book.ProfileIdentities.At(scene.ViewpointId,null,scene.Chapter);
        bool InScope(string id) => book.FindScene(id) is { } at && at.HistoryScope == scene.HistoryScope &&
            book.ProfileIdentities.At(scene.ViewpointId,null,at.Chapter) == identity;
        bool Own(string id) => InScope(id) && book.FindScene(id)?.ViewpointId == scene.ViewpointId;
        var offset = state.Revision - state.Turns.Count;
        Turn? Receipt(int revision) => revision > offset && revision <= state.Revision &&
            state.Turns[revision - 1 - offset] is { } turn && turn.Revision == revision ? turn : null;
        bool Witnessed(int revision,string id) =>
            revision == 0 ? state.PreviousVolume != null || id == book.StartScene :
            Receipt(revision) is { } turn && (turn.FromSceneId == id || turn.SceneId == id);
        var updates = new List<Update>();
        foreach (var e in state.ExperienceHistory.TakeLast(ReceiptLimit))
        {
            if (e.ActorId != scene.ViewpointId || e.Narrative is not { VisibleToReader:true } note ||
                Receipt(e.Revision) is not { } turn || turn.SceneId != e.SceneId || turn.Minute != e.Minute ||
                !Own(turn.FromSceneId) || !Own(e.SceneId) || note.Opened > e.Revision || e.Minute > state.Minute ||
                (note.Opened == 0 ? state.PreviousVolume == null :
                    Receipt(note.Opened) is not { } start || !Own(start.FromSceneId)) ||
                e.State is not ("open" or "resolved" or "expired" or "abandoned")) continue;
            if (!note.Automatic && e.State != "expired" &&
                book.FindScene(turn.FromSceneId)?.World?.Narrative?.Any(rule => rule.Key == e.Key &&
                    rule.ActionId == turn.ActionId && rule.Text == note.Line) != true) continue;
            updates.Add(new("narrative",e.Key,e.Revision,note.Title,note.Line,e.State != "open",
                e.State is "expired" or "abandoned"));
        }

        if (state.Progress.Count > 0)
        {
            var known = state.Progress.TakeLast(ReceiptLimit).Where(p => Witnessed(p.Revision,p.SceneId) && Own(p.SceneId) &&
                p.Change.KnownTo.Contains(scene.ViewpointId)).ToArray();
            var keys = known.Select(p => p.Change.ArcId).ToHashSet(StringComparer.Ordinal);
            var arcs = book.Arcs.Where(a => a.ReaderVisible && keys.Contains(a.Id)).ToDictionary(a => a.Id);
            foreach (var p in known)
            {
                var change = p.Change;
                if (!arcs.TryGetValue(change.ArcId,out var arc)) continue;
                var label = change.ReaderLabel;
                // Automatic beats have no explicit public label. Only use the
                // indexed, visible beat already observed in this very scene.
                if (label == null && change.Status == "progress" && change.Evidence != null)
                    label = book.BeatIndex?[p.SceneId].FirstOrDefault(b => b.Position.ReaderVisible &&
                        b.Position.ArcId == arc.Id && b.Beat.Id == change.Stage && b.Beat.Evidence == change.Evidence)
                        ?.Position.BeatTitle;
                if (label == null) continue;
                updates.Add(new("arc",arc.Id,p.Revision,arc.Title,label,change.Status is "resolved" or "abandoned",
                    change.Status is "setback" or "abandoned"));
            }
        }

        // Never repeat free-form instructions or condition text to a model.
        // A ready signal is a development, not evidence that the act occurred.
        var intentions = new Dictionary<int,string>();
        foreach (var d in state.Directives.TakeLast(ReceiptLimit))
        {
            if (d.ActorId != scene.ViewpointId || Receipt(d.Revision) is not { } turn ||
                !Own(turn.FromSceneId)) continue;
            string? label = d.Kind switch
            {
                "goal" => "Personal goal", "always" => "Standing instruction",
                "when" => "Conditional intention", "watch" => "Watch for a change", _ => null
            };
            if (label != null)
            {
                intentions[d.Revision] = label;
                updates.Add(new("intention",Key(d.Revision),d.Revision,label,null));
            }
            else if (d.Reference is int id && intentions.TryGetValue(id,out var title))
            {
                var change = d.Kind switch
                {
                    "ready" => "Ready to act", "performed" => "Carried out", "fulfilled" => "Fulfilled",
                    "cancel" => "Withdrawn", _ => null
                };
                if (change == null) continue;
                var closed = d.Kind is "fulfilled" or "cancel";
                updates.Add(new("intention",Key(id),d.Revision,title,change,closed));
                if (closed) intentions.Remove(id);
            }
        }

        // The notebook already distinguishes an observed missed deadline
        // from work whose outcome was never communicated to the creditor.
        var social = state.SocialHistory.TakeLast(EmergentThreads.RecentTurnLimit)
            .Where(s => Witnessed(s.Revision,s.SceneId) && s.Minute <= state.Minute && InScope(s.SceneId)).ToList();
        if (social.Any(s => s.Promise != null))
        {
            foreach (var duty in ReadingReview.History(book,scene,state with { SocialHistory=social }))
            {
                var receipts = duty.Steps.Where(s => s.Revision.HasValue).ToArray();
                for (int i=0; i<receipts.Length; i++)
                {
                    var latest = i == receipts.Length - 1;
                    updates.Add(new("agreement",Key(duty.Origin),receipts[i].Revision!.Value,
                        receipts[0].Description,latest ? duty.Steps[^1].Description : receipts[i].Description,
                        latest && !duty.Open,latest && duty.Status is "expired" or "overdue" or "broken" or "prevented"));
                }
            }
        }
        if (updates.Count == 0) return [];

        // A change of viewpoint cannot age a private thread. Only actual
        // turns in this role and history count toward the quiet interval.
        var turns = state.Turns.TakeLast(EmergentThreads.RecentTurnLimit)
            .Where(t => Own(t.FromSceneId) && Own(t.SceneId)).Select(t => t.Revision).ToArray();
        bool Quiet(int since,int until) => turns.Count(r => r > since && r <= until) >= QuietTurns;
        NarrativeThread Project(IGrouping<(string Kind,string Key),Update> group)
        {
            var events = group.OrderBy(e => e.Revision).ToArray();
            var current = events[^1];
            var stage = current.Closed ? NarrativeThreadState.Resolved :
                Quiet(current.Revision,state.Revision) ? NarrativeThreadState.Dormant :
                events.Length == 1 ? NarrativeThreadState.Introduced :
                current.Revision == state.Revision && Quiet(events[^2].Revision,current.Revision-1)
                    ? NarrativeThreadState.Resurfacing : NarrativeThreadState.Developing;
            return new(current.Kind,current.Label,stage,events[0].Revision,current.Revision,events.Length-1,current.Missed)
                { Development=current.Detail == current.Label ? null : current.Detail };
        }
        bool Safe(string text) => !string.IsNullOrWhiteSpace(text) && text.Length <= 300 && !text.Any(char.IsControl) &&
            PassageSafety.AllowsSupplement(book,scene,state,text);
        return updates.GroupBy(e => (e.Kind,e.Key)).Select(Project)
            .OrderByDescending(t => t.LastChangedAt == state.Revision).ThenByDescending(t => t.Open)
            .ThenByDescending(t => t.LastChangedAt).ThenBy(t => t.Kind,StringComparer.Ordinal)
            .ThenBy(t => t.Label,StringComparer.Ordinal).Take(ResultLimit * 2)
            .Where(t => Safe(t.Label) && (t.Development == null || Safe(t.Development))).Take(ResultLimit).ToArray();
    }

    private static string Key(int revision) => revision.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
