using System.Text.RegularExpressions;

namespace Numa.Core;

// All clauses are the reader's words. A target ID is a reference in the current
// view, never evidence that a condition is true or permission to act.
public sealed record CapturedRequest(string Original, string ActorId, string Action, string? Target, string? TargetId,
    string? Purpose, string? Method, IReadOnlyList<string> Exclusions, string? Condition, string? Fallback,
    string? StoppingPoint, string? PreviousActionId);

public static partial class ReaderIntentions
{
    private const RegexOptions CaptureOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant |
        RegexOptions.NonBacktracking;

    [GeneratedRegex(@"^(?:if|only if|provided that|when|si|seulement si|à condition que|quand)\s+(?<test>.+?)(?:,\s*(?:(?:then|alors)\s+)?|\s+(?:then|alors)\s+)", CaptureOptions)]
    private static partial Regex LeadingCondition();

    [GeneratedRegex(@"\b(?:otherwise|or else|if not|sinon|dans le cas contraire)\b[,:]?\s*", CaptureOptions)]
    private static partial Regex AlternativeClause();

    [GeneratedRegex(@"\b(?:(?<exclude>without|but (?:do not|don['’]t|never)|sans|mais ne pas)|(?<stop>until|stop (?:when|if|as soon as)|jusqu['’]à ce que|arrête(?:-toi|r)? (?:si|quand|dès que))|(?<condition>only if|provided that|seulement si|à condition que)|(?<purpose>in order to|so that|pour|afin de)|(?<method>using|with|by|avec|en utilisant|à l['’]aide de))\s+", CaptureOptions)]
    private static partial Regex RequestClause();

    private const string RequestPrefix = @"^(?:(?:please|i would like to|i want to|i['’]d like to|je voudrais|j['’]aimerais|i|je)\s+)*";

    [GeneratedRegex(RequestPrefix + @"(?:(?<how>quietly|discreetly|in private|privately|à voix basse|discrètement|en privé)\s+)?", CaptureOptions)]
    private static partial Regex OpeningWords();

    [GeneratedRegex(@"^(?:(?<pronoun>lui|leur)\s+)?(?:ask|tell|speak to|talk to|inquire of|question|demande[r]?|parle[r]?|dis|dire|interroge[r]?)(?:-(?<suffix>lui|leur)|\s+à)?\s+(?<rest>.+)$", CaptureOptions)]
    private static partial Regex AddressedRequest();

    [GeneratedRegex(@"\s+(?:about|whether|if|that|to|for|de|du|des|sur|à propos de|au sujet de|si|que)\s+|[:,]\s*", CaptureOptions)]
    private static partial Regex TopicBoundary();

    [GeneratedRegex("""“[^”]*”|"[^"]*"|«[^»]*»""", CaptureOptions)]
    private static partial Regex QuotedSpan();

    [GeneratedRegex(@"\b(?:alone|by (?:herself|himself|themselves)|in private|seul(?:e|es|s)?|en privé)\b", CaptureOptions)]
    private static partial Regex PrivateAudience();

    // The existing watch and activity grammars accept their complete input.
    // Never submit just the positive action to a sequence, matcher or provider.
    public static void CheckConstraints(CapturedRequest request)
    {
        var input = request.Original.Trim().TrimEnd('.', '!');
        bool audience = request.Condition != null && PrivateAudience().IsMatch(request.Condition);
        bool unknownCondition = request.Condition != null && !ConditionalRequest().IsMatch(input);
        bool unknownStop = request.StoppingPoint != null && !WaitPattern().IsMatch(input) &&
            !MatchClockWait(Normalize(input)).Success && !WaitUnless().IsMatch(input) && !FinishBefore().IsMatch(input);
        if (!audience && !unknownCondition && !unknownStop && request.Exclusions.Count == 0 &&
            request.Fallback == null) return;
        bool french = InFrench(input) || input.StartsWith("si ",StringComparison.OrdinalIgnoreCase) ||
            input.Contains(" sans ",StringComparison.OrdinalIgnoreCase);
        if (audience) throw new InvalidOperationException(french
            ? "Je ne peux pas confirmer qui pourrait entendre cette conversation. Je n’ai rien fait."
            : "I can’t confirm who might hear this conversation. I haven’t taken either action.");
        throw new InvalidOperationException(french
            ? "Je ne peux pas respecter toutes ces consignes ici. Aucune action effectuée."
            : "I can’t verify all of those instructions here. No action was taken.");
    }

    private static bool RepeatsAction(string text) => text is "again" or "do that again" or "repeat that" or
        "repeat my last action" or "encore une fois" or "je recommence" or "répéter ma dernière action" or
        "refaire la même chose";

