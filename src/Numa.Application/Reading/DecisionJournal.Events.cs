using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class DecisionJournal
{
    private void RelationshipEvents(EvidenceWindow result, Dictionary<int,RecordedTurn> decisions)
    {
        if (book.FormatVersion < BookEdition.ThematicDevelopmentFormat || book.Responses == null) return;
        var state = save.State;
        var responses = book.Responses.Where(r => r.DevelopmentPlan != null).ToDictionary(r => r.Id);
        if (responses.Count == 0) return;
        var recalls = state.Turns.Skip(result.First - 1).Take(result.Last - result.First + 1)
            .Where(t => t.OfferRevision != null).ToLookup(t => t.OfferRevision!.Value);
        var memories = state.CharacterMemories;
        var (start, end) = RevisionRange(memories, m => m.Revision, result.First, result.Last);
        if (end - start > Horizon) return;
        var observed = memories.Skip(start).Take(end - start)
            .Where(m => m.Kind == "event-observation").ToLookup(m => (m.EventId,m.Revision));
        foreach (var occurrence in state.Events.TakeLast(Horizon))
        {
            if (occurrence is not { Outcome:EventOutcome.Applied, EarlierResponse:int earlier, ResolvedRevision:int n } ||
                n > result.Last || !decisions.TryGetValue(earlier,out var reply) ||
                !book.EventsById.TryGetValue(occurrence.RuleId,out var rule) ||
                rule.Initiative?.Relationship is not { } move || !responses.TryGetValue(move.ResponseId,out var response) ||
                reply.Turn.Response?.ResponseId != response.Id || !response.Effect.Matches(reply.Turn) ||
                !Shows(reply, response.Passage) || !Recorded(n,out var step) || !SameRoute(reply,step) ||
                step.Origin.Id != rule.SiteSceneId || step.Destination.Id != step.Origin.Id ||
                !observed[(rule.Id,n)].Any(m => ObservedDiscovery(rule,occurrence,step,m))) continue;
            var words = rule.Discoveries[0].Text;
            result.Points.TryAdd(n,new(step.Origin.Chapter,words.Length <= 160 ? words : "A later encounter"));
            result.Join(earlier,n,Basis.Initiative);
            foreach (var turn in recalls[n])
            {
                var path = response.DevelopmentPlan!.Outcome(move);
                if (book.ResponseIndex?.MatchesMove(turn, n, rule.Id)!=true || turn.Label != path.Recall.Label ||
                    !Recorded(turn.Revision,out var later) || !SameRoute(step,later) ||
                    later.After.Source != "authored" || !Shows(later,turn.Passage)) continue;
                result.Points[turn.Revision] = new(later.Origin.Chapter,turn.Label);
                result.Join(n,turn.Revision,Basis.Recollection);
            }
        }
    }

    private void VisibleEvents(EvidenceWindow result, Dictionary<int,RecordedTurn> decisions)
    {
        var state = save.State;
        var events = state.Events;
        var memories = state.CharacterMemories;
        int last = Math.Min(result.Last,state.Revision-1);
        if (events.Count == 0 || decisions.Count == 0 || last <= result.First ||
            save.Moments.Count != state.Revision+1) return;

        // Both logs append in revision order. A partial batch could hide a
        // second occurrence or witness, so omit an overfull window.
        var (start,end) = RevisionRange(events,e => e.CauseRevision,result.First,last);
        var (firstMemory,endMemory) = RevisionRange(memories,m => m.Revision,result.First,last);
        if (end-start > Horizon || endMemory-firstMemory > Horizon) return;

        var seen = new Dictionary<int,CharacterMemory?>();
        for (int i=firstMemory;i<endMemory;i++)
        {
            var memory = memories[i];
            int n = memory.Revision;
            if (memory.Kind != "event-observation" || n < result.First || n > last ||
                memory.CharacterId != save.Moments[n].ViewpointId || memory.SceneId != save.Moments[n].SceneId) continue;
            if (!seen.TryAdd(n,memory)) seen[n] = null;
        }
        if (seen.Count == 0) return;

        // A memory identifies the rule, not its occurrence. Two firings of
        // that rule on the same turn cannot identify a unique cause.
        var occurrence = new Dictionary<int,int>();
        for (int i=start;i<end;i++)
        {
            if (events[i] is { Outcome: EventOutcome.Applied, ResolvedRevision: int n } e &&
                seen.GetValueOrDefault(n)?.EventId == e.RuleId && !occurrence.TryAdd(n,i)) occurrence[n] = -1;
        }

        // A child needs its exact, publicly witnessed parent. Never join
        // around an invisible, ambiguous or clipped intermediate event.
        var sources = new Dictionary<int,RecordedTurn>();
        for (int i=start;i<end;i++)
        {
            var e = events[i];
            if (e.Outcome != EventOutcome.Applied || e.ResolvedRevision is not int n ||
                e.CauseRevision < result.First || n < e.CauseRevision || n > last ||
                e.Cycle != 0 || e.ContributingRevisions != null || e.ResolvedMinute != e.DueMinute ||
                e.DueMinute < save.Moments[n-1].Minute || e.DueMinute > save.Moments[n].Minute ||
                book.FormatVersion >= 25 && e.ResolutionOrder is not > 0 ||
                !book.EventsById.TryGetValue(e.RuleId,out var rule) || rule.Repetitions != 1 ||
                e.DueMinute != (rule.AtMinute is int at ? Math.Max(at,e.CauseMinute) :
                    Math.Min(int.MaxValue,(long)e.CauseMinute+rule.Delay))) continue;

            RecordedTurn source;
            if (e.ParentOccurrence is int parent)
            {
                if (parent >= i || !sources.TryGetValue(parent,out source)) continue;
                var previous = events[parent];
                if (rule.AfterEvent != previous.RuleId || e.CauseRevision != previous.ResolvedRevision ||
                    e.CauseMinute != previous.ResolvedMinute || e.CauseActor != book.EventsById[previous.RuleId].ActorId ||
                    e.ResolutionOrder <= previous.ResolutionOrder) continue;
            }
            else if (!decisions.TryGetValue(e.CauseRevision,out source) || rule.AfterEvent != null ||
                e.CauseActor != source.Origin.ViewpointId || e.CauseMinute != source.Turn.Minute ||
                rule.Trigger?.Matches(source.Turn) != true && !rule.AlsoTriggeredBy.Any(t => t.Matches(source.Turn))) continue;

            var site = book.FindScene(rule.SiteSceneId);
            if (site == null || site.HistoryScope != source.Origin.HistoryScope ||
                site.ViewpointId != source.Origin.ViewpointId) continue;
            if (!occurrence.TryGetValue(n,out var index) || index != i || seen[n] is not { } observation ||
                result.Points.ContainsKey(n) || !Recorded(n,out var step) || !SameRoute(source,step) ||
                ReadingContext.IsDecision(book,step.Origin,step.Before,step.After,step.Turn) ||
                step.After.Source != "authored" || step.After.Title != step.Turn.Label ||
                !ObservedDiscovery(rule,e,step,observation)) continue;

            var title = observation.Item.Length <= 160 && !observation.Item.Any(char.IsControl)
                ? observation.Item : "A consequence became visible";
            result.Points.Add(n,new(step.Destination.Chapter,title));
            result.Join(source.Number,n,Basis.Event);
            sources[i] = step;
        }
    }

    private static (int Start,int End) RevisionRange<T>(List<T> rows, Func<T,int> revision, int first, int last)
    {
        int Before(int turn)
        {
            int lo=0, hi=rows.Count;
            while (lo<hi)
            {
                int mid = lo+(hi-lo)/2;
                if (revision(rows[mid]) < turn) lo=mid+1;
                else hi=mid;
            }
            return lo;
        }
        return (Before(first),Before(last+1));
    }

    private bool ObservedDiscovery(StoryEventRule rule,StoryOccurrence occurrence,RecordedTurn step,CharacterMemory memory)
    {
        var scene = step.Destination;
        if (memory.Confidential || memory.SubjectId != scene.ViewpointId &&
            (memory.SubjectId != rule.ActorId || scene.Id != rule.SiteSceneId ||
                !rule.Witnesses.Contains(scene.ViewpointId) || memory.ObservedAt != occurrence.DueMinute) ||
            book.FormatVersion >= 25 && memory.ObservedAt == null ||
            memory.ObservedAt is int minute && minute != occurrence.DueMinute && minute != step.Turn.Minute) return false;
        var discovery = rule.Discoveries.Find(d => d.SceneId == scene.Id && d.Text == memory.Item);
        return discovery != null && discovery.Perceptible(scene,scene.ViewpointId) &&
            (discovery.Requires == null || discovery.Requires.All(step.After.Facts.Contains)) && Shows(step,discovery.Text);
    }
}
