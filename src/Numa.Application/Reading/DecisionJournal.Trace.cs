using Numa.Core;

namespace Numa.Web.Services;

public sealed record DecisionTrace(int SelectedTurn,IReadOnlyList<DecisionStep> Steps,bool Truncated);
public sealed record DecisionStep(int Turn,int Chapter,string Title,string Reason,int? FromTurn)
{
    public IReadOnlyList<DecisionCause> OtherCauses { get; init; } = [];
}
public sealed record DecisionCause(int Turn,string Reason);

public sealed partial class DecisionJournal
{
    // One bounded projection over the already loaded save. Keep navigable
    // titles and typed links only. It never contains an unplayed outcome.
    private const int Horizon = 4096;
    private const int StepLimit = 24;
    private EvidenceWindow? window;
    private enum Basis { Reply, Offer, Callback, Knowledge, Requirement, Blocker, Practice, Situation, Stage, Pursuit, Wearable, ArticleFocus, Reflection,
        Arrival, Event, Agreement, Withdrawal, StandingBoundary, Participation, Sequence, Pause, Resume, Honoured, Ignored, Recollection, Initiative,
        Imagining, Remembering, Acted, PhysicalTrace, Expectation, PublicAct, Suspicion, Association, Routine, Reassessment,
        Conversation, FollowThrough }
    private sealed record Link(int From,int To,Basis Basis);
    private sealed record Point(int Chapter,string Title);
    private sealed class EvidenceWindow(int start,int end)
    {
        internal readonly int First = start;
        internal readonly int Last = end;
        internal readonly Dictionary<int,Point> Points = [];
        internal readonly Dictionary<int,List<Link>> Parents = [];
        internal readonly Dictionary<int,List<Link>> Children = [];

        internal void Join(int from,int to,Basis basis)
        {
            if (from < First || to <= from || to > Last || !Points.ContainsKey(from) || !Points.ContainsKey(to)) return;
            if (!Parents.TryGetValue(to,out var earlier)) Parents.Add(to,earlier=[]);
            if (earlier.Any(edge => edge.From == from)) return;
            if (!Children.TryGetValue(from,out var later)) Children.Add(from,later=[]);
            var connection = new Link(from,to,basis);
            earlier.Add(connection);
            later.Add(connection);
        }
    }

    private EvidenceWindow Evidence(int turn)
    {
        var count = save.State.Revision;
        if (window == null || window.First > Math.Max(1,turn-Horizon/4) || window.Last < Math.Min(count,turn+Horizon/4))
        {
            int start = Math.Clamp(turn-Horizon/2,1,Math.Max(1,count-Horizon+1));
            window = BuildWindow(start,Math.Min(count,start+Horizon-1));
        }
        return window;
    }

