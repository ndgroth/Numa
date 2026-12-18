using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class CharacterReality
{
    [GeneratedRegex(@"^(?:did|had|was|has|is|will) (?<subject>.+?) (?<comparison>before|after|by|at) (?<time>\d{1,2}[:.]\d{2}(?:\s*(?:am|pm))?)\??$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ClockQuestion();

    private static string? ClockAnswer(BookEdition book,Scene scene,Reading state,string request,out string? focus)
    {
        focus=null;
        if (scene.World?.Reality?.Calculations is not { } rules ||
            ClockQuestion().Match(request.Trim()) is not { Success:true } match ||
            StatementMeaning.Measurement(match.Groups["time"].Value,"clock") is not { } threshold) return null;
        static HashSet<string> Terms(string words) => CharacterRecall.SignificantWords(words)
            .Select(w=>w is "depart" or "departed" or "leave" or "left" or "departure" or "sailed" or "sailing" ? "depart" : w)
            .Where(w=>w is not ("did" or "has" or "was" or "had" or "would" or "actually")).ToHashSet(StringComparer.Ordinal);
        var terms=Terms(match.Groups["subject"].Value);
        var known=ReasoningFindings(scene,state,scene.ViewpointId).Where(f=>f.Unit=="clock").ToDictionary(f=>f.Key);
        var matches=rules.Where(c=>c.ActorId==scene.ViewpointId && (known.ContainsKey(c.Key) ||
            c.Left.Unit=="clock" && c.Right.Unit!="clock" && c.Operation is "add" or "subtract"))
            .Where(c=>terms.Count>0 && c.Queries.Append(c.Result).Any(t=>terms.IsSubsetOf(Terms(t))))
            .Take(2).ToArray();
        if (matches.Length==0) return null;
        if (matches.Length>1) return "Which time do you mean?";
        focus=matches[0].Key;
        if (!known.TryGetValue(focus,out var result))
            return MissingMeasurement(book,scene,state,focus) ?? "There is not enough evidence yet.";
        if (MeasuredBounds.From(result) is not { } interval) return null;
        var comparison=match.Groups["comparison"].Value.ToLowerInvariant();
        return interval.Compare(comparison,threshold.Value) switch
        {
            true=>"Yes. "+result.Text,
            false=>"No. "+result.Text,
            null=>$"The evidence does not settle whether it happened {comparison} {threshold.Display()}. "+result.Text
        };
    }

    private static string? MissingMeasurement(BookEdition book,Scene scene,Reading state,string key)
    {
        if (scene.World?.Reality is not { } rules ||
            rules.Calculations?.FirstOrDefault(c=>c.Key==key && c.ActorId==scene.ViewpointId) is not { } calculation ||
            !calculation.Left.Range && !calculation.Right.Range) return null;
        var inputs=new[] {calculation.Left.Clue,calculation.Right.Clue}.Concat(calculation.Requires);
        var possible=inputs.Where(k=>MeasurementReceipt(scene,state,scene.ViewpointId,k)==null).ToHashSet();
        var methods=rules.Impressions.Where(i=>i.ObserverId==scene.ViewpointId &&
            (possible.Contains(i.Key) || i.SupersedesKey!=null && possible.Contains(i.SupersedesKey)) &&
            (i.Sense==null || WorldRules.CanSense(scene,scene.ViewpointId,i.Sense)))
            .Select(i=>i.ActionId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        if (methods.Count==0) return null;
        var action=StoryEngine.Available(book,state).Where(a=>methods.Contains(a.Id) &&
            PassageSafety.Allows(book,scene,state,a.Label)).OrderBy(a=>WorldRules.Duration(scene,a)).FirstOrDefault();
        return action==null ? null : $"There is not enough evidence yet. A possible next step is “{action.Label}”.";
    }
}
