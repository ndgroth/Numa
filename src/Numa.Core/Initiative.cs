namespace Numa.Core;

// A spoken request is evidence for one listener. Reading a private plan or
// matching a name in another scene cannot give them the instruction.
public sealed record InitiativeRequest(string Evidence)
{
    public bool DeclineAfterBreach { get; init; }

    internal bool Heard(Scene scene, Reading state, string actor)
    {
        var here = scene.Canonical.At(state);
        return CharacterReality.ActorPresent(here,state,actor) &&
            here.People.Any(p => p.Id == actor && p.CanConverse) &&
            CharacterDialogue.TryLanguage(here,here.ViewpointId,actor,out var language) &&
            Attention.Full(here,state,here.ViewpointId,actor,language,Evidence,null,null,state.Revision,[]);
    }

    internal bool WillConsider(Reading state, string actor, string requester) =>
        !DeclineAfterBreach || !Negotiations.Known(state,actor).Any(p =>
            p.Debtor == requester && p.Creditor == actor && p.Status is "broken" or "overdue");
}

// The value of pursuing a private objective belongs to the actor. A strategy,
// forecast or scheduled exchange can supply the actual consequences.
public sealed record Initiative(int Value)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public InitiativeRequest? Request { get; init; }
    public int Cost { get; init; }
    public int DisclosureCost { get; init; }
    public int GraceMinutes { get; init; }
    public Inquiry? Inquiry { get; init; }
    public string? MessageId { get; init; }
    public string? ResponseId { get; init; }

    internal void Validate(BookEdition book, StoryEventRule rule, Scene site, IReadOnlyDictionary<string,Scene> scenes)
    {
        if (book.FormatVersion < 18 || Value is < 1 or > 100 || Cost is < 0 or > 100 ||
            DisclosureCost is < 0 or > 100 || GraceMinutes is < 0 or > 525600 ||
            rule.Delay < 1 || rule.LocationIndependent || rule.Appointment != null ||
            rule.AtMinute != null || rule.Repetitions != 1 || rule.Recurrence != null ||
            rule.Forecast?.WaitMinutes != null || rule.Crossing != null || rule.Expectation != null ||
            rule.Hint != null || rule.Opportunity != null || rule.AfterEvent != null ||
            rule.OnEntry.Any(id => id != site.Id) ||
            rule.Trigger == null && rule.OnEntry.Count == 0 ||
            rule.ActorId == site.ViewpointId && MessageId == null ||
            rule.Trigger is { } trigger && MessageId == null && trigger.SceneId != site.Id ||
            rule.AlsoTriggeredBy.Count != 0 || rule.ResetBy.Count != 0)
            throw new BookValidationException($"'{rule.Id}' needs a local, time-bounded format 18 initiative.");
        if (Inquiry != null && (MessageId != null || rule.Exchange != null || !Inquiry.Valid(site,rule.ActorId)))
            throw new BookValidationException($"'{rule.Id}' needs a question with one supported observation or contact.");
        Inquiry?.Decision?.Validate(book,rule,site,Inquiry);
        if (MessageId != null || ResponseId != null)
            Correspondence.ValidateResponse(this,rule,site,scenes);
        if (Request is { } request && (book.FormatVersion < 25 || MessageId != null || Inquiry != null ||
            rule.OnEntry.Count != 0 || rule.Trigger is not { } requestTrigger ||
            !site.People.Any(p => p.Id == rule.ActorId && p.CanConverse && p.HearsSpeech) ||
            string.IsNullOrWhiteSpace(request.Evidence) || request.Evidence.Length > 400 ||
            request.Evidence.Any(char.IsControl) ||
            !site.Actions.Any(a => a.Id == requestTrigger.ActionId && !ReadingControls.Utility(a) && a.Audible &&
                a.Speech.Any(s => s.CharacterId == site.ViewpointId && s.Start >= 0 && s.Length > 0 &&
                    s.Start <= a.Passage.Length - s.Length &&
                    a.Passage.AsSpan(s.Start, s.Length).Contains(request.Evidence, StringComparison.Ordinal)))))
            throw new BookValidationException($"'{rule.Id}' needs a local, audible request cited from its triggering action in format 25.");
    }

    internal decimal Score(BookEdition book, StoryEventRule rule, Reading perspective, bool travelling=false)
    {
        var site = book.ScenesById[rule.SiteSceneId];
        decimal value = Value;
        if (Inquiry?.Decision is { } decision)
        {
            value = Math.Min(value, decision.Gain(book,rule,Inquiry,perspective));
            if (value <= 0) return 0;
        }
        var forecast = rule.Forecast?.Evaluate(perspective,rule.ActorId).Score ?? 0;
        var source = Inquiry?.SourceId;
        if (Request is { } request)
        {
            source = site.ViewpointId;
            if (!request.WillConsider(perspective,rule.ActorId,source)) return 0;
        }
        if (MessageId != null && site.Actions.Find(a => a.Id == ResponseId)?.Message?.Kind != "ignore")
            source = perspective.SocialHistory.FindLast(s => s.Message?.Id == MessageId &&
                s.Minute <= perspective.Minute && s.Revision <= perspective.Revision &&
                s.Message.Recipient == rule.ActorId && s.Message.RecipientStatus != null)?.Message?.Sender;
        // An observer can prefer a trusted source without knowing the source's
        // actual answer. A high disclosure cost can favour checking alone.
        var confidence = 0;
        if (source != null)
        {
            var standing = SocialDynamics.Attitude(perspective,rule.ActorId,source);
            confidence = standing.Trust + standing.Loyalty + standing.Reputation - standing.Suspicion - standing.Resentment;
            if (Inquiry != null)
                confidence += KnowledgeHistory.Reliability(perspective,rule.ActorId,source,Inquiry.Topic,
                    KnowledgeHistory.InCompany(site,perspective,rule.ActorId,source,
                        absent:travelling || site.Id != perspective.SceneId ? book.ScenesById[perspective.SceneId].ViewpointId : null));
        }
        return value + forecast + confidence - Cost - DisclosureCost;
    }

    internal AppointmentDecision? Reschedule(BookEdition book, StoryEventRule rule,
        StoryOccurrence occurrence, Reading state)
    {
        if (book.Schedules == null) return null;
        int now = occurrence.DueMinute;
        int first = occurrence.Bookings?.FirstOrDefault()?.Requested ?? now;
        int deadline = (int)Math.Min(int.MaxValue, (long)first + GraceMinutes);
        var site = book.ScenesById[rule.SiteSceneId];
        // A busy source can delay this inquiry, but an independent check or
        // another source can still be available at the original decision.
        int? When(StoryEventRule option) => option.Initiative?.Inquiry?.SourceId is string source
            ? book.Schedules.NextMeeting(state,site,option.ActorId,source,now,deadline)
            : book.Schedules.NextFree(state,option.ActorId,site,now,0,deadline);
        var start = rule.PlanId is { } plan ? book.Plans[plan].Min(When) : When(rule);
        if (start == now) return null;
        return new(state.Revision, rule.ActorId, first, now, start ?? now, start == null ? "missed" : "postponed");
    }

    internal Reading? Resolve(BookEdition book, Scene site, Reading result, StoryEventRule rule, int minute,
        HashSet<string> facts, List<CharacterMemory> memories, bool travelling)
    {
        var atTime = result with { Minute = minute, Facts = [..facts], CharacterMemories = memories };
        var local = site.At(atTime);
        if (!CharacterReality.ActorPresent(local,atTime,rule.ActorId) || Score(book,rule,atTime,travelling) <= 0 ||
            rule.Forecast?.Outcomes.All(effect => effect.Chance(atTime,rule.ActorId) == null) == true)
            return null;
        var updated = MessageId != null ? Correspondence.Respond(book,local,atTime,this) :
            Inquiry != null ? Inquiry.Pursue(book,local,atTime,rule,travelling) : atTime;
        return updated == null ? null : updated with
        {
            SceneId = result.SceneId, Minute = result.Minute, Facts = result.Facts
        };
    }
}

