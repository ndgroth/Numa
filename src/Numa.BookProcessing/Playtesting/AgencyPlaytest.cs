using Numa.Core;

namespace Numa.BookStudio;

// Per-pair evidence belongs to the compiler only. Reports retain counts,
// never the private condition, action IDs, outcomes or submitted words.
internal sealed record AgencyTrial(string Status,int Steps=0,string? LaterSceneId=null,string? LaterActionId=null,
    bool FirstEarned=false,bool Suggested=false)
{
    internal bool Verified => Status == "verified";
}

internal sealed partial class AgencyPlaytest
{
    private static int ApproachLimit(BookEdition edition) => edition.FormatVersion>=BookEdition.NetworkFormat ? 256 : 112;
    private const int Horizon = 16;
    private readonly BookEdition book;
    private readonly Func<string?,Reading> start;
    private readonly Dictionary<string,Reading> openings = new(StringComparer.Ordinal);

    internal AgencyPlaytest(BookEdition book) : this(book,id => StoryEngine.Start(book,id)) { }
    internal AgencyPlaytest(StoryPackage package) : this(package.Book,package.StartReading) { }
    internal AgencyPlaytest(BookEdition book,Func<string?,Reading> start) => (this.book,this.start) = (book,start);

    internal static AgencyTrial Probe(StoryPackage package,string sceneId,string firstId,string secondId,
        CancellationToken token=default,string? expectedLaterId=null,string? expectedLaterSceneId=null) =>
        new AgencyPlaytest(package).Probe(sceneId,firstId,secondId,token,expectedLaterId,expectedLaterSceneId);

    internal static AgencyTrial Probe(BookEdition book,string sceneId,string firstId,string secondId,
        CancellationToken token=default,string? expectedLaterId=null,string? expectedLaterSceneId=null) =>
        new AgencyPlaytest(book).Probe(sceneId,firstId,secondId,token,expectedLaterId,expectedLaterSceneId);

    // Reuse real opening states between proposals on one immutable edition.
    // Never start at a requested scene by editing the state or its facts.
    internal AgencyTrial Probe(string sceneId,string firstId,string secondId,CancellationToken token=default,
        string? expectedLaterId=null,string? expectedLaterSceneId=null)
    {
        token.ThrowIfCancellationRequested();
        if (book.FindScene(sceneId) is not { Ending:false } target || firstId == secondId)
            return new("rejected");
        var reached = false;
        foreach (var state in Visits(target,token))
        {
            reached = true;
            var trial = Compare(book,state,firstId,secondId,token,expectedLaterId,expectedLaterSceneId);
            if (trial.Status != "unavailable") return trial;
        }
        return new(reached ? "unavailable" : "unreached");
    }

