using Numa.Core;

namespace Numa.BookStudio;

// No prose, private assessments, action IDs or person IDs enter the aggregate.
public sealed record HistoryFutureCoverage(int Version,int Proposed,int Reached,int Verified,
    int Rejoined,int AlternateEndings,int Preserved,int Replaced,int Reactions);

internal sealed partial class AgencyPlaytest
{
    internal IEnumerable<Reading> HistoryVisits(Scene target,CancellationToken token) => Visits(target,token);
}

internal sealed partial class HistoryPlaytest
{
    // Reject a proposed addition that cannot be exercised from a real opening.
    // The full edition report uses the same checks from its baseline visits.
    internal static bool VerifiedFuture(StoryPackage package,AlternativeHistory path,CancellationToken token=default,
        string? expectedReturnId=null)
    {
        token.ThrowIfCancellationRequested();
        if (path.Future == null || package.Book.FormatVersion < BookEdition.FutureFormat) return false;
        string topic=EditionCompiler.HistoryKey(path);
        var origins=package.Book.Scenes.Where(s => s.HistoryScope == null && s.ViewpointId == path.Viewpoint &&
            s.Chapter == path.Chapter && s.Actions.Any(a => a.Topic == topic && a.To != null &&
                package.Book.FindScene(a.To)?.HistoryScope == topic)).Take(2).ToArray();
        if (origins is not [var site]) return false;
        foreach (var before in new AgencyPlaytest(package).HistoryVisits(site,token))
        {
            if (Check(package.Book,before,topic,path,token,expectedReturnId)) return true;
        }
        return false;
    }