public sealed record Inquiry(string Topic, string Question)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public InquiryDecision? Decision { get; init; }
    public string? Observation { get; init; }
    public string? Sense { get; init; }
    public string? SourceId { get; init; }
    public int? MaxAge { get; init; }

    internal bool Valid(Scene site, string actor)
    {
        static bool Text(string value, int bound) => !string.IsNullOrWhiteSpace(value) && value.Length <= bound &&
            value.Trim() == value && !value.Any(char.IsControl);
        bool Speaker(string id) => site.People.Any(p => p.Id == id && p.CanConverse);
        if (!Text(Topic,80) || !Text(Question,240) || !CommunicationProfile.ValidSignal(Question) ||
            MaxAge is < 1 or > 5256000) return false;
        if (SourceId != null)
            return SourceId != actor && Speaker(SourceId) && Speaker(actor) && Observation == null && Sense == null;
        return Sense != null && Text(Sense,40) && (Observation == null ? Decision != null :
            Observation.Length >= 3 && Text(Observation,500) && site.Passage.Contains(Observation,StringComparison.Ordinal));
    }

    private bool Current(Reading state, CharacterMemory memory) =>
        KnowledgeHistory.Current(state,memory) && KnowledgeHistory.ObservedMinute(state,memory) <= state.Minute &&
        (MaxAge == null || state.Minute - (long)KnowledgeHistory.ObservedMinute(state,memory) < MaxAge);

    private bool Open(Reading state, string actor)
    {
        var answer = KnowledgeHistory.Preferred(state,actor,Topic);
        return answer == null || !Current(state,answer) || answer.Item.EndsWith('?') ||
            answer.Kind is "account-inferred" or "account-mistaken";
    }

    internal Reading? Pursue(BookEdition book, Scene site, Reading state, StoryEventRule rule, bool travelling)
    {
        string actor = rule.ActorId;
        if (!Open(state,actor)) return null;
        if (SourceId == null)
        {
            if (!WorldRules.CanSense(site,actor,Sense!) ||
                Sense!.Equals("sight",StringComparison.OrdinalIgnoreCase) && !Attention.Sightline(site,site.ViewpointId,actor)) return null;
            var passage = SceneContinuity.Passage(site,state);
            var observation = Observation ?? Decision?.Observe(passage);
            if (observation == null || !passage.Contains(observation,StringComparison.Ordinal)) return null;
            var memory = new CharacterMemory(actor, actor, "account-observed", observation, site.Id,state.Revision)
            {
                Topic = Topic, ObservedAt = state.Minute, EvidenceSource = "observation/" + site.Id + "/" + Topic,
                ValidUntil = MaxAge is int age ? (int)Math.Min(int.MaxValue,state.Minute + (long)age) : null
            };
            return state with { CharacterMemories=[..state.CharacterMemories,memory] };
        }

        // Resolve only after selection. An unanswered question is still a real
        // exchange and can disclose the investigator's interest to a witness.
        if (!CharacterReality.ActorPresent(site,state,SourceId) ||
            !CharacterDialogue.TryLanguage(site,actor,SourceId,out _)) return null;
        var lines = new List<ConversationBeat> { new(actor, SourceId, "say", Question) };
        var account = KnowledgeHistory.Preferred(state,SourceId,Topic);
        if (account != null && (account.Item.EndsWith('?') || !CharacterAccounts.Reportable(book,state,account)))
            account = null;
        account = EvidenceHistory.Answer(state,SourceId,actor,Topic,account);
        string? language = null;
        // The decision to ask cannot inspect the source's knowledge or attitude.
        // Only the source decides whether to volunteer an answer.
        bool receives = account != null && Current(state,account) && account.ReportedBy != actor &&
            Negotiations.Willing(state,SourceId,actor) &&
            CharacterDialogue.TryLanguage(site,SourceId,actor,out language) &&
            CommunicationProfile.ValidSignal(account.Item);
        if (receives) lines.Add(new(SourceId,actor,"say",CharacterAccounts.Report(book,account!)));
        var heard = SocialDynamics.ScheduledExchange(book,site,state,
            rule with { Topic = Topic, Exchange = lines },state.Minute,travelling,report:true);
        if (heard == null) return null;
        Reading Remember(Reading after,bool answered)
        {
            var receipt = new SocialChange(state.Revision,site.Id,Topic,actor,SourceId,"consultation")
                { Minute=state.Minute, Response=answered ? "answered" : "unanswered" };
            return after with { SocialHistory=[..after.SocialHistory,receipt] };
        }
        if (!receives) return Remember(heard,false);
        // Only complete receipts of this reply can become evidence. Preserve
        // fragments as such, including when a bystander hears more than the asker.
        var listeners = heard.CharacterMemories.Skip(state.CharacterMemories.Count)
            .Where(m => m.SubjectId == SourceId && m.Item == lines[1].Text &&
                m.Kind is "heard-from" or "overheard-speech")
            .Select(m => m.CharacterId).Distinct(StringComparer.Ordinal).ToList();
        if (listeners.Count == 0) return Remember(heard,false);
        var after = CharacterAccounts.Record(heard,site,new(SourceId,Topic,account!.Item,"reported")
            { Origin=account, HeardBy=listeners, Language=language },recipient:actor,
            absent:travelling || state.SceneId != site.Id ? book.ScenesById[state.SceneId].ViewpointId : null);
        return Remember(after,listeners.Contains(actor));
    }
}
