namespace Numa.Core;

public sealed record Investigation(string Key,string ActorId,string Topic,string Trigger,
    IReadOnlyList<Explanation> Alternatives);

public sealed record Explanation(string Key,string Text,string Test,string Counterexample)
{
    public IReadOnlyList<string> Supports { get; init; } = [];
    public IReadOnlyList<string> Against { get; init; } = [];
}

public static partial class CharacterReality
{
    public static bool Requires23(CharacterRealityRules? rules) =>
        rules?.Investigations!=null ||
        rules?.Deductions?.Any(d=>d?.AlternativeContraryClues!=null)==true ||
        rules?.Calculations?.Any(c=>c?.Left?.Range==true || c?.Right?.Range==true)==true;

    private static string? InvestigationProblem(CharacterRealityRules rules,Func<string,string,string,bool> add)
    {
        static bool Text(string? text,int max) => !string.IsNullOrWhiteSpace(text) && text.Length<=max &&
            text.Trim()==text && text.Any(char.IsLetterOrDigit) && !text.Any(char.IsControl);
        if (rules.Investigations==null) return null;
        if (rules.Investigations.Count is <1 or >4) return "Use one to four investigations in a scene.";
        var topics=new HashSet<(string Actor,string Topic)>();
        foreach (var question in rules.Investigations)
        {
            if (question==null || !add(question.ActorId,question.Key,"investigation") || !Text(question.Topic,80) ||
                !topics.Add((question.ActorId,StoryEngine.MatchText(question.Topic))) ||
                question.Alternatives is not { Count:>=2 and <=6 })
                return "An investigation needs a distinct topic and two to six competing explanations.";
            var clues=rules.Impressions.Where(i=>i.ObserverId==question.ActorId && i.Kind=="clue")
                .ToDictionary(i=>i.Key,StringComparer.Ordinal);
            bool Valid(IReadOnlyList<string> keys) => keys is { Count:<=8 } &&
                keys.All(k=>k!=null && k!=question.Trigger && clues.ContainsKey(k)) && keys.Distinct().Count()==keys.Count;
            if (question.Trigger==null || !clues.ContainsKey(question.Trigger)) return "Use an observed clue to introduce the question.";
            var lines=new HashSet<string>();
            foreach (var idea in question.Alternatives)
            {
                if (idea==null || !add(question.ActorId,idea.Key,"explanation") || !Text(idea.Text,200) ||
                    !lines.Add(StoryEngine.MatchText(idea.Text)) || !Text(idea.Counterexample,240) ||
                    !Valid(idea.Supports) || !Valid(idea.Against) || idea.Supports.Intersect(idea.Against).Any() ||
                    idea.Test==null || !clues.TryGetValue(idea.Test,out var cue) || cue.ActionId==null ||
                    !idea.Supports.Contains(idea.Test) && !idea.Against.Contains(idea.Test))
                    return "An explanation needs separate evidence for and against it, a local test and a possible counterexample.";
            }
        }
        return null;
    }

    private static int Direction(Explanation idea,string key) =>
        idea.Supports.Contains(key) ? 1 : idea.Against.Contains(key) ? -1 : 0;

    // Count each independently sourced observation once per explanation.
    // Conflicting copies of one origin cancel rather than resolving by order.
    private static void Weigh(Scene scene,Reading state,string actor,Investigation question,
        Dictionary<string,ReasoningFinding> findings)
    {
        if (SourceReceipt(scene,state,actor,question.Trigger) is not { Kind:"impression" } trigger) return;
        var readings=new List<(Explanation Idea,int Score,string[] Keys)>();
        var expiry=trigger.Expires;
        foreach (var idea in question.Alternatives)
        {
            var roots=new Dictionary<string,(int Vote,string Key)>();
            foreach (var key in idea.Supports.Concat(idea.Against))
            {
                if (SourceReceipt(scene,state,actor,key) is not { Kind:"impression" } observed ||
                    observed.OriginKey!=null && Attribution(state,observed)==null) continue;
                var origin=observed.OriginId is { } id ? "id/"+id : "text/"+StoryEngine.NormalizeWords(observed.Detail!);
                var vote=Direction(idea,key);
                if (!roots.TryAdd(origin,(vote,key)) && roots[origin].Vote!=vote) roots[origin]=(0,key);
                if (observed.Expires is int until) expiry=Math.Min(expiry ?? until,until);
            }
            readings.Add((idea,roots.Values.Sum(r=>r.Vote),roots.Values.Where(r=>r.Vote!=0).Select(r=>r.Key).ToArray()));
        }
        var order=readings.OrderByDescending(row=>row.Score).ToArray();
        bool tied=order[0].Score==order[1].Score;
        bool lead=!tied && order[0].Score>=0;
        foreach (var row in order)
        {
            string status=row.Score<0 ? "weakened" : row.Score!=order[0].Score ? "possible" : lead ? "leading" : "tied";
            findings.Add(row.Idea.Key,new(row.Idea.Key,"explanation",status,row.Idea.Text,
                [trigger.Key,..row.Keys],Expires:expiry) { Score=row.Score });
        }
        string line=lead ? $"{order[0].Idea.Text} That fits the evidence for {question.Topic} best so far." :
            order[0].Score<0 ? $"There is evidence against every explanation for {question.Topic}." :
            $"The evidence leaves several explanations open for {question.Topic}.";
        findings.Add(question.Key,new(question.Key,"investigation",lead ? "leading" : "open",line,
            order.Select(r=>r.Idea.Key).ToArray(),Expires:expiry));
    }

