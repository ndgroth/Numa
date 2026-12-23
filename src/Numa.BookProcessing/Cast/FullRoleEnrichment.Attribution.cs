using System.Text.RegularExpressions;

namespace Numa.BookStudio;

public static partial class FullRoleEnrichment
{
    // Both conventional positions of the attribution are common in novels.
    // Match only the opening exchange, never dialogue elsewhere in the paragraph.
    private const string NamedPerson = @"(?:(?:Mr|Mrs|Ms|Dr)\. |Sir |Lady |Miss )?" + Person;
    private const string QuoteMark = "[\"“”]";
    private const string SpeechAct = "(?<act>said|answered|replied|declared|wrote)";
    private const string Speaker = "(?<speaker>" + NamedPerson + ")";
    private static readonly Regex AttributedWords = new(
        @"\A" + QuoteMark + "(?<words>[^\"“”]{1,140})" + QuoteMark + " (?:" +
        SpeechAct + " " + Speaker + "|" + Speaker + " " + SpeechAct + @")\b(?<rest>.*)\z",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    // Link a stated intention or limit to the speaker's next attributed response.
    // These are two observations, not proof that the plan succeeded or that the
    // second remark answers the first. Leave any further events to the author.
    private static readonly Regex Declaration = new(
        @"\bI (?:will|shall|intend to|plan to|promise to|refuse to|cannot|can’t|can't|won’t|won't|must)\s+\p{L}",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private static SceneChoice? AttributedChoice(AdaptedScene scene, StudioEvidence source, ReadOnlySpan<AdaptedScene> following,
        IReadOnlyDictionary<string, string> names)
    {
        var first = AttributedWords.Match(source.Quote);
        if (!ByActor(first) || first.Groups["act"].Value == "wrote") return null;
        var speaker = first.Groups["speaker"].Value;
        var words = DeclarationIn(first.Groups["words"].Value) ??
            DeclarationIn(QuotedContinuation(first.Groups["rest"].Value));
        if (words is null) return null;

        foreach (var later in following)
        {
            if (later.Evidence.FirstOrDefault(e => later.Passage.StartsWith(e.Quote, StringComparison.Ordinal)) is not { } target ||
                later.SourceContext?.Contains(target.Quote, StringComparison.Ordinal) != true) continue;
            var next = AttributedWords.Match(target.Quote);
            if (!ByActor(next)) continue;
            if (next.Groups["act"].Value is not ("answered" or "replied" or "wrote") ||
                source.Quote == target.Quote) return null;

            // Both excerpts have already been read when the optional ending
            // becomes available. The first choice reveals only the initial line.
            return new($"Hold on to “{words}”", $"{speaker} paused over the words.",
                source.Quote, null, null, $"Compare these words with “{words}”",
                $"{speaker} remembered the exact words.\n\n{source.Quote}")
            {
                ChoiceEvidence = source, CallbackTarget = new(later.Order, target),
                AlternateEnding = new($"Let {speaker}’s words close the story here",
                    $"{speaker} had nothing more to add.", $"{speaker}’s words",
                    $"{source.Quote}\n\n{target.Quote}")
            };
        }
        return null;

        bool ByActor(Match line) => line.Success && names.TryGetValue(line.Groups["speaker"].Value, out var id) && id == scene.Viewpoint;
    }

    private static string? DeclarationIn(string line)
    {
        var text = line.Trim().TrimEnd(',', '.', '!', ';');
        return text.Length is >= 6 and <= 100 && !line.Contains('?') && Declaration.IsMatch(text) ? text : null;
    }

    private static string QuotedContinuation(string rest)
    {
        if (rest.Length < 4 || rest[0] is not (',' or ';' or ':') || rest[1] != ' ' || rest[2] is not ('"' or '“')) return "";
        var last = rest.AsSpan(3).IndexOfAny('"', '”');
        return last < 0 ? rest[3..] : rest.Substring(3, last);
    }
}
