using System.Globalization;
using System.Text.Json.Serialization;

namespace Numa.Core;

// Public intent is a purpose the viewpoint can recognise, never a promise
// that the action succeeds. Private outcomes are not used in the search.
public sealed record GoalMethod(string Outcome,string Evidence,string Risk,string Social)
{
    public IReadOnlyList<string> Aliases { get; init; }=[];
    public IReadOnlyList<string> Resources { get; init; }=[];
    public string? Expense { get; init; }
}

public sealed partial class StoryAction
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public GoalMethod? Method { get; init; }
}

public sealed record GoalAlternative(string Goal,string First,string FirstId,int Steps,int Minutes,
    string[] Resources,string[] Costs,string[] Dependencies,string[] Risks,string[] Social);

public static partial class GoalPlanning
{
    internal static void ValidateMethods(BookEdition book)
    {
        static bool Short(string? s,int limit) => !string.IsNullOrWhiteSpace(s) && s.Length<=limit &&
            s.Trim()==s && s.Any(char.IsLetterOrDigit) && !s.Any(char.IsControl);
        if (book.Rules.Any(r=>r.Action.Method!=null))
            throw new BookValidationException("A goal method needs a local action.");
        foreach (var scene in book.Scenes)
        {
            var names=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach (var action in scene.Actions)
            {
                if (action.Method is not { } m) continue;
                if (book.FormatVersion<23 || scene.ViewpointId=="source-narrator" || scene.Interventions.Count!=0 ||
                    !Short(m.Outcome,100) || !Short(m.Evidence,300) ||
                    !(scene.Passage.Contains(m.Evidence,StringComparison.Ordinal) || action.Label==m.Evidence) ||
                    !Short(m.Risk,160) || !Short(m.Social,160) ||
                    m.Resources is not { Count:<=6 } || m.Resources.Any(s=>!Short(s,80)) ||
                    m.Aliases is not { Count:<=8 } || m.Aliases.Any(s=>!Short(s,120)) ||
                    m.Expense!=null && (!book.SituationsById.TryGetValue(m.Expense,out var account) ||
                        !account.ShowValue || !action.SituationChanges.Any(c=>c.SituationId==m.Expense && c.Delta<0)))
                    throw new BookValidationException($"'{action.Id}' needs a cited goal and public trade-offs. A price must use a real debit.");
                foreach (var term in m.Aliases.Append(m.Outcome).Append(action.Label))
                {
                    var key=StoryEngine.MatchText(term);
                    if (names.TryGetValue(key,out var existing) && existing!=m.Outcome)
                        throw new BookValidationException($"'{action.Id}' gives the same phrase two different purposes.");
                    names[key]=m.Outcome;
                }
            }
        }
    }

    private static string GoalText(string text)
    {
        var words=StoryEngine.MatchText(text);
        foreach (var prefix in new[] {"is there another way to ","what are my options to ","how else can i ",
            "what are my alternatives to ","how can i ","what other ways can i ","can i still ","find a way to ",
            "another way to ","compare ways to ","what is the cheapest way to ","what is the fastest way to "})
            if (words.StartsWith(prefix,StringComparison.Ordinal)) return words[prefix.Length..];
        return words;
    }

    public static IReadOnlyList<GoalAlternative> Alternatives(BookEdition book,Reading state,string request)
    {
        if (book.FormatVersion<23 || state.BookId!=book.Id || state.Edition!=book.Edition ||
            request.Length>300 || request.Any(char.IsControl) ||
            book.FindScene(state.SceneId)?.At(state) is not { } scene || !ReaderIntentions.Available(scene,state))
            return [];
        return CompareMethods(book,scene,state,request,StoryEngine.Available(book,state));
    }