    private static string? TestSuggestion(BookEdition book,Scene scene,Reading state,Investigation question,
        IReadOnlyList<ReasoningFinding> ranked)
    {
        var rules=scene.World!.Reality!;
        var available=StoryEngine.Available(book,state);
        var ideas=question.Alternatives;
        var tests=ideas.Select(a=>a.Test).Concat(ideas.SelectMany(a=>a.Supports.Concat(a.Against)))
            .Distinct().Select(key=>
            rules.Impressions.Single(i=>i.Key==key && i.ObserverId==question.ActorId))
            .Where(i=>i.ActionId!=null && !Current(state,Latest(state,question.ActorId,i.Key)) &&
                Latest(state,question.ActorId,i.Key)?.ReplacedBy==null &&
                (i.Sense==null || WorldRules.CanSense(scene,question.ActorId,i.Sense)))
            .GroupBy(i=>i.ActionId);
        // Prefer a test that separates the largest number of live pairs.
        // No unseen outcome text or outcome fact enters the response.
        var candidates=new List<(StoryAction Action,int Benefit)>();
        foreach (var test in tests)
        {
            var action=available.FirstOrDefault(a=>a.Id==test.Key);
            if (action==null || StoryEngine.MatchAction(available,action.Label)!=action.Id ||
                !PassageSafety.Allows(book,scene,state,action.Label)) continue;
            int benefit=0;
            for (int i=0;i<ideas.Count;i++)
                for (int j=0;j<i;j++)
                {
                    int separation=test.Max(cue=>Math.Abs(Direction(ideas[i],cue.Key)-Direction(ideas[j],cue.Key)));
                    bool weakened=ranked.Any(r=>r.State=="weakened" &&
                        (r.Key==ideas[i].Key || r.Key==ideas[j].Key));
                    benefit+=separation*(weakened ? 1 : 2);
                }
            if (benefit>0) candidates.Add((action,benefit));
        }
        return candidates.OrderByDescending(c=>c.Benefit).ThenBy(c=>WorldRules.Duration(scene,c.Action))
            .Select(c=>c.Action.Label).FirstOrDefault();
    }

    private static string? InvestigationAnswer(BookEdition book,Scene scene,Reading state,string input,out string? focus)
    {
        focus=null;
        if (scene.World?.Reality?.Investigations is not { } questions) return null;
        string? preceding=state.Turns.LastOrDefault() is { ActionId:CharacterRecall.ActionId } prior &&
            prior.FromSceneId==scene.Id ? prior.ReviewKey : null;
        string mode=input switch
        {
            "what else could explain this" or "what else could explain that" or "what are the alternatives" or
                "what are the possible explanations"=>"all",
            "which explanation is most likely" or "what is the most likely explanation" or
                "which explanation fits best"=>"lead",
            "what would prove me wrong" or "what would rule this out" or "what would disprove that"=>"counter",
            "why" or "how do i know" or "what is that based on" or "how did you work that out"
                when questions.Any(q=>q.ActorId==scene.ViewpointId && q.Key==preceding)=>"reasons",
            "what should i check next" or "how can i tell them apart" or "how can i distinguish between them" or
                "which test would tell me the most" or "how can i test that"=>"test",
            _=>""
        };
        if (mode.Length==0) return null;
        var actor=scene.ViewpointId;
        var findings=ReasoningFindings(scene,state,actor).ToDictionary(f=>f.Key);
        var question=questions.Where(q=>q.ActorId==actor && findings.ContainsKey(q.Key))
            .OrderByDescending(q=>q.Key==preceding).ThenByDescending(q=>Latest(state,actor,q.Key)?.Revision).FirstOrDefault();
        if (question==null) return "I need an observation to go on first.";
        focus=question.Key;
        var result=findings[question.Key];
        var ranked=result.Sources.Select(k=>findings[k]).ToArray();
        var lines=new List<string>();
        if (mode is "lead" or "test" or "reasons") lines.Add(result.Text);
        if (mode=="all")
            lines.AddRange(ranked.Select(f=>f.State switch
            {
                "weakened"=>"Less likely · "+f.Text,"leading"=>"Best supported · "+f.Text,_=>f.Text
            }));
        if (mode=="counter")
            foreach (var option in ranked.TakeWhile(r=>r.Score==ranked[0].Score))
                lines.Add(option.Text+" "+question.Alternatives.Single(a=>a.Key==option.Key).Counterexample);
        if (mode is "lead" or "reasons")
            foreach (var key in ranked.SelectMany(r=>r.Sources).Where(k=>mode=="reasons" || k!=question.Trigger)
                .Distinct().Take(mode=="reasons" ? 6 : 2))
                if (SourceReceipt(scene,state,actor,key)?.Detail is { } words) lines.Add(words);
        if (mode is "test" or "counter")
            lines.Add(TestSuggestion(book,scene,state,question,ranked) is { } action ?
                $"A useful check would be “{action}”." : "I have no further way to distinguish them here.");
        return string.Join("\n\n",lines);
    }
}
