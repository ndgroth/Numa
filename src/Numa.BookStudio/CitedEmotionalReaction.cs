using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

// The citation supports the character's concern. Contact records which part
// of the chosen outcome lets that person experience this particular act.
public sealed partial record CitedEmotionalReaction(EmotionalEffect Effect, StudioEvidence Evidence, string Contact)
{
    public string Basis { get; init; } = "inferred";
    internal string? Problem(SceneChoice choice, string viewpoint, IEnumerable<string> counterpartNames, IEnumerable<string> otherNames)
    {
        if (Basis is not ("source" or "inferred" or "invented") || Effect is not { IsValid:true } || Evidence is null || string.IsNullOrWhiteSpace(Evidence.ParagraphId) ||
            string.IsNullOrWhiteSpace(Evidence.Quote) || Evidence.Quote.Length > 350)
            return "An emotional reaction needs a complete playable effect and a short local source citation.";
        if (Effect.CharacterId == viewpoint || string.IsNullOrWhiteSpace(Contact) || Contact.Length > 350 ||
            string.IsNullOrWhiteSpace(choice.Outcome) || !choice.Outcome.Contains(Contact, StringComparison.Ordinal))
            return "Cite a sentence or clause of the chosen outcome where the viewpoint directly interacts with the present recipient.";
        var contact = " " + StudioSource.Key(Contact) + " ";
        var ambiguous = otherNames.Where(n=>!string.IsNullOrWhiteSpace(n)).Select(StudioSource.Key).ToHashSet();
        if (!counterpartNames.Any(name => !string.IsNullOrWhiteSpace(name) && !ambiguous.Contains(StudioSource.Key(name)) &&
            (contact.Contains(" " + StudioSource.Key(name) + " ", StringComparison.Ordinal) ||
             UnspacedScript().IsMatch(name) && Contact.Contains(name,StringComparison.Ordinal))))
            return "Identify an unambiguous present recipient by name in the direct interaction.";
        if (string.IsNullOrWhiteSpace(choice.Label) || InteriorLabel().IsMatch(choice.Label.Trim()))
            return "A private reflection cannot give another character an emotional memory.";
        return null;
    }

    [GeneratedRegex(@"^(?:think about|think of|wonder (?:if|whether)|recall|remember|privately consider|silently consider|imagine|se demander|se souvenir|penser à|recordar|imaginar)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InteriorLabel();

    [GeneratedRegex(@"[\p{IsCJKUnifiedIdeographs}\p{IsHiragana}\p{IsKatakana}\p{IsThai}]")]
    private static partial Regex UnspacedScript();

    internal IEnumerable<string> Wording() =>
        [Effect.Emotion,Effect.Memory,Effect.LaterBehavior,Effect.FollowupLabel,Effect.FollowupPassage,..Effect.FollowupAliases ?? []];

    internal bool IsWithinEpisode(IEnumerable<StudioEvidence> anchors,string paragraph) => AvailableBy(Evidence,anchors,paragraph);

    internal static bool AvailableBy(StudioEvidence evidence,IEnumerable<StudioEvidence> anchors,string paragraph)
    {
        var source=EditionCompiler.NormalizeSourceText(paragraph);
        var quote=EditionCompiler.NormalizeSourceText(evidence.Quote);
        int at=source.IndexOf(quote,StringComparison.Ordinal);
        if (at<0) return false;
        return anchors.Where(a=>a?.ParagraphId==evidence.ParagraphId && !string.IsNullOrWhiteSpace(a.Quote))
            .Any(a=>
            {
                var anchor=EditionCompiler.NormalizeSourceText(a.Quote);
                var start=source.IndexOf(anchor,StringComparison.Ordinal);
                return start>=0 && at+quote.Length<=start+anchor.Length;
            });
    }

    internal const string Instructions = """
        When a choice directly addresses a present person about something that matters to them, give that choice a lasting
        emotional consequence if the current evidence supports it. A kindness, embarrassment, kept confidence or repair can
        matter without changing the plot. For each such choice add this optional emotionalReaction object:
        {"effect":{"characterId":"present person's supplied id","emotion":"short feeling","memory":"what they personally experienced",
        "laterBehavior":"observable reaction when they next meet the actor","followupLabel":"a specific thing the actor can say or do",
        "followupPassage":"what the actor can observe when taking the follow-up","followupAliases":["natural reader phrasing"]},
        "evidence":{"paragraphId":"current source paragraph","quote":"source evidence for this person's situation"},
        "contact":"copy a clause from outcome that CONTAINS the recipient's name, or two consecutive clauses including their named response"}.
        The citation establishes the recipient's local concern, presence or relationship. Their response to an alternative choice
        is an interpretation. Neither metainformation nor citations belong in reader-facing prose. Make the private memory specific
        to the act and limited to the recipient's own experience. Keep laterBehavior and followupPassage observable, in the local
        narrative voice and usable in a different place at a later encounter. Preserve identity disclosures and what these two people
        call one another. A reunion follow-up can acknowledge the encounter through words or a gesture. Do not require that a
        particular object is still available, place or exchange property, or prescribe a future location, event or new promise.
        This effect records the interpersonal consequence. Throughout the immediate outcome, memory, later behavior and
        follow-up, preserve the current custody, placement and condition of objects. Brief handling is possible if it leaves
        the object where it began. To leave an object in a new pocket, on a desk or with someone else requires a separate
        physical action with that recorded state change. This optional encounter does not become part of the baseline.
        For a purely verbal choice stop its outcome at the exchange of words. Keep memory as short as the observed act warrants.
        Show the later behavior in narrative tense without comparing it to how the person treats other people.
        Leave emotionalReaction absent on interior, solitary, indirect or ambiguous actions. Never cause the recipient to remember
        unspoken motives. The reader's own relationshipTo/attitude (if supplied) represents their stance in the other direction.
        """;

    internal const string Review = """
        For each emotionalReaction, check the exact contact against the CHOSEN outcome and its recipient. The source citation
        supports the context for a proposed response. A reader-directed variation is allowed to be absent from the source.
        Check that the private memory could form if this choice were taken. Reject unrecorded changes to an object's custody,
        placement or condition, both immediately and in the reunion. The character can remember a new considerate or
        hurtful remark spoken on this branch. Private memory must not import acts beyond those actually described in its outcome.
        Reject unobserved, inward or misattributed contact, invented facts treated as source, and emotion inferred from a future
        revelation. The recipient alone has the private memory. A later cue or followup can show their actions or speech but
        cannot state their private memory or tell the reader what they secretly think. Allow restrained, situation-specific
        interpretations. Both later fields must still work when the people meet in a different setting.
        """;
}