    private static StoryAction? PreviousAction(Scene scene, Reading state, IReadOnlyList<StoryAction> choices)
    {
        var previous = state.Turns.FindLast(t => t.FromSceneId == scene.Id && t.ActionId != "reader:instruction");
        return previous == null ? null : choices.FirstOrDefault(a => a.Id == previous.ActionId && a.Label == previous.Label);
    }

    public static CapturedRequest Capture(Scene scene, Reading state, IReadOnlyList<StoryAction> available, string input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 600 || input.Any(char.IsControl))
            throw new InvalidOperationException("Use one line of 1-600 characters for your action.");

        static string Trim(string text) => text.Trim(' ', '.', ';', ',', '!');
        string? condition = null, fallback = null, stop = null, method = null, purpose = null;
        var exclusions = new List<string>();
        var command = Trim(input);
        // Keep offsets into the original. Dialogue can itself contain an order,
        // an exclusion or a complete alternative.
        var masked = QuotedSpan().Replace(command, m => new string('_', m.Length));
        if (LeadingCondition().Match(masked) is { Success:true } lead)
        {
            var test = lead.Groups["test"];
            condition = command.Substring(test.Index, test.Length).Trim();
            command = command[lead.Length..];
            masked = masked[lead.Length..];
        }
        var separator = masked.IndexOfAny([',', ':']);
        bool direct = separator >= 0 && CharacterDialogue.IsDirectUtterance(command) &&
            !TopicBoundary().IsMatch(masked[..separator]) && !RequestClause().IsMatch(masked[..separator]);
        if (!direct)
        {
            if (AlternativeClause().Match(masked) is { Success:true } otherwise)
            {
                fallback = Trim(command[(otherwise.Index + otherwise.Length)..]);
                command = command[..otherwise.Index];
                masked = masked[..otherwise.Index];
            }
            var clauses = RequestClause().Matches(masked);
            for (int i = 0; i < clauses.Count; i++)
            {
                var part = clauses[i];
                int end = i + 1 == clauses.Count ? command.Length : clauses[i + 1].Index;
                var value = Trim(command[(part.Index + part.Length)..end]);
                if (part.Groups["exclude"].Success) exclusions.Add(value);
                else if (part.Groups["condition"].Success) condition ??= value;
                else if (part.Groups["stop"].Success) stop ??= value;
                else if (part.Groups["purpose"].Success) purpose ??= value;
                else method ??= value;
            }
            if (clauses.Count > 0) command = command[..clauses[0].Index];
        }
        command = Trim(command);
        var opening = OpeningWords().Match(command);
        if (opening.Groups["how"].Success) method ??= opening.Groups["how"].Value;
        var action = command[opening.Length..];
        var repeat = RepeatsAction(StoryEngine.MatchText(command));
        var previous = repeat ? PreviousAction(scene,state,available) : null;
        string? target = null, targetId = null;
        if (AddressedRequest().Match(action) is { Success:true } address)
        {
            var rest = address.Groups["rest"].Value;
            var pronoun = address.Groups["pronoun"].Value + address.Groups["suffix"].Value;
            if (pronoun.Length > 0)
            {
                target = pronoun;
                purpose ??= rest;
            }
            // An inquiry may have a topic but no named listener. Keep the
            // topic intact for clarification instead of treating it as a name.
            else if (TopicBoundary().Match(" " + rest) is { Success:true } topic)
            {
                int splitAt = Math.Max(0, topic.Index - 1);
                target = splitAt == 0 ? null : rest[..splitAt].Trim();
                purpose ??= rest[splitAt..].TrimStart(' ', ',', ':');
            }
            else target = rest;
            if (target != null) targetId = ReferencedPartner(scene.At(state),state,target,condition);
        }
        else if (!repeat && action.IndexOf(' ') is > 0 and var split)
            target = action[(split + 1)..].Trim();
        return new(input,scene.ViewpointId,command,target,targetId,purpose,method,exclusions.ToArray(),
            condition,fallback,stop,previous?.Id);
    }

    private static string? ReferencedPartner(Scene scene, Reading state, string target, string? condition)
    {
        var subject = StoryEngine.MatchText(target);
        bool pronoun = subject is "her" or "him" or "them" or "lui" or "leur";
        var context = condition == null ? null : " " + StoryEngine.MatchText(condition) + " ";
        bool RefersTo(ScenePerson person) => pronoun && context == null ||
            person.Aliases.Append(person.Name).Any(name => pronoun
                ? context!.Contains(" " + StoryEngine.MatchText(name) + " ", StringComparison.Ordinal)
                : StoryEngine.MatchText(name) == subject);
        var candidates = CharacterDialogue.Contacts(scene).Where(p => CharacterReality.ActorPresent(scene,state,p.Id) &&
            RefersTo(p)).Take(2).ToArray();
        return candidates is [{ Masked:false } person] ? person.Id : null;
    }
}
