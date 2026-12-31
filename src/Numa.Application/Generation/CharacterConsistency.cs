using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

// A pre-display guard for unambiguous contradictions. The separate
// literary review still handles contextual readings and other languages.
// Never include the rejected sentence or a private counterexample in a retry.
internal static partial class CharacterConsistency
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    [GeneratedRegex(@"\b(?:i (?:solemnly )?(?:promise|swear|agree to|undertake to)|i give you my word|you have my word|(?:promises|promised|agrees|agreed|undertakes|undertook) to|we (?:agreed to|promised)|i (?:have )?already agreed|you (?:agreed to|promised)|(?:he|she|they) (?:promised to|agreed to|gave (?:his|her|their) word)|je (?:te |vous )?(?:promets|jure|m engage)|nous avons (?:convenu|promis)|tu as promis|vous avez promis)\b", Options)]
    private static partial Regex Pledge();

    [GeneratedRegex(@"\b(?:i (?:already |always |secretly |somehow )?(?:knew|know) (?:all along|your secret|exactly|what (?:you|he|she|they) (?:really |secretly )?(?:want|think|intend|meant|wanted|thought|planned)|that)|i (?:remember|recall) (?:when you|what you told me|our (?:first|last))|you (?:already )?told me (?:that|where|why|about|when)|as (?:we|you) (?:agreed|discussed|told me)|(?:he|she|they) (?:had )?(?:known|knew|realized|realised|understood) (?:all along|exactly|that)|je (?:sais|savais) (?:déjà |parfaitement )?(?:que|ce que (?:tu|vous))|tu m as dit que|vous m avez dit que)\b", Options)]
    private static partial Regex Knowledge();

    [GeneratedRegex(@"\b(?:secretly (?:thought|wanted|knew|feared|hoped|loved|hated)|(?:could read|read) (?:his|her|their|your) mind|(?:his|her|their|your) (?:secret|hidden|true|real) (?:plan|motive|desire|intention)|(?:au fond de (?:lui|elle)|en secret) (?:il|elle) (?:voulait|pensait|savait))\b", Options)]
    private static partial Regex HiddenMotive();

    [GeneratedRegex(@"\b(?:(?:suddenly|instantly|overnight|now|at once) (?:trusted|trusts|hated|hates|loved|loves|forgave|forgives|adored|adores|despised|despises|felt safe)|(?:changed|reversed) (?:his|her|their|my) mind|(?:no longer|never again) (?:afraid|feared|trusted|hated|loved)|(?:all (?:her|his|their|my) (?:fear|anger|doubt|distrust)) (?:vanished|disappeared|dissolved)|(?:soudain|désormais) (?:il|elle) (?:aimait|détestait|pardonna))\b", Options)]
    private static partial Regex Reversal();

    [GeneratedRegex(@"\b(?:i (?:love|adore|despise|hate|completely trust|fully trust|forgive) you|i (?:now |suddenly )?(?:believe|trust) you (?:completely|implicitly)|je (?:t aime|te déteste|vous déteste|vous aime|te pardonne|vous pardonne))\b", Options)]
    private static partial Regex Declaration();

    [GeneratedRegex(@"\b(?:my (?:dearest|darling|beloved)|dearest friend|i m (?:delighted|thrilled) to see you|mon amour|ma chérie|mon chéri)\b", Options)]
    private static partial Regex FamiliarAddress();

    [GeneratedRegex(@"\b(?:you (?:idiot|fool|disgust me)|get out of my sight|you re (?:pathetic|beneath me)|tu me dégoûtes|vous me dégoûtez)\b", Options)]
    private static partial Regex HostileAddress();

    [GeneratedRegex(@"\b(?:profile matrix|profile score|trait score|hidden rating|actual versus expressed|score de profil|matrice de traits)\b", Options)]
    private static partial Regex InternalExplanation();

    private static string? NewClaim(string sentence)
    {
        if (Pledge().IsMatch(sentence)) return "commitment";
        if (Knowledge().IsMatch(sentence) || HiddenMotive().IsMatch(sentence)) return "knowledge";
        if (Reversal().IsMatch(sentence) || Declaration().IsMatch(sentence)) return "character-shift";
        if (InternalExplanation().IsMatch(sentence)) return "disclosure";
        return null;
    }

    private static IEnumerable<string> Clauses(string text) => text.Split(
        ['.', '!', '?', ';', '\n', '…', '。', '！', '？'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    internal static string? Prose(string candidate, string approved)
    {
        // Restoration of the original statement, including an intentional
        // change or a deliberate lie, always has an attributable basis.
        HashSet<string>? allowed = null;
        foreach (var clause in Clauses(candidate))
        {
            string statement = StoryEngine.NormalizeWords(clause);
            if (NewClaim(statement) is not { } reason) continue;
            allowed ??= Clauses(approved).Select(StoryEngine.NormalizeWords).ToHashSet(StringComparer.Ordinal);
            if (!allowed.Contains(statement)) return reason;
        }
        return null;
    }

    internal static string? Dialogue(BookEdition book, Scene scene, Reading state, string speaker,
        string heard, string line, ProfileWritingView view, string? approved = null)
    {
        var normalized = StoryEngine.NormalizeWords(line);
        bool original = approved != null && normalized == StoryEngine.NormalizeWords(approved);
        if (original) return null;
        if (ProfileTimeline.ReusesDelivery(book, state, speaker, scene.ViewpointId, view.Speech, line, reply: true,
            requestedRepeat: LiteraryReview.RequestsRepetition(heard))) return "voice-copy";
        if (InternalExplanation().IsMatch(normalized)) return "disclosure";
        bool negative = normalized.StartsWith("i will not ", StringComparison.Ordinal) ||
            normalized.StartsWith("i will never ", StringComparison.Ordinal) ||
            normalized.StartsWith("i ll never ", StringComparison.Ordinal);
        if (Pledge().IsMatch(normalized) || Negotiations.CompletionClaim(normalized) ||
            !line.EndsWith('?') && !negative && Negotiations.IsReplyOffer(line, book.Calendar)) return "commitment";
        if (Knowledge().IsMatch(normalized) || HiddenMotive().IsMatch(normalized)) return "knowledge";
        if (Reversal().IsMatch(normalized) || Declaration().IsMatch(normalized)) return "character-shift";

        // A delivered boundary or a change in circumstances can legitimately
        // break a habitual rhythm. Neither licenses a new event or promise.
        var request = SpeechAppraisal.Interpret(heard);
        bool exceptional = view.ChangedSituation || request?.Act is "pressure" or "threat" or "insult" or
            "apology" or "withdrawal" or "confession" || request?.Framing == "leverage";
        if (!exceptional && !view.RestrainedDisplay)
        {
            if (view.Distant && !view.Receptive && FamiliarAddress().IsMatch(normalized) ||
                view.Receptive && !view.Distant && HostileAddress().IsMatch(normalized))
                return "character-shift";
            if (view.TypicalWords is >= 1 and <= 8 && normalized.Count(c => c == ' ') >= 32)
                return "voice";
            if (Contradiction(book,scene,state,speaker,heard,line,normalized,view) is {} conflict)
                return conflict;
        }

        // Reusing a substantial distinctive line from a different speaker
        // collapses two voices. Compare only verified public deliveries to
        // this viewpoint, never an unseen line from another encounter.
        if (normalized.Count(c => c == ' ') >= 6 &&
            !LiteraryReview.RequestsRepetition(heard))
        {
            foreach (var change in state.SocialHistory.TakeLast(64))
            {
                if (change.Kind != "exchange" || change.ActorId == speaker || change.SubjectId != scene.ViewpointId ||
                    change.SceneId != scene.Id || change.Revision >= state.Revision || change.Minute > state.Minute ||
                    change.Detail is not { } text || change.Speech is not [var span] ||
                    !ExchangeReceipt.Received(state, change)) continue;
                var earlier = text.Substring(span.Start + 1, span.Length - 2);
                if (StoryEngine.NormalizeWords(earlier) == normalized &&
                    ExchangeReceipt.DirectDelivery(state.CharacterMemories, change.Revision, scene.Id, change.Minute,
                        change.ActorId, change.SubjectId, earlier)) return "repetition";
            }
        }
        return null;
    }

    // The local repair is intentionally narrow. Keep a single identical
    // question only. No clause can be paraphrased, reordered or invented.
    internal static string RepairQuestion(string line, string heard)
    {
        if (line.Length < 7 || !line.EndsWith('?') || LiteraryReview.RequestsRepetition(heard)) return line;
        int split = line.IndexOf('?');
        if (split < 3 || split == line.Length - 1 || !char.IsWhiteSpace(line[split + 1])) return line;
        string first = line[..(split + 1)];
        return first == line[(split + 1)..].Trim() ? first : line;
    }
}
