namespace Numa.Core;

// The book can allow a conversation, but has no report text to dispatch.
// The words must come from the witness's own memory in this reading.
public sealed record CircleReport(string EarlierCompetition,string LaterCompetition);

internal sealed partial class AmbitionIndex
{
    private sealed record Circle(StoryEventRule Report,Side Beneficiary,Side Listener,StoryEventRule Assistance);
    private readonly Dictionary<string,Circle> reports=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Circle> listeners=new(StringComparer.Ordinal);

    private void LinkCircles(BookEdition book,IReadOnlyDictionary<string,Scene> scenes,
        IReadOnlyDictionary<(string,string),Side> actors)
    {
        var sources=new HashSet<string>(StringComparer.Ordinal);
        foreach (var report in book.EventRules)
        {
            if (report.Initiative?.Relay is not { Circle:{} link } relay) continue;
            var site=scenes[report.SiteSceneId];
            if (book.FormatVersion<BookEdition.CircleFormat ||
                !actors.TryGetValue((link.EarlierCompetition,report.ActorId),out var beneficiary) ||
                !actors.TryGetValue((link.LaterCompetition,relay.ToId),out var listener) ||
                beneficiary.Rival.Actor!=listener.Rival.Actor || listener.Own.Actor==beneficiary.Own.Actor ||
                beneficiary.Rival.Claim.Delay>=beneficiary.Own.Claim.Delay ||
                listener.Own.Claim.Delay>=listener.Rival.Claim.Delay ||
                listener.Own.Claim.Delay<=report.Delay || listener.Own.Claim.SiteSceneId!=site.Id ||
                scenes[beneficiary.Own.Aim.Followup!.SceneId].Chapter>=site.Chapter ||
                scenes[beneficiary.Own.Claim.SiteSceneId].ViewpointId!=site.ViewpointId ||
                scenes[beneficiary.Own.Claim.SiteSceneId].People.Any(p=>p.Id==relay.ToId) ||
                !site.People.Any(p=>p.Id==relay.ToId && p.HearsSpeech) ||
                report.Topic!=beneficiary.Own.Claim.Topic ||
                StoryEngine.MatchText(report.Topic!)==StoryEngine.MatchText(listener.Own.Claim.Topic!) ||
                listener.Own.Aim.PreviousCompetition!=null || beneficiary.Own.Aim.PreviousCompetition!=null ||
                !sources.Add(link.EarlierCompetition) || !PlainReport(report,site))
                throw new BookValidationException("A social report needs a beneficiary, a new listener and the same helper at two different opportunities.");
            var assistance=book.Plans[beneficiary.Rival.Claim.PlanId!]
                .Single(r=>r.Initiative!.Ambition!.Method=="help");
            if (relay.Expected!=null && relay.Expected!=assistance.Discoveries[0].Text)
                throw new BookValidationException("A reported favour must match what the witness could have seen.");
            var circle=new Circle(report,beneficiary,listener,assistance);
            if (!listeners.TryAdd(listener.Own.Claim.PlanId!,circle) ||
                !reports.TryAdd(report.Id,circle))
                throw new BookValidationException("Only one personal account may influence this decision.");
        }
    }

    private static bool PlainReport(StoryEventRule rule,Scene site) =>
        rule.Initiative is { Relay:{ Support:false },
            Inquiry:null,Request:null,MessageId:null,ResponseId:null,AfterResult:null,Alignment:null,
            Resumption:null,Ambition:null,GraceMinutes:0 } &&
        rule.OnEntry is [var at] && at==site.Id && rule.Permanent && rule.Delay==1 &&
        rule.Evidence is { Length:>=8 and <=240 } proof && site.Passage.Contains(proof,StringComparison.Ordinal) &&
        rule.PlanId==null && rule.Trigger==null && rule.AfterEvent==null &&
        rule.Strategy==null && rule.Fulfils==null && rule.Contest==null && rule.Forecast==null &&
        rule.Practice==null && rule.Preference==null && rule.Reactions==null &&
        rule.Add.Count==0 && rule.Remove.Count==0 && rule.SituationChanges.Count==0 &&
        rule.Witnesses.Count==0 && rule.Discoveries.Count==0;

