using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed partial record Initiative
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public GoalResumption? Resumption { get; init; }
}

// The earlier actor must actually have pursued this goal. Entry into the
// later scene offers a new decision, with no transfer of evidence or facts.
public sealed record GoalResumption(string EarlierRuleId,int MaxAgeMinutes)
{
    // A later passage may independently support this question. Preserve
    // that opportunity if the earlier conversation never occurred.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? LocalInquiryId { get; init; }

    internal static void Validate(BookEdition book,IReadOnlyDictionary<string,Scene> scenes)
    {
        var alternatives=new Dictionary<string,StoryEventRule>(StringComparer.Ordinal);
        book.ResumedInquiries=alternatives;
        var entries=book.EventRules.Where(r=>r.Initiative?.Resumption!=null).ToArray();
        if (entries.Length==0) return;
        if (book.FormatVersion<BookEdition.ResumptionFormat || entries.Any(r=>r.PlanId==null))
            throw new BookValidationException("A resumed goal needs a format 40 plan.");
        var used=new HashSet<(string Actor,string Earlier,int Chapter)>();
        foreach (var group in entries.GroupBy(r=>r.PlanId))
        {
            var first=group.First();
            var link=first.Initiative!.Resumption!;
            var site=scenes[first.SiteSceneId];
            if (string.IsNullOrWhiteSpace(link.EarlierRuleId) ||
                !book.EventsById.TryGetValue(link.EarlierRuleId,out var previous) ||
                previous is not { Permanent:true,PlanId:null,Trigger:null,AfterEvent:null,OnEntry:[var origin],
                    Initiative:{ Resumption:null,GraceMinutes:0,Inquiry:{ SourceId:not null } question } } ||
                origin!=previous.SiteSceneId || previous.ActorId!=first.ActorId ||
                previous.Topic!=question.Topic || previous.Topic!=first.Topic ||
                scenes[origin].ViewpointId!=site.ViewpointId || scenes[origin].Chapter>=site.Chapter ||
                site.HistoryScope!=null || scenes[origin].HistoryScope!=null ||
                site.Ending || site.ReplyReturn!=null || scenes[origin].ReplyReturn!=null ||
                !used.Add((first.ActorId,previous.Id,site.Chapter)) ||
                link.MaxAgeMinutes is <1 or >525600 || first.Delay>link.MaxAgeMinutes ||
                !Options(book,group,first))
                throw new BookValidationException($"'{group.Key}' needs an earlier consultation and four local ways to reconsider it.");
            if (link.LocalInquiryId is {} id &&
                (!book.EventsById.TryGetValue(id,out var local) ||
                    local is not { Permanent:true,PlanId:null,Trigger:null,AfterEvent:null,OnEntry:[var arrival],
                        Initiative:{ Resumption:null,Inquiry:{ SourceId:not null } inquiry } } ||
                    arrival!=site.Id || local.SiteSceneId!=site.Id || local.ActorId!=first.ActorId ||
                    local.Topic!=first.Topic || inquiry.Topic!=first.Topic ||
                    inquiry.SourceId!=group.Single(r=>r.Initiative!.Relay!=null).Initiative!.Relay!.ToId ||
                    !alternatives.TryAdd(id,first)))
                throw new BookValidationException("Only a matching later inquiry can yield to a continuing goal.");
        }
    }

