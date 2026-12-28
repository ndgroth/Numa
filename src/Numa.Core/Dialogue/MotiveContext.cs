using System.Text.Json.Serialization;

namespace Numa.Core;

// The cue grounds the author's interpretation. Its presence by itself
// never establishes a resource, office, witness, belief or voluntary role.
public sealed record MotiveEvidence(string Source, string Reference, string Cue)
{
    public int Weight { get; init; } = 1;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Minimum { get; init; }

    public static IReadOnlyList<string> Sources { get; } = Array.AsReadOnly<string>(
        ["office","resources","custody","knowledge","audience","role","practice","obligation"]);

    public static bool SupportsPower(string source) => source is not ("practice" or "obligation") && Sources.Contains(source);

    internal bool Valid(BookEdition book, Scene scene, string actor, string topic, bool power)
    {
        if (!MotiveCue.Name(Reference) || Cue is not { Length: >= 6 and <= 240 } || Cue.Any(char.IsControl) ||
            !scene.Passage.Contains(Cue,StringComparison.Ordinal) || Weight is < 1 or > 3 ||
            power && (Weight!=1 || !SupportsPower(Source)) || Source!="resources" && Minimum!=null)
            return false;
        return Source switch
        {
            "office" => book.FactsById.TryGetValue(Reference,out var fact) &&
                (fact.KnownTo.Contains(actor) || fact.Relationship?.From == actor),
            "resources" => Minimum != null && book.SituationsById.TryGetValue(Reference,out var account) &&
                (account.SubjectId == actor || account.CounterpartyId == actor) &&
                !(Minimum<account.Minimum || Minimum>account.Maximum),
            "custody" => scene.Possessions.Any(item => item.Id == Reference) ||
                scene.InitialPlacements.Any(item => item.Id == Reference),
            "knowledge" or "obligation" => WorldStudy.FindPhrase(Cue,Reference,StringComparison.OrdinalIgnoreCase)>=0,
            "audience" => Reference!=actor && Reference!=scene.ViewpointId && scene.People.Any(p =>
                p.Id == Reference && p.ObservesActions && WorldStudy.FindPhrase(Cue,p.Name,StringComparison.Ordinal)>=0),
            "role" => scene.Actions.Any(a => a.Participation is { Kind:"agreed", Roles:{ } roles } grant &&
                grant.Scope.PartnerId==actor && grant.Scope.Activity==topic && roles.PartnerRole==Reference &&
                WorldStudy.FindPhrase(Cue,grant.Scope.Circumstances,StringComparison.OrdinalIgnoreCase)>=0),
            "practice" => scene.World?.Development?.Any(t=>t.Actor(scene)==actor && t.Key==Reference)==true,
            _ => false
        };
    }

    internal bool Active(BookEdition book, Scene scene, Reading state, string actor, string topic)
    {
        if (!SceneContinuity.Passage(scene,state).Contains(Cue,StringComparison.Ordinal)) return false;
        return Source switch
        {
            "office" => state.Facts.Contains(Reference),
            "resources" => Situations.Meets(state,new(Reference) { AtLeast=Minimum },actor),
            "custody" => state.PersonalItems.Any(i => i.SourceId==Reference && i.HolderId==actor &&
                i.Container==null && i.Placement==null && i.CarrierId==null && !i.Consumed),
            "knowledge" => KnowledgeHistory.Preferred(state,actor,Reference) is { } known &&
                book.FindScene(known.SceneId) is { } site && site.HistoryScope == scene.HistoryScope && site.Chapter <= scene.Chapter,
            "audience" when book.FormatVersion>=BookEdition.PerceptionFormat =>
                Attention.NoticesWatching(scene,state,actor,Reference),
            "audience" => scene.People.Any(p=>p.Id==Reference && !p.Masked) &&
                CharacterReality.Identity(state,actor,Reference) is not { State:not "recognized" } &&
                Attention.Sees(scene,Reference,actor) && Attention.Sees(scene,actor,Reference),
            "role" => ParticipationRules.HoldsRole(book,scene,state,actor,topic,Reference,Cue),
            "practice" => scene.World?.Development?.Any(t=>t.Actor(scene)==actor && t.Key==Reference &&
                CharacterGrowth.Known(scene,state,t) && CharacterGrowth.Meets(scene,state,t))==true,
            "obligation" => Negotiations.Known(state,actor).Any(p=>p.Status=="accepted" && !(p.Deadline<state.Minute) &&
                p.Debtor==actor && p.Creditor==scene.ViewpointId &&
                WorldStudy.FindPhrase(p.Terms,Reference,StringComparison.OrdinalIgnoreCase)>=0),
            _ => false
        };
    }
}

public sealed record MotiveContext
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MotiveEvidence? Desire { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MotiveEvidence? Inhibition { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MotiveEvidence? Power { get; init; }

    internal bool Valid(BookEdition book, Scene scene, string actor, string topic) =>
        (Desire!=null || Inhibition!=null || Power!=null) &&
        Desire?.Valid(book,scene,actor,topic,false)!=false && Inhibition?.Valid(book,scene,actor,topic,false)!=false &&
        Power?.Valid(book,scene,actor,topic,true)!=false;
}

public sealed record RelationshipExpense(string SituationId,decimal Amount);
public sealed record RelationshipObserver(string WitnessId,int Reputation);
public sealed record RelationshipRecovery(int EveryMinutes,int Retained);

public sealed record RelationshipEffects
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RelationshipExpense? Expense { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RelationshipObserver? Observer { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RelationshipRecovery? Recovery { get; init; }

    internal bool Valid(BookEdition book, Scene site, string actor, int shift) =>
        (Expense!=null || Observer!=null || Recovery!=null) &&
        (Expense==null || Expense.Amount>0 && !string.IsNullOrWhiteSpace(Expense.SituationId) &&
            book.SituationsById.TryGetValue(Expense.SituationId,out var account) &&
            account.SubjectId==actor && account.Minimum is >=0 &&
            (account.KnownTo==null || account.KnownTo.Contains(actor))) &&
        (Observer==null || Observer.Reputation is >=-1 and <=1 && Observer.WitnessId!=actor &&
            Observer.WitnessId!=site.ViewpointId && site.People.Any(p=>p.Id==Observer.WitnessId && p.ObservesActions)) &&
        (Recovery==null || Recovery.EveryMinutes is >=1 and <=525600 &&
            Recovery.Retained>=0 && Recovery.Retained<Math.Abs(shift));
}
