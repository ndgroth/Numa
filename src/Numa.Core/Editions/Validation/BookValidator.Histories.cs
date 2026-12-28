namespace Numa.Core;

internal static partial class BookValidator
{
    // One explicit intervention enters a history. A location match, a choice
    // from another branch or a chapter jump cannot stand in for that decision.
    private static void ValidateHistoryScopes(BookEdition book, IReadOnlyDictionary<string,Scene> scenes)
    {
        if (book.Rules.Any(r => r.Action.HistoryReturn != null))
            throw new BookValidationException("A history return must belong to one local scene.");
        var exits = book.Scenes.SelectMany(s => s.Actions.Where(a => a.HistoryReturn != null)
            .Select(a => (Site:s,Action:a))).ToArray();
        if (exits.Length == 0 && !book.Scenes.Any(s => s.HistoryScope != null)) return;
        if (exits.Length > 0 && book.FormatVersion < BookEdition.FutureFormat)
            throw new BookValidationException("A reviewed return requires format 39.");
        if (book.FormatVersion < BookEdition.HistoryFormat || scenes[book.StartScene].HistoryScope != null ||
            book.Scenarios.Any(s => scenes[s.Scene].HistoryScope != null))
            throw new BookValidationException("Alternative histories require format 30 and must be entered during play.");

        var origins = new Dictionary<string,Scene>(StringComparer.Ordinal);
        void Transition(Scene from, string? to, bool mayCommit)
        {
            if (to == null) return;
            var target = scenes[to];
            if (from.HistoryScope == null && target.HistoryScope == null) return;
            if (target.HistoryScope == null || from.ViewpointId != target.ViewpointId || target.Chapter < from.Chapter)
                throw new BookValidationException($"'{from.Id}' cannot leave its alternative history or reverse time.");
            if (from.HistoryScope == target.HistoryScope) return;
            if (from.HistoryScope != null || !mayCommit || !origins.TryAdd(target.HistoryScope,from))
                throw new BookValidationException($"'{from.Id}' has an invalid transition into an alternative history.");
        }

        foreach (var scene in book.Scenes)
        {
            if (scene.HistoryScope is { } scope)
            {
                Identifier(scope, $"{scene.Id}.historyScope");
                if (scene.ViewpointId=="source-narrator" || scene.ReplyReturn!=null || scene.SourceEntryOffset!=null)
                    throw new BookValidationException($"'{scene.Id}' cannot combine an alternative history with a source opening.");
            }
            foreach (var action in scene.Actions)
            {
                if (action.HistoryReturn == null) Transition(scene,action.To,mayCommit:true);
                Transition(scene,action.Inspection?.FoundTo,mayCommit:false);
            }
        }
        foreach (var rule in book.Rules)
        {
            if (rule.Action.To is not { } to) continue;
            if (rule.Scenes.Count == 0)
            {
                if (scenes[to].HistoryScope != null)
                    throw new BookValidationException("A general rule cannot enter an alternative history.");
                continue;
            }
            foreach (var id in rule.Scenes)
            {
                var scene = scenes[id];
                if (!rule.AppliesTo(scene)) continue;
                Transition(scene,to,mayCommit:false);
            }
        }
        foreach (var scene in book.Scenes)
        {
            if (scene.HistoryScope is not { } scope) continue;
            if (!origins.TryGetValue(scope,out var origin) || scene.ViewpointId!=origin.ViewpointId)
                throw new BookValidationException($"'{scene.Id}' requires one intervention by the same viewpoint.");
            scene.HistoryOrigin=origin;
        }
        if (exits.Length == 0) return;
        var markers = exits.Select(x => x.Action.HistoryReturn!.CommitmentFact).ToHashSet(StringComparer.Ordinal);
        var introduced = new HashSet<string>(StringComparer.Ordinal);
        foreach (var action in book.Scenes.SelectMany(s => s.Actions).Concat(book.Rules.Select(r => r.Action)))
        {
            if (action.Add.Any(id => markers.Contains(id) && !introduced.Add(id)) ||
                action.EffectiveRemovals.Any(markers.Contains))
                throw new BookValidationException("An intervention receipt must be unique and permanent.");
        }
        if (book.Scenarios.Any(s => s.InitialFacts.Any(markers.Contains)) ||
            StoryReachability.DynamicFacts(book).Overlaps(markers))
            throw new BookValidationException("Only a committed action can leave a history receipt.");
        var checkedScopes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (site,action) in exits)
        {
            if (site.HistoryScope == null || !checkedScopes.Add(site.HistoryScope) ||
                !ValidHistoryReturn(book,scenes,site,action,action.HistoryReturn!))
                throw new BookValidationException($"'{site.Id}' needs a single verified return to a later original encounter.");
        }
    }

    private static bool ValidHistoryReturn(BookEdition book,IReadOnlyDictionary<string,Scene> scenes,
        Scene site,StoryAction exit,HistoryReturn link)
    {
        if (site.HistoryOrigin is not {} origin || link.Commit == null || link.Commit.SceneId != origin.Id ||
            origin.Actions.Find(a => a.Id == link.Commit.ActionId) is not { To:{} to } entry ||
            scenes[to].HistoryScope != site.HistoryScope || !entry.Add.Contains(link.CommitmentFact) ||
            !entry.Forbids.Contains(link.CommitmentFact) || entry.Inspection != null || entry.Timing != null ||
            entry.Discretion != null || entry.Message != null || entry.IsIncidental ||
            book.Facts.Find(f => f.Id == link.CommitmentFact) is not
                { Kind:"event",ReaderVisible:false,KnownTo:[var actor],Relationship:null,Fixture:null } ||
            actor != site.ViewpointId || exit.Requires is not [var required] || required != link.CommitmentFact ||
            !PlainTransition(exit) || exit.To is not {} targetId) return false;
        var target = scenes[targetId];
        if (target.HistoryScope != null || target.Ending || target.ViewpointId != site.ViewpointId ||
            target.Chapter <= site.Chapter || target.ReplyReturn != null ||
            // An offset alone locates the role in the narrator's text.
            // A return must not cross a source transfer or timed change.
            target.SourceEntryOffset != null && book.Scenes.Any(s => s.Chapter==target.Chapter &&
                s.ViewpointId=="source-narrator" && (s.SourceHandoffs.Count>0 || s.SourceSituations.Count>0)) ||
            target.Interventions.Count != 0 || target.SourceHandoffs.Count != 0 || target.SourceSituations.Count != 0 ||
            site.Interventions.Count != 0 || PovChoices.IsPicker(book,target) || PovChoices.IsPicker(book,origin) ||
            site.PlaceId != target.PlaceId || site.PlaceId == null && site.Location != target.Location)
            return false;
        // A rejoin is optional even if the opening is unavailable at run
        // time. Keep a direct, unconditional ending in the changed history.
        return site.Actions.Any(a => a.HistoryReturn == null && a.To is {} end && scenes[end].Ending &&
                scenes[end].HistoryScope == site.HistoryScope && a.Requires.Count == 0 && PlainTransition(a)) &&
            ForwardRoute(scenes,origin,target) && ForwardRoute(scenes,scenes[to],site);
    }

    // The bridge cannot award missed knowledge, handoffs or trigger a
    // conditional substitute destination. It may close the private objective.
    private static bool PlainTransition(StoryAction action) =>
        !action.IsIncidental && action.Forbids.Count == 0 && action.Add.Count == 0 && action.Remove.Count == 0 &&
        action.SituationRequires.Count == 0 && action.SituationChanges.Count == 0 && action.ArcRequires.Count == 0 &&
        action.ArcChanges.All(c => c.Status is "resolved" or "abandoned") &&
        action.VisitsFixtures.Count == 0 && action.WitnessSummary == null && action.EmotionalEffect == null &&
        action.Pursuit == null && action.Timing == null && action.Inspection == null && action.Discretion == null &&
        action.Held == null && action.Handoff == null && action.Object == null && action.Exchange == null &&
        action.Message == null && action.MessageRequires == null && action.Carrier == null && action.Account == null &&
        action.Team == null && action.TeamRequires == null && action.BeliefRequires == null &&
        action.Participation == null && action.ParticipationRequires == null &&
        action.AfterInterior == null && action.AfterReaction == null && action.ExchangeRequires==null && action.CapabilityRule==null &&
        action.KnowledgeRequires == null && action.PerspectiveRequires == null && action.Method == null &&
        action.Document == null && action.DisclosureRequires == null && action.Motives == null &&
        action.Forecast == null && action.Episode == null;

    private static bool ForwardRoute(IReadOnlyDictionary<string,Scene> scenes,Scene start,Scene target)
    {
        var queue = new Queue<Scene>();
        var seen = new HashSet<string>(StringComparer.Ordinal) { start.Id };
        queue.Enqueue(start);
        while (queue.TryDequeue(out var here))
        {
            if (here.Id == target.Id) return true;
            foreach (var action in here.Actions)
            {
                if (action.To is not {} id || action.HistoryReturn != null) continue;
                var next = scenes[id];
                if (next.ViewpointId != start.ViewpointId || next.HistoryScope != start.HistoryScope ||
                    next.Chapter < here.Chapter || next.Chapter > target.Chapter || next.ReplyReturn != null ||
                    !seen.Add(id)) continue;
                queue.Enqueue(next);
            }
        }
        return false;
    }
}
