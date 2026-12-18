namespace Numa.Core;

public static partial class ReaderIntentions
{
    internal static WatchCondition[] Watches(Scene scene, Reading state, WatchCondition? until) =>
        state.Directives.Count == 0 && until == null ? [] :
        Pending(scene,state).Where(d => d.Watch != null && !Ready(state,d))
            .Select(d => d.Watch).Append(until).OfType<WatchCondition>().SelectMany(Signals).ToArray();

    // Advance between possible changes. A hidden checkpoint never ends a
    // wait. Only the single final transition is committed to the journal.
    internal static int NextCheck(BookEdition book,Scene scene,Reading state,int end,WatchCondition[] watches)
    {
        int next = CharacterReality.NextEncounter(scene,state,end);
        if (watches.Any(w => w.Kind == "weather"))
            next = (int)Math.Min(next, StoryTime.NextWeatherChange(book,scene,state));
        foreach (var e in state.Events)
            if (e.Outcome == EventOutcome.Pending && e.DueMinute > state.Minute) next = Math.Min(next,e.DueMinute);
        if (watches.Any(w => w.Kind is "reply" or "call" or "no-call" or "delivery"))
            foreach (var message in state.SocialHistory.AsEnumerable().Reverse().Where(s => s.Message != null)
                .Select(s => s.Message!).DistinctBy(m => m.Id))
                if (message.Recipient == scene.ViewpointId && message.DeliveryMinute is int due && due > state.Minute)
                    next = Math.Min(next,due);
        if (book.Schedules != null && watches.Any(w => w.Kind == "arrival"))
            foreach (var person in scene.Canonical.People)
                if (CharacterReality.InEncounter(scene,state,person.Id) && !CharacterReality.ActorPresent(scene,state,person.Id) &&
                    book.Schedules.NextFree(state,person.Id,scene,state.Minute+1,0,next) is int present)
                    next = Math.Min(next,present);
        return next;
    }

    private static bool Received(Reading before,Reading after,string actor,WatchCondition watch)
    {
        var updates = watch.SinceRevision is int revision
            ? after.SocialHistory.AsEnumerable().Reverse().TakeWhile(c => c.Revision > revision)
            : after.SocialHistory.Skip(before.SocialHistory.Count);
        foreach (var entry in updates)
        {
            if (entry.Message is not { } m || m.Recipient != actor || entry.ActorId != actor ||
                watch.Subject != null && watch.Kind != "no-call" && m.Sender != watch.Subject ||
                watch.Deadline != null && entry.Minute > watch.Deadline) continue;
            if (watch.Kind == "reply" ? m.IsReply && m.RecipientStatus == "delivered" :
                m.Channel == "phone" && m.RecipientStatus is "delivered" or "missed") return true;
        }
        return false;
    }

    private static bool Position(BookEdition book,Scene scene,Reading state,WatchCondition watch)
    {
        if (state.SceneId != scene.Id || !WorldRules.CanSense(scene,scene.ViewpointId,"sight")) return false;
        if (state.Turns.LastOrDefault() is { } turn && turn.FromSceneId == scene.Id &&
            scene.Actions.Concat(book.Rules.Where(r => r.AppliesTo(scene)).Select(r => r.Action))
                .FirstOrDefault(a => a.Id == turn.ActionId)?.Add.Any(id => state.Facts.Contains(id) &&
                    book.FixtureFacts.TryGetValue(id,out var fact) && scene.Fixtures.Contains(fact.Fixture!) &&
                    (" " + StoryEngine.MatchText(fact.Label) + " ").Contains(" " + watch.Subject + " ",StringComparison.Ordinal)) == true)
        {
            var label = StoryEngine.MatchText(turn.Label);
            if (watch.Kind == "open" && (label.EndsWith($" {watch.Subject} ajar",StringComparison.Ordinal) ||
                    label.EndsWith($" {watch.Subject} open",StringComparison.Ordinal)) ||
                watch.Kind == "closed" && (label.StartsWith("latch ",StringComparison.Ordinal) ||
                    label.StartsWith("close ",StringComparison.Ordinal)) && label.EndsWith(" " + watch.Subject,StringComparison.Ordinal))
                return true;
        }
        var expressions = watch.Kind == "open" ?
            new[] { "opens", "is open", "is ajar", "swings open", "stands open", "opened" } :
            new[] { "closes", "shuts", "is closed", "is shut", "swings shut", "closed" };
        var local = SceneContinuity.VisibleConditions(book,scene,state).Append(SceneContinuity.Passage(scene,state))
            .Concat(WorldRules.Observations(scene,state,"sight"))
            .Concat(state.CharacterMemories.Where(m => m.CharacterId == scene.ViewpointId && m.SceneId == scene.Id &&
                m.Revision == state.Revision && m.Kind == "event-observation").Select(m => m.Item));
        return local.Any(line => expressions.Any(phrase =>
            (" " + StoryEngine.MatchText(line) + " ").Contains($" {watch.Subject} {phrase} ",StringComparison.Ordinal)));
    }

