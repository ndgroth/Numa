using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class ReaderIntentions
{
    private const string FrenchCourtesy = @"(?: s il (?:te|vous) pla[iî]t)?$";

    [GeneratedRegex(@"^(?:(?:je(?: veux| voudrais| souhaite)?|j|j aimerais|puis je|pourrais je) )?" +
        @"(?:(?:l|le|la|les) (?<verb>\p{L}+)|(?<verb>\p{L}+) l (?:un|une) (?:des deux|d eux|d elles|des (?<group>\p{L}+)))" +
        FrenchCourtesy, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex FrenchPronoun();

    [GeneratedRegex(@"^(?:celui|celle) (?:de l |de la |du |à |à l )?(?<direction>nord|sud|est|ouest|gauche|droite)" +
        FrenchCourtesy, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex FrenchDirection();

    [GeneratedRegex(@"^(?:(?:quel|quelle) (?<noun>\p{L}+) )?(?:(?:dois je|devrais je|je|j) )?" +
        @"(?<verb>\p{L}+) (?<first>.+?) ou (?<second>.+?)" + FrenchCourtesy,
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex FrenchPair();

    [GeneratedRegex(@"^(?:.+? non )?je voulais dire (?<revision>.+?)" + FrenchCourtesy,
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex FrenchRevision();

    // Keep ordinals, dialogue and inventory operations with their own resolvers.
    // Parse the verb in a French sentence so "examine" is not read as English.
    private static Match? FrenchReference(string text)
    {
        if (text.Contains("je voulais dire ",StringComparison.Ordinal) &&
            FrenchRevision().Match(text) is { Success: true } revision) return revision;
        if (text.StartsWith("cel",StringComparison.Ordinal) &&
            FrenchDirection().Match(text) is { Success: true } direction) return direction;
        var match = text.Contains(" ou ",StringComparison.Ordinal) ? FrenchPair().Match(text) : FrenchPronoun().Match(text);
        if (!match.Success) return null;
        return ReferenceVerb(match) is "lire" or "examiner" or "consulter" or "suivre" or "ouvrir" or "fermer" or "observer"
            ? match : null;
    }

    private static string? ReferenceVerb(Match match) =>
        CommandPhrasing.Parse("je " + match.Groups["verb"].Value,false)?.Verb;

    private static ClarificationNeeded ClarifyReference(Match reference, IReadOnlyList<StoryAction> allowed,
        Func<StoryAction,bool> isPublic)
    {
        static InvalidOperationException Unclear() =>
            new("Précisez chaque action et sa cible, ou choisissez une action disponible.");
        if (reference.Groups["revision"] is { Success: true } revision)
        {
            if (NamedOption(allowed,revision.Value) is not { } revised || !isPublic(revised)) throw Unclear();
            return new([revised.Label],"Choisir cette action à la place ?");
        }

        var verb = ReferenceVerb(reference);
        var direction = reference.Groups["direction"].Value;
        var group = reference.Groups["group"].Value;
        var noun = reference.Groups["noun"].Value;
        var first = reference.Groups["first"].Value;
        var second = reference.Groups["second"].Value;
        if (first.Length > 0)
        {
            var left = Resolve(first,false);
            var right = Resolve(second,true);
            if (left == right) throw Unclear();
            return new([left,right],"Laquelle de ces actions préférez-vous ?");
        }

        var labels = new List<string>();
        foreach (var action in allowed.Take(64))
        {
            if (CommandPhrasing.Parse(action.Label,false) is not { Object.Length: > 0 } candidate) continue;
            if (direction.Length > 0)
            {
                if (candidate.Object != direction && !candidate.Object.EndsWith(" " + direction,StringComparison.Ordinal))
                    continue;
            }
            else if (candidate.Verb != verb) continue;
            if (group.Length > 0)
            {
                var head = candidate.Object.Split(' ',2)[0];
                if (group != head && group != head + "s" && group != head + "x") continue;
            }
            if (!isPublic(action)) continue;
            labels.Add(action.Label);
            if (labels.Count == StoryEngine.MaximumSuggestions) break;
        }
        if (labels.Count == 0) throw Unclear();
        return new(labels,verb == "suivre" ? "Qui souhaitez-vous suivre ?" : "Quel est votre choix ?");

        // A shared verb or noun may be restored, but the complete remaining
        // object (including its owner, direction or condition) must still match.
        string Resolve(string target, bool trailing)
        {
            if (noun.Length > 0)
            {
                if (!target.StartsWith("celle ",StringComparison.Ordinal) && !target.StartsWith("celui ",StringComparison.Ordinal))
                    throw Unclear();
                target = noun + target[5..];
            }
            else if (trailing && CommandPhrasing.IsVerb(target.Split(' ',2)[0]) &&
                NamedOption(allowed,target) is { } full)
                return isPublic(full) ? full.Label : throw Unclear();
            var phrase = verb + " " + target;
            if (NamedOption(allowed,phrase) is { } exact) return isPublic(exact) ? exact.Label : throw Unclear();
            if (CommandPhrasing.Parse(phrase,false) is not { } desired) throw Unclear();
            var options = allowed.Take(64).Where(a => CommandPhrasing.Parse(a.Label,false) == desired && isPublic(a))
                .Take(2).ToArray();
            return options is [var choice] ? choice.Label : throw Unclear();
        }
    }
}
