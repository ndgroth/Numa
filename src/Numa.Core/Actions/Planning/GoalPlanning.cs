namespace Numa.Core;

// A proposed route is advisory. Only the next legal label may leave the
// planner. Later labels, future state and simulated prose are never disclosed.
public sealed record GoalAdvice(string NextStep,string Reason,int Steps);

public static partial class GoalPlanning
{
    [System.Text.RegularExpressions.GeneratedRegex(@"^(?<label>[\p{L}\d][\p{L}\d\p{M} ’'-]{0,100}?)\s*(?<rule>>=|<=|at least |at most |au moins |au plus )\s*(?<value>-?\d{1,12}(?:[.,]\d{1,6})?)$",System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.NonBacktracking)]
    private static partial System.Text.RegularExpressions.Regex Threshold();

    internal static SituationRequirement? Quantity(BookEdition book,Scene scene,Reading state,string text)
    {
        if(book.Situations.Count==0 || Threshold().Match(text.Trim()) is not {Success:true} match ||
            !decimal.TryParse(match.Groups["value"].Value.Replace(',','.'),System.Globalization.NumberStyles.AllowDecimalPoint |
                System.Globalization.NumberStyles.AllowLeadingSign,System.Globalization.CultureInfo.InvariantCulture,out var amount))return null;
        var candidates=book.Situations.Where(d=>d.ShowValue && Same(match.Groups["label"].Value,d.Label) &&
            Situations.Last(state,d.Id,scene.ViewpointId)?.Value!=null).Take(2).ToArray();
        if(candidates is not [var subject])return null;
        return match.Groups["rule"].Value.Trim().ToLowerInvariant() is ">=" or "at least" or "au moins" ?
            new(subject.Id){AtLeast=amount}:new(subject.Id){AtMost=amount};
    }