    internal static bool Observed(BookEdition book, Scene scene,Reading before,Reading after,WatchCondition watch)
    {
        if (watch.Kind == "weather") return Worse(book,scene,before,after);
        if (watch.Kind is "delivery" or "funds" or "mention") return FutureObserved(book,scene,before,after,watch);
        if (watch.Kind == "refusal") return Refused(scene,before,after,watch.Subject!);
        if (watch.Kind is "reply" or "call") return Received(before,after,scene.ViewpointId,watch);
        if (watch.Kind == "no-call") return after.Minute >= watch.Deadline && !Received(before,after,scene.ViewpointId,watch);
        if (watch.Kind is "open" or "closed")
            return before.SceneId == after.SceneId && Position(book,scene,after,watch) && !Position(book,scene,before,watch);
        if (watch.Kind != "arrival" || before.SceneId != scene.Id || after.SceneId != scene.Id) return false;
        var entries = after.ExperienceHistory.Skip(before.ExperienceHistory.Count)
            .Where(e => e.SceneId == scene.Id && e.Kind == "encounter" && e.State == "enter").ToArray();
        if (entries.Any(e => e.Detail != null && (watch.Subject == null || watch.Subject == e.SubjectId &&
            !CharacterReality.Masked(scene,after,e.SubjectId!)))) return true;
        return book.Schedules != null && WorldRules.CanSense(scene,scene.ViewpointId,"sight") &&
            scene.At(after).People.Any(p => (watch.Subject == null || watch.Subject == p.Id && !p.Masked) &&
                !CharacterReality.ActorPresent(scene,before,p.Id) && entries.All(e => e.SubjectId != p.Id) &&
                Attention.Sightline(scene,p.Id,scene.ViewpointId));
    }

    private static string Notice(WatchCondition watch) => watch.Kind switch
    {
        "no-call" => "No call came through by the deadline. Reminder to " + watch.Subject + ".",
        "reply" => "A reply has arrived.",
        "call" => "A call has come through.",
        "weather" => "The weather has worsened.",
        "refusal" => "The request was refused.",
        "delivery" => "The delivery has arrived.",
        "mention" => "The subject came up again.",
        "funds" => "The observed balance now covers the cost.",
        "open" => $"The {watch.Subject} is open.",
        "closed" => $"The {watch.Subject} is closed.",
        _ => "Someone has arrived."
    };

    private static Reading Alert(BookEdition book, Scene scene, Reading state, string line)
    {
        if (!PassageSafety.Allows(book,scene,state,line) || StoryTime.Changes(scene,state).Contains(line)) return state;
        var entry = new ClockEntry(state.Revision,scene.ViewpointId,scene.Id,"watch",state.Minute,1,line,true);
        return state with { ClockHistory=[..state.ClockHistory,entry] };
    }

    internal static Reading Notify(BookEdition book,Scene scene,Reading before,Reading after)
    {
        after = ActivityProgress.Invalidate(book,scene,after);
        if (before.Directives.Count == 0 || !Available(scene,after)) return after;
        foreach (var order in Pending(scene,before))
        {
            if (order.Watch is not { } watch || Ready(after,order)) continue;
            var called = watch.Kind == "no-call" && Received(before,after,scene.ViewpointId,watch);
            bool expired = after.Minute >= watch.Deadline;
            var signal = called ? null : Signals(watch).FirstOrDefault(w => Observed(book,scene,before,after,w));
            bool met = signal != null;
            if (!called && !expired && !met) continue;
            bool offer = met && watch.Fallback != null;
            string followUp=offer && watch.Fallback!.Prospective &&
                Confirmable(scene,after,StoryEngine.Available(book,after),order)==null
                ? " Your follow-up is saved until it becomes available."
                : offer ? " A follow-up is ready for confirmation." : "";
            if (!called) after = Alert(book,scene,after,signal != null ? Notice(signal) + followUp :
                "The reminder period has ended.");
            after = after with { Directives=[..after.Directives,
                new(after.Revision,order.ActorId,offer ? "ready" : "fulfilled",order.Text) { Reference=order.Revision }] };
        }
        return after;
    }

    private static Reading FinishWatch(BookEdition book, Scene scene, Reading before, Reading after, WatchCondition condition) =>
        Signals(condition).FirstOrDefault(w => Observed(book,scene,before,after,w)) is { } found
            ? Alert(book,scene,after,Notice(found)) : after;

    internal static (StoryAction Action,Reading State) WaitUntil(BookEdition book,Scene scene,Reading before,
        int requested,bool french,WatchCondition? until = null)
    {
        int end = before.Minute + StoryTime.WaitDuration(book,scene,before,requested);
        var watches = Watches(scene,before,until);
        bool attend = book.FormatVersion >= 25 && (book.Discoveries[scene.Id].Any(d => d.Discovery.Interrupt) ||
            scene.World?.Reality?.Encounters.Any(e => e.Kind == "interrupt" && e.AfterMinutes != null) == true);
        var cursor = before;
        while (true)
        {
            int target = watches.Length == 0 && !attend ? end : NextCheck(book,scene,cursor,end,watches);
            if (target <= cursor.Minute) throw new InvalidOperationException("The next wait checkpoint must advance the clock.");
            var action = PhysicalItems.Idle(target-before.Minute,french);
            var next = StoryEngine.ApplyResolved(book,before,action);
            if (until != null && Signals(until).FirstOrDefault(w => Observed(book,scene,before,next,w)) is { } met)
                return (action,Alert(book,scene,next,Notice(met)));
            if (CharacterReality.Interrupted(next) || StoryEvents.Interrupted(book,scene,next,before.CharacterMemories.Count) ||
                next.ClockHistory.Skip(before.ClockHistory.Count).Any(c => c.Interrupted && c.ActorId == scene.ViewpointId))
                return (action,next);
            if (target >= end)
            {
                if (until != null && target - before.Minute == requested)
                    next = Alert(book,scene,next,"The wait ends without a sign of it.");
                return (action,next);
            }
            cursor = next;
        }
    }
}
