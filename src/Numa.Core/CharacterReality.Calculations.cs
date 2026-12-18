namespace Numa.Core;

public sealed partial class Scene
{
    // Private result wording is indexed during publication for the same
    // disclosure checks as authored deductions. No answer is granted here.
    internal List<(string Actor,string Key,string Text)>? CalculationLabels { get; set; }
}

public static partial class CharacterReality
{
    public static bool Requires21(CharacterRealityRules? rules) =>
        rules?.Calculations!=null || rules?.Claims!=null || rules?.Deductions?.Any(d=>d?.Discussion!=null)==true;

    private static string? ReasoningProblem(CharacterRealityRules rules,Func<string,string,string,bool> add,
        List<(string Actor,string Key,string Text)>? labels)
    {
        if (rules.Calculations==null && rules.Claims==null) return null;
        static bool Text(string? value,int limit) => !string.IsNullOrWhiteSpace(value) && value.Length<=limit &&
            value==value.Trim() && value.Any(char.IsLetterOrDigit) && !value.Any(char.IsControl);
        var questions=new HashSet<(string,string)>();
        bool Queries(string actor,IReadOnlyList<string> list) => list is { Count:<=12 } &&
            list.All(q=>Text(q,160) && questions.Add((actor,StoryEngine.MatchText(q))));
        if (rules.Calculations is { Count:0 or >12 } || rules.Claims is { Count:0 or >6 })
            return "Use up to twelve calculations and six compound statements per scene.";
        var sources=rules.Impressions.Where(i=>i.Kind=="clue").ToDictionary(i=>(i.ObserverId,i.Key));
        var samples=new Dictionary<(string,string),MeasuredBounds>();
        bool Keys(string actor,IReadOnlyList<string> list) =>
            list is { Count:<=8 } && list.Distinct().Count()==list.Count &&
            list.All(key=>Text(key,80) && (sources.ContainsKey((actor,key)) ||
                rules.Deductions.Any(d=>d.ActorId==actor && d.Key==key)));
        MeasuredBounds? Sample(Operand operand,string actor)
        {
            if (operand==null || !Text(operand.Clue,80) || !Text(operand.Unit,32) ||
                operand.Quote!=null && !Text(operand.Quote,120)) return null;
            if (sources.TryGetValue((actor,operand.Clue),out var clue))
                return StatementMeaning.Bounds(clue.Text,operand);
            if (operand.Quote==null && samples.TryGetValue((actor,operand.Clue),out var prior) && prior.Unit==operand.Unit)
                return prior;
            return null;
        }

        // Only earlier computations may be operands. Sampling the cited
        // values here also rejects division by zero and incompatible units.
        foreach (var calc in rules.Calculations ?? [])
        {
            if (calc==null || !add(calc.ActorId,calc.Key,"calculation") || !Text(calc.Result,240) ||
                calc.Result.Split("{value}",StringSplitOptions.None).Length!=2 ||
                !Queries(calc.ActorId,calc.Queries) || !Keys(calc.ActorId,calc.Requires) ||
                calc.Left==calc.Right || Sample(calc.Left,calc.ActorId) is not { } left ||
                Sample(calc.Right,calc.ActorId) is not { } right ||
                left.Apply(calc.Operation,right) is not { } total)
                return "A calculation needs two measured clues or earlier results, compatible units and a single {value} placeholder.";
            samples.Add((calc.ActorId,calc.Key),total);
            labels?.Add((calc.ActorId,calc.Key,calc.Result.Replace("{value}",total.Display(),StringComparison.Ordinal)));
        }
        foreach (var claim in rules.Claims ?? [])
        {
            if (claim==null || !add(claim.ActorId,claim.Key,"claim") || !Queries(claim.ActorId,claim.Queries) ||
                !sources.TryGetValue((claim.ActorId,claim.Source),out var source) ||
                claim.Assertions is not { Count:>=2 and <=6 } || claim.Assertions.Any(a=>a==null) ||
                claim.Assertions.DistinctBy(a=>StoryEngine.MatchText(a.Text)).Count()!=claim.Assertions.Count)
                return "A compound claim needs a source observation and two to six separate assertions.";
            foreach (var part in claim.Assertions)
            {
                if (!add(claim.ActorId,part.Key,"assertion") || !Text(part.Text,180) ||
                    !source.Text.Contains(part.Text,StringComparison.OrdinalIgnoreCase) ||
                    !Keys(claim.ActorId,part.SupportedBy) || !Keys(claim.ActorId,part.ContradictedBy) ||
                    part.SupportedBy.Concat(part.ContradictedBy).Contains(claim.Source) ||
                    part.SupportedBy.Count>0 && part.SupportedBy.ToHashSet().SetEquals(part.ContradictedBy) ||
                    part.OmittedBy is { } shortKey && (!sources.TryGetValue((claim.ActorId,shortKey),out var summary) ||
                        summary.Text.Contains(part.Text,StringComparison.OrdinalIgnoreCase) ||
                        !claim.Assertions.Any(a=>a!=part && Text(a.Text,180) && summary.Text.Contains(a.Text,StringComparison.OrdinalIgnoreCase))) ||
                    (part.Calculation==null) != (part.Comparison==null) ||
                    part.Threshold!=null && (part.Calculation==null || !Text(part.Threshold,80)) ||
                    part.Calculation!=null && (!samples.TryGetValue((claim.ActorId,part.Calculation),out var measured) ||
                        part.Comparison is not ("at" or "by" or "before" or "after" or "equal" or "at-most" or "at-least" or "more-than" or "less-than") ||
                        StatementMeaning.Measurement(source.Text,measured.Unit,part.Threshold)==null))
                    return "Each assertion needs a source excerpt and independent evidence or a comparable measured bound.";
            }
        }
        return null;
    }