    private static bool Cooperative(Reading state,string actor,string other) =>
        StrategyStep.WillCooperate(state,actor,other) && !Negotiations.HasKnownBreach(state,actor,other);

    // The witness's own success is often the newest observation about the
    // resource. It cannot replace the earlier act of help as the source.
    internal CharacterMemory? Testimony(BookEdition book,Scene local,Reading state,StoryEventRule rule)
    {
        var circle=reports[rule.Id];
        var side=circle.Beneficiary;
        var actor=side.Own.Actor;
        var helper=side.Rival.Actor;
        var to=circle.Listener.Own.Actor;
        if (ReaderIntentions.Freedom(state)!=NarrativeFreedom.Free ||
            state.Events.FindLast(e=>e.InitialRule==rule.Id) is not {Outcome:EventOutcome.Pending} pending ||
            pending.RuleId!=rule.Id || pending.DueMinute!=state.Minute || pending.CauseMinute+1L!=state.Minute ||
            !Entry(state,pending,local.Id) ||
            Decision(state,circle.Listener.Own) is not {Outcome:EventOutcome.Pending} next ||
            Decision(state,circle.Listener.Rival) is not {Outcome:EventOutcome.Pending} rival ||
            next.CauseRevision!=pending.CauseRevision || rival.CauseRevision!=pending.CauseRevision ||
            next.DueMinute<=state.Minute || next.CauseMinute!=pending.CauseMinute ||
            Decision(state,side.Own) is not {} success || success.RuleId!=side.Own.Claim.Id ||
            Decision(state,side.Rival) is not {} offer || offer.RuleId!=circle.Assistance.Id ||
            !Completed(book,state,side.Own,success) || !Completed(book,state,side.Rival,offer) ||
            success.CauseRevision!=offer.CauseRevision || offer.ResolutionOrder>=success.ResolutionOrder ||
            success.ResolvedRevision>=pending.CauseRevision || success.DueMinute>pending.CauseMinute ||
            !SceneContinuity.Passage(local,state).Contains(rule.Evidence!,StringComparison.Ordinal) ||
            !Cooperative(state,actor,helper) || !Cooperative(state,actor,to) ||
            SocialDynamics.Attitude(state,actor,helper).Loyalty<=0 || !Allied(state,side,success)) return null;
        int index=Observation(state,actor,circle.Assistance,offer);
        if (index<0) return null;
        var origin=state.CharacterMemories[index];
        return origin.Topic==rule.Topic && origin.ReportedBy==null && origin.RelayPath==null &&
            origin.EvidenceSource==null && KnowledgeHistory.Current(state,origin) ? origin : null;
    }

    // The listener's own opinion and receipts are the only inputs here.
    // A witness can speak even if the addressee will discount their story.
    private static bool Credible(Reading now,Circle circle,SocialChange receipt)
    {
        var listener=circle.Listener.Own.Actor;
        var witness=circle.Beneficiary.Own.Actor;
        if (!Cooperative(now,listener,witness) ||
            SocialRelay.HeldAccount(now,circle.Report,receipt) is not { RelayPath.Count:1 } account ||
            account.Item!=circle.Assistance.Discoveries[0].Text || account.SubjectId!=witness ||
            account.ObservedAt>=receipt.Minute || account.ObservedAt==null ||
            CharacterReality.Identity(now,listener,circle.Listener.Rival.Actor) is { State:not "recognized" }) return false;
        var standing=SocialDynamics.Attitude(now,listener,witness);
        return standing.Willingness+standing.Reputation+
            KnowledgeHistory.Reliability(now,listener,witness,receipt.Key,account.InCompany)>=0;
    }

