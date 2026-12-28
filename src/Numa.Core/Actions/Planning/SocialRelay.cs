using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed partial record Initiative
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public SocialRelay? Relay { get; init; }
}

// The edition chooses a possible recipient, never the truth of a claim.
// The actual words come from the speaker's surviving account at dispatch.
public sealed record SocialRelay(string ToId)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CircleReport? Circle { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Expected { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? MisunderstoodAs { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool Support { get; init; }

    private const int HopLimit = 4;

    internal void Validate(BookEdition book,StoryEventRule rule,Scene site)
    {
        bool Speaker(string id) => id != site.ViewpointId && site.People.Any(p => p.Id == id && p.CanConverse);
        static bool Statement(string value) => value is { Length: >= 3 and <= 240 } && value.Trim() == value &&
            !value.EndsWith('?') && CommunicationProfile.ValidSignal(value);
        if (book.FormatVersion < BookEdition.SocietyFormat ||
            rule.Initiative is not { Request:null, MessageId:null, ResponseId:null, Inquiry:null } initiative ||
            rule.Exchange != null || rule.ActorId == ToId || !Speaker(rule.ActorId) || !Speaker(ToId) ||
            rule.Topic is not { Length: > 0 and <= 80 } topic || topic.Trim() != topic || topic.Any(char.IsControl) ||
            Expected != null && (!Statement(Expected) || Circle==null && !Grounded(book,rule,site,Expected)) ||
            MisunderstoodAs != null && (Expected == null || !Statement(MisunderstoodAs) || Expected == MisunderstoodAs) ||
            Support && (initiative.Alignment?.BackId != ToId || MisunderstoodAs != null))
            throw new BookValidationException($"'{rule.Id}' needs a local, attributable report between two speakers in format 37.");
    }

    private static bool Grounded(BookEdition book,StoryEventRule rule,Scene site,string expected)
    {
        if (site.Passage.Contains(expected,StringComparison.Ordinal)) return true;
        if (rule.AfterEvent == null || !book.EventsById.TryGetValue(rule.AfterEvent,out var parent) ||
            parent.SiteSceneId != rule.SiteSceneId) return false;
        if (parent.Initiative?.Relay is { } incoming)
            return incoming.ToId == rule.ActorId && parent.Topic == rule.Topic &&
                (incoming.MisunderstoodAs ?? incoming.Expected) == expected;
        if (parent.Initiative?.Inquiry is { } inquiry && parent.ActorId == rule.ActorId)
            return inquiry.Topic == rule.Topic && inquiry.Observation == expected;
        return parent.Topic == rule.Topic && parent.Exchange?.Any(b => b.ToId == rule.ActorId &&
            (b.MisunderstoodAs ?? b.Text) == expected) == true;
    }

    private static IReadOnlyList<string> PriorPath(CharacterMemory origin) =>
        origin.RelayPath ?? (origin.ReportedBy == null ? [] : [origin.ReportedBy]);

    internal static IReadOnlyList<string> ForwardPath(CharacterMemory origin) =>
        [..PriorPath(origin).Take(HopLimit-1),origin.CharacterId];

    internal static bool CanForward(CharacterMemory origin,string recipient)
    {
        var path = PriorPath(origin);
        return recipient != origin.CharacterId && path.Count < HopLimit &&
            (origin.RelayPath == null || path.Count > 0 && path[^1] == origin.ReportedBy &&
                !path.Any(string.IsNullOrWhiteSpace) && path.Distinct(StringComparer.Ordinal).Count() == path.Count) &&
            !path.Contains(origin.CharacterId) && !path.Contains(recipient) &&
            origin.AddressedTo?.Contains(recipient) != true &&
            origin.ReportedBy != recipient && EvidenceLineage.SourceOf(origin) != "speaker/"+recipient;
    }

    // Selection may compare two otherwise equivalent deliveries. Use
    // the same sender-side eligibility as execution, without looking up
    // the addressee's actual knowledge or simulating their response.
    internal CharacterMemory? OfferedAccount(BookEdition book, Scene local, Reading atTime, StoryEventRule rule,
        out string? language)
    {
        language = null;
        var actor = rule.ActorId;
        var topic = rule.Topic!;
        if (!CharacterReality.ActorPresent(local,atTime,actor) || !CharacterReality.ActorPresent(local,atTime,ToId) ||
            !StrategyStep.WillCooperate(atTime,actor,ToId) ||
            CharacterReality.Identity(atTime,ToId,actor) is { State:not "recognized" } ||
            !CharacterDialogue.TryLanguage(local,actor,ToId,out language)) return null;
        var origin = Circle==null ? KnowledgeHistory.Preferred(atTime,actor,topic) :
            book.Ambitions!.Testimony(book,local,atTime,rule);
        if (origin == null || origin.Kind is "account-inferred" or "account-mistaken" ||
            !CharacterAccounts.Reportable(book,atTime,origin) || !CanForward(origin,ToId) ||
            Expected != null && origin.Item != Expected || origin.Item.TrimEnd().EndsWith('?') ||
            KnowledgeHistory.ObservedMinute(atTime,origin) > atTime.Minute ||
            !ReferenceEquals(EvidenceHistory.Answer(atTime,actor,ToId,topic,origin),origin)) return null;
        var source = EvidenceLineage.SourceOf(origin);
        if (atTime.SocialHistory.Exists(s => s.ActorId == actor && s.SubjectId == ToId && s.Key == topic &&
            s.Kind is "reported-to" or "relay" && s.EvidenceSource == source &&
            (s.EvidenceVersion ?? 0) >= (origin.EvidenceVersion ?? 0) &&
            s.Minute <= atTime.Minute && s.Revision <= atTime.Revision)) return null;

        var words = CharacterAccounts.Report(book,origin);
        if (words.Length > 600 || !CommunicationProfile.ValidSignal(words)) return null;
        return origin;
    }