    private static bool KnownMeasurement(Scene scene,Reading state,string actor,string key,out CharacterExperience? clue)
    {
        clue=SourceReceipt(scene,state,actor,key);
        return clue is { Kind:"impression" };
    }

    private static MeasuredBounds? Read(Scene scene,Reading state,string actor,Operand operand,Dictionary<string,ReasoningFinding> earlier)
    {
        if (earlier.TryGetValue(operand.Clue,out var result))
            return result.Unit==operand.Unit ? MeasuredBounds.From(result) : null;
        if (MeasurementReceipt(scene,state,actor,operand.Clue) is not { } source) return null;
        return StatementMeaning.Bounds(source.Detail!,operand);
    }

    // Work entirely from this actor's evidence. Neither a private truth flag
    // nor the original text of an impression missed by the actor is an input.
    public static IReadOnlyList<ReasoningFinding> ReasoningFindings(Scene scene,Reading state,string actor)
    {
        if (scene.World?.Reality is not { } rules ||
            rules.Calculations==null && rules.Claims==null && rules.Investigations==null) return [];
        var findings=new Dictionary<string,ReasoningFinding>(StringComparer.Ordinal);
        var inferences=ResolveDeductions(rules,state,actor);
        bool Proof(string key) => KnownMeasurement(scene,state,actor,key,out _) ||
            inferences.GetValueOrDefault(key)?.State=="confirmed";
        int? Expiry(IEnumerable<string> keys) => keys.Select(k=>findings.TryGetValue(k,out var value)
            ? value.Expires : inferences.TryGetValue(k,out var inference) ? inference.Expires :
                Latest(state,actor,k)?.Expires).Min();
        foreach (var calc in rules.Calculations ?? [])
        {
            if (calc.ActorId!=actor || !calc.Requires.All(Proof) ||
                Read(scene,state,actor,calc.Left,findings) is not { } left || Read(scene,state,actor,calc.Right,findings) is not { } right ||
                left.Apply(calc.Operation,right) is not { } total) continue;
            string Key(Operand input) => findings.ContainsKey(input.Clue) ? input.Clue :
                MeasurementReceipt(scene,state,actor,input.Clue)?.Key ?? input.Clue;
            var evidence=calc.Requires.Append(Key(calc.Left)).Append(Key(calc.Right)).Distinct().ToArray();
            findings.Add(calc.Key,new(calc.Key,"calculation",total.Exact ? "confirmed" : "estimated",
                calc.Result.Replace("{value}",total.Display(),StringComparison.Ordinal),evidence,
                total.Exact ? total.Low.Value : null,total.Unit,Expiry(evidence))
            {
                Minimum=total.Exact || total.Approximate ? null : total.Low.Value,
                Maximum=total.Exact || total.Approximate ? null : total.High.Value,
                Estimate=total.Approximate ? total.Low.Value : null
            });
        }
        foreach (var claim in rules.Claims ?? [])
        {
            if (claim.ActorId!=actor || !KnownMeasurement(scene,state,actor,claim.Source,out var statement) ||
                !claim.Assertions.All(p=>statement!.Detail!.Contains(p.Text,StringComparison.OrdinalIgnoreCase))) continue;
            var parts=new List<ReasoningFinding>();
            bool shortened=false;
            foreach (var part in claim.Assertions)
            {
                var evidence=new List<string> {claim.Source};
                bool supports=part.SupportedBy.Count>0 && part.SupportedBy.All(Proof);
                bool contradicts=part.ContradictedBy.Count>0 && part.ContradictedBy.All(Proof);
                if (supports) evidence.AddRange(part.SupportedBy);
                if (contradicts) evidence.AddRange(part.ContradictedBy);
                if (part.Calculation!=null && findings.TryGetValue(part.Calculation,out var finding) &&
                    MeasuredBounds.From(finding) is { } resultBounds &&
                    StatementMeaning.Measurement(statement!.Detail!,resultBounds.Unit,part.Threshold) is { } threshold)
                {
                    var verdict=resultBounds.Compare(part.Comparison!,threshold.Value);
                    if (verdict==true) supports=true;
                    if (verdict==false) contradicts=true;
                    evidence.Add(part.Calculation);
                }
                bool omitted=part.OmittedBy!=null && KnownMeasurement(scene,state,actor,part.OmittedBy,out _);
                if (omitted) { shortened=true; evidence.Add(part.OmittedBy!); }
                string status=supports ? contradicts ? "disputed" : "supported" : contradicts ? "contradicted" : "unverified";
                var result=new ReasoningFinding(part.Key,"assertion",status,
                    $"{char.ToUpperInvariant(status[0])}{status[1..]} · {part.Text}" + (omitted ? " · omitted in the retelling" : ""),
                    evidence.ToArray(),Expires:Expiry(evidence));
                findings.Add(part.Key,result);
                parts.Add(result);
            }
            var verdicts=parts.Select(p=>p.State).ToHashSet();
            var overall=shortened ? "selective" : verdicts.Count==1 ? verdicts.Single() :
                verdicts.Contains("supported") && verdicts.Contains("contradicted") ? "mixed" :
                verdicts.Contains("disputed") ? "disputed" : "partial";
            findings.Add(claim.Key,new(claim.Key,"claim",overall,string.Join("\n",parts.Select(p=>p.Text)),
                parts.Select(p=>p.Key).ToArray(),Expires:parts.Min(p=>p.Expires)));
        }
        foreach (var question in rules.Investigations ?? [])
            if (question.ActorId==actor) Weigh(scene,state,actor,question,findings);
        return findings.Values.ToArray();
    }

    public static bool Verifies(Scene scene,Reading state,CharacterExperience receipt)
    {
        if (receipt.SceneId!=scene.Id || receipt.Revision>state.Revision || receipt.Minute>state.Minute ||
            receipt.Kind is not ("calculation" or "assertion" or "claim" or "investigation" or "explanation")) return false;
        var current=ReasoningFindings(scene,state,receipt.ActorId).FirstOrDefault(f=>f.Key==receipt.Key && f.Kind==receipt.Kind);
        return current==null ? receipt.State=="unknown" || !Current(state,receipt) :
            current.State==receipt.State && current.Text==receipt.Detail && current.Value==receipt.Number &&
            current.Unit==receipt.Unit && current.Expires==receipt.Expires &&
            current.Minimum==receipt.Minimum && current.Maximum==receipt.Maximum && current.Estimate==receipt.Estimate &&
            current.Score==receipt.Level;
    }
}