    internal static IReadOnlyList<GoalAlternative> CompareMethods(BookEdition book,Scene scene,Reading state,
        string request,IReadOnlyList<StoryAction> current)
    {
        string goal=GoalText(request);
        bool implicitGoal=goal is "this" or "it" or "achieve this" or "do this" or "do that" or
            "is there another way" or "what are my alternatives" or "what are my options";
        var known=SceneContinuity.Passage(scene,state);
        bool Safe(string line)=>PassageSafety.Allows(book,scene,state,line);
        var start=current.Where(a=>a.Method!=null && !a.IsReaderControl && !a.IsIncidental &&
            StoryEngine.MatchAction(current,a.Label)==a.Id && Safe(a.Label)).ToDictionary(a=>a.Id);
        if (start.Count==0) return [];
        var candidates=scene.Actions.Where(a=>a.Method is { } m &&
            (known.Contains(m.Evidence,StringComparison.Ordinal) || m.Evidence==a.Label && start.ContainsKey(a.Id)) &&
            Safe(m.Evidence) && Safe(m.Outcome) && Safe(m.Risk) && Safe(m.Social) && m.Resources.All(Safe))
            .Take(64).ToArray();
        if (implicitGoal)
        {
            var instruction=ReaderIntentions.Visible(book,scene,state,current).FirstOrDefault(c=>!c.Order && c.Cue == null);
            var prior=state.Turns.TakeLast(16).Reverse().Where(t=>t.FromSceneId==scene.Id)
                .Select(t=>candidates.FirstOrDefault(a=>a.Id==t.ActionId)).OfType<StoryAction>().FirstOrDefault();
            var common=candidates.GroupBy(a=>a.Method!.Outcome).Where(group=>group.Count()>1 &&
                group.Any(a=>start.ContainsKey(a.Id))).Select(group=>group.Key).Take(2).ToArray();
            goal=GoalText(instruction?.Label ?? prior?.Method?.Outcome ?? (common is [var one] ? one : ""));
        }
        var goals=candidates.Where(a=>a.Method!.Aliases.Append(a.Method.Outcome).Append(a.Label)
            .Any(name=>Same(name,goal))).Select(a=>a.Method!.Outcome).Distinct().Take(2).ToArray();
        if (goals is not [var intention]) return [];
        var targets=candidates.Where(a=>a.Method!.Outcome==intention).ToArray();
        // Start at the intended effect. Include only declared, observable
        // producers of the facts required by the next step.
        // A visible producer can supply a future prerequisite without
        // disclosing its result text. Only currently held labels may be shown.
        bool Public(string id)=>book.FactsById.TryGetValue(id,out var f) &&
            FactVisibility.ForViewpoint(f,scene);
        var needed=targets.Select(a=>a.Id).ToHashSet(StringComparer.Ordinal);
        for (int level=1;level<MaxDepth;level++)
        {
            var conditions=candidates.Where(a=>needed.Contains(a.Id)).SelectMany(a=>a.Requires)
                .Where(Public).ToHashSet(StringComparer.Ordinal);
            int prior=needed.Count;
            foreach (var action in candidates)
                if ((action.To==null || action.To==scene.Id) && action.Add.Any(conditions.Contains) &&
                    action.Inspection==null && action.Timing==null && action.Message==null && action.Handoff==null)
                    needed.Add(action.Id);
            if (needed.Count==prior) break;
        }
        var results=new List<GoalAlternative>();
        var frontier=new Queue<(Reading At,StoryAction[] Steps)>();
        frontier.Enqueue((state,[]));
        int expanded=0;
        while (frontier.TryDequeue(out var node) && expanded<MaxNodes)
        {
            var pool=node.Steps.Length==0 ? current : StoryEngine.Available(book,node.At);
            foreach (var option in candidates.Where(a=>needed.Contains(a.Id)))
            {
                if (node.Steps.Any(a=>a.Id==option.Id) ||
                    pool.FirstOrDefault(a=>a.Id==option.Id) is not { } step ||
                    node.Steps.Length==0 && !start.ContainsKey(step.Id)) continue;
                if (node.Steps.Length>0 && (!step.Requires.All(Public) ||
                    !step.Forbids.All(f=>Public(f) || step.Add.Contains(f) &&
                        !state.Turns.Any(t=>t.FromSceneId==scene.Id && t.ActionId==step.Id)) ||
                    !step.Requires.Any(f=>node.Steps.Any(a=>a.Add.Contains(f))) ||
                    step.BeliefRequires!=null || step.KnowledgeRequires!=null || step.PerspectiveRequires!=null || step.MessageRequires!=null ||
                    step.TeamRequires!=null || step.DisclosureRequires!=null || step.Pursuit!=null)) continue;
                if (++expanded>MaxNodes) break;
                StoryAction[] path=[..node.Steps,step];
                if (step.Method!.Outcome==intention)
                {
                    if (Describe(path) is { } route) results.Add(route);
                    continue;
                }
                if (path.Length>=MaxDepth || step.To!=null && step.To!=scene.Id ||
                    step.Message!=null || step.Inspection!=null || step.Timing!=null || step.Handoff!=null ||
                    !step.Add.Any(f=>Public(f) && !node.At.Facts.Contains(f))) continue;
                var minutes=WorldRules.Duration(scene,step);
                if (node.At.Minute>int.MaxValue-minutes) continue;
                // Project declared effects only. Running story events here
                // would leak future changes through the route list.
                var next=node.At with { Minute=node.At.Minute+minutes,
                    Facts=[..node.At.Facts.Except(step.EffectiveRemovals).Union(step.Add.Where(Public))] };
                if (step.SituationChanges.Count>0)
                {
                    if (step.SituationChanges.Any(c=>Situations.Last(node.At,c.SituationId,scene.ViewpointId)==null ||
                        c.Delta==null)) continue;
                    next=Situations.Apply(book,next,step.SituationChanges,SituationCause.Action,step.Id,scene.Id);
                }
                frontier.Enqueue((next,path));
            }
        }
        return results.OrderBy(r=>r.Minutes).ThenBy(r=>r.Steps).ThenBy(r=>r.FirstId,StringComparer.Ordinal)
            .DistinctBy(r=>r.FirstId).Take(3).ToArray();

        GoalAlternative? Describe(StoryAction[] path)
        {
            long minutes=path.Sum(a=>(long)WorldRules.Duration(scene,a));
            if (minutes>int.MaxValue-state.Minute) return null;
            var costs=new List<string>();
            foreach (var group in path.Where(a=>a.Method?.Expense!=null).GroupBy(a=>a.Method!.Expense!))
            {
                var def=book.SituationsById[group.Key];
                if (!Safe(def.Label) || Situations.Last(state,group.Key,scene.ViewpointId)?.Value==null) return null;
                decimal price=-group.SelectMany(a=>a.SituationChanges)
                    .Where(c=>c.SituationId==group.Key && c.Delta<0).Sum(c=>c.Delta!.Value);
                costs.Add(price.ToString("0.##",CultureInfo.InvariantCulture)+" "+(def.Unit ?? def.Label));
            }
            var held=FactVisibility.ForPrompt(book,scene,state).Select(f=>f.Id).ToHashSet(StringComparer.Ordinal);
            var resources=path.SelectMany(a=>a.Method!.Resources.Concat(
                a.Requires.Where(f=>held.Contains(f) && Public(f)).Select(f=>book.FactsById[f].Label)
                    .Where(Safe))).Distinct().ToArray();
            var risks=path.Select(a=>a.Method!.Risk).Distinct().ToList();
            int finish=state.Minute+(int)minutes;
            if (Assignments(state,scene.ViewpointId).Any(r=>r.Deadline>=state.Minute && r.Deadline<finish) ||
                Negotiations.Known(state,scene.ViewpointId).Any(p=>p.Debtor==scene.ViewpointId && p.Status=="accepted" &&
                    p.Deadline>=state.Minute && p.Deadline<finish)) risks.Add("An existing deadline would pass.");
            return new(intention,path[0].Label,path[0].Id,path.Length,(int)minutes,resources,[..costs],
                path.SkipLast(1).Select(a=>a.Method!.Outcome).Distinct().ToArray(),[..risks],
                path.Select(a=>a.Method!.Social).Distinct().ToArray());
        }
    }

    internal static string DescribeMethods(IReadOnlyList<GoalAlternative> alternatives)
    {
        var lines=new List<string> { "Ways to "+alternatives[0].Goal };
        foreach (var route in alternatives)
        {
            string cost=route.Costs.Length==0 ? "no stated fee" : string.Join(", ",route.Costs);
            var line=$"{route.First} · {route.Minutes} min · {cost}";
            if (route.Resources.Length!=0) line+="\nNeeded · "+string.Join(", ",route.Resources);
            if (route.Steps>1) line+=$"\n{route.Steps} steps. First, "+string.Join(", then ",route.Dependencies)+".";
            line+="\n"+string.Join(" ",route.Risks.Concat(route.Social));
            if (lines.Sum(s=>s.Length)+line.Length<2300) lines.Add(line);
        }
        return lines.Count>1 ? string.Join("\n\n",lines) : "The route needs more detail before I can compare it.";
    }
}
