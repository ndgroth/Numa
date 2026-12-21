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
    private static readonly Regex WithheldReason = new(
        @"\bI (?:have|know) (?<reason>[\p{Ll}-]+(?: [\p{Ll}-]+){0,4}) (?:that|which) I (?:cannot|will not|won’t|can't|can’t) (?:share|reveal|disclose|divulge)\b",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex Visitor = new(
        @"\AI (?:will|shall) (?:ask|see|inquire|enquire), (?<visitor>" + NamedPerson + @")[,.!]\z",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex Admission = new(
        @"\A, (?:admitting|welcoming|ushering in|showing in) (?:the|his|her) (?:visitor|guest|caller)\b",
        RegexOptions.CultureInvariant);
    private static readonly Regex RestrictedVisits = new(
        @"\b(?:(?:saw|received|admitted) (?:no one|nobody|no visitors|no callers)|(?:visits|visitors|callers) were (?:forbidden|refused))\b",
        RegexOptions.CultureInvariant);

    private static SceneChoice? AttributedChoice(AdaptedScene scene, StudioEvidence source, ReadOnlySpan<AdaptedScene> following,
        IReadOnlyDictionary<string, string> names)
    {
        var first = AttributedWords.Match(source.Quote);
        if (!ByActor(first) || first.Groups["act"].Value == "wrote") return null;
        var speaker = first.Groups["speaker"].Value;
        var words = first.Groups["words"].Value;
        var rest = first.Groups["rest"].Value;
        var reason = WithheldReason.Match(words + " " + QuotedContinuation(rest));
        var visitor = Visitor.Match(words);
        var admitted = visitor.Groups["visitor"].Value;
        bool welcome = visitor.Success && Admission.IsMatch(rest) &&
            names.TryGetValue(admitted, out var guest) && guest != scene.Viewpoint;
        if (!reason.Success && !welcome) return null;

        foreach (var later in following)
        {
            if (later.Evidence.FirstOrDefault(e => later.Passage.StartsWith(e.Quote, StringComparison.Ordinal)) is not { } target ||
                later.SourceContext?.Contains(target.Quote, StringComparison.Ordinal) != true) continue;
            var next = AttributedWords.Match(target.Quote);
            if (!ByActor(next)) continue;
            var reply = next.Groups["words"].Value + " " + QuotedContinuation(next.Groups["rest"].Value);
            if (reason.Success && next.Groups["act"].Value == "wrote" && reply.StartsWith("I ", StringComparison.Ordinal))
            {
                var confidence = reason.Groups["reason"].Value;
                return new($"Draw the line at disclosing the {confidence}",
                    $"{speaker} had said enough to invite a question. The reasons themselves would stay private.",
                    source.Quote, null, null, $"Check the letter for hints about the {confidence}",
                    $"A spoken refusal was one thing. On paper, {speaker} could weigh each word for what it might give away.")
                {
                    ChoiceEvidence = source, CallbackTarget = new(later.Order, target),
                    AlternateEnding = new($"Enclose a signed account of the {confidence}",
                        $"{speaker} took a fresh sheet. The first line gave more away than the whole of the letter. At the foot of the page there was barely room for a signature.",
                        "The second sheet",
                        $"By six the next morning three people had come to the door. Each carried a copy of the second sheet. On all three copies the same line had been marked in pencil.\n\n" +
                        $"{speaker} had spent half the night preparing a denial. At the sight of that small company, all the labour of the night went for nothing.\n\n" +
                        "“Come in,” was the invitation. “I shall tell you the rest.”")
                };
            }
            if (welcome && next.Groups["act"].Value != "wrote" && RestrictedVisits.IsMatch(reply))
                return new($"Admit {admitted} without promising a meeting",
                    $"{speaker} let {admitted} in. An inquiry was all the visitor had been promised.",
                    source.Quote, null, null, $"Reconsider the welcome given to {admitted}",
                    $"Once, {speaker} had been able to offer to ask on behalf of {admitted}. Even that much might raise false hopes now.")
                {
                    ChoiceEvidence = source, CallbackTarget = new(later.Order, target),
                    AlternateEnding = new($"Let {admitted} through in spite of the refusal",
                        $"When {admitted} next appeared, {speaker} opened the door wide enough for two. “You had better come with me. I shall have to answer for it.”",
                        "The exception",
                        $"From within came a sharp demand to know who had given leave. “I did,” said {speaker}.\n\n" +
                        $"The interview lasted an hour. It took scarcely a minute afterwards to settle who should keep the key.\n\n" +
                        $"{speaker} laid it on the hall table and went out empty-handed. This time it was {admitted} who held the door.")
                };
        }
        return null;

        bool ByActor(Match line) => line.Success && names.TryGetValue(line.Groups["speaker"].Value, out var id) && id == scene.Viewpoint;
    }

    private static string QuotedContinuation(string rest)
    {
        if (rest.Length < 4 || rest[0] is not (',' or ';' or ':') || rest[1] != ' ' || rest[2] is not ('"' or '“')) return "";
        var last = rest.AsSpan(3).IndexOfAny('"', '”');
        return last < 0 ? rest[3..] : rest.Substring(3, last);
    }
}