    private sealed class FutureTrial(BookEdition book,AlternativeHistory path,HistoryFuture future,string topic,
        Reading origin,StoryAction commit,CancellationToken token,Outcomes? outcomes)
    {
        private readonly StoryTrigger entry = new(origin.SceneId,commit.Id);
        private readonly string? eventId = future.Reaction != null ? HistoryReactions.EventId(path) : null;
        private readonly string? contactId = future.Reaction != null ? HistoryReactions.ContactId(path) : null;
        private readonly HashSet<string> prevented = book.EventRules
            .Where(r => r.ResetBy.Contains(new(origin.SceneId,commit.Id)) || r.Forbids.Any(commit.Add.Contains))
            .Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        private string? target;
        private string? sourceEnding;
        private readonly List<(string Scene,StoryAction Move)> remainder=[];
        internal string? EndId { get; private set; }
        internal string? PursuitEndId { get; private set; }

        internal bool Original(Reading control,Reading withdrawn,string? expectedReturnId)
        {
            if (book.FormatVersion < BookEdition.FutureFormat || !AlternativeHistories.KnownFuture(future) ||
                future.Encounters.Count is <1 or >AlternativeHistories.FutureLimit ||
                commit.Add.Count == 0 || origin.Facts.Any(commit.Add.Contains) ||
                future.Return == null && expectedReturnId != null ||
                control.SceneId != withdrawn.SceneId ||
                control.Turns[^1].ActionId != withdrawn.Turns[^1].ActionId) return false;
            var source = new Dictionary<int,List<Scene>>();
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var prior = path.Chapter;
            // Keep the control independent of the changed history. In particular
            // never transplant facts, social records or events from this walk.
            for (int step=0;step<AlternativeHistories.ChapterLimit+AlternativeHistories.SuffixLimit;step++)
            {
                token.ThrowIfCancellationRequested();
                if (control.SceneId != withdrawn.SceneId || book.FindScene(control.SceneId) is not {} scene ||
                    scene.ViewpointId != path.Viewpoint || scene.HistoryScope != null || scene.Chapter < prior ||
                    !visited.Add(scene.Id) || !Unchanged(control) || !Unchanged(withdrawn)) return false;
                prior=scene.Chapter;
                if (scene.Ending)
                {
                    sourceEnding=scene.Passage;
                    break;
                }
                if (!source.TryGetValue(scene.Chapter,out var chapters)) source.Add(scene.Chapter,chapters=[]);
                chapters.Add(scene);
                if (target==null && future.Return is {} back && scene.Chapter == back.Chapter &&
                    (expectedReturnId == null || scene.Id == expectedReturnId) &&
                    scene.Passage.Contains(back.Evidence.Quote,StringComparison.Ordinal))
                    target=scene.Id;
                if (target==null && step>=AlternativeHistories.ChapterLimit ||
                    remainder.Count>=AlternativeHistories.SuffixLimit) return false;
                var actions=StoryEngine.Available(book,control);
                var onward=actions.Where(a => a.To != null && a.To != scene.Id &&
                        book.FindScene(a.To) is { HistoryScope:null } destination && destination.ViewpointId == path.Viewpoint)
                    .OrderByDescending(ReadingControls.Continue).FirstOrDefault();
                if (onward == null || !StoryEngine.Available(book,withdrawn).Any(a => a.Id == onward.Id &&
                    a.Label == onward.Label && a.To == onward.To)) return false;
                if (target!=null) remainder.Add((scene.Id,onward));
                control=StoryEngine.Apply(book,control,onward.Id);
                withdrawn=StoryEngine.Apply(book,withdrawn,onward.Id);
            }
            if (!source.ContainsKey(path.LaterChapter) || sourceEnding==null ||
                future.Return!=null && (target==null || remainder.Count==0)) return false;
            int chapter=path.LaterChapter;
            foreach (var item in future.Encounters)
            {
                if (item.Chapter <= chapter || !source.TryGetValue(item.Chapter,out var sites)) return false;
                chapter=item.Chapter;
                if (item.Treatment == "preserve")
                {
                    if (item.PursuedPassage != null || !item.Passage.Contains(item.Evidence.Quote,StringComparison.Ordinal) ||
                        !sites.Any(s=>s.Passage == item.Passage && s.Title == item.Title))
                        return false;
                }
                else if (item.Treatment != "replace" || string.IsNullOrWhiteSpace(item.PursuedPassage) ||
                    item.PursuedPassage == item.Passage || sites.Any(s => s.Passage == item.Passage ||
                        s.Passage == item.PursuedPassage)) return false;
            }
            return true;

            bool Unchanged(Reading state) => !state.Facts.Any(commit.Add.Contains) && NoContact(state);
        }

        private bool NoContact(Reading state) => eventId == null ||
            !state.Events.Any(e=>e.RuleId == eventId) &&
            !state.CharacterMemories.Any(m=>m.TriggerActionId == contactId || m.EventId == eventId);

        private bool InHistory(Reading state)
        {
            if (book.FindScene(state.SceneId)?.HistoryScope != topic || !commit.Add.All(state.Facts.Contains)) return false;
            return !state.Events.Any(e => prevented.Contains(e.RuleId) &&
                e.Outcome is EventOutcome.Applied or EventOutcome.Pending or EventOutcome.Counting);
        }

        internal bool Committed(Reading state,out Reading? observed)
        {
            observed=null;
            if (!InHistory(state) || !NoContact(state) || state.Turns[^1].ActionId != entry.ActionId ||
                state.Turns[^1].FromSceneId != entry.SceneId || state.Turns[^1].Passage != path.Story.Commit.Passage)
                return false;
            if (future.Reaction is not {} response) return true;
            var contact=HistoryReactions.ContactId(path);
            var wait=HistoryReactions.WaitId(path);
            var id=HistoryReactions.EventId(path);
            var choices=StoryEngine.Available(book,state);
            if (choices.Any(c=>c.Id == wait) ||
                choices.FirstOrDefault(c=>c.Id == contact && c.Label == response.Contact.Label) is not {} action ||
                Advance(state,action,response.Contact,0) is not {} told || told.SceneId != state.SceneId ||
                !told.CharacterMemories.Any(m=>m.Revision == told.Revision && m.Kind == "emotional-encounter" &&
                    m.TriggerActionId == contact && m.CharacterId == response.ActorId && m.SubjectId == path.Viewpoint &&
                    m.Item == response.Knowledge && m.Emotion == response.Emotion) ||
                told.CharacterMemories.Any(m=>m.TriggerActionId == contact && m.CharacterId != response.ActorId &&
                    m.Item == response.Knowledge) ||
                !told.Events.Any(e=>e.RuleId == id && e.Outcome == EventOutcome.Pending &&
                    e.CauseRevision == told.Revision && e.DueMinute == told.Minute+1)) return false;
            var pending=StoryEngine.Available(book,told);
            if (pending.Any(c=>c.Id == contact) ||
                pending.FirstOrDefault(c=>c.Id == wait && c.Label == response.Wait.Label) is not {} watching ||
                Advance(told,watching,response.Wait,1) is not {} result ||
                !result.Events.Any(e=>e.RuleId == id && e.Outcome == EventOutcome.Applied &&
                    e.CauseRevision == told.Revision && e.ResolvedMinute == result.Minute) ||
                !result.CharacterMemories.Any(m=>m.EventId == id && m.Kind == "event-observation" &&
                    m.CharacterId == path.Viewpoint && m.Item == response.Behavior && m.Revision == result.Revision) ||
                StoryEngine.Available(book,result).Any(c=>c.Id == wait)) return false;
            observed=result;
            return true;
        }

        // Every step uses an eligible action on the actual state. Wording,
        // elapsed time, event outcomes and facts must survive serialization.
        private Reading? Advance(Reading state,StoryAction action,PreparedTurn move,int minutes) =>
            action.Label == move.Label && action.Aliases.SequenceEqual(move.Aliases)
                ? Advance(state,action,move.Passage,minutes) : null;

        private Reading? Advance(Reading state,StoryAction action,string passage,int minutes)
        {
            token.ThrowIfCancellationRequested();
            var allowed = StoryEngine.Available(book,state);
            if (action.Passage!=passage || !allowed.Any(c=>c.Id == action.Id) ||
                action.Aliases.Append(action.Label).Any(word=>StoryEngine.MatchAction(allowed,word)!=action.Id)) return null;
            var after=StoryEngine.Apply(book,state,action.Id);
            var saved=EditionPlaytest.Restore(after);
            var turn=StoryEngine.ResolvedTurn(book,state,action,saved);
            if (saved.Minute-state.Minute != minutes || saved.SceneId != (action.To ?? state.SceneId) ||
                turn.ActionId != action.Id || turn.Passage != passage || !saved.Facts.SequenceEqual(after.Facts) ||
                !saved.Events.Select(Receipt).SequenceEqual(after.Events.Select(Receipt))) return null;
            return saved;

            static (string,int,int,int,EventOutcome,int?,int?) Receipt(StoryOccurrence e) =>
                (e.RuleId,e.CauseRevision,e.CauseMinute,e.DueMinute,e.Outcome,e.ResolvedRevision,e.ResolvedMinute);
        }

        internal bool Follow(Reading state,StoryAction[] exits,bool pursued,bool reacted=false)
        {
            if (!InHistory(state) || NoContact(state) == reacted ||
                exits.Where(a=>a.Label == future.Continue.Label).ToArray() is not [var opening] ||
                !opening.Requires.Any(commit.Add.Contains) ||
                Advance(state,opening,future.Continue,0) is not {} next) return false;
            foreach (var (index,item) in future.Encounters.Index())
            {
                if (!InHistory(next) || book.FindScene(next.SceneId) is not {} scene || scene.Ending ||
                    scene.ViewpointId != path.Viewpoint || scene.Chapter != item.Chapter ||
                    scene.Title != item.Title || scene.Passage != item.Passage ||
                    SceneContinuity.Arrival(scene,next)?.Passage != (pursued ? item.PursuedPassage : null)) return false;
                if (index == 0) outcomes?.ReachedFutures.Add(topic);
                var available=StoryEngine.Available(book,next).Where(a=>a.Topic == topic).ToArray();
                if (index == future.Encounters.Count-1)
                    return item.Forward == null && Finish(next,scene,available,pursued);
                if (item.Forward is not {} forward || available is not [var move] ||
                    !move.Requires.Any(commit.Add.Contains) ||
                    Advance(next,move,forward,0) is not {} after) return false;
                next=after;
            }
            return false;
        }

        private bool Finish(Reading prior,Scene scene,StoryAction[] choices,bool pursued)
        {
            var ending=future.Ending;
            if (choices.Length != (future.Return == null ? 1 : 2)+(pursued && future.PursuitEnding!=null ? 1 : 0) ||
                choices.Where(a=>a.Label == ending.Label).ToArray() is not [var finish] ||
                Advance(prior,finish,ending.Outcome,0) is not {} closed || !InHistory(closed) ||
                book.FindScene(closed.SceneId) is not { Ending:true } end ||
                end.Chapter != scene.Chapter || end.ViewpointId != path.Viewpoint ||
                end.Title != ending.Title || end.Passage != ending.Passage ||
                sourceEnding == end.Passage || StoryEngine.Available(book,closed).Count != 0 ||
                closed.Progress.LastOrDefault(p=>p.Change.ArcId == topic)?.Change.Status != "resolved") return false;
            if (EndId != null && EndId != end.Id) return false;
            EndId=end.Id;
            if (future.PursuitEnding is {} earned)
            {
                var match=StoryEngine.ResolveCustom(book,prior,earned.Label);
                if (!pursued)
                {
                    if (match!=null || choices.Any(a=>a.Label==earned.Label)) return false;
                }
                else
                {
                    if (choices.Where(a=>a.Label==earned.Label).ToArray() is not [var choice] ||
                        match!=choice.Id || !choice.Requires.Any(commit.Add.Contains) ||
                        Advance(prior,choice,earned.Outcome,0) is not {} fulfilled || !InHistory(fulfilled) ||
                        book.FindScene(fulfilled.SceneId) is not { Ending:true } goal ||
                        goal.Chapter!=scene.Chapter || goal.ViewpointId!=path.Viewpoint || goal.Title!=earned.Title ||
                        goal.Passage!=earned.Passage || goal.Passage==end.Passage || goal.Passage==sourceEnding ||
                        StoryEngine.Available(book,fulfilled).Count!=0 ||
                        fulfilled.Progress.LastOrDefault(p=>p.Change.ArcId==topic)?.Change.Status!="resolved" ||
                        PursuitEndId!=null && PursuitEndId!=goal.Id) return false;
                    PursuitEndId=goal.Id;
                }
            }
            if (future.Return is not {} back) return true;
            if (choices.Where(a=>a.Label == back.Action.Label).ToArray() is not [var action] ||
                action.HistoryReturn is not {} guard ||
                guard.Commit != entry || !commit.Add.Contains(guard.CommitmentFact) || action.To != target ||
                Advance(prior,action,back.Action,0) is not {} returned || returned.SceneId != target ||
                !returned.Facts.Contains(guard.CommitmentFact) ||
                returned.Progress.LastOrDefault(p=>p.Change.ArcId == topic)?.Change.Status != "resolved" ||
                book.FindScene(returned.SceneId) is not { HistoryScope:null, Ending:false } original ||
                original.Chapter != back.Chapter || original.ViewpointId != path.Viewpoint ||
                original.Chapter <= scene.Chapter || SceneContinuity.Arrival(original,returned) != null ||
                !original.Passage.Contains(back.Evidence.Quote,StringComparison.Ordinal)) return false;
            // A legal first step can still strand the changed reading later.
            // Replay the control's actual decisions all the way to its ending.
            foreach (var (site,onward) in remainder)
            {
                token.ThrowIfCancellationRequested();
                if (returned.SceneId!=site || !StoryEngine.Available(book,returned).Any(a=>a.Id==onward.Id &&
                    a.Label==onward.Label && a.To==onward.To)) return false;
                returned=EditionPlaytest.Restore(StoryEngine.Apply(book,returned,onward.Id));
                if (returned.SceneId!=onward.To || returned.Turns[^1].ActionId!=onward.Id ||
                    !returned.Facts.Contains(guard.CommitmentFact) ||
                    returned.Events.Any(e=>prevented.Contains(e.RuleId) &&
                        e.Outcome is EventOutcome.Applied or EventOutcome.Pending or EventOutcome.Counting) ||
                    book.FindScene(returned.SceneId) is not { HistoryScope:null } siteAfter ||
                    SceneContinuity.Arrival(siteAfter,returned)!=null) return false;
            }
            return book.FindScene(returned.SceneId) is { Ending:true } finishSite && finishSite.Passage==sourceEnding;
        }
    }
}