    internal Reading ConsiderReport(Scene site,Reading now,StoryEventRule rule,SocialChange receipt,CharacterMemory account)
    {
        var circle=reports[rule.Id];
        if (!Credible(now,circle,receipt) || account.Item!=circle.Assistance.Discoveries[0].Text ||
            account.ReportedBy!=circle.Beneficiary.Own.Actor || account.RelayPath is not {Count:1}) return now;
        List<SocialChange> changes=[];
        SocialDynamics.WeighReputation(now,site,rule.Id,rule.Topic!,circle.Listener.Own.Actor,
            circle.Listener.Rival.Actor,account,1,changes);
        return changes.Count==0 ? now : now with {SocialHistory=[..now.SocialHistory,..changes]};
    }

    private int ReportSupport(BookEdition book,Reading state,Side side)
    {
        if (!listeners.TryGetValue(side.Own.Claim.PlanId!,out var circle) ||
            Decision(state,side.Own) is not { Outcome:EventOutcome.Pending } pending ||
            !BackedByReport(state,circle,pending)) return 0;
        const int single=4;
        int standing=SocialDynamics.Attitude(state,side.Own.Actor,side.Rival.Actor).Reputation;
        if (book.FormatVersion<BookEdition.NetworkFormat || standing<2) return single;
        // A second trusted account must describe a different act in an
        // earlier encounter. Popularity by itself cannot confer this benefit.
        foreach (var other in listeners.Values)
        {
            if (other.Listener.Own.Actor!=side.Own.Actor || other.Listener.Rival.Actor!=side.Rival.Actor ||
                other.Assistance.Id==circle.Assistance.Id ||
                Decision(state,other.Listener.Own) is not { Outcome:EventOutcome.Applied } prior ||
                prior.ResolvedRevision>=pending.CauseRevision || prior.DueMinute>pending.CauseMinute) continue;
            if (BackedByReport(state,other,prior)) return single+1;
        }
        return single;
    }

    private static bool BackedByReport(Reading state,Circle circle,StoryOccurrence decision)
    {
        var side=circle.Listener;
        var rule=circle.Report;
        if (state.Events.FindLast(e=>e.InitialRule==rule.Id) is not
                { Outcome:EventOutcome.Applied,ResolvedMinute:int at,ResolvedRevision:int revision,ResolutionOrder:>0 } done ||
            done.RuleId!=rule.Id || done.CauseRevision!=decision.CauseRevision || done.CauseMinute!=decision.CauseMinute ||
            at!=done.DueMinute || at!=done.CauseMinute+1L || at>state.Minute || at>=decision.DueMinute ||
            revision<=done.CauseRevision || revision>state.Revision || !Entry(state,done,rule.SiteSceneId)) return false;
        var receipt=state.SocialHistory.FindLast(h=>h.Kind=="relay" && h.ActorId==rule.ActorId &&
            h.SubjectId==side.Own.Actor && h.Key==rule.Topic && h.SceneId==rule.SiteSceneId &&
            h.Minute==at && h.Revision==revision);
        if (receipt==null || !Credible(state,circle,receipt)) return false;
        var judgement=state.SocialHistory.FindLast(h=>h.ActorId==side.Own.Actor && h.SubjectId==side.Rival.Actor &&
            h.EvidenceSource==receipt.EvidenceSource && h.Reputation?.Topic==rule.Topic &&
            h.Minute<=state.Minute && h.Revision<=state.Revision);
        return judgement is { Kind:"reaction",Response:"reputation",Reputation.Direction:1 } &&
            judgement.Key==rule.Id && judgement.Minute==at && judgement.Revision==revision &&
            judgement.SceneId==rule.SiteSceneId && judgement.EvidenceVersion==receipt.EvidenceVersion &&
            judgement.Reputation.Statement==circle.Assistance.Discoveries[0].Text &&
            SocialDynamics.Attitude(state,side.Own.Actor,side.Rival.Actor).Reputation>0;
    }
}