    // Walk in both directions from the actual selected choice. A sibling
    // decision sharing the same cause is not a consequence of this choice.
    public DecisionTrace Trace(int turn)
    {
        if (turn < 1 || turn > save.State.Revision || save.State.Turns.Count != save.State.Revision ||
            save.EditionDigest != published.Digest || Transition(turn) is not { } focus ||
            !ReadingContext.IsDecision(book,focus.Origin,focus.Before,focus.After,focus.Turn))
            return new(turn,[],false);
        var links = Evidence(turn);
        if (!links.Points.ContainsKey(turn)) return new(turn,[],false);
        var selected = new HashSet<int> { turn };
        var route = new Dictionary<int,List<Link>>();
        bool truncated = links.First != 1 || links.Last != save.State.Revision;
        void Follow(bool backward)
        {
            var queue = new Queue<int>();
            var queued = new HashSet<int> { turn };
            queue.Enqueue(turn);
            var index = backward ? links.Parents : links.Children;
            while (queue.TryDequeue(out var here))
            {
                if (!index.TryGetValue(here,out var edges)) continue;
                foreach (var edge in edges)
                {
                    var next = backward ? edge.From : edge.To;
                    // A conditional arrival changes the passage. It does not
                    // establish the independent decision made on that turn.
                    if (backward && here != turn && edge.Basis == Basis.Arrival) continue;
                    if (!selected.Contains(next) && selected.Count == StepLimit) { truncated=true; continue; }
                    selected.Add(next);
                    if (!route.TryGetValue(edge.To,out var causes)) route.Add(edge.To,causes=[]);
                    causes.Add(edge);
                    if ((backward || edge.Basis != Basis.Arrival) && queued.Add(next)) queue.Enqueue(next);
                }
            }
        }
        Follow(true);
        Follow(false);
        var steps = selected.Order().Select(n =>
        {
            var point = links.Points[n];
            var causes = route.GetValueOrDefault(n);
            var prior = causes?.FirstOrDefault();
            return new DecisionStep(n,point.Chapter,point.Title,prior == null ?
                n == turn ? "Your decision" : "Earlier decision" : Explain(prior.Basis),prior?.From)
            {
                OtherCauses = causes is { Count: > 1 }
                    ? causes.Skip(1).Select(c => new DecisionCause(c.From,Explain(c.Basis))).ToArray() : []
            };
        }).ToArray();
        return new(turn,steps,truncated);
    }

    private static string Explain(Basis basis) => basis switch
    {
        Basis.Reply => "A character responded to your earlier choice.",
        Basis.Offer => "You took the opportunity that response opened.",
        Basis.Recollection => "The earlier reply came to mind here.",
        Basis.Imagining => "A private possibility became a silent rehearsal.",
        Basis.Remembering => "A detail witnessed earlier came back to mind.",
        Basis.Acted => "After thinking it through, you chose to act.",
        Basis.Expectation => "This encounter shaped what you expected.",
        Basis.Association => "This experience changed what the detail brought to mind.",
        Basis.Routine => "This occasion shaped your experience of the routine.",
        Basis.Reassessment => "You considered your earlier position again.",
        Basis.Conversation => "You continued the earlier exchange.",
        Basis.FollowThrough => "This action followed what was said earlier.",
        Basis.PublicAct => "You followed through on a private aim.",
        Basis.Suspicion => "You wondered how the earlier action came across.",
        Basis.PhysicalTrace => "You chose how to respond to a visible change.",
        Basis.Reflection => "This earlier decision changed how the later moment was remembered.",
        Basis.Callback => "This option became available because of the earlier decision.",
        Basis.Knowledge => "This decision used knowledge you gained earlier.",
        Basis.Requirement => "The earlier choice met a requirement for this action.",
        Basis.Blocker => "The earlier decision removed a restriction on this choice.",
        Basis.Practice => "That experience changed what you could do here.",
        Basis.Wearable => "This choice drew on what you remembered about the article.",
        Basis.ArticleFocus => "Where you directed your attention made this response possible.",
        Basis.Situation => "The earlier change met a condition for this decision.",
        Basis.Stage => "This decision required the stage you reached earlier.",
        Basis.Pursuit => "That earlier choice helped open this route.",
        Basis.Arrival => "The earlier choice changed the passage you reached.",
        Basis.Event => "You witnessed a later result of that action.",
        Basis.Initiative => "The other person acted on the earlier exchange.",
        Basis.Agreement => "The earlier agreement covered this one action.",
        Basis.Sequence => "This was the next stage both participants agreed to.",
        Basis.Pause => "Participation paused without changing the original time limit.",
        Basis.Resume => "Both participants confirmed that they wanted to resume.",
        Basis.Honoured => "The earlier boundary was respected.",
        Basis.Ignored => "The earlier boundary was ignored.",
        Basis.Withdrawal => "This decision withdrew the earlier agreement.",
        Basis.StandingBoundary => "The earlier refusal or withdrawal still stood.",
        Basis.Participation => "This choice depended on what happened in the earlier exchange.",
        _ => throw new ArgumentOutOfRangeException(nameof(basis))
    };