    private IEnumerable<Reading> Visits(Scene target,CancellationToken token)
    {
        foreach (var origin in Openings(target,token))
        {
            var state = origin;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int step=0;step<=ApproachLimit(book);step++)
            {
                token.ThrowIfCancellationRequested();
                var scene = book.FindScene(state.SceneId)!;
                if (!SameRoute(target,scene) || scene.Ending || !seen.Add(scene.Id)) break;
                if (scene.Id == target.Id)
                {
                    yield return state;
                    break;
                }
                if (step == ApproachLimit(book) || Forward(book,scene,StoryEngine.Available(book,state),null,target.Id) is not {} next ||
                    Play(book,state,next) is not {} advanced) break;
                state = advanced;
            }
        }
    }

    private IEnumerable<Reading> Openings(Scene target,CancellationToken token)
    {
        Reading Open(string? scenario)
        {
            var key = scenario ?? "";
            if (!openings.TryGetValue(key,out var state)) openings.Add(key,state=start(scenario));
            return state;
        }
        var initial = Open(null);
        var opening = book.FindScene(initial.SceneId)!;
        if (SameRoute(target,opening)) yield return initial;
        foreach (var choice in StoryEngine.Available(book,initial)
            .Where(a => a.To != opening.Id && a.To is {} id && book.FindScene(id) is {} next && SameRoute(target,next))
            .OrderByDescending(a => a.To == target.Id).Take(4))
        {
            token.ThrowIfCancellationRequested();
            if (Play(book,initial,choice) is {} entry) yield return entry;
        }
        foreach (var scenario in book.Scenarios.Where(s => s.Id != initial.ScenarioId &&
            book.FindScene(s.Scene) is {} scene && SameRoute(target,scene)).Take(4))
        {
            token.ThrowIfCancellationRequested();
            yield return Open(scenario.Id);
        }
    }

    private static bool SameRoute(Scene origin,Scene next) =>
        origin.ViewpointId == next.ViewpointId && origin.HistoryScope == next.HistoryScope;

    private static StoryAction? Forward(BookEdition book,Scene scene,IReadOnlyList<StoryAction> allowed,
        IReadOnlyList<StoryAction>? other,string? target) =>
        allowed.Where(a => a.To is {} id && id != scene.Id && book.FindScene(id) is {} next && SameRoute(scene,next) &&
            (ReadingControls.Continue(a) || Decision(a)) && !ReadingControls.AtIntervention(scene,a.Id) &&
            (other == null || other.Any(b => b.Id == a.Id && b.Label == a.Label && b.To == a.To)))
            .OrderByDescending(a => a.To == target).ThenByDescending(ReadingControls.Continue).FirstOrDefault();

    private static bool Decision(StoryAction action) => RouteReview.IsSceneChoice(action) && !action.IsIncidental;

    private static Reading? Play(BookEdition book,Reading state,StoryAction action)
    {
        try
        {
            var after = StoryEngine.Apply(book,state,action.Id);
            var turn = after.Turns[^1];
            return after.Revision == state.Revision+1 && turn.Revision == after.Revision && turn.ActionId == action.Id &&
                turn.Label == action.Label && turn.FromSceneId == state.SceneId && turn.SceneId == after.SceneId &&
                after.Branch == null && ReadingWorld.Position(after)<0 ? after : null;
        }
        catch (InvalidOperationException) { return null; }
    }

    internal static bool VisibleChange(BookEdition book,Scene scene,Reading left,Reading right) =>
        !Situations.Visible(book,scene,left).SequenceEqual(Situations.Visible(book,scene,right)) ||
        !EmotionalContinuity.ObservableBehavior(book,scene,left).SequenceEqual(EmotionalContinuity.ObservableBehavior(book,scene,right)) ||
        !SceneContinuity.VisibleConditions(book,scene,left).SequenceEqual(SceneContinuity.VisibleConditions(book,scene,right));

    private static AgencyTrial Compare(BookEdition book,Reading origin,string firstId,string secondId,CancellationToken token,
        string? expectedLaterId=null,string? expectedLaterSceneId=null,Action<Reading,Reading>? observe=null,bool includeMenu=false)
    {
        token.ThrowIfCancellationRequested();
        var site = book.FindScene(origin.SceneId)!;
        var available = ReadingControls.AfterInterventions(site,StoryEngine.Available(book,origin));
        if (available.FirstOrDefault(a => a.Id == firstId) is not {} first ||
            available.FirstOrDefault(a => a.Id == secondId) is not {} second) return new("unavailable");
        if (!Decision(first) || !(Decision(second) || ReadingControls.Continue(second)) ||
            StoryEngine.MatchAction(available,first.Label) != first.Id ||
            !ReadingControls.Continue(second) && StoryEngine.MatchAction(available,second.Label) != second.Id ||
            !VisibleLabel(book,site,origin,first,includeMenu) || !VisibleLabel(book,site,origin,second,includeMenu))
            return new("rejected");
        if (Play(book,origin,first) is not {} left || Play(book,origin,second) is not {} right) return new("rejected");

        // A local action can be tested against skipping it. The same
        // onward action must also work on the branch that stayed behind.
        if (left.SceneId == site.Id && right.SceneId != site.Id)
        {
            if (Play(book,left,second) is not {} moved) return new("separated");
            left = moved;
        }
        else if (right.SceneId == site.Id && left.SceneId != site.Id)
        {
            if (Play(book,right,first) is not {} moved) return new("separated");
            right = moved;
        }

        observe?.Invoke(left,right);
        bool difference = false, visitedTarget = expectedLaterSceneId == null;
        int rejected = 0;
        AgencyTrial Stop(string status,int n) => new(rejected == 0 ? status : "rejected",n);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int step=left.SceneId == site.Id ? 0 : 1;step<=Horizon;step++)
        {
            token.ThrowIfCancellationRequested();
            var scene = book.FindScene(left.SceneId)!;
            if (left.SceneId != right.SceneId || !SameRoute(site,scene) || scene.Chapter < site.Chapter ||
                !seen.Add(scene.Id)) return Stop("separated",step);
            if (scene.Ending) return Stop(!visitedTarget ? "unreached" : difference ? "observed" : "cosmetic",step);
            var a = ReadingControls.AfterInterventions(scene,StoryEngine.Available(book,left));
            var b = ReadingControls.AfterInterventions(scene,StoryEngine.Available(book,right));
            if (step>0 && scene.Id != site.Id)
            {
                var one = a.Where(Decision).ToDictionary(c => c.Id,StringComparer.Ordinal);
                var two = b.Where(Decision).ToDictionary(c => c.Id,StringComparer.Ordinal);
                var exclusive = one.Keys.Except(two.Keys).Concat(two.Keys.Except(one.Keys)).ToArray();
                difference |= exclusive.Length > 0 || VisibleChange(book,scene,left,right);
                if (expectedLaterSceneId == null || scene.Id == expectedLaterSceneId)
                {
                    visitedTarget = true;
                    foreach (var id in exclusive)
                    {
                        bool firstEarned = one.ContainsKey(id);
                        if (expectedLaterId != null && (!firstEarned || id != expectedLaterId)) continue;
                        if (!scene.Actions.Any(c => c.Id == id) &&
                            !book.Rules.Any(r => r.Action.Id == id && r.AppliesTo(scene))) continue;
                        token.ThrowIfCancellationRequested();
                        var action = firstEarned ? one[id] : two[id];
                        var trial = Confirm(book,scene,firstEarned ? left : right,firstEarned ? right : left,action,step,firstEarned);
                        // A conflicting label can defeat this proof without
                        // ruling out a different exclusive action. Keep the
                        // expensive round trips bounded across the whole walk.
                        if (trial.Verified || expectedLaterId != null || ++rejected == 3) return trial;
                    }
                }
            }
            if (step == Horizon) break;
            var shared = Forward(book,scene,a,b,expectedLaterSceneId);
            if (shared == null || Play(book,left,shared) is not {} nextLeft || Play(book,right,shared) is not {} nextRight)
                return Stop("separated",step);
            left = nextLeft;
            right = nextRight;
        }
        return Stop("limited",Horizon);
    }

    private static AgencyTrial Confirm(BookEdition book,Scene scene,Reading allowed,Reading denied,
        StoryAction action,int step,bool firstEarned)
    {
        var before = EditionPlaytest.Restore(allowed);
        var skipped = EditionPlaytest.Restore(denied);
        if (ConfirmAction(book,scene,before,action,[skipped]) == null) return new("rejected",step);
        bool suggested = StoryEngine.Suggest(book,before).Any(c => c.Id == action.Id && c.Label == action.Label);
        return new("verified",step,scene.Id,action.Id,firstEarned,suggested);
    }

    private static bool Exposed(IEnumerable<StoryAction> allowed,StoryAction action) =>
        allowed.Any(a => a.Id == action.Id || StoryEngine.MatchAction([a],action.Label) != null);

    // Older books sometimes store a hidden completion marker verbatim under
    // the same wording as a public button. Only a menu actually produced at
    // this revision can establish that the label was shown. This exception
    // applies solely to offline evaluation, never to prose or to providers.
    private static bool VisibleLabel(BookEdition book,Scene scene,Reading state,StoryAction action,bool includeMenu)=>
        PassageSafety.Allows(book,scene,state,action.Label) || includeMenu &&
        StoryEngine.Suggest(book,state).Any(a=>a.Id==action.Id && a.Label==action.Label);

    // Callers supply reloaded states from the same encounter. A missing
    // suggestion alone cannot establish that another path lost a choice.
    private static Reading? ConfirmAction(BookEdition book,Scene scene,Reading before,StoryAction action,
        IReadOnlyList<Reading> denied,bool includeMenu=false)
    {
        var choices = StoryEngine.Available(book,before);
        if (!choices.Any(a => a.Id == action.Id && a.Label == action.Label) ||
            !VisibleLabel(book,scene,before,action,includeMenu) || StoryEngine.MatchAction(choices,action.Label) != action.Id)
            return null;
        foreach (var skipped in denied)
        {
            if (Exposed(StoryEngine.Available(book,skipped),action)) return null;
            try
            {
                _ = StoryEngine.Apply(book,skipped,action.Id);
                return null;
            }
            catch (InvalidOperationException) { }
        }
        if (Play(book,before,action) is not {} played || string.IsNullOrWhiteSpace(played.Turns[^1].Passage) ||
            !SameRoute(scene,book.FindScene(played.SceneId)!)) return null;
        var restored = EditionPlaytest.Restore(played);
        if (restored.SceneId != played.SceneId || restored.Revision != played.Revision ||
            restored.Turns[^1].ActionId != action.Id || restored.Turns[^1].Passage != played.Turns[^1].Passage ||
            !restored.Facts.SequenceEqual(played.Facts)) return null;
        return restored;
    }
}