    internal Reading? Share(BookEdition book,Scene local,Reading atTime,StoryEventRule rule,bool travelling)
    {
        var actor = rule.ActorId;
        var topic = rule.Topic!;
        var origin = OfferedAccount(book,local,atTime,rule,out var language);
        if (origin == null) return null;
        var source = EvidenceLineage.SourceOf(origin);
        var words = CharacterAccounts.Report(book,origin);
        var line = new ConversationBeat(actor,ToId,"say",words) { Language=language, Intent=Support ? "support" : null };
        var heard = SocialDynamics.ScheduledExchange(book,local,atTime,rule with { Exchange=[line] },
            atTime.Minute,travelling,report:true);
        if (heard == null) return null;
        var listeners = heard.CharacterMemories.Skip(atTime.CharacterMemories.Count)
            .Where(m => m.SubjectId == actor && m.Item == words && m.Kind is "heard-from" or "overheard-speech")
            .Select(m => m.CharacterId).Distinct(StringComparer.Ordinal).ToList();
        if (!listeners.Contains(ToId)) return null;

        // The sender remembers their actual words. Only the addressed
        // recipient can interpret them differently. Bystanders get the words
        // they heard, with the same original evidence and observation time.
        var delivered = CharacterAccounts.Record(heard,local,new(actor,topic,origin.Item,"reported")
            { Origin=origin,HeardBy=listeners,Language=language },book.FormatVersion,recipient:ToId,
            absent:travelling || local.Id != atTime.SceneId ? book.ScenesById[atTime.SceneId].ViewpointId : null,
            interpretation:MisunderstoodAs);
        var receipt = new SocialChange(atTime.Revision,local.Id,topic,actor,ToId,"relay")
            { Minute=atTime.Minute,EvidenceSource=source,EvidenceVersion=origin.EvidenceVersion };
        if (!Received(delivered,receipt,out var account)) return null;
        var result=delivered with { SocialHistory=[..delivered.SocialHistory,receipt] };
        return Circle==null ? result : book.Ambitions!.ConsiderReport(local,result,rule,receipt,account!);
    }

    private static bool Received(Reading state,SocialChange receipt,out CharacterMemory? account)
    {
        account = state.CharacterMemories.FindLast(m => m.Revision == receipt.Revision &&
            m.SceneId == receipt.SceneId && m.ReceivedAt == receipt.Minute &&
            m.CharacterId == receipt.SubjectId && m.ReportedBy == receipt.ActorId &&
            m.Topic == receipt.Key && m.EvidenceSource == receipt.EvidenceSource &&
            m.EvidenceVersion == receipt.EvidenceVersion && m.Kind is "account-heard" or "account-correction");
        return account != null && !account.Confidential && KnowledgeHistory.Current(state,account);
    }

    internal static bool StillHeld(Reading state,StoryEventRule parent,SocialChange receipt) =>
        HeldAccount(state,parent,receipt)!=null;

    internal static CharacterMemory? HeldAccount(Reading state,StoryEventRule parent,SocialChange receipt) =>
        parent.Initiative?.Relay is { } relay && receipt.Kind == "relay" && receipt.SceneId == parent.SiteSceneId &&
        receipt.ActorId == parent.ActorId && receipt.SubjectId == relay.ToId && receipt.Key == parent.Topic &&
        receipt.EvidenceSource != null && receipt.Minute <= state.Minute && receipt.Revision <= state.Revision &&
        CharacterReality.Identity(state,relay.ToId,parent.ActorId) is not { State:not "recognized" } &&
        Received(state,receipt,out var account) &&
        account!.RelayPath is { Count: > 0 and <= HopLimit } path && path[^1] == parent.ActorId &&
        ((relay.MisunderstoodAs ?? relay.Expected) is not { } expected || account.Item == expected) &&
        ReferenceEquals(KnowledgeHistory.Preferred(state,relay.ToId,receipt.Key),account) ? account : null;
}
