using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class ReaderIntentions
{
    [GeneratedRegex(@"^(?:look|check|search)(?: for)? (?:any |the |a )?(?<subject>message|letter|note|report|document|invitation|postcard)s? (?:from|(?:sent|left|written|delivered|signed) by) (?<author>\p{L}+(?: \p{L}+){0,3})$",RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ReceivedWriting();

    [GeneratedRegex(@"^(?:(?:check|see|find out) (?:if|whether) there (?:is|are|s) |(?:look|check|listen) for |listen in on )(?:(?:any|a|an|the) )?(?:(?:incoming|new|unusual|recent) )?(?:signal|transmission|communication)s?$",RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ListeningQuery();

    [GeneratedRegex(@"^ask (?:(?:if|whether) someone (?:can|could) let me |to )(?:borrow|use) (?:a|an|the|their) (?<item>\p{L}+)$",RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex PermissionQuery();

    // These are weaker ways to investigate an object or pursue a goal.
    // They never imply the requested action succeeded. The normal reader
    // rechecks the exact public wording if the player chooses it.
    private static ClarificationNeeded? PreparatoryChoice(IReadOnlyList<StoryAction> allowed,
        CommandPhrasing.Phrase request,string text,bool french)
    {
        ClarificationNeeded? Offer(Func<CommandPhrasing.Phrase,bool> matches,string message)
        {
            var labels=allowed.Take(64).Where(a=>CommandPhrasing.Parse(a.Label,false) is {} target &&
                matches(target) && SafeLabel(allowed,a)).Select(a=>a.Label).Distinct().Take(StoryEngine.MaximumSuggestions).ToArray();
            return labels.Length==0?null:new(labels,message);
        }

        if(request.Verb is "open" or "ouvrir" or "unlock" or "close" or "fermer" or "lock" &&
            request.Object.Length>0 && !HasMethod(request.Object))
            return Offer(t=>t.Verb is "inspect" or "examiner" && t.Object==request.Object,
                french?"Vous pouvez examiner cet objet avant de décider quoi faire.":
                    "You can examine this object before deciding how to proceed.");

        if(ReceivedWriting().Match(text) is { Success:true } writing)
        {
            var sender=writing.Groups["author"].Value;
            var item=writing.Groups["subject"].Value;
            return Offer(t=>t.Verb is "inspect" or "read" &&
                (t.Object==sender+" s "+item || t.Object==item+" from "+sender),
                "You can inspect this item from the named sender. It may already be familiar.");
        }

        if(request.Verb=="listen for" && ListeningQuery().IsMatch("listen for "+request.Object) ||
            ListeningQuery().IsMatch(text))
            return Offer(t=>t.Verb=="listen for" && t.Object is "signal" or "transmission" or "communications",
                "You can listen for a signal. There may be no reply.");

        if(PermissionQuery().Match(text) is { Success:true } permission)
        {
            string item=permission.Groups["item"].Value;
            static string Term(string noun)=>noun=="phone"?"telephone":noun;
            return Offer(t=>t.Verb=="ask" && t.Object.Split(' ') is ["to","use",..var detail,var last] &&
                detail.Length<=2 && !detail.Any(w=>w.Any(char.IsDigit) || w is "and" or "or" or "without" or "no" or
                    "not" or "then" or "my" or "his" or "her" or "its" or "your" or "our" or "s" or "second" or "another") &&
                Term(last)==Term(item),
                "You can ask for permission to use this item. Asking does not transfer it.");
        }
        return null;
    }
}
