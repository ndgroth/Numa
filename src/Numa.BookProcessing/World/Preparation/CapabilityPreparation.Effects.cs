using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

internal static partial class CapabilityPreparation
{
    // A result must explicitly repeat the target in this very sentence. A
    // pronoun could equally refer to the surface or to another participant.
    private const string StateWord = @"\p{Ll}{2,32}(?:-\p{Ll}{2,16})?";
    private const string DeclaredChanges =
        @"(?:, making the \k<item> (?<condition>" + StateWord + @")" +
        @"(?:, then (?<next>" + Method + @") the \k<item>, making the \k<item> (?<result>" + StateWord + @"))?)?";

    private static CitedWorldRule<WorldLaw>[]? DeclaredLaws(AdaptedScene scene, StudioEvidence source,
        Match statement, string itemId, bool past)
    {
        var first = statement.Groups["verb"].Value;
        var condition = statement.Groups["condition"];
        var next = statement.Groups["next"].Value;
        var result = statement.Groups["result"].Value;
        var item = statement.Groups["item"].Value;
        if (scene.World?.Laws is { Count: > 0 } || Consumes(first) || !LocalCondition(condition.Value)) return null;

        var firstRule = Rule(first, source.Quote[..(condition.Index + condition.Length)] + ".", condition.Value);
        if (next.Length == 0) return [firstRule];
        if (Command(next) == Command(first) || !CanOffer(scene, next, item) || Consumes(next) ||
            !LocalCondition(result) || Command(result) == Command(condition.Value)) return null;

        // The second method belongs to the same identity and only becomes
        // available after this reading has actually established the first state.
        var second = $"Once the {item} {(past ? "was" : "is")} {condition.Value}, " +
            $"{statement.Groups["actor"].Value} {statement.Groups["tense"].Value} {source.Quote[statement.Groups["next"].Index..]}";
        return [firstRule, Rule(next, second, result, condition.Value)];

        CitedWorldRule<WorldLaw> Rule(string verb, string principle, string value, string? from = null) =>
            new(new WorldLaw(verb, principle)
            {
                Operation = new([itemId], value, $"The {{item}} {(past ? "became" : "becomes")} {value}.")
                {
                    Command = UseLabel(verb, "{item}"), From = from
                }
            }, "source", source);
    }

    // A descriptive condition cannot stand in for custody, disappearance,
    // consumption or a change of access. Those need independently modeled effects.
    private static bool LocalCondition(string text) => !Restricted().IsMatch(text) && !Continuation().IsMatch(text) &&
        text is not ("mine" or "his" or "hers" or "theirs" or "ours" or "yours" or "owned" or "stolen" or
            "gone" or "removed" or "destroyed" or "consumed" or "empty" or "spent" or "broken" or "unlocked" or
            "open" or "closed" or "invisible" or "visible" or "accessible" or "available");
}
