namespace Numa.Core;

// This assessment belongs to one named means of doing something. An
// unblocked claim is never proof of ability, harmlessness or permission.
public readonly record struct CapabilityFinding(bool Blocked,bool KnownBlocked,bool Permanent,bool KnownPermanent,bool Assessed)
{
    public bool Temporary { get; init; }
    public bool Ongoing { get; init; }
}

public sealed record ClaimCapability(string Key,IReadOnlyList<CapabilityLimit> Limits)
{
    public bool Valid(BookEdition book,Scene scene) =>
        MotiveCue.Name(Key) && scene.ViewpointId!="source-narrator" &&
        ReferenceEquals(scene.Canonical,book.FindScene(scene.Id)) &&
        Limits is {Count:>=1 and <=8} && Limits.All(limit=>limit!=null && limit.Valid(book,scene.Canonical)) &&
        Limits.Distinct().Count()==Limits.Count;

    public CapabilityFinding Evaluate(BookEdition book,Scene scene,Reading state,string listenerId)
    {
        if (state.BookId!=book.Id || state.Edition!=book.Edition || state.SceneId!=scene.Id ||
            state.Revision!=state.Turns.Count || state.Minute<0 || state.Branch!=null ||
            ReadingWorld.Position(state)>=0 || !Valid(book,scene)) return default;
        var here=scene.At(state);
        var recognized=here.People.Find(p=>p.Id==listenerId && p.Id!=here.ViewpointId) is {} listener &&
            SocialInteractions.Recognized(here,state,listener);
        bool temporary=false,ongoing=false,permanent=false,known=false,knownPermanent=false;
        foreach (var limit in Limits)
        {
            if (!limit.Blocks(book,here,state)) continue;
            temporary|=limit.Duration=="temporary";
            ongoing|=limit.Duration=="ongoing";
            permanent|=limit.Duration=="permanent";
            if (!recognized) continue;
            var established=limit.Shared(book,state,listenerId);
            known|=established || limit.Disclosure?.Received(state,here.ViewpointId,listenerId)==true;
            // "I cannot do it" need not reveal how long a restriction lasts.
            knownPermanent|=limit.Duration=="permanent" && established;
        }
        return new(temporary || ongoing || permanent,known,permanent,knownPermanent,true)
            { Temporary=temporary,Ongoing=ongoing };
    }
}

// The citation fixes the role, period and route. An author may make an
// earlier episode contingent on playing it. Otherwise the earlier passage
// documents continuity even for a reading starting at this encounter.
public sealed record CapabilityLimit(string Duration,string Evidence,string? Fact=null,string? ReleaseFact=null,
    string? SourceScene=null)
{
    public bool RequiresVisit { get; init; }
    public SituationRequirement? Situation { get; init; }
    public string? BodyAction { get; init; }
    public string? DisclosureFact { get; init; }
    public CapabilityDisclosure? Disclosure { get; init; }

    private static FactDefinition? Definition(BookEdition book,string id) =>
        book.FactsById.Count==0 ? book.Facts.Find(f=>f.Id==id) : book.FactsById.GetValueOrDefault(id);

    internal bool Valid(BookEdition book,Scene scene)
    {
        if (Duration is not ("temporary" or "ongoing" or "permanent") ||
            Evidence is not {Length:>=6 and <=480} || Evidence.Trim()!=Evidence ||
            Evidence.Any(c=>char.IsControl(c) && c is not ('\n' or '\r')) || !Evidence.Any(char.IsLetterOrDigit) ||
            book.FindScene(SourceScene ?? scene.Id) is not {} source ||
            source.ViewpointId!=scene.ViewpointId || source.HistoryScope!=scene.HistoryScope ||
            (source.Id==scene.Id ? RequiresVisit : source.Chapter>=scene.Chapter) ||
            !source.Passage.Contains(Evidence,StringComparison.Ordinal)) return false;

        // Separate independently sufficient obstacles. Ending one must
        // never clear another, or transfer its duration to the listener.
        int sources=(Fact==null ? 0 : 1)+(Situation==null ? 0 : 1)+(BodyAction==null ? 0 : 1);
        if (sources>1 || Duration=="permanent" && (ReleaseFact!=null || Situation!=null || BodyAction!=null) ||
            Fact!=null && (Fact==ReleaseFact || Definition(book,Fact)==null) ||
            ReleaseFact!=null && Definition(book,ReleaseFact)==null ||
            DisclosureFact!=null && (DisclosureFact==ReleaseFact || DisclosureFact==Fact ||
                Definition(book,DisclosureFact) is not { Kind:"knowledge" or "memory",KnownTo.Count:>0 }) ||
            Disclosure?.Valid(book,scene,source.Chapter)==false) return false;
        if (Situation is {} r)
        {
            if (r.SituationId==null || !book.SituationsById.TryGetValue(r.SituationId,out var d) ||
                d.SubjectId!=scene.ViewpointId || r.AtLeast>r.AtMost || r.AtLeast>d.Maximum || r.AtMost<d.Minimum ||
                r.Active==false && (r.AtLeast!=null || r.AtMost!=null)) return false;
        }
        return BodyAction==null || scene.World?.Body?.Demands.Any(d=>d.ActionId==BodyAction)==true &&
            scene.Actions.Any(a=>a.Id==BodyAction);
    }

    internal bool Blocks(BookEdition book,Scene scene,Reading state)
    {
        if (ReleaseFact!=null && state.Facts.Contains(ReleaseFact)) return false;
        if (SourceScene==null || SourceScene==scene.Id)
        {
            if (!SceneContinuity.Passage(scene,state).Contains(Evidence,StringComparison.Ordinal)) return false;
        }
        else if (RequiresVisit && !state.Turns.TakeLast(4096).Any(t=>t.FromSceneId==SourceScene &&
            t.Revision>0 && t.Revision<=state.Revision && t.Minute<=state.Minute &&
            ReferenceEquals(state.Turns[t.Revision-1],t))) return false;
        if (Fact!=null) return state.Facts.Contains(Fact);
        if (Situation!=null)
            return Situations.Last(state,Situation.SituationId) is {} current &&
                current.Minute<=state.Minute && current.Revision<=state.Revision &&
                book.FindScene(current.SceneId) is {} origin && origin.HistoryScope==scene.HistoryScope &&
                origin.Chapter<=scene.Chapter && Situations.Matches(current,Situation);
        if (BodyAction!=null)
            return scene.Actions.Find(a=>a.Id==BodyAction) is {} action &&
                !Embodiment.Eligible(scene,state,action);
        return true;
    }

    internal bool Shared(BookEdition book,Reading state,string listener) =>
        Fact!=null && Definition(book,Fact)?.KnownTo.Contains(listener)==true ||
        Situation!=null && Situations.Last(state,Situation.SituationId)?.KnownTo.Contains(listener)==true ||
        DisclosureFact!=null && state.Facts.Contains(DisclosureFact) &&
            Definition(book,DisclosureFact)?.KnownTo.Contains(listener)==true;
}