    private static bool Options(BookEdition book,IGrouping<string?,StoryEventRule> group,StoryEventRule first)
    {
        // Withholding has no outward effect. The other options obtain or
        // transmit evidence through the normal conversation rules only.
        if (group.Count()!=4 || group.Any(r=>r.Topic!=first.Topic || r.OnEntry is not [var site] ||
            site!=r.SiteSceneId || !r.Permanent || r.Trigger!=null || r.AfterEvent!=null ||
            r.Initiative is not {Request:null,AfterResult:null,MessageId:null,ResponseId:null,
                Alignment:null,GraceMinutes:0} || r.Initiative.Inquiry?.Decision!=null ||
            r.Exchange!=null || r.Strategy!=null || r.Fulfils!=null || r.Forecast!=null ||
            r.Practice!=null || r.Reactions!=null || r.Add.Count!=0 || r.Remove.Count!=0 ||
            r.Discoveries.Count!=0 || r.Witnesses.Count!=0 || r.SituationChanges.Count!=0 ||
            book.EventChildren[r.Id].Any())) return false;
        var options=group.Select(r=>r.Initiative!).ToArray();
        return options.Where(i=>i.Inquiry?.SourceId!=null).ToArray() is [{Inquiry:{} ask}] &&
            options.Where(i=>i.Inquiry is {SourceId:null}).ToArray() is [{Inquiry:{} see}] &&
            options.Where(i=>i.Relay!=null).ToArray() is [{Relay:{Expected:null,MisunderstoodAs:null} tell}] &&
            options.Count(i=>i.Inquiry==null && i.Relay==null)==1 &&
            ask.SourceId==tell.ToId && ask.Topic==first.Topic && see.Topic==first.Topic &&
            see.MaxAge==ask.MaxAge && see.Observation!=null;
    }

    // On meeting the same actor again, they cannot still be at the earlier
    // site pursuing this particular inquiry. Leave other people's plans alone.
    internal IEnumerable<int> Superseded(BookEdition book,Scene destination,List<StoryOccurrence> history)
    {
        var source=book.EventsById[EarlierRuleId];
        for (int i=0;i<history.Count;i++)
        {
            if (history[i].Outcome!=EventOutcome.Pending ||
                !book.EventsById.TryGetValue(history[i].RuleId,out var previous) ||
                previous.ActorId!=source.ActorId || book.ScenesById[previous.SiteSceneId].Chapter>=destination.Chapter)
                continue;
            if (previous.Initiative?.Resumption?.EarlierRuleId==EarlierRuleId) { yield return i; continue; }
            if (previous.SiteSceneId!=source.SiteSceneId) continue;
            int current=i;
            for (int n=0;n<=16;n++)
            {
                if (history[current].RuleId==source.Id) { yield return i; break; }
                if (history[current].ParentOccurrence is not int parent || parent<0 || parent>=current) break;
                current=parent;
            }
        }
    }

    // Entry only links events already resolved in this reading. A topic,
    // a visit or an answer learned elsewhere cannot stand in for the ask.
    internal (int Parent,int Receipt)? Find(BookEdition book,StoryEventRule rule,Reading now,
        List<StoryOccurrence> history,int due)
    {
        if (history.Any(e=>e.RuleId==LocalInquiryId ||
            book.EventsById.TryGetValue(e.RuleId,out var prior) && prior.PlanId==rule.PlanId))
            return null;
        int parent=history.FindLastIndex(e=>e.RuleId==EarlierRuleId && e.Outcome==EventOutcome.Applied);
        if (parent<0 || history[parent].ConsultationIndex is not int receipt ||
            !Established(book,rule,now,history,parent,receipt,now.Revision,now.Minute,due)) return null;
        return (parent,receipt);
    }

    internal bool ReplacesLocal(BookEdition book,StoryEventRule rule,Reading now,List<StoryOccurrence> history) =>
        history.Any(e=>book.EventsById.TryGetValue(e.RuleId,out var prior) && prior.PlanId==rule.PlanId) ||
        CharacterReality.ActorPresent(book.ScenesById[rule.SiteSceneId].At(now),now,rule.ActorId) &&
        now.Minute<=int.MaxValue-rule.Delay && Find(book,rule,now,history,now.Minute+rule.Delay)!=null;

    internal bool StillRelevant(BookEdition book,StoryEventRule rule,StoryOccurrence occurrence,
        IReadOnlyList<StoryOccurrence> history,Reading now) =>
        occurrence.ParentOccurrence is int parent && occurrence.ConsultationIndex is int receipt &&
        occurrence.DueMinute==now.Minute &&
        (long)occurrence.CauseMinute+rule.Delay==now.Minute &&
        book.FindScene(now.SceneId) is { HistoryScope:null } here &&
        here.Chapter>=book.ScenesById[rule.SiteSceneId].Chapter &&
        Established(book,rule,now,history,parent,receipt,occurrence.CauseRevision,occurrence.CauseMinute,now.Minute);

