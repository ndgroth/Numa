using Numa.Core;

namespace Numa.Web.Services;

public sealed record ReaderPlans(NarrativeFreedom Freedom, IReadOnlyList<IntentionCard> Intentions,
    IReadOnlyList<string> Time,IReadOnlyList<string> Events)
{
    public const string ShowFollowUps = "reader:show-follow-ups";
    public bool MoreFollowUps { get; init; }
    public bool CanNotice { get; init; }

    // Linked narration is projected down to the actual character encounter by
    // VisibleText. A window or partial segment cannot certify the whole scene.
    internal static bool CanMarkPhrase(PublishedBook book, SavedRun save, string? current = null) =>
        ReaderIntentions.CanReflect(book.Book,book.Scene(save.State.SceneId).At(save.State),save.State) &&
        CompletePassage(book,save,current) != null;

    internal static string? CompletePassage(PublishedBook book, SavedRun save, string? current = null)
    {
        var state = save.State;
        var scene = book.Scene(state.SceneId).At(state);
        if (save.Moments[^1] is not { Detour:null, ReadThrough:null, Source:not (Moment.ReflectionSource or Moment.ComparisonSource) } ||
            book.Metadata.ChoiceWindows?.ContainsKey(scene.Id) == true || !ReaderIntentions.Available(scene,state) ||
            scene.ReplyReturn != null || ReaderIntentions.Freedom(state) != NarrativeFreedom.Free) return null;
        var passage = SceneContinuity.Passage(scene,state);
        return (current ?? PassageLayout.VisibleText(book,save)).Contains(passage,StringComparison.Ordinal) ? passage : null;
    }
    // The browser's native time picker always assumes a 24-hour day.
    public TimeOnly? TimeOfDay { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Lazy<WaitSchedule>? Waits { get; init; }
    public int RemainingIntentions => Math.Max(0, ReaderIntentions.MaximumIntentions - Intentions.Count);
    public int? NextOrderId { get; init; }
    public string? NextOrderLabel { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<ChoiceCard> RelatedActions { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    internal Lazy<IReadOnlyDictionary<string, DecisionHint>>? RelatedHints { get; init; }
    public IReadOnlyList<string> Connections { get; init; }=[];
    public IReadOnlyList<string> Causes { get; init; }=[];
    // Reader-only. Never use as actor evidence or pass this record to a model.
    public IReadOnlyList<string> Recollections { get; init; }=[];
    public IReadOnlyDictionary<int,GoalAdvice> Routes { get; init; }=new Dictionary<int,GoalAdvice>();
    public IReadOnlyList<int> ReviewableIntentions { get; init; } = [];

    public static ReaderPlans? For(PublishedBook book,SavedRun save) => For(book, save, null, save.Moments[^1].Menu);

    internal static ReaderPlans? For(PublishedBook book, SavedRun save,
        IReadOnlyList<StoryAction>? available, IReadOnlyList<ChoiceCard>? choices)
    {
        var state=save.State;
        var scene=book.Scene(state.SceneId).At(state);
        if (save.Moments[^1].Detour != null || !ReaderIntentions.Available(scene,state)) return null;
        var events = book.Book.Calendar?.Cues.Where(c => c.SceneId == scene.Id &&
            !state.Directives.Any(d => d.Event == c) && save.Moments[^1].Text.Contains(c.Evidence,StringComparison.Ordinal) &&
            PassageSafety.Allows(book.Book,scene,state,c.Label)).Take(4).Select(c=>c.Label).ToArray() ?? [];
        // An unanswered question can open a follow-up even without a fact,
        // an inventory change or a change in the weather.
        var pool=ReaderIntentions.Freedom(state)!=NarrativeFreedom.Faithful
            ? ReadingControls.AfterInterventions(scene,available ?? StoryEngine.Available(book.Book,state)) : null;
        // The notebook has no transient page position. Only the decision
        // on the final page may announce that the phrase was found.
        if (pool?.Any(a => a.FulfillsIntention != null) == true && ChoicePage.Project(book,save,pool) != null)
            pool = pool.Where(a => a.FulfillsIntention == null).ToArray();
        var related = ReaderSubjects.AdditionalChoices(book.Book, scene, state, pool, choices);
        var cards=ReaderIntentions.Visible(book.Book,scene,state,pool);
        var next = cards.Count == 0 ? null : ReaderIntentions.NextOrder(state, cards);
        // Resolving a saved instruction does not grant permission to disclose
        // an action. Only use wording already available to this reader.
        var label = next?.ReadyAction is { } id
            ? choices?.FirstOrDefault(c => c.Id == id)?.Label ?? related.FirstOrDefault(c => c.Id == id)?.Label
            : null;
        var routes=new Dictionary<int,GoalAdvice>();
        foreach(var card in cards.Where(c=>!c.Order && c.Cue==null && c.ReadyAction==null))
            if(GoalPlanning.Next(book.Book,state,card.Label) is {} plan)routes[card.Id]=plan;
        return new(ReaderIntentions.Freedom(state),cards,StoryTime.Visible(book.Book,scene,state).Take(4).ToList(),events)
        {
            CanNotice = CanMarkPhrase(book,save),
            ReviewableIntentions = pool != null && cards.Any(c => c is { Cue:not null, ReadyAction:null }) &&
                CompletePassage(book,save) is { } passage
                ? ReadingConnections.Candidates(book.Book,scene,state,passage,pool).Select(c => c.Revision).ToArray() : [],
            TimeOfDay = book.Book.Calendar is null or { MinutesPerDay: 1440 }
                ? TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(state.Minute % 1440)) : null,
            Waits = new(() => WaitSchedule.For(book.Book, scene, state)),
            NextOrderId = next?.Id,
            NextOrderLabel = label,
            MoreFollowUps=pool?.Any(a=>a.FollowUp!=null && choices?.Any(c=>c.Id==a.Id)!=true)==true,
            RelatedActions = related,
            RelatedHints = pool is null || related.Count == 0 ? null :
                new(() => DecisionHint.For(book, scene, state, related, pool, null)),
            Connections=SemanticWorld.NotebookConnections(book.Book,state).Context("",6),
            Causes=CurrentCauses(book.Book,scene,state,choices,pool),
            Recollections=NarrativeDepth.ReaderRecollection(book.Book,state),
            Routes=routes
        };
    }

    private static IReadOnlyList<string> CurrentCauses(BookEdition book, Scene scene, Reading state,
        IReadOnlyList<ChoiceCard>? choices, IReadOnlyList<StoryAction>? available)
    {
        var consequences = DecisionAnalysis.ObservedCauses(book,state);
        if (choices == null || available == null) return consequences;
        var earned = from card in choices
                     let action = available.FirstOrDefault(a => a.Id == card.Id)
                     where action != null
                     let earlier = ReadingConnections.EarlierChoice(book,scene,state,action)
                     where earlier != null && PassageSafety.Allows(book,scene,state,card.Label)
                     select $"{earlier} → {card.Label}";
        return earned.Concat(consequences).Distinct(StringComparer.Ordinal).Take(4).ToArray();
    }
}