    public static GoalAdvice? Question(BookEdition book,Reading state,string request,IReadOnlyList<StoryAction> current)
    {
        foreach(var prefix in new[]{"How can I ","Find a way to ","Comment puis-je ","Why can't I ","Why can’t I ","Why can't we ","Pourquoi ne puis-je pas "})
            if(request.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
            {
                var goal=request[prefix.Length..].Trim().TrimEnd('?','.','!').Trim();
                if((StoryEngine.MatchAction(current,goal) ?? LocalInspection(book,state,goal,current)) is {} available &&
                    current.First(a=>a.Id==available) is {} exact && StoryEngine.MatchAction(current,exact.Label)==available)
                    return new(exact.Label,ReaderIntentions.InFrench(request)?"Cette action est disponible. La choisir ?":
                        "This action is available. Would you like to take it?",1);
                return Next(book,state,goal,current);
            }
        return null;
    }

    private const int MaxDepth=5,MaxNodes=48;
    private static bool Same(string a,string b)=>StoryEngine.MatchText(a)==StoryEngine.MatchText(b);
    private static bool Mentions(string text,string label)=>label.Length>=3 &&
        (" "+text+" ").Contains(" "+StoryEngine.MatchText(label)+" ",StringComparison.Ordinal);

    public static GoalAdvice? Next(BookEdition book,Reading state,string goal,IReadOnlyList<StoryAction>? now=null)
    {
        if(goal.Length is <2 or >200 || state.Turns.Count>4096 || book.FindScene(state.SceneId)?.At(state) is not {} scene ||
            !ReaderIntentions.Available(scene,state) || ReaderIntentions.IsControl(goal))return null;
        var current=now ?? StoryEngine.Available(book,state);
        if(StoryEngine.MatchAction(current,goal)!=null)return null;
        var disclosed=StoryEngine.NormalizeWords(SceneContinuity.Passage(scene,state));
        var shown=new HashSet<string>(StringComparer.Ordinal);
        foreach(var turn in state.Turns.TakeLast(128).Where(t=>t.FromSceneId==scene.Id))
        {
            shown.Add(turn.ActionId);
            if(turn.Offered!=null)shown.UnionWith(turn.Offered);
        }
        var viewer=scene.ViewpointId;
        var familiar=scene.Actions.Concat(book.Rules.Where(r=>r.AppliesTo(scene)).Select(r=>r.Action))
            .Where(a=>a.Label.Length<=200 && (current.Any(c=>c.Id==a.Id) || shown.Contains(a.Id) || Mentions(disclosed,a.Label)))
            .Where(a=>PassageSafety.Allows(book,scene,state,a.Label)).Take(64).ToArray();
        var targetId=StoryEngine.MatchAction(familiar,goal);
        var target=familiar.FirstOrDefault(a=>a.Id==targetId);
        var amount=target==null ? Quantity(book,scene,state,goal) : null;
        if(target==null && amount==null)return ReturnToKnownPlace(book,state,goal,current);
        if(amount!=null && Situations.Meets(state,amount,viewer))return null;

        var publicFacts=book.Facts.Where(f=>FactVisibility.ForViewpoint(f,scene) &&
            (state.Facts.Contains(f.Id) || Mentions(disclosed,f.Label) ||
                state.Turns.TakeLast(128).Any(t=>t.Audit?.Changes.Any(c=>c.Kind=="fact" && c.Subject==f.Id &&
                    c.KnownTo.Contains(viewer))==true))).Select(f=>f.Id).ToHashSet(StringComparer.Ordinal);
        bool Known(StoryAction action)=>action.Requires.Concat(action.Forbids).All(publicFacts.Contains) &&
            action.SituationRequires.All(r=>state.SituationHistory.Any(s=>s.SituationId==r.SituationId && s.KnownTo.Contains(viewer))) &&
            action.BeliefRequires==null && action.PerspectiveRequires==null && action.Pursuit==null && action.ArcRequires.Count==0;
        if(target!=null && !Known(target))return null;

        // Work backwards from the goal to candidate producers. A direction
        // or a prerequisite can change between attempts, so validate the
        // proposed order forwards through normal, same-viewpoint transitions.
        var needed=new HashSet<string>(StringComparer.Ordinal);
        if(target!=null)needed.Add(target.Id);
        if(amount!=null)
        {
            var name=book.SituationsById[amount.SituationId].Label;
            foreach(var a in familiar.Where(a=>Known(a) && a.SituationChanges.Any(c=>c.SituationId==amount.SituationId &&
                !c.Observe && !c.Close) && (Mentions(StoryEngine.NormalizeWords(a.Label),name) ||
                state.Turns.TakeLast(128).Any(t=>t.FromSceneId==scene.Id && t.ActionId==a.Id &&
                    t.Audit?.Changes.Any(c=>c.Kind=="situation" && c.Subject==amount.SituationId &&
                        c.KnownTo.Contains(viewer))==true))))
                needed.Add(a.Id);
        }
        for(int level=0;level<MaxDepth;level++)
        {
            var required=familiar.Where(a=>needed.Contains(a.Id)).ToArray();
            int prior=needed.Count;
            foreach(var a in familiar.Where(a=>(a.To==null || a.To==scene.Id) && Known(a)))
                if(required.Any(t=>a.Add.Any(t.Requires.Contains) || a.EffectiveRemovals.Any(t.Forbids.Contains) ||
                    a.SituationChanges.Any(c=>!c.Observe && t.SituationRequires.Any(r=>r.SituationId==c.SituationId))))
                    needed.Add(a.Id);
            if(needed.Count==prior)break;
        }
        if(needed.Count<(target==null?1:2))return null;
        var frontier=new Queue<(Reading State,string? First,int Depth)>();
        frontier.Enqueue((state,null,0));
        int explored=0;
        while(frontier.TryDequeue(out var node))
        {
            var pool=node.Depth==0?current:StoryEngine.Available(book,node.State);
            if(node.First!=null && (amount!=null ? Situations.Meets(node.State,amount,viewer) :
                pool.Any(a=>a.Id==target!.Id && Same(a.Label,target.Label))))
            {
                var reason=ReaderIntentions.InFrench(goal)?
                    "Cette étape peut débloquer votre objectif. La suite sera vérifiée après chaque choix.":
                    "This step can help meet a prerequisite. The route will be checked again after each choice.";
                if(amount!=null)
                {
                    var value=Situations.Last(state,amount.SituationId,viewer)?.Value;
                    reason=$"{book.SituationsById[amount.SituationId].Label} · {value} → {amount.AtLeast??amount.AtMost}. "+reason;
                }
                else if(target?.Requires.FirstOrDefault(id=>!state.Facts.Contains(id) && publicFacts.Contains(id)) is {} missing &&
                    book.Facts.First(f=>f.Id==missing) is {} fact && Mentions(disclosed,fact.Label) &&
                    PassageSafety.Allows(book,scene,state,fact.Label))
                    reason=(ReaderIntentions.InFrench(goal)?"Condition requise · ":"Required condition · ")+fact.Label+". "+reason;
                return new(node.First,reason,node.Depth+(target==null?0:1));
            }
            if(node.Depth>=MaxDepth-1 || explored>=MaxNodes)continue;
            foreach(var a in pool.Where(a=>needed.Contains(a.Id) && a.Id!=target?.Id &&
                familiar.Any(f=>f.Id==a.Id && Same(f.Label,a.Label)) && StoryEngine.MatchAction(pool,a.Label)==a.Id))
            {
                if(++explored>MaxNodes)break;
                try
                {
                    var next=StoryEngine.ApplyResolved(book,node.State,a);
                    if(next.SceneId!=scene.Id || next.Branch!=null ||
                        next.Facts.SequenceEqual(node.State.Facts) && next.SituationHistory.Count==node.State.SituationHistory.Count)continue;
                    frontier.Enqueue((next,node.First??a.Label,node.Depth+1));
                }
                catch(InvalidOperationException) { /* A notional step cannot overrule the current state. */ }
            }
        }
        return null;
    }
}
