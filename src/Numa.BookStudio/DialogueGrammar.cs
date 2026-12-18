using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

internal sealed record GrammarClue(string Actor, string Kind, string Paragraph, string Reason);

internal sealed partial class DialogueAttribution
{
    // Editorial evidence only. Keep the original dialogue turns and their source
    // offsets untouched, even when the speaker is very likely.
    internal IEnumerable<GrammarClue> Grammar(DialogueTurn turn, IReadOnlyList<SourceParagraph> preceding)
    {
        var text = turn.Evidence.Quote;
        if (turn.Explicit || turn.Cue is SpeakerCue.Continuation or SpeakerCue.Reviewed ||
            text.Length is < 3 or > 1200 || turn.Start < 0 || turn.End < 3 || turn.End > text.Length ||
            turn.Start > turn.End - 3 || turn.Words.Length is < 1 or > 300 ||
            SpeechAttribution.QuotationRanges(text).Take(2).ToArray() is not [var quote] ||
            quote.Start.Value != turn.Start || quote.End.Value != turn.End ||
            text[(turn.Start + 1)..(turn.End - 1)].Trim() != turn.Words ||
            turn.Words.EndsWith('—') || SpeakerAdvisor.NotDialogue(turn) ||
            Blocked(SceneEvidenceIndex.Narration(text, 0, text.Length))) yield break;

        var before = text[..turn.Start].Trim();
        var after = text[turn.End..].Trim();
        if (before.Length != 0 && after.Length != 0) yield break;
        var previous = preceding.Count == 0 ? null : preceding[^1];
        if (previous != null && previous.Text.TrimEnd().EndsWith(':')) yield break;

        var intro = SelfIntroduction().Match(turn.Words);
        var introduced = intro.Success ? names.Identify(intro.Groups["name"].Value) : null;
        if (intro.Success && introduced == null) yield break;
        GrammarClue? clue = null;
        if (before.Length != 0 || after.Length != 0)
        {
            if (before.Length != 0 && before[^1] is not (',' or ':')) yield break;
            var tag = before.Length != 0 ? before[..^1].TrimEnd() : after.TrimStart(',', ' ').TrimEnd('.', '!', '?');
            if (PronounTag().IsMatch(tag))
            {
                // A grammatical subject is grounded in the immediately preceding
                // action. Never match a pronoun against a profile or cast order.
                if (previous == null || previous.Id == turn.Evidence.ParagraphId ||
                    previous.Text.Length > 160 || Blocked(previous.Text) ||
                    SingleAction().Match(previous.Text.Trim()) is not { Success: true } action ||
                    names.Identify(action.Groups["name"].Value) is not { } subject)
                    yield break;
                clue = new(subject, "subject", previous.Id,
                    "One named person acts immediately before a pronoun speech tag.");
            }
            else if (MannerTag().Match(tag) is { Success: true } named &&
                names.Identify(named.Groups["name"].Value) is { } actor)
                clue = new(actor, "tag", turn.Evidence.ParagraphId, "A speech tag names this person alongside a description of delivery.");
            else yield break;
        }
        if (introduced != null)
        {
            if (clue != null && clue.Actor != introduced) yield break;
            clue = new(introduced, "intro", turn.Evidence.ParagraphId, "The speaker gives this name in a direct introduction.");
        }
        if (clue != null && (turn.Actor == null || turn.Actor == clue.Actor) && !Listeners(turn.Words).Contains(clue.Actor))
            yield return clue;
    }

    private const string Manner = @"(?i:softly|quietly|gently|slowly|calmly|firmly|quickly|sharply|coldly|dryly|evenly|politely|flatly|plainly|loudly|hoarsely|hesitantly|patiently|carefully|nervously|angrily)";
    private const string Speaking = "(?:" + Verb + @"|muttered|mumbled|snapped|drawled|remarked|declared|protested|exclaimed)";

    [GeneratedRegex(@"^(?:I am|I['’]m|This is|My name is) " + Person + @"(?: speaking)?[.!,]?$", RegexOptions.CultureInvariant, 100)]
    private static partial Regex SelfIntroduction();

    [GeneratedRegex(@"^(?i:he|she|they) (?:" + Manner + " )?" + Speaking + "(?: " + Manner + ")?$", RegexOptions.CultureInvariant, 100)]
    private static partial Regex PronounTag();

    [GeneratedRegex(@"^(?:" + Person + @",? " + Manner + @",? " + Speaking + "|" + Person + " " + Speaking + " " + Manner +
        "|" + Manner + @",? (?:" + Speaking + " " + Person + "|" + Person + " " + Speaking + "))$", RegexOptions.CultureInvariant, 100)]
    private static partial Regex MannerTag();

    [GeneratedRegex("^" + Person + @" (?:nodded|smiled|paused|hesitated|turned|frowned|shrugged|sighed|blinked|waited|laughed|stood|sat down|stood up|stepped (?:forward|back)|(?:looked|glanced) (?:up|down|away|at the (?:clock|door|window|floor))|(?:opened|closed) the (?:door|window|book|gate)|(?:shook|raised|lowered) (?:his|her|their) (?:head|hand|eyes))\.$", RegexOptions.CultureInvariant, 100)]
    private static partial Regex SingleAction();
}
