namespace Numa.Core;

// Each condition is a perception of the acting character. A third
// person's unexpressed beliefs and the reader's knowledge are irrelevant.
public sealed record AudienceCondition(string ObserverId,string Condition,string Tactic,string Cue)
{
    public const int Limit=4;

    internal bool Valid(Scene site,string actor)
    {
        if (ObserverId==actor || ObserverId==site.ViewpointId || Condition is not ("present" or "watching" or "earshot" or "aware") ||
            Tactic is not ("hold" or "reveal" or "divert") || Cue is not {Length:>=6 and <=240} ||
            Cue!=Cue.Trim() || Cue.Any(char.IsControl) || !site.Passage.Contains(Cue,StringComparison.Ordinal) ||
            site.People.Find(p=>p.Id==ObserverId) is not {} person ||
            !person.Aliases.Append(person.Name).Any(name=>WorldStudy.FindPhrase(Cue,name,StringComparison.OrdinalIgnoreCase)>=0))
            return false;
        return Condition switch
        {
            "watching" => person.ObservesActions,
            "earshot" => person.HearsSpeech,
            _ => true
        };
    }

    internal bool Applies(BookEdition book,Scene site,Reading state,string actor,string topic)
    {
        if (Condition=="watching") return Attention.NoticesWatching(site,state,actor,ObserverId);
        if (!CharacterReality.ActorPresent(site,state,ObserverId) ||
            CharacterReality.Identity(state,actor,ObserverId) is {State:not "recognized"} ||
            !Attention.Sees(site,ObserverId,actor,watchingThisAction:true)) return false;
        return Condition switch
        {
            "present"=>true,
            // This establishes exposure to ordinary speech. It never credits
            // understanding or knowledge of anything that has not been said.
            "earshot"=>site.People.Any(p=>p.Id==ObserverId && WorldRules.Listens(site,p)) &&
                Attention.SoundReaches(site,state,actor,ObserverId),
            "aware"=>SharedAccount(book,site,state,actor,topic),
            _=>false
        };
    }

    private bool SharedAccount(BookEdition book,Scene site,Reading state,string actor,string topic)
    {
        // A complete statement from this person, or an account the actor
        // directly addressed to them, gives a reason to expect familiarity.
        // A private memory belonging to the other person never does.
        var after=state.ExperienceHistory.TakeLast(4096).LastOrDefault(e=>e.Kind=="identity" &&
            e.ActorId==actor && e.SubjectId==ObserverId && e.State!="recognized" &&
            e.Revision<=state.Revision && e.Minute<=state.Minute)?.Revision ?? -1;
        bool Local(string id)=>book.FindScene(id) is {} source && source.ViewpointId==site.ViewpointId &&
            source.HistoryScope==site.HistoryScope && source.Chapter<=site.Chapter;
        // The speaker receives this estimate for an addressed listener.
        // A silent bystander's private receipt cannot generate the estimate.
        if (state.SocialHistory.TakeLast(4096).LastOrDefault(s=>s.Revision>after && s.Revision<=state.Revision &&
            s.Minute<=state.Minute && s.ActorId==actor && s.SubjectId==ObserverId &&
            s.Estimate is {Aspect:"heard",AboutId:null} heard && heard.Topic==topic &&
            heard.SubjectId==ObserverId && Local(s.SceneId)) is {} notice &&
            CharacterDeliberation.CurrentEstimate(state,notice)) return true;
        return state.CharacterMemories.TakeLast(4096).Any(m=>m.CharacterId==actor && m.Topic==topic &&
            m.Revision>after && m.Revision<=state.Revision && !m.Item.EndsWith('?') &&
            (m.SubjectId==ObserverId && m.ReportedBy==ObserverId && m.Kind is "account-heard" or "account-correction" ||
             m.SubjectId==ObserverId && m.Kind is "heard-from" or "overheard-speech" ||
             m.SubjectId==actor && m.AddressedTo?.Contains(ObserverId)==true) &&
            Local(m.SceneId) && KnowledgeHistory.LearnedMinute(state,m)<=state.Minute && KnowledgeHistory.Current(state,m));
    }
}

public sealed record RelationshipAudience(IReadOnlyList<AudienceCondition> Conditions,bool HoldByDefault,
    RelationshipPath? Reveal,RelationshipPath? Divert)
{
    internal bool Valid(Scene site,string actor) =>
        Conditions is {Count:>=1 and <=AudienceCondition.Limit} &&
        Conditions.All(c=>c!=null && c.Valid(site,actor)) &&
        Conditions.DistinctBy(c=>(c.ObserverId,c.Condition)).Count()==Conditions.Count &&
        Conditions.Any(c=>c.Tactic=="reveal")== (Reveal!=null) &&
        Conditions.Any(c=>c.Tactic=="divert")== (Divert!=null) &&
        (!HoldByDefault || Reveal!=null || Divert!=null);

    // A reason to withhold takes priority over an invitation to reveal.
    // The usual route remains available when no reviewed condition matches.
    internal string? Decision(BookEdition book,Scene site,Reading state,string actor,string topic)
    {
        string? selected=null;
        foreach (var rule in Conditions)
        {
            if (!rule.Applies(book,site,state,actor,topic)) continue;
            if (rule.Tactic=="hold") return "hold";
            if (selected==null || rule.Tactic=="divert") selected=rule.Tactic;
        }
        return selected ?? (HoldByDefault ? "hold" : null);
    }
}
