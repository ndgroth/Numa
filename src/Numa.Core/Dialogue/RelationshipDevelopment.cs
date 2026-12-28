using System.Text.Json.Serialization;

namespace Numa.Core;

// Two reviewed tendencies compete at a later encounter. Keys connect
// evidence across periods. The cast's trait names and explanations stay
// in the editorial project, outside the edition and reading.
public sealed record RelationshipDevelopment(string Focus, string Counter, int Strength, int CounterStrength, int Shift,
    string Topic, string SceneId, string Cue, int Delay, RelationshipPath Pursue, RelationshipPath Reconsider)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Practice { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MotiveContext? Context { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RelationshipPath? Compromise { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RelationshipExpectations? Expectations { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ConcealedMotive? Concealment { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RelationshipAudience? Audience { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ObserverAttention? Attention { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ObserverAdaptation? Adaptation { get; init; }

    internal RelationshipPath Outcome(RelationshipMove move) => move.Tactic switch
    {
        "reveal"=>Audience!.Reveal!,
        "divert"=>Audience!.Divert!,
        "attend"=>Attention!.Attend,
        "redirect"=>Attention!.Redirect,
        "practised"=>Adaptation!.Practised,
        "cope"=>Adaptation!.Cope,
        _=>move.Guarded ? Concealment!.Tactic : move.Compromise ? Compromise! : move.Reconsider ? Reconsider : Pursue
    };

    public IEnumerable<StoryEventRule> Plans(CharacterResponse response)
    {
        // A tie favours the less demanding alternative. All options
        // undergo the existing schedule, location and initiative checks.
        yield return Option(true, Reconsider, CounterStrength);
        if (Compromise is { } middle)
            yield return Option(false, middle, Math.Min(Strength, CounterStrength), true);
        if (Concealment is {} concealment)
            yield return Option(false, concealment.Tactic, Strength, guarded:true);
        if (Audience?.Reveal is {} reveal)
            yield return Option(false,reveal,Strength,tactic:"reveal");
        if (Audience?.Divert is {} divert)
            yield return Option(false,divert,Strength,tactic:"divert");
        if (Attention?.Attend is {} attend)
            yield return Option(false,attend,Strength,tactic:"attend");
        if (Attention?.Redirect is {} redirect)
            yield return Option(false,redirect,Strength,tactic:"redirect");
        if (Adaptation?.Practised is {} practised)
            yield return Option(false,practised,Strength,tactic:"practised");
        if (Adaptation?.Cope is {} cope)
            yield return Option(false,cope,CounterStrength,tactic:"cope");
        yield return Option(false, Pursue, Strength);

        StoryEventRule Option(bool restraint, RelationshipPath path, int strength, bool compromise=false,bool guarded=false,
            string? tactic=null)
        {
            var group = "relationship." + response.Id;
            var witnesses = new List<string> { response.SubjectId };
            var reactions = new List<EventReaction>();
            if (path.Trust != 0) reactions.Add(new(response.SubjectId, path.Action, Trust:path.Trust));
            if (path.Effects?.Observer is { } observer)
            {
                witnesses.Add(observer.WitnessId);
                if (observer.Reputation != 0)
                    reactions.Add(new(observer.WitnessId, path.Action, Reputation:observer.Reputation));
            }
            // Actual witnesses are evaluated separately at execution. Someone
            // the actor never noticed may still observe the chosen action.
            if (Audience?.Conditions is {} conditions)
                foreach (var member in conditions.OfType<AudienceCondition>())
                    if (!witnesses.Contains(member.ObserverId)) witnesses.Add(member.ObserverId);
            if (Attention?.HideFrom is {} person && !witnesses.Contains(person)) witnesses.Add(person);
            var suffix=tactic switch
            {
                "reveal"=>".e","divert"=>".f","attend"=>".g","redirect"=>".h",
                "practised"=>".i","cope"=>".j",
                _=>guarded ? ".d" : compromise ? ".c" : restraint ? ".b" : ".a"
            };
            return new(group+suffix, null, response.ActorId, SceneId, path.Action)
            {
                PlanId = group, OnEntry = [SceneId], Delay = Delay, Evidence = Cue, Permanent = true,
                Witnesses = witnesses, Topic = path.Effects?.Observer == null && Audience==null ? null : Topic,
                Discoveries = [new(SceneId, path.Action) { Sense = "sight" }],
                Initiative = new(3 + strength)
                {
                    Cost = path.Cost, Relationship = new(response.Id, restraint)
                    {
                        Compromise=compromise, Guarded=guarded,
                        AudienceTactic=tactic is "reveal" or "divert" ? tactic : null,
                        AttentionTactic=tactic is "attend" or "redirect" ? tactic : null,
                        AdaptationTactic=tactic is "practised" or "cope" ? tactic : null
                    }
                },
                Practice = Practice == null || compromise || guarded || tactic!=null ? null : new(Practice, restraint ? -1 : 1),
                Reactions = reactions.Count==0 ? null : reactions,
                SituationChanges = path.Effects?.Expense is { Amount:>0 } expense ?
                    [new(expense.SituationId) { Delta = -expense.Amount, Evidence=path.Action }] : []
            };
        }
    }
}

public sealed record RelationshipExpectations(int FadeMinutes,IReadOnlyList<ExpectationEncounter> Encounters);
public sealed record ExpectationEncounter(StoryTrigger Choice,string Effect,string Cue,int Weight=1,
    StoryTrigger? Addresses=null);

public sealed record RelationshipPath(string Action, int Cost, int Trust, ResponseRecall Recall)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public RelationshipEffects? Effects { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int AfterShift { get; init; }
}
public sealed record RelationshipMove(string ResponseId, bool Reconsider)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Compromise { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Guarded { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AudienceTactic { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AttentionTactic { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AdaptationTactic { get; init; }
    [JsonIgnore] internal string? Tactic => AudienceTactic ?? AttentionTactic ?? AdaptationTactic;
}

public sealed partial record Initiative
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RelationshipMove? Relationship { get; init; }
}

internal sealed partial class ResponseIndex
{
    private readonly Dictionary<string, CharacterResponse> developing;
    private readonly ILookup<(string Actor, string Subject, string Track), CharacterResponse> tendencies;
    private readonly ILookup<string, ReturnChoice> laterChoices;
    private readonly HashSet<string> laterShifts;

    private static void ValidateDevelopment(BookEdition book, CharacterResponse response, Scene cause, Scene effect,
        RelationshipDevelopment development, int format)
    {
        if (format < BookEdition.ThematicDevelopmentFormat || !Text(development.Focus, 80) ||
            !Text(development.Counter, 80) || development.Focus == development.Counter ||
            development.Strength is < 1 or > 4 || development.CounterStrength is < 1 or > 4 ||
            development.Shift is < -3 or > 3 or 0 ||
            !Text(development.Topic, 80) || !Text(development.SceneId, 200) ||
            !Text(development.Cue, 240) || development.Cue.Length < 6 ||
            WorldStudy.FindPhrase(development.Cue, development.Topic, StringComparison.OrdinalIgnoreCase) < 0 ||
            development.Delay is < 1 or > 1440 ||
            book.FindScene(development.SceneId) is not { Ending:false, Interventions.Count:0, ReplyReturn:null } site ||
            site.ViewpointId != response.SubjectId || cause.HistoryScope != effect.HistoryScope ||
            site.HistoryScope != effect.HistoryScope || site.Chapter <= effect.Chapter ||
            !site.People.Any(p => p.Id == response.ActorId) || !site.Passage.Contains(development.Cue, StringComparison.Ordinal) ||
            development.Pursue == null || development.Reconsider == null ||
            development.Pursue.Action == development.Reconsider.Action)
            throw new BookValidationException($"'{response.Id}' needs two directed tendencies and an evidenced later encounter.");

        if (development.Context!=null && (format<BookEdition.MotiveFormat ||
                !development.Context.Valid(book,site,response.ActorId,development.Topic)) ||
            development.Compromise!=null && development.Context is not { Desire:not null, Inhibition:not null } &&
            development.Expectations==null)
            throw new BookValidationException($"'{response.Id}' needs local evidence for each motive and source of authority.");
        if (development.Audience is {} audience &&
            (format<BookEdition.PerceptionFormat || !audience.Valid(site,response.ActorId)))
            throw new BookValidationException($"'{response.Id}' needs a cited audience and matching actions at the later encounter.");
        var actions=new HashSet<string>(StringComparer.Ordinal);
        var choices=new HashSet<string>(StringComparer.Ordinal);
        var alternatives = development.Plans(response).ToArray();
        foreach (var option in alternatives)
        {
            var path=development.Outcome(option.Initiative!.Relationship!);
            if (path.Cost is < 0 or > 7 || path.Trust is < -1 or > 1 || path.AfterShift is < -2 or > 2 ||
                path.Effects!=null && (format<BookEdition.MotiveFormat || !path.Effects.Valid(book,site,response.ActorId,path.AfterShift)) ||
                !Text(path.Action, 240) || !actions.Add(path.Action) ||
                SpeechAttribution.QuotationRanges(path.Action).Any() || path.Recall == null)
                throw new BookValidationException($"'{response.Id}' needs distinct observable actions and bounded costs.");
            ValidateRecall(book, response, cause, site, path.Recall, format);
            if (format>=BookEdition.MotiveFormat && !choices.Add(StoryEngine.MatchText(path.Recall.Label)))
                throw new BookValidationException($"'{response.Id}' needs distinct later choices.");
        }
        if (book.Plans[alternatives[0].PlanId!].Count() != alternatives.Length)
            throw new BookValidationException($"'{response.Id}' needs a matching set of competing initiatives.");
        foreach (var expected in alternatives)
        {
            if (!book.EventsById.TryGetValue(expected.Id, out var actual) ||
                actual.ActorId != response.ActorId || actual.SiteSceneId != site.Id || actual.PlanId != expected.PlanId ||
                actual.Delay != expected.Delay || actual.Evidence != expected.Evidence ||
                actual.Initiative != expected.Initiative || actual.Practice != expected.Practice ||
                !actual.OnEntry.SequenceEqual(expected.OnEntry) || !actual.Witnesses.SequenceEqual(expected.Witnesses) ||
                !(actual.Reactions ?? []).SequenceEqual(expected.Reactions ?? []) ||
                !actual.Discoveries.SequenceEqual(expected.Discoveries) || !actual.Permanent ||
                actual.Intention != expected.Intention || actual.Trigger != null || actual.Exchange != null ||
                actual.Add.Count != 0 || actual.Remove.Count != 0 || actual.Topic!=expected.Topic ||
                !actual.SituationChanges.SequenceEqual(expected.SituationChanges))
                throw new BookValidationException($"'{response.Id}' has a substituted initiative or outcome.");
        }
    }
}
