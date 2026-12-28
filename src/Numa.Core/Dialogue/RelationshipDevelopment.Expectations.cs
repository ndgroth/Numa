namespace Numa.Core;

internal sealed partial class ResponseIndex
{
    private readonly Dictionary<string,Dictionary<string,ExpectationEncounter>> expectationSites;
    private readonly HashSet<StoryTrigger> expectationSignals;
    internal bool IsExpectationSignal(Scene scene,StoryAction action) =>
        expectationSignals.Count>0 && expectationSignals.Contains(new(scene.Id,action.Id));

    // The intent behind a gesture is an editorial interpretation. The actor
    // can see only the actual, cited gesture. Never treat a speech fragment,
    // a private thought or a participation decision as that gesture.
    private static void ValidateExpectations(BookEdition book, CharacterResponse response, Scene effect,
        RelationshipExpectations plan, Func<StoryTrigger,Scene> siteOf, int format)
    {
        if (format<BookEdition.ExpectationFormat || plan.FadeMinutes is <1 or >525600 ||
            plan.Encounters is not {Count:>=2 and <=ExpectationHistory.Limit})
            throw new BookValidationException($"'{response.Id}' needs two to eight distinct encounters and a fading interval.");
        var known=new Dictionary<string,ExpectationEncounter>(StringComparer.Ordinal);
        var chapter=effect.Chapter;
        var observations=0;
        var development=response.DevelopmentPlan!;
        var encounter=book.FindScene(development.SceneId)!;
        var before=0;
        var changesDirection=false;
        string? initialDirection=null;
        foreach (var item in plan.Encounters)
        {
            if (item?.Choice==null || !Text(item.Cue,240) || item.Cue.Length<6 ||
                item.Effect is not ("supports" or "challenges" or "reconsiders" or "resolves") ||
                item.Weight is <1 or >3 || item.Effect=="resolves" && item.Weight!=1)
                throw new BookValidationException($"'{response.Id}' needs a cited observation, correction or repair.");
            var scene=siteOf(item.Choice);
            var action=scene.Actions.First(a=>a.Id==item.Choice.ActionId);
            if (scene.Id==effect.Id || scene.HistoryScope!=effect.HistoryScope || scene.Chapter<chapter ||
                scene.Interventions.Count!=0 || scene.ReplyReturn!=null || item.Choice==response.Repair ||
                scene.People.All(p=>p.Id!=response.ActorId || !p.ObservesActions) ||
                action.Participation!=null || action.Account!=null || action.Speech.Count!=0 || action.Quiet ||
                SpeechAttribution.QuotationRanges(item.Cue).Any() ||
                !action.Passage.Contains(item.Cue,StringComparison.Ordinal) || !known.TryAdd(scene.Id,item))
                throw new BookValidationException($"'{response.Id}' needs a visible decision from a distinct later encounter with this same observer.");
            chapter=scene.Chapter;
            bool timely=scene.Chapter<encounter.Chapter || scene.Chapter==encounter.Chapter &&
                (scene.Id!=encounter.Id || action.To==null && action.Minutes<development.Delay);
            if (item.Effect is "supports" or "challenges" && item.Addresses==null)
            {
                observations++;
                if (timely)
                {
                    before++;
                    initialDirection??=item.Effect;
                    changesDirection|=initialDirection!=item.Effect;
                }
                continue;
            }
            if (item.Effect is not ("reconsiders" or "resolves") || item.Addresses?.SceneId is not {} id ||
                scene.Id==id || !known.TryGetValue(id,out var earlier) || earlier.Choice!=item.Addresses ||
                earlier.Effect=="resolves")
                throw new BookValidationException($"'{response.Id}' must revise or settle a specific earlier observation.");
            if (timely && item.Effect=="reconsiders") changesDirection=true;
        }
        if (observations<2)
            throw new BookValidationException($"'{response.Id}' needs at least two independent observations.");
        if (development.Compromise!=null && development.Context is not {Desire:not null,Inhibition:not null} &&
            (before<2 || !changesDirection))
            throw new BookValidationException($"'{response.Id}' needs two potentially conflicting readings before the mixed initiative.");
    }

    internal readonly record struct Outlook(int Hope,int Concern)
    {
        internal bool Conflicted => Hope>0 && Concern>0;
        internal int Balance => Hope-Concern;
    }

    // Reconstruct from the approved reply and its subsequent witnessed
    // decisions. Nothing about the observer's private forecast is serialized
    // into the journal. Undo, replay and counterfactuals use the same receipts.
    private Outlook Expectations(BookEdition book,Scene current,Reading state,CharacterResponse response,int reply)
    {
        if (response.DevelopmentPlan?.Expectations is not {} plan || reply<1 ||
            state.Branch!=null || ReadingWorld.Position(state)>=0 ||
            reply<=state.Revision-Horizon || state.Turns.Count!=state.Revision) return default;
        var signals=expectationSites[response.Id];
        var history=new ExpectationHistory();
        var votes=new Dictionary<string,(int Revision,int Minute,int Weight,string Direction)>(StringComparer.Ordinal);
        var seen=new HashSet<string>(StringComparer.Ordinal);
        int Remaining(int strength,int at,int now) => Math.Max(0,strength-(now-at)/plan.FadeMinutes);
        int previous=state.Turns[reply-1].Minute;
        for (int i=reply;i<state.Revision && seen.Count<signals.Count;i++)
        {
            var turn=state.Turns[i];
            if (turn.Revision!=i+1 || turn.Minute<previous || turn.Minute>state.Minute ||
                !signals.TryGetValue(turn.FromSceneId,out var item) || !item.Choice.Matches(turn) ||
                turn.Response?.Witnesses.Contains(response.ActorId)!=true ||
                turn.Participation!=null || turn.Interior is {Kind:not "acted"} ||
                state.Turns[i-1].SceneId!=turn.FromSceneId || !turn.Passage.Contains(item.Cue,StringComparison.Ordinal) ||
                book.ScenesById[turn.FromSceneId] is not {} source || source.Chapter>current.Chapter ||
                !source.Actions.Any(a=>a.Id==turn.ActionId && turn.Passage.StartsWith(a.Passage,StringComparison.Ordinal)) ||
                !seen.Add(turn.FromSceneId)) continue;
            previous=turn.Minute;
            var direction=item.Effect;
            if (item.Addresses is {} target)
            {
                if (!votes.TryGetValue(target.SceneId,out var prior) || !history.Active(prior.Revision) ||
                    Remaining(prior.Weight,prior.Minute,turn.Minute)==0) continue;
                var opposite=prior.Direction=="supports" ? "challenges" : "supports";
                history.Apply(turn.Revision,item.Effect,prior.Revision,item.Effect=="resolves" ? null : opposite);
                direction=opposite;
            }
            else history.Apply(turn.Revision,item.Effect);
            if (history.Active(turn.Revision))
                votes.Add(turn.FromSceneId,(turn.Revision,turn.Minute,item.Weight,direction));
        }
        int hope=0, concern=0;
        foreach (var vote in votes.Values)
        {
            if (!history.Active(vote.Revision)) continue;
            var strength=Remaining(vote.Weight,vote.Minute,state.Minute);
            if (vote.Direction=="supports") hope+=strength;
            else concern+=strength;
        }
        return new(Math.Min(4,hope),Math.Min(4,concern));
    }
}
