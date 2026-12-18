using Numa.Core;

namespace Numa.Web.Services;

public sealed record ReaderPlans(NarrativeFreedom Freedom, IReadOnlyList<IntentionCard> Intentions,
    IReadOnlyList<string> Time,IReadOnlyList<string> Events)
{
    public const string ShowFollowUps = "reader:show-follow-ups";
    public bool MoreFollowUps { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<ChoiceCard> RelatedActions { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    internal Lazy<IReadOnlyDictionary<string, DecisionHint>>? RelatedHints { get; init; }
    public IReadOnlyList<string> Connections { get; init; }=[];
    public IReadOnlyList<string> Causes { get; init; }=[];
    // Reader-only. Never use as actor evidence or pass this record to a model.
    public IReadOnlyList<string> Recollections { get; init; }=[];
    public IReadOnlyDictionary<int,GoalAdvice> Routes { get; init; }=new Dictionary<int,GoalAdvice>();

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
            ? available ?? StoryEngine.Available(book.Book,state) : null;
        var related = ReaderSubjects.AdditionalChoices(book.Book, scene, state, pool, choices);
        var cards=ReaderIntentions.Visible(book.Book,scene,state,pool);
        var routes=new Dictionary<int,GoalAdvice>();
        foreach(var card in cards.Where(c=>!c.Order && c.ReadyAction==null))
            if(GoalPlanning.Next(book.Book,state,card.Label) is {} plan)routes[card.Id]=plan;
        return new(ReaderIntentions.Freedom(state),cards,StoryTime.Visible(book.Book,scene,state).Take(4).ToList(),events)
        {
            MoreFollowUps=pool?.Any(a=>a.FollowUp!=null && choices?.Any(c=>c.Id==a.Id)!=true)==true,
            RelatedActions = related,
            RelatedHints = pool is null || related.Count == 0 ? null :
                new(() => DecisionHint.For(book.Book, scene, state, related, pool, null)),
            Connections=SemanticWorld.NotebookConnections(book.Book,state).Context("",6),
            Causes=DecisionAnalysis.ObservedCauses(book.Book,state),
            Recollections=NarrativeDepth.ReaderRecollection(book.Book,state),
            Routes=routes
        };
    }
}
