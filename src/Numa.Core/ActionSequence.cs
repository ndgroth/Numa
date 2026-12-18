using System.Text.RegularExpressions;

namespace Numa.Core;

// A request is a plan, never a batch of pre-authorized turns. The reader explicitly
// submits the next line, which goes through normal resolution against the new state.
public sealed partial record ActionSequence(int Completed, IReadOnlyList<string> Remaining, string? Stopped = null)
{
    private const int MaximumSteps = 6;
    public string? Next => Stopped is null ? SuggestedStep ?? Remaining.FirstOrDefault() : null;

    [GeneratedRegex(@"(?:\s*[,.;]?\s*\b(?:and\s+then|then|afterwards|et\s+puis|puis|ensuite|dann|danach|luego|después|poi)\b\s*[:,]?\s*|\s*;\s*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Separator();

    [GeneratedRegex(@"\s+(?:and|et|und|y|e)\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Conjunction();

    [GeneratedRegex(@"\s*,?\s+\b(?:before\s+(?<verb>\p{L}+ing)|avant\s+(?:de\s+|d['’])(?<fr>\p{L}+))\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Before();

    private static StoryAction? Paraphrase(IReadOnlyList<StoryAction> choices, string input)
    {
        if (CommandPhrasing.Parse(input, true) is not { Cautious: false, Item: false, Person: false } request)
            return null;
        var matches = choices.Where(a => a.Aliases.Prepend(a.Label).Any(s =>
            CommandPhrasing.Parse(s, false) is { } target && CommandPhrasing.SameAction(request, target)));
        return matches.Take(2).ToArray() is [var match] ? match : null;
    }

    public static ActionSequence? Begin(BookEdition book, Reading state, string request, ActionSequence? prior)
    {
        if (request.Length is 0 or > 600) throw new InvalidOperationException("Use 1–600 characters for your action.");
        if (prior?.Next == request)
        {
            var current = prior.Recheck(book, state);
            if (current.Stopped is { } problem) throw new InvalidOperationException(problem);
            return current;
        }
        // In French "puis-je" asks a question. Hide its word boundary from
        // the sequence parser without changing any submitted text or offsets.
        var commands=request.Replace("puis-je","puis_je",StringComparison.OrdinalIgnoreCase);
        var explicitOrder = Separator().IsMatch(commands);
        if (!explicitOrder && !Conjunction().IsMatch(request) && !Before().IsMatch(request)) return null;
        var available = StoryEngine.Available(book,state);
        if (StoryEngine.NamesPreparedAction(book,state,request) || StoryEngine.MatchAction(available,request) != null)
            return null;

        var masked = commands.ToCharArray();
        char end = '\0';
        for (int i = 0; i < masked.Length; i++)
        {
            var c = masked[i];
            if (end != '\0')
            {
                if (c == end && (i == 0 || masked[i-1] != '\\')) end = '\0';
                masked[i] = '_';
                continue;
            }
            end = c switch
            {
                '"' => '"', '“' => '”', '«' => '»', '‘' => '’',
                '\'' when i == 0 || !char.IsLetterOrDigit(masked[i-1]) => '\'',
                _ => '\0'
            };
        }
        var unquoted=new string(masked);
        // A temporal phrase ("before noon") is a constraint, never another
        // action. Recognize a single explicit verb and preserve the full tail.
        if(!explicitOrder && end=='\0' && !Conjunction().IsMatch(unquoted) && Before().Matches(unquoted) is [var priorTo])
        {
            var french=priorTo.Groups["fr"];
            var verb=french.Success?french:priorTo.Groups["verb"];
            var root=verb.Value.ToLowerInvariant();
            if(priorTo.Index>0 && (french.Success ? CommandPhrasing.IsVerb(root) : CommandPhrasing.Progressive(root)!=null))
                return Prepare(book,state,available,[request[..priorTo.Index].Trim(),request[verb.Index..].Trim()]);
        }
        var pieces = new List<string>();
        var start = 0;
        // A reassembled clarification uses semicolons. Preserve exact authored
        // labels which themselves contain a sequencing word.
        var firstCut=Array.IndexOf(masked,';');
        if (firstCut>0 && StoryEngine.MatchAction(available,request[..firstCut].Trim())!=null)
        {
            pieces.Add(request[..firstCut].Trim());
            start=firstCut+1;
        }
        var separator = explicitOrder ? Separator() : Conjunction();
        foreach (Match match in separator.Matches(unquoted,start))
        {
            if (match.Index == 0 && !match.Value.Contains(';')) continue;
            pieces.Add(request[start..match.Index].Trim());
            start = match.Index + match.Length;
        }
        if (pieces.Count == 0) return null;
        pieces.Add(request[start..].Trim());
        // A conjunction also joins nouns and descriptions. Require each
        // side to independently name one whole action, retaining its wording.
        if (!explicitOrder)
        {
            if(pieces.Count>MaximumSteps)return null;
            if(!pieces.All(piece=>StoryEngine.NamesPreparedAction(book,state,piece) || Paraphrase(available,piece)!=null))return null;
        }
        if (end != '\0' || pieces.Count > MaximumSteps || pieces.Any(s => string.IsNullOrWhiteSpace(s)))
            throw new InvalidOperationException($"Use two to {MaximumSteps} complete actions separated by “then”.");
        return Prepare(book,state,available,pieces);
    }

    public ActionSequence FinishStep(BookEdition book, Scene origin, Scene destination, StoryAction action, Reading result) =>
        Advance(book,origin,destination,action,result).Recheck(book,result);

    private ActionSequence Advance(BookEdition book, Scene origin, Scene destination, StoryAction action, Reading result)
    {
        if (ActionTiming.WasInterrupted(result.Turns[^1]))
            return book.FormatVersion>=22 && ReaderIntentions.Available(destination,result) &&
                origin.ViewpointId==destination.ViewpointId ? Interrupted(book,origin,action,result) :
                new(Completed, [], "The action was interrupted. Decide what to do next.");
        var pending = Remaining.Skip(1).ToArray();
        var reason = action.Id == "attempt-incidental-item" || action.Attempt?.Result=="failure" ? "The attempt failed. The sequence stopped here." :
            action.Attempt?.Result=="partial" ? "The action only partly succeeded. Decide what to do next." :
            pending.Length == 0 ? null :
            destination.Ending ? "This route has ended." :
            origin.ViewpointId != destination.ViewpointId ? "The viewpoint changed." :
            destination.Interventions.Count != 0 ? "Read the next passage before deciding what to do." :
            Disrupted(result, destination) ? "Something changed during the action. Decide what to do next." : null;
        if (reason == null && pending.Length > 0 && action.ItemUpdate is { Consumed:false } item &&
            item.HolderId == destination.ViewpointId && StoryEngine.MatchText(pending[0]) is { } instruction &&
            instruction.EndsWith(" it",StringComparison.Ordinal))
        {
            // Resolve a direct reference only when a unique eligible operation targets
            // this exact object. Show the expanded label before the reader commits.
            var available = StoryEngine.Available(book,result);
            var id = StoryEngine.MatchAction(available,instruction[..^2]+"the "+item.Name);
            if (id != null && StoryEngine.MatchAction(available,pending[0]) == null &&
                available.FirstOrDefault(a=>a.Id==id && a.ItemUpdate?.Id==item.Id) is { } match)
                pending[0] = match.Label;
        }
        if (book.FormatVersion>=22 && ReaderIntentions.Available(destination,result) &&
            origin.ViewpointId==destination.ViewpointId && action.Id!="attempt-incidental-item" &&
            action.Attempt?.Result is not ("failure" or "partial"))
        {
            bool returning=Work is { Deferred:true } && SuggestedStep!=null;
            bool finished=Work is { Deferred:false } job && origin.Id==job.SceneId && action.Id==job.ActionId;
            var reviewed = (this with { Completed=returning ? Completed : Completed+1, Remaining=pending, Work=finished ? null : Work })
                .Review(book,destination,result);
            return reason == null ? reviewed : reviewed with { Stopped = reason };
        }
        return reason == null && pending.Length > 0
            ? this with { Completed=Completed+1, Remaining=pending }
            : new(Completed+1,[],reason);
    }
}
