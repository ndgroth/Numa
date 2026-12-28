namespace Numa.Core;

public sealed partial record Initiative
{
    private void ValidateFollowUp(BookEdition book, StoryEventRule rule)
    {
        if (rule.AfterEvent == null && AfterResult == null) return;
        if (book.FormatVersion < BookEdition.AgencyFormat || rule.AfterEvent == null ||
            Request != null || MessageId != null || ResponseId != null ||
            !book.EventsById.TryGetValue(rule.AfterEvent,out var parent) || parent.Initiative == null ||
            parent.SiteSceneId != rule.SiteSceneId)
            throw new BookValidationException($"'{rule.Id}' needs a supported outcome of a local format 36 initiative.");

        if (parent.Initiative.Relay is { } transfer)
        {
            // Receiving news permits an independent decision. It cannot
            // recruit the recipient or transfer the sender's strategy.
            if (book.FormatVersion >= BookEdition.SocietyFormat && AfterResult == "received" &&
                rule.ActorId == transfer.ToId && rule.Topic == parent.Topic &&
                rule.Strategy is null or { From:"start" }) return;
            throw new BookValidationException($"'{rule.Id}' needs a report received by this actor on this subject.");
        }
        if (parent.Initiative.Inquiry?.SourceId != null ?
                AfterResult is not ("answered" or "unanswered") : AfterResult != "completed")
            throw new BookValidationException($"'{rule.Id}' needs a supported outcome of the preceding initiative.");
        if (Relay != null && parent.Initiative.Inquiry is { } inquiry &&
            (AfterResult == "unanswered" || inquiry.Topic != rule.Topic))
            throw new BookValidationException($"'{rule.Id}' needs an actual answer or observation on the same subject.");

        var stage = parent.Strategy;
        if (rule.ActorId == parent.ActorId)
        {
            if (stage == null ? rule.Strategy == null || rule.Strategy.From == "start" :
                rule.Strategy is { } next && next.Key == stage.Key && next.From == stage.To)
                return;
        }
        else if (stage != null && stage.DelegateTo == rule.ActorId && rule.Strategy is { From:"recruited" } helper &&
            helper.Key == stage.Key) return;
        throw new BookValidationException($"'{rule.Id}' must continue the actor's own plan or an accepted assignment.");
    }

    internal static void ValidateContinuations(BookEdition book)
    {
        // The event graph already bounds ancestry and rejects cycles. For a
        // given actor, alternatives at one fork compete in a single decision.
        var decisions = new HashSet<(string Parent,string Result,string Actor)>();
        foreach (var child in book.EventRules)
        {
            if (child.Initiative?.AfterResult is not { } outcome ||
                child.PlanId is { } plan && book.Plans[plan].First().Id != child.Id) continue;
            if (!decisions.Add((child.AfterEvent!,outcome,child.ActorId)))
                throw new BookValidationException($"'{child.Id}' must share a plan with the other alternatives for this outcome.");
        }
    }

    // An unanswered consultation is itself a completed exchange. Only a
    // receipt produced by this occurrence can select its causal branch.
    internal static bool Consultation(SocialChange change, StoryEventRule rule, int revision, int minute) =>
        rule.Initiative?.Inquiry is { SourceId: { } source } inquiry &&
        change.Kind == "consultation" && change.SceneId == rule.SiteSceneId &&
        change.ActorId == rule.ActorId && change.SubjectId == source && change.Key == inquiry.Topic &&
        change.Revision == revision && change.Minute == minute;

    private static bool Delivery(SocialChange change,StoryEventRule rule,int revision,int minute) =>
        rule.Initiative?.Relay is { } relay && change.Kind == "relay" && change.SceneId == rule.SiteSceneId &&
        change.ActorId == rule.ActorId && change.SubjectId == relay.ToId && change.Key == rule.Topic &&
        change.Revision == revision && change.Minute == minute;

    internal static (string? Outcome,int? Receipt) ResultOf(StoryEventRule rule, Reading applied, int firstChange, int minute)
    {
        if (rule.Initiative?.Inquiry?.SourceId == null && rule.Initiative?.Relay == null) return ("completed",null);
        for (int i=applied.SocialHistory.Count-1; i>=firstChange; i--)
        {
            var change = applied.SocialHistory[i];
            if (Delivery(change,rule,applied.Revision,minute)) return ("received",i);
            if (Consultation(change,rule,applied.Revision,minute)) return (change.Response,i);
        }
        return (null,null);
    }

    internal bool StillRelevant(BookEdition book, StoryEventRule rule, StoryOccurrence occurrence,
        IReadOnlyList<StoryOccurrence> history, Reading now)
    {
        if (Resumption!=null) return Resumption.StillRelevant(book,rule,occurrence,history,now);
        if (AfterResult == null) return true;
        if (occurrence.ParentOccurrence is not int index || index < 0 || index >= history.Count ||
            history[index] is not { Outcome:EventOutcome.Applied } cause ||
            cause.RuleId != rule.AfterEvent || cause.ResolvedRevision != occurrence.CauseRevision ||
            cause.ResolvedMinute != occurrence.CauseMinute) return false;
        var parent = book.EventsById[cause.RuleId];
        if (occurrence.CauseActor != parent.ActorId) return false;
        if (AfterResult == "received")
            return occurrence.RelayIndex is int indexOfReport && indexOfReport >= 0 &&
                indexOfReport < now.SocialHistory.Count &&
                Delivery(now.SocialHistory[indexOfReport],parent,occurrence.CauseRevision,occurrence.CauseMinute) &&
                SocialRelay.StillHeld(now,parent,now.SocialHistory[indexOfReport]);
        if (Relay != null && parent.Initiative?.Inquiry is { } inquiry)
        {
            var answer = KnowledgeHistory.Preferred(now,rule.ActorId,inquiry.Topic);
            if (answer == null || answer.Revision != occurrence.CauseRevision ||
                answer.SceneId != parent.SiteSceneId || answer.ReportedBy != inquiry.SourceId ||
                (answer.ReceivedAt ?? answer.ObservedAt) != occurrence.CauseMinute) return false;
        }
        if (AfterResult == "completed") return true;
        // A later answer can remove the need to try again, and an expired
        // report can remove the grounds for acting on it.
        return occurrence.ConsultationIndex is int receipt && receipt >= 0 && receipt < now.SocialHistory.Count &&
            Consultation(now.SocialHistory[receipt],parent,occurrence.CauseRevision,occurrence.CauseMinute) &&
            now.SocialHistory[receipt].Response == AfterResult &&
            parent.Initiative!.Inquiry!.Open(now,parent.ActorId) == (AfterResult == "unanswered");
    }
}