    private static bool SameRoute(RecordedTurn from,RecordedTurn to) =>
        from.Number < to.Number && from.Origin.ViewpointId == to.Origin.ViewpointId &&
        from.Origin.HistoryScope == to.Origin.HistoryScope && from.Origin.Chapter <= to.Origin.Chapter &&
        from.Turn.Minute <= to.Before.Minute;

    private static bool Shows(RecordedTurn step,string words)
    {
        var text = step.After.JournalText;
        int length = step.After.Narration is { } narration ? Math.Min(narration.PrefixLength,text.Length) : text.Length;
        return length > 0 && words.Length > 0 && text.AsSpan(0,length).Contains(words,StringComparison.Ordinal);
    }

    private bool Recorded(int n,out RecordedTurn step)
    {
        step = default;
        if (Transition(n) is not { } record || record.Number != n ||
            record.Origin.ViewpointId == "source-narrator" || record.Before.ViewpointId != record.Origin.ViewpointId ||
            record.Origin.HistoryScope != record.Destination.HistoryScope ||
            record.Origin.Interventions.Count != 0 || record.Destination.Interventions.Count != 0 ||
            record.Before.Detour != null || record.After.Detour != null || record.After.Sequence != null ||
            record.Turn.Minute != record.After.Minute || record.Turn.Minute < record.Before.Minute ||
            record.Turn.Audit is { } audit && audit.Actor != record.Origin.ViewpointId ||
            ActionTiming.WasInterrupted(record.Turn)) return false;
        step = record;
        return true;
    }

