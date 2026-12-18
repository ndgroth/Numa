using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class ReaderIntentions
{
    private const string Preference = @"(?:instead of|rather than|(?<fr>au lieu de?|plutôt que(?: de?)?))";

    [GeneratedRegex(@"^(?:(?:would it be possible to|is it possible to|how about|(?<fr>serait il possible de?|est il possible de?|que diriez vous de?)) (?<first>.+)|" +
        @"(?:should i|(?<fr>devrais je|dois je)) (?<first>.+?) (?:or|ou)(?<other>(?: .*)?)|" +
        @"(?<first>.+?) " + Preference + @"(?<avoid>(?: .*)?))$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex DeliberationPattern();

    [GeneratedRegex("^" + Preference + @" (?<avoid>.+)$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex LeadingPreference();

    // The caller has already checked the complete request against both eligible
    // and unavailable prepared commands. Never execute one half of a question.
    internal static ClarificationNeeded? Deliberation(BookEdition book, Reading state,
        IReadOnlyList<StoryAction> allowed, string input, Func<StoryAction, bool>? onMenu = null)
    {
        if (input.Length is 0 or > 600 || input.Any(char.IsControl) ||
            input.IndexOfAny(['"', '“', '”', '«', '»', ';', ':']) >= 0 ||
            IsControl(input) || CharacterDialogue.IsDirectUtterance(input) ||
            book.FindScene(state.SceneId)?.At(state) is not { } scene || !Available(scene,state)) return null;

        var text = StoryEngine.NormalizeWords(input);
        if (EnglishAlternativePattern().IsMatch(text)) return null;
        if (FrenchReference(text) is { } reference)
        {
            if (SocialDynamics.AnswerTarget(scene,state,input) != null) return null;
            return ClarifyReference(reference,allowed,IsPublic);
        }
        var comma = input.IndexOf(',');
        var lead = LeadingPreference().Match(comma < 0 ? text : StoryEngine.NormalizeWords(input[..comma]));
        var match = DeliberationPattern().Match(text);
        var french = match.Groups["fr"].Success || lead.Groups["fr"].Success;
        if (!lead.Success && !match.Success)
        {
            var correction = CorrectedVerb(allowed,text);
            if (correction == null || SocialDynamics.AnswerTarget(scene,state,input) != null) return null;
            french = InFrench(input) || StoryEnvironment.French(book);
            var label = PublicLabel(correction);
            return new([label],french || InFrench(label) ? "Vouliez-vous dire ceci ?" : "Did you mean this action?");
        }

        if (SocialDynamics.AnswerTarget(scene,state,input) != null) return null;
        if (lead.Success && comma < 0) throw Unclear();
        var first = lead.Success ? StoryEngine.NormalizeWords(input[(comma+1)..]) : match.Groups["first"].Value;
        var preferred = PublicLabel(NamedOption(allowed,first));

        if (lead.Success || match.Groups["avoid"].Success || match.Groups["other"].Success)
        {
            var compare = match.Groups["other"].Success;
            var second = lead.Success ? lead.Groups["avoid"].Value : match.Groups[compare ? "other" : "avoid"].Value;
            var other = PublicLabel(NamedOption(allowed,second.TrimStart()));
            if (other == preferred) throw Unclear();
            if (compare) return new([preferred,other],french ?
                "Laquelle de ces actions préférez-vous ?" : "Which of these actions do you prefer?");
        }
        return new([preferred],french ? "Voulez-vous faire cela ?" : "Do you want to take this action?");

        // The current menu can name a thing that has yet to be studied.
        // A new label reached through an alias needs its own disclosure check.
        bool IsPublic(StoryAction action) =>
            !action.IsReaderControl && !ReadingControls.Utility(action) && SafeLabel(allowed,action) &&
            (onMenu?.Invoke(action) == true || PassageSafety.Allows(book,scene,state,action.Label));

        string PublicLabel(StoryAction? action) => action != null && IsPublic(action) ? action.Label : throw Unclear();

        InvalidOperationException Unclear() => new(french ?
            "Précisez chaque action et sa cible, ou choisissez une action disponible." :
            "Name each action and its target, or choose an available action.");
    }

    private static StoryAction? NamedOption(IReadOnlyList<StoryAction> allowed, string clause)
    {
        if (clause.Length == 0 || NegativeStart().IsMatch(clause)) return null;
        int space = clause.IndexOf(' ');
        if (space > 0 && CommandPhrasing.Progressive(clause[..space]) is { } verb)
            clause = verb + clause[space..];
        var id = StoryEngine.MatchAction(allowed,clause);
        return id == null ? null : allowed.First(a => a.Id == id);
    }

    // Correct only an unknown verb. The entire remainder, including names,
    // quantities, direction and any qualifications, must already match.
    private static StoryAction? CorrectedVerb(IReadOnlyList<StoryAction> allowed, string text)
    {
        int space = text.IndexOf(' ');
        if (space is < 4 or > 24 || allowed.Count > 64) return null;
        var verb = text[..space];
        if (!verb.All(char.IsLetter) || CommandPhrasing.IsVerb(verb)) return null;
        StoryAction? match = null;
        foreach (var action in allowed)
        {
            var label = StoryEngine.MatchText(action.Label);
            if (label.Length != text.Length || label.IndexOf(' ') != space ||
                !text.AsSpan(space).SequenceEqual(label.AsSpan(space)) ||
                !CommandPhrasing.IsVerb(label[..space]) || !SingleMistake(verb,label.AsSpan(0,space))) continue;
            if (match != null) return null;
            match = action;
        }
        return match;

        static bool SingleMistake(ReadOnlySpan<char> typed, ReadOnlySpan<char> expected)
        {
            int i = typed.CommonPrefixLength(expected);
            if (i == typed.Length) return false;
            return typed[(i+1)..].SequenceEqual(expected[(i+1)..]) ||
                i+1 < typed.Length && typed[i] == expected[i+1] && typed[i+1] == expected[i] &&
                typed[(i+2)..].SequenceEqual(expected[(i+2)..]);
        }
    }
}