// A hypothetical Studio visit can rehearse the same literal disclosure as
// a real reading. The proposal alone supplies no evidence to the listener.
public sealed record CapabilityDisclosure(string ListenerId,string Words,string SceneId)
{
    internal bool Valid(BookEdition book,Scene scene,int firstChapter) =>
        !string.IsNullOrWhiteSpace(SceneId) && book.FindScene(SceneId) is {} prior &&
        prior.Chapter>=firstChapter && (prior.Id==scene.Id || prior.Chapter<scene.Chapter) &&
        prior.ViewpointId==scene.ViewpointId && prior.HistoryScope==scene.HistoryScope &&
        ListenerId!=scene.ViewpointId && scene.People.Any(p=>p.Id==ListenerId) &&
        prior.People.Any(p=>p.Id==ListenerId && p.CanConverse) &&
        Words is { Length:>=3 and <=600 } && Words.Trim()==Words && Words.Any(char.IsLetterOrDigit) &&
        CommunicationProfile.ValidSignal(Words) && !SpeechAttribution.QuotationRanges(Words).Any();

    internal bool Received(Reading state,string speaker,string listener)
    {
        if (ListenerId!=listener) return false;
        int earliest=Math.Max(0,state.Revision-4096);
        var heard=state.CharacterMemories.TakeLast(4096).LastOrDefault(m=>
            m.CharacterId==listener && m.SubjectId==speaker && m.SceneId==SceneId &&
            m.Kind=="heard-from" && m.Item==Words && !m.ReportedSpeech && !m.Confidential &&
            m.ReportedBy==null && m.Revision>earliest && m.Revision<=state.Revision);
        if (heard==null || !KnowledgeHistory.Current(state,heard) || heard.ObservedAt>state.Minute) return false;
        var turn=state.Turns[heard.Revision-1];
        if (turn.Revision!=heard.Revision || turn.FromSceneId!=SceneId || turn.Minute>state.Minute ||
            turn.ReportedSpeech || turn.Participation!=null || turn.Speech==null ||
            heard.TriggerActionId!=null && heard.TriggerActionId!=turn.ActionId ||
            !turn.Speech.Any(s=>s.CharacterId==speaker && s.Start>=0 && s.Length==Words.Length+2 &&
                s.Start<=turn.Passage.Length-s.Length &&
                turn.Passage.AsSpan(s.Start+1,Words.Length).SequenceEqual(Words))) return false;
        var identity=state.ExperienceHistory.FindLast(e=>e.Kind=="identity" && e.ActorId==listener &&
            e.SubjectId==speaker && e.Revision<=heard.Revision && e.Minute<=turn.Minute);
        return identity is not {State:not "recognized"} &&
            state.CharacterMemories.TakeLast(4096).Any(m=>m.Revision==heard.Revision && m.SceneId==SceneId &&
                m.CharacterId==speaker && m.SubjectId==listener && m.Kind=="said-to" && m.Item==Words &&
                m.TriggerActionId==heard.TriggerActionId && m.Language==heard.Language &&
                !m.ReportedSpeech && !m.Confidential && m.ReportedBy==null && KnowledgeHistory.Current(state,m));
    }
}