    private EvidenceWindow BuildWindow(int first,int last)
    {
        var result = new EvidenceWindow(first,last);
        var decisions = new Dictionary<int,RecordedTurn>();
        var facts = new Dictionary<string,(RecordedTurn Step,StoryChange Change)>(StringComparer.Ordinal);
        var history = new HistoryGates(save.State,first,last);
        var responses = (book.Responses ?? []).ToDictionary(r => r.Id,StringComparer.Ordinal);
        var participation=new Dictionary<(string,string?,ParticipationScope),RecordedTurn>();
        var exchanges=save.State.SocialHistory.TakeLast(4096).Where(c=>c.Revision>=first && c.Revision<=last &&
            (c.Exchange!=null || c.SummonsFor!=null || c.ReminderFor!=null)).ToLookup(c=>c.Revision);
        for (int n=first;n<=last;n++)
        {
            var turn = save.State.Turns[n-1];
            if (Recorded(n,out var step))
            {
                var action = RecordedTurn.AuthoredAction(book,step.Origin,turn.ActionId);
                foreach (var exchange in exchanges[n])
                {
                    if (exchange.Detail==null || !Shows(step,exchange.Detail) ||
                        exchange.SubjectId!=step.Destination.ViewpointId || exchange.SceneId!=step.Destination.Id) continue;
                    if (exchange.Exchange is {} heard && heard.Verified(book,save.State,exchange))
                    {
                        result.Points[n]=new(step.Origin.Chapter,turn.Label);
                        if (heard.Previous is int previousTurn)
                            result.Join(previousTurn,n,Basis.Conversation);
                    }
                    if (exchange.ReminderFor is int earlier && earlier<n && ExchangeReceipt.Received(save.State,exchange) &&
                        exchanges[earlier].Any(c=>c.ActorId==exchange.ActorId && c.SubjectId==exchange.SubjectId &&
                            c.Exchange is {Intention:"revisit" or "reassert"} intent && intent.Verified(book,save.State,c)))
                    {
                        result.Points[n]=new(step.Destination.Chapter,turn.Label);
                        result.Join(earlier,n,Basis.Initiative);
                    }
                    if (exchange.SummonsFor is int sourceTurn && exchanges[sourceTurn].Any(c=>
                        c.ActorId==exchange.ActorId && c.SubjectId==exchange.SubjectId &&
                        c.Exchange is {Pursuit:"pending"} plan && plan.Verified(book,save.State,c)))
                    {
                        result.Points[n]=new(step.Destination.Chapter,turn.Label);
                        result.Join(sourceTurn,n,Basis.FollowThrough);
                    }
                }
                if (action==null && InteriorNote.For(published,save,n) is {} note)
                {
                    result.Points[n]=new(step.Origin.Chapter,turn.Label);
                    if (note.EarlierTurn is int source)
                    {
                        if (note.PublicTurn is int acted)
                        {
                            if (decisions.TryGetValue(acted,out var outward) && SameRoute(outward,step) &&
                                note.PublicCue is {} cue && Shows(outward,cue))
                            {
                                result.Join(source,acted,Basis.PublicAct);
                                result.Join(acted,n,Basis.Suspicion);
                            }
                        }
                        else if (note.ResponseToDetail!=null)
                        {
                            if (decisions.TryGetValue(source,out var previous) && SameRoute(previous,step) &&
                                note.WitnessedDetail is {} trigger && Shows(previous,trigger))
                                result.Join(source,n,Basis.Association);
                        }
                        else result.Join(source,n,note.WitnessedDetail==null ? Basis.Imagining : Basis.Remembering);
                    }
                    if (note.Expectation is {} review)
                        foreach (var evidence in review.Experiences)
                            result.Join(evidence.Revision,n,Basis.Expectation);
                    if (note.Adaptation is {} development)
                    {
                        foreach (var occasion in development.Review.Experiences)
                            if (decisions.TryGetValue(occasion.Revision,out var priorAct) &&
                                SameRoute(priorAct,step) && Shows(priorAct,occasion.Cue))
                                result.Join(occasion.Revision,n,Basis.Routine);
                        if (development.PreviousTurn is int priorPosition)
                            result.Join(priorPosition,n,Basis.Reassessment);
                    }
                }
                if (action==null && turn.OfferRevision is int reply && decisions.TryGetValue(reply,out var earlierReply) &&
                    SameRoute(earlierReply,step) && earlierReply.Turn.Response?.ResponseId is {} responseId &&
                    responses.TryGetValue(responseId,out var recalled) && recalled.Effect.Matches(earlierReply.Turn) &&
                    ResponseIndex.MatchesRecall(recalled,turn,reply) && step.After.Source=="authored" &&
                    step.After.Title==turn.Label && Shows(step,turn.Passage) && Shows(earlierReply,recalled.Passage))
                {
                    result.Points[n]=new(step.Origin.Chapter,turn.Label);
                    result.Join(reply,n,Basis.Recollection);
                }
                if (action != null && !RecordedTurn.IsControl(action) && turn.Label == action.Label &&
                    step.After.Title == turn.Label && step.After.Source == "authored")
                {
                    result.Points[n] = new(step.Origin.Chapter,step.After.Title);
                    decisions.Add(n,step);
                    if (action.ExchangeRequires?.Cause(book,step.Origin,save.State,n-1) is int priorExchange)
                        result.Join(priorExchange,n,Basis.FollowThrough);
                    if (action.AfterInterior is {} sourceScene &&
                        turn.Interior is {Kind:"acted",EarlierRevision:int thought} inner &&
                        inner.Owner==step.Origin.ViewpointId && thought<n && thought>=first &&
                        save.State.Turns[thought-1].FromSceneId==sourceScene &&
                        InteriorNote.For(published,save,thought)!=null) result.Join(thought,n,Basis.Acted);
                    if (action.AfterReaction is {} eventId &&
                        IndependentReaction.Trace(book,step.Origin,save.State,eventId,n-1) is {} trace &&
                        decisions.TryGetValue(trace.Revision,out var sighting) && SameRoute(sighting,step) &&
                        Shows(sighting,trace.Item)) result.Join(trace.Revision,n,Basis.PhysicalTrace);
                    if (step.Origin.Direction?.Return is {} change && change.ActionId==action.Id &&
                        turn.Passage.StartsWith(action.Passage+"\n\n"+change.Reflection,StringComparison.Ordinal) &&
                        Shows(step,change.Reflection) && decisions.Values.LastOrDefault(d=>d.Number<n &&
                            change.Earlier.Matches(d.Turn) && SameRoute(d,step)) is {} remembered)
                        result.Join(remembered.Number,n,Basis.Reflection);
                    if (turn.Wear?.EarlierRevision is int encounter && decisions.TryGetValue(encounter,out var witness) &&
                        SameRoute(witness,step) && step.Origin.World?.Body?.Demands.FirstOrDefault(d=>d.ActionId==action.Id)?.Wear is { Recall:{ } occasion } wear &&
                        witness.Turn.Wear?.Encounter == occasion && step.Origin.WearSources?.GetValueOrDefault(occasion) is { } sourceArticle &&
                        step.Origin.World?.Body?.Wardrobe?.FirstOrDefault(w=>w.Key==wear.Key) is {} article &&
                        article.Reminders?.FirstOrDefault(r=>r.Encounter==occasion) is {} reminder &&
                        Wardrobe.Related(step.Origin,article,sourceArticle,reminder.Scope) && sourceArticle.Trigger.Matches(witness.Turn) &&
                        Shows(witness,sourceArticle.Encounter.Evidence))
                    {
                        if (turn.Wear.AttentionRevision is int focusNumber && focusNumber<n &&
                            decisions.TryGetValue(focusNumber,out var directed) && SameRoute(directed,step) &&
                            Wardrobe.DirectedChoice(step.Origin,article,reminder,encounter,directed.Turn,out var anchor) &&
                            Shows(directed,anchor!))
                            result.Join(focusNumber,n,Basis.ArticleFocus);
                        result.Join(encounter,n,Basis.Wearable);
                        if (turn.Wear.PrecedingRevision is int priorNumber && priorNumber<encounter &&
                            decisions.TryGetValue(priorNumber,out var previousContact) && SameRoute(previousContact,witness) &&
                            previousContact.Turn.Wear?.Encounter is {} earlierKey &&
                            step.Origin.WearSources?.GetValueOrDefault(earlierKey) is {} priorArticle &&
                            Wardrobe.Related(step.Origin,article,priorArticle,reminder.Scope) && priorArticle.Trigger.Matches(previousContact.Turn) &&
                            reminder.Associations?
                                .Any(a=>a.Key==wear.AssociationKey && a.EarlierEncounter==earlierKey)==true &&
                            Shows(previousContact,priorArticle.Encounter.Evidence))
                            result.Join(priorNumber,n,Basis.Wearable);
                    }
                    if (action.ParticipationRequires is {} requirement &&
                        participation.TryGetValue((step.Origin.ViewpointId,step.Origin.HistoryScope,requirement.Scope),out var earlier) &&
                        SameRoute(earlier,step) && earlier.Turn.Participation is {} receipt &&
                        receipt.Matches(requirement) && action.Participation?.Kind is not ("honoured" or "ignored"))
                        result.Join(earlier.Number,n,Basis.Participation);
                    if (action.Participation is {} decision && turn.Participation is {} observed &&
                        observed.ViewpointId==step.Origin.ViewpointId && observed.Scope==decision.Scope &&
                        observed.Kind==decision.Kind && Shows(step,decision.Evidence) &&
                        (decision.PartnerEvidence==null || Shows(step,decision.PartnerEvidence)))
                    {
                        var key=(observed.ViewpointId,step.Origin.HistoryScope,observed.Scope);
                        if (participation.TryGetValue(key,out var lastSeen) && SameRoute(lastSeen,step) &&
                            lastSeen.Turn.Participation is {} priorDecision)
                        {
                            if (priorDecision.Progress != null && lastSeen.Number==n-1 &&
                                observed.AgreementRevision==(priorDecision.AgreementRevision ?? lastSeen.Number) &&
                                lastSeen.Origin.Id==step.Origin.Id)
                                result.Join(lastSeen.Number,n,observed.Kind switch
                                {
                                    "withdrawn" => Basis.Withdrawal, "suspended" => Basis.Pause,
                                    "resumed" => Basis.Resume, _ => Basis.Sequence
                                });
                            else if (priorDecision.Kind=="agreed" && lastSeen.Number==n-1 &&
                                observed.AgreementRevision==lastSeen.Number && lastSeen.Origin.Id==step.Origin.Id)
                                result.Join(lastSeen.Number,n,observed.Kind=="withdrawn" ? Basis.Withdrawal : Basis.Agreement);
                            else if (observed.Kind=="checked-in" && priorDecision.Kind is "voluntary" or "withdrawn" or
                                "refused" or "honoured" or "ignored" or "pressured" or "imposed")
                                result.Join(lastSeen.Number,n,Basis.Participation);
                            else if (observed.Kind is "imposed" or "pressured" or "honoured" or "ignored" && observed.Boundary!=null &&
                                observed.Boundary==priorDecision.Boundary && observed.SetBy==priorDecision.SetBy)
                                result.Join(lastSeen.Number,n,observed.Kind switch
                                {
                                    "honoured" => Basis.Honoured, "ignored" => Basis.Ignored, _ => Basis.StandingBoundary
                                });
                        }
                        participation[key]=step;
                    }
                    if (turn.Response is { ResponseId: { } response,CauseRevision:int source } &&
                        responses.TryGetValue(response,out var answer) && answer.Effect.Matches(turn) &&
                        answer.SubjectId == step.Origin.ViewpointId && decisions.TryGetValue(source,out var trigger) &&
                        SameRoute(trigger,step) && answer.Cause.Matches(trigger.Turn) &&
                        trigger.Turn.Response?.Witnesses.Contains(answer.ActorId) == true &&
                        (answer.WitnessId==null || trigger.Turn.Response.Witnesses.Contains(answer.WitnessId)) &&
                        turn.Passage.EndsWith("\n\n"+answer.Passage,StringComparison.Ordinal) && Shows(step,turn.Passage))
                        result.Join(source,n,Basis.Reply);
                    if (turn.OfferRevision is int offer && decisions.TryGetValue(offer,out var previous) &&
                        SameRoute(previous,step) && previous.Turn.Response?.ResponseId is { } id &&
                        responses.TryGetValue(id,out var rule) && rule.SubjectId == step.Origin.ViewpointId &&
                        rule.Opportunity?.Matches(turn) == true && rule.Effect.Matches(previous.Turn) &&
                        previous.Turn.Passage.EndsWith("\n\n"+rule.Passage,StringComparison.Ordinal) &&
                        Shows(previous,previous.Turn.Passage))
                        result.Join(offer,n,Basis.Offer);
                    if (action.Requires is [var requiredChoice] && action.Remove.Contains(requiredChoice) &&
                        Consumed(step,requiredChoice,out var parent)) result.Join(parent,n,Basis.Callback);
                    foreach (var fact in action.Requires)
                        if (Established(step,fact,out var cause))
                            result.Join(cause,n,book.FactsById[fact].Kind == "knowledge" ? Basis.Knowledge : Basis.Requirement);
                    foreach (var fact in action.Forbids)
                        if (Cleared(step,fact,out var cause)) result.Join(cause,n,Basis.Blocker);
                    history.Link(book,result,decisions,step,action);
                }
                // A revised arrival is an effect, never evidence that a
                // passive continuation itself caused a later decision.
                if (step.Origin.Id != step.Destination.Id && step.After.ArrivalIndex is int pos && n < save.State.Revision &&
                    pos >= 0 && pos < step.Destination.Arrivals.Count &&
                    step.Destination.Arrivals[pos] is { Held:null, Requires:[var required] } arrival &&
                    step.After.Source == "authored" && arrival.Passage != step.Destination.Passage &&
                    step.After.Facts.Contains(required) && Shows(step,arrival.Passage) &&
                    Established(step,required,out var entry))
                {
                    result.Points.TryAdd(n,new(step.Destination.Chapter,step.After.Title));
                    result.Join(entry,n,Basis.Arrival);
                }
            }
            // Invalidate on any later change, including an unseen one.
            if (turn.Audit != null)
                foreach (var change in turn.Audit.Changes.Where(c => c.Kind == "fact"))
                {
                    if (decisions.TryGetValue(n,out var decision)) facts[change.Subject]=(decision,change);
                    else facts.Remove(change.Subject);
                }
            history.Advance(n);
        }
        VisibleEvents(result,decisions);
        RelationshipEvents(result,decisions);
        return result;

        // Only the two public decisions are disclosed. A general private
        // flag, including one set by a world event, is never a receipt.
        bool Consumed(RecordedTurn now,string key,out int cause)
        {
            cause = 0;
            if (!facts.TryGetValue(key,out var item) || !SameRoute(item.Step,now) ||
                !book.FactsById.TryGetValue(key,out var fact) ||
                fact is not { Kind:"decision",ReaderVisible:false,KnownTo:[var actor] } ||
                actor != now.Origin.ViewpointId || item.Step.Turn.Audit?.Actor != actor ||
                item.Change.Effect != "established" || item.Change.CauseRevision != item.Step.Number ||
                item.Step.Before.Facts.Contains(key) || !item.Step.After.Facts.Contains(key) ||
                !now.Before.Facts.Contains(key) || now.After.Facts.Contains(key) ||
                now.Turn.Audit?.Changes.Any(c => c.Kind == "fact" && c.Subject == key &&
                    c.Effect == "cleared" && c.CauseRevision == now.Number) != true ||
                !item.Step.Origin.Actions.Any(a => a.Id == item.Step.Turn.ActionId && a.Add.Contains(key))) return false;
            cause = item.Step.Number;
            return true;
        }

        bool Established(RecordedTurn now,string key,out int cause)
        {
            cause = 0;
            if (!facts.TryGetValue(key,out var item) || !SameRoute(item.Step,now) ||
                !book.FactsById.TryGetValue(key,out var fact) || fact.Kind is not ("knowledge" or "event" or "item" or "condition") ||
                !FactVisibility.ForViewpoint(fact,now.Origin) || !now.Before.Facts.Contains(key) ||
                !item.Step.After.Facts.Contains(key) || item.Step.Before.Facts.Contains(key) ||
                ReadingConnections.EstablishingAction(book,now.Origin,item.Step.Turn,item.Change) == null) return false;
            cause = item.Step.Number;
            return true;
        }

        bool Cleared(RecordedTurn now,string key,out int cause)
        {
            cause = 0;
            if (!facts.TryGetValue(key,out var item) || !SameRoute(item.Step,now) ||
                !book.FactsById.TryGetValue(key,out var fact) || !FactVisibility.ForViewpoint(fact,now.Origin) ||
                item.Change.Effect != "cleared" || item.Change.CauseRevision != item.Step.Number ||
                !item.Change.KnownTo.Contains(now.Origin.ViewpointId) || !item.Step.Before.Facts.Contains(key) ||
                item.Step.After.Facts.Contains(key) || now.Before.Facts.Contains(key) ||
                !item.Step.Origin.Actions.Any(a => a.Id == item.Step.Turn.ActionId && a.Remove.Contains(key))) return false;
            cause = item.Step.Number;
            return true;
        }
    }
}