    private bool Established(BookEdition book,StoryEventRule rule,Reading state,IReadOnlyList<StoryOccurrence> history,
        int parent,int receipt,int revision,int minute,int due)
    {
        if (revision<=0 || revision>state.Revision || revision>state.Turns.Count ||
            state.Turns[revision-1] is not {} entry || entry.Revision!=revision ||
            entry.Minute!=minute || entry.SceneId!=rule.SiteSceneId || entry.FromSceneId==entry.SceneId ||
            parent<0 || parent>=history.Count || receipt<0 || receipt>=state.SocialHistory.Count ||
            history[parent] is not { Outcome:EventOutcome.Applied,ResolvedMinute:int when,ResolvedRevision:int at,
                ResolutionOrder:>0 } earlier || earlier.RuleId!=EarlierRuleId || earlier.InitialRule!=EarlierRuleId ||
            earlier.ConsultationIndex!=receipt || earlier.DueMinute!=when ||
            earlier.CauseRevision<0 || earlier.CauseRevision>=at || at>revision || when>minute ||
            at==revision && when>=minute || (long)due-when>MaxAgeMinutes) return false;
        var source=book.EventsById[EarlierRuleId];
        var change=state.SocialHistory[receipt];
        if (!Initiative.Consultation(change,source,at,when) ||
            change.Response is not ("answered" or "unanswered") ||
            earlier.CauseMinute+(long)source.Delay!=when || state.Turns[at-1].Minute<when ||
            state.Turns[at-1].Revision!=at) return false;
        if (earlier.CauseRevision==0)
            return state.Turns[0].FromSceneId==source.SiteSceneId;
        var arrival=state.Turns[earlier.CauseRevision-1];
        return arrival.Revision==earlier.CauseRevision && arrival.Minute==earlier.CauseMinute &&
            arrival.SceneId==source.SiteSceneId && arrival.FromSceneId!=source.SiteSceneId;
    }

    // Compare the actor's current interests, not the contents of the
    // prospective listener's mind. A promise can sway a choice but cannot
    // give access to a protected report or count as its fulfilment.
    internal int Inclination(BookEdition book,StoryEventRule rule,Scene site,Reading now)
    {
        var option=rule.Initiative!;
        var partner=option.Relay?.ToId ?? option.Inquiry?.SourceId;
        if (partner==null || ReaderIntentions.Freedom(now)!=NarrativeFreedom.Free ||
            CharacterDeliberation.Profile(book,site,now,rule.ActorId,partner,rule.Topic) is not {} receiver)
            return 0;
        var duty=receiver.OwesDuty ? 3 : 0;
        if (option.Inquiry!=null) return duty;
        var earlier=book.EventsById[EarlierRuleId].Initiative!.Inquiry!.SourceId!;
        var source=earlier==partner ? null :
            CharacterDeliberation.Profile(book,site,now,rule.ActorId,earlier,rule.Topic);
        var caution=receiver.Aim is "protect" or "distance" || receiver.Pressure>=receiver.PressureLimit ||
            receiver.ConflictingMotives ? 3 : 0;
        if (source is { OwesDuty:true }) caution+=3;
        int trust=Math.Clamp(receiver.Attitude.Willingness,-3,3);
        return Math.Clamp(trust+duty-caution,-5,5);
    }

    internal static bool Allows(BookEdition book,StoryEventRule rule,Scene site,Reading now)
    {
        var option=rule.Initiative!;
        var partner=option.Inquiry?.SourceId ?? option.Relay?.ToId;
        if (partner!=null && (!StrategyStep.WillCooperate(now,rule.ActorId,partner) ||
            Negotiations.HasKnownBreach(now,rule.ActorId,partner) ||
            CharacterReality.Identity(now,partner,rule.ActorId) is { State:not "recognized" })) return false;
        // Inquiry.Pursue handles open questions and local perception. Silence
        // is a meaningful alternative only where an actual answer exists.
        if (option.Inquiry!=null) return true;
        var question=book.Plans[rule.PlanId!].First(r=>r.Initiative?.Inquiry?.SourceId!=null).Initiative!.Inquiry!;
        return !question.Open(now,rule.ActorId) &&
            CharacterReality.ActorPresent(site,now,question.SourceId!);
    }
}
