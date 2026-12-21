using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

// A visual distinction, never evidence for a turn. Work only with words
// already in the passage and leave attributed dialogue with its speaker.
public static partial class CorrespondenceLayout
{
    internal static IReadOnlyList<PassageBlock> Format(List<PassageBlock> blocks, Reading state, int? revision, Scene scene)
    {
        var wording = revision is int number ? WrittenHere(state, number, scene) : [];
        return Format(blocks, wording);
    }

    // Shared stories supply plain page text without solo reading receipts.
    public static IReadOnlyList<PassageBlock> Page(string text) => Format(
        text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(p => new PassageBlock(p, 0)).ToList(), []);

    private static IReadOnlyList<string> WrittenHere(Reading state, int revision, Scene scene)
    {
        // A journal entry can be much older than the current turn. Find its
        // receipts without reading later deliveries or the rest of the mailbox.
        var history = state.SocialHistory;
        int low = 0, high = history.Count;
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            if (history[mid].Revision < revision) low = mid + 1;
            else high = mid;
        }
        List<string>? words = null;
        for (var i = low; i < history.Count && history[i].Revision == revision; i++)
        {
            var change = history[i];
            if (change.SceneId != scene.Id || change.ActorId != scene.ViewpointId ||
                change.Message is not { Channel: "text" or "email" or "letter" } message) continue;
            var shown = message.Sender == change.ActorId ? message.Text :
                message.Recipient == change.ActorId && message.RecipientStatus == "understood"
                    ? message.MisunderstoodAs ?? message.Text : null;
            if (!string.IsNullOrWhiteSpace(shown)) (words ??= []).Add(shown);
        }
        return words ?? [];
    }

    private static IReadOnlyList<PassageBlock> Format(List<PassageBlock> blocks, IReadOnlyList<string> wording)
    {
        var result = new List<PassageBlock>(blocks.Count);
        var previous = "";
        bool exchange = false, letter = false;
        foreach (var block in blocks)
        {
            var text = block.Text;
            if (block.Speaker != null)
            {
                result.Add(block);
                exchange = letter = false;
                // The spoken instruction to read a message can follow its
                // introduction in the same paragraph.
                if (!previous.Contains("message", StringComparison.OrdinalIgnoreCase)) previous = "";
                continue;
            }
            if (block.BeginsArrival) exchange = letter = false;

            var direct = text.Length <= 600 && !text.StartsWith('“') && !text.StartsWith('"') && Addressed().IsMatch(text);
            var heading = Header().IsMatch(text) || (text.Length < 150 && Subject().IsMatch(previous) &&
                !text.Any(char.IsLower) && text.Any(char.IsLetter));
            var greeting = Greeting().IsMatch(text) || (AddressLine().IsMatch(text) && Introduction().IsMatch(previous));
            if (letter && SignOff().IsMatch(previous))
            {
                if (SignatureName().IsMatch(text))
                {
                    result.Add(block with { IsCorrespondence = true });
                    previous = text;
                    letter = false;
                    continue;
                }
                letter = false;
            }
            if (letter && (ReturnToProse().IsMatch(text) || text.StartsWith('“') || text.StartsWith('"'))) letter = false;
            if (greeting || heading || previous.EndsWith("went on reading:", StringComparison.OrdinalIgnoreCase) ||
                text.StartsWith("P.S. ", StringComparison.Ordinal) && Signature().IsMatch(previous)) letter = true;

            // A handwritten letter may start with its body, without a greeting.
            if (Paper().IsMatch(previous) && !direct && text.StartsWith("If ", StringComparison.Ordinal)) letter = true;
            if (letter)
            {
                result.Add(block with { IsCorrespondence = true });
                if (Signature().IsMatch(text) || Closing().IsMatch(text) || heading && !Header().IsMatch(text)) letter = false;
                exchange = false;
            }
            else if (Inline(text, wording) is { } span)
            {
                AppendParts(result, block, span);
                exchange = false;
            }
            else
            {
                // In an exchange each new line can belong to either writer.
                // A reference to a message alone is never its contents.
                var cue = Introduction().IsMatch(previous);
                exchange = direct && (exchange || cue) ||
                    text.Length < 160 && ShortDraft().IsMatch(previous) && !ReturnToProse().IsMatch(text);
                result.Add(exchange ? block with { IsCorrespondence = true } : block);
            }
            previous = text;
        }
        return result;
    }

    private static Range? Inline(string text, IReadOnlyList<string> wording)
    {
        foreach (var words in wording)
        {
            var index = text.IndexOf(words, StringComparison.Ordinal);
            if (index < 0 || index > 0 && !char.IsWhiteSpace(text[index - 1])) continue;
            var end = index + words.Length;
            if (end == text.Length || char.IsWhiteSpace(text[end])) return index..end;
        }
        if (!Introduction().IsMatch(text)) return null;
        var tagged = WrittenTag().Match(text);
        if (tagged.Success && Addressed().IsMatch(text)) return 0..tagged.Index;
        var draft = ErasedDraft().Match(text);
        if (draft.Success)
        {
            var words = draft.Groups["draft"];
            return words.Index..(words.Index + words.Length);
        }
        var cue = InlineIntroduction().Match(text);
        if (!cue.Success) return null;
        var start = cue.Index + cue.Length;
        var tail = text[start..];
        if (tail.Length == 0) return null;
        if (tail[0] is '“' or '"' or '«')
        {
            if (cue.Value.StartsWith("wrote", StringComparison.OrdinalIgnoreCase) && OtherWriting().IsMatch(text[..start])) return null;
            foreach (var quote in SpeechAttribution.QuotationRanges(tail))
                if (quote.Start.Value == 0) return start..(start + quote.End.Value);
            return null;
        }
        if (cue.Value.TrimEnd().EndsWith(':') || Addressed().IsMatch(tail) ||
            cue.Value.StartsWith("reply came", StringComparison.OrdinalIgnoreCase) && tail.Contains("We "))
        {
            var end = NarrativeSentence().Match(tail);
            return start..(end.Success ? start + end.Index + 1 : text.Length);
        }
        return null;
    }

    private static void AppendParts(List<PassageBlock> result, PassageBlock block, Range span)
    {
        if (span.Start.Value == 0 && span.End.Value == block.Text.Length)
        {
            result.Add(block with { IsCorrespondence = true });
            return;
        }

        // Match the source reader's word and character offsets exactly. Page
        // turns, sound cues and journal text continue to use original positions.
        Append(0, span.Start.Value, false);
        Append(span.Start.Value, span.End.Value, true);
        Append(span.End.Value, block.Text.Length, false);

        void Append(int from, int to, bool written)
        {
            if (from >= to) return;
            foreach (var part in SourceReading.Slice([block], block.TextStart + from, block.TextStart + to))
                result.Add(part with { IsCorrespondence = written, BeginsArrival = block.BeginsArrival && from == 0 });
        }
    }

    private const RegexOptions IgnoreCase = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
    [GeneratedRegex(@"\b(?:texts?|texted|texting|sms|e-?mails?|messages?|inbox|wrote|typed|drafted|reply|letters?|folded (?:sheet|page)|added (?:a|one) line|sent (?:back )?(?:a picture|two lines|the reminder)|waiting in the box|writ(?:es|ing) back|courriel|lettre|écrivit|texto)\b", IgnoreCase)]
    private static partial Regex Introduction();

    [GeneratedRegex(@"^(?:I\b|We\b|You\b|Your\b|Please\b|Don[’']t\b|Send me\b|Look\b|Sorry\b|(?:Can|Could|Would|Will) (?:we|you|I)\b|Are you\b|How (?:do|does|are)\b|What[’']s\b|That(?:[’']s| makes)\b|There[’']s\b|It[’']s me\b|It would .{1,100}\bme\b|If .{1,100}\byou\b|Je\b|Nous\b|Tu\b|Vous\b)|\b(?:Let me know|I need you)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Addressed();

    [GeneratedRegex(@"\b(?:typed (?:his|her|an) answer\.|took out (?:his|her|the) phone\.|(?:text|message|email|letter) (?:read|said):|(?:SMS|text|message|e-?mail)(?: from [^:\r\n]{1,60})?:)$", IgnoreCase)]
    private static partial Regex ShortDraft();

    [GeneratedRegex(@"\b(?:letter|ink|paper|unfolded the page)\b", IgnoreCase)]
    private static partial Regex Paper();

    [GeneratedRegex(@"^(?:(?:Dear|Dearest|My dear|Cher|Chère)\s+[^“”""\r\n]{1,90}[,:—]|(?:Monsieur|Madame) [^,\r\n]{1,70},$)", RegexOptions.CultureInvariant)]
    private static partial Regex Greeting();

    [GeneratedRegex(@"^(?:\p{Lu}[\p{L}.'’-]* ){0,4}\p{Lu}[\p{L}.'’-]*,$", RegexOptions.CultureInvariant)]
    private static partial Regex AddressLine();

    [GeneratedRegex(@"^(?:Subject|From|To|Cc|Bcc|Sent|Objet|De|À):\s+\S", IgnoreCase)]
    private static partial Regex Header();

    [GeneratedRegex(@"\bsubject line\b", IgnoreCase)]
    private static partial Regex Subject();

    [GeneratedRegex(@"^(?:\([Ss]igned\)\s+|(?:\p{Lu}\.\s+){1,3}\p{Lu}[\p{L}'’-]+\.?$|\p{Lu}{2,25}$)", RegexOptions.CultureInvariant)]
    private static partial Regex Signature();

    [GeneratedRegex(@"^(?:Thank you for .{1,180}\.|(?:Yours(?: sincerely| faithfully)?|Love|Best regards|Sincerely|Regards),\s*\p{Lu}[\p{L}'’ .-]{0,60})$", RegexOptions.CultureInvariant)]
    private static partial Regex Closing();

    [GeneratedRegex(@"^(?:Yours(?: sincerely| faithfully)?|Love|Best regards|Sincerely|Regards|Best|With love),?$", IgnoreCase)]
    private static partial Regex SignOff();

    [GeneratedRegex(@"^(?:\p{Lu}[\p{L}'’.-]* ){0,3}\p{Lu}[\p{L}'’.-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex SignatureName();

    [GeneratedRegex(@"^(?:(?:\p{Lu}[\p{L}'’-]+|He|She) (?:re)?(?:read|folded|closed|opened|put down|looked at|set down|tore up|finished reading)\b|The (?:letter|message|email) (?:ended|was signed)\b)", RegexOptions.CultureInvariant)]
    private static partial Regex ReturnToProse();

    [GeneratedRegex(@"(?<=[:?!.])\s+(?:he|she|they) (?:wrote|texted|typed)(?: back)?[.,]", RegexOptions.CultureInvariant)]
    private static partial Regex WrittenTag();

    [GeneratedRegex(@"\bgot as far as (?<draft>[^.!?\r\n]{1,140}[!?]) and (?:erased|deleted) it\b", IgnoreCase)]
    private static partial Regex ErasedDraft();

    [GeneratedRegex(@"\b(?:album|journal|diary|notebook|blackboard|chalkboard|inscription)\b", IgnoreCase)]
    private static partial Regex OtherWriting();

    [GeneratedRegex(@"\b(?:(?:SMS|text|message|e-?mail|letter)(?: (?:read|said|says)| from [^:.\r\n]{1,60})?:|(?:texted|wrote|typed)(?: back)?[:,]|(?:message (?:came through|arrived)|sent (?:back )?(?:a )?(?:picture|photo)|reply came)[^.!?\r\n]{0,160}\.)\s+", IgnoreCase)]
    private static partial Regex InlineIntroduction();

    [GeneratedRegex(@"[.!?]\s+(?=(?:He|She|They|\p{Lu}[\p{Ll}]+) (?:went|put|kept|set|looked|read|closed|folded|opened|took|turned|paused|said|sent|left)\b)", RegexOptions.CultureInvariant)]
    private static partial Regex NarrativeSentence();
}
