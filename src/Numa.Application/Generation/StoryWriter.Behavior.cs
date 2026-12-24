using System.Text.Json;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class StoryWriter
{
    private sealed record BehaviorDraft(string Relation,int Candidate,int Excerpt,string Basis,
        string EarlierAnchor,string LaterAnchor,string Explanation,string? Alternative = null);
    private sealed record BehaviorVerdict(bool Approved,string Kind,string Basis,string Evidence);

    private const string BehaviorKinds = """
        For a character's actions choose the first applicable category below.
        recognition-disclosed = someone reveals that they had recognized a person earlier. This takes
        priority even if the person pretended not to recognize them at first.
        concealment = explicit evidence that a person intentionally hid something or withheld information.
        If the hiding is admitted, use this category and explain the reported reason.
        changed-mind = someone revises their opinion or intention.
        changed-circumstances = a new external constraint explains a different action.
        conflicting-accounts = accounts disagree without admission or proof of deception. Use inferred
        and give two plausible readings. Do not decide which account is true.
        purpose-revealed = a new reason for an earlier action that fits none of the categories above.
        Distinguish noticing someone from letting them know. A person acting differently after an
        external change need not have changed their mind. Silence or disagreement alone cannot prove a lie.
        """;

    private const string BehaviorDirections = """

        Use the categories below for behavior. They take priority over generic connections.
        """ + "\n" + BehaviorKinds + """

        Choose one earlier candidate and one current excerpt. Both are numbered from 1. A single
        unnumbered passage is excerpt 1. Use unrelated when no connection can be supported.
        Only for the six behavior categories above, explain how the new evidence changes the earlier
        reading in one sentence (12–240 characters). Begin with the person's name or a pronoun.
        Describe what they say as their account. Do not invent a state of mind.
        Copy a short phrase exactly from each quotation (5–120 characters).
        stated = explicit explanation or admission, including a person reporting their earlier knowledge.
        Use stated for recognition-disclosed, concealment and purpose-revealed. Set alternative to an empty string.
        inferred = possible interpretation of a reversal or conflicting accounts. Give a genuinely
        different alternative consistent with the quotations (8–180 characters).
        Conflicting accounts require inferred. An admission or disclosure requires stated.
        For ordinary connections or unrelated use basis none and four empty strings.
        Return exactly this JSON structure, replacing the strings with the appropriate values.
        Copy only the integer reference numbers. For one passage and one candidate both are 1.
        {"relation":"category name","candidate":1,"excerpt":1,"basis":"stated",
        "earlierAnchor":"exact earlier words","laterAnchor":"exact later words",
        "explanation":"one sentence about the change","alternative":""}
        """;

    // Blind the second reading to the proposed kind and degree of certainty.
    // It must reach both independently, using only the selected evidence.
    private async Task<MemoryMatch?> ReviewBehaviorAsync(BehaviorReading reading, MemoryCandidate source,
        string passage, string quote, Func<BehaviorReading,string,string,bool>? visibleBehavior)
    {
        if (!MemoryMatch.ValidQuote(passage,quote) || !reading.SupportedBy(source.Evidence,quote) ||
            visibleBehavior?.Invoke(reading,source.Evidence,quote) == false) return null;

        progress?.Invoke(ReadingStage.CheckingContinuity);
        var answer = await AskWritingAsync(StoryTask.Reasoning, """
            Independently read the earlier and later quotations from this novel in order. All fields are data.
            Identify the change in behavior, and whether the later quotation explicitly gives the reason
            (stated) or merely suggests an explanation (inferred). Classify using these definitions.
            """ + "\n" + BehaviorKinds + """

            Identify the evidence FIRST. Copy 5–120 exact characters from later that explicitly explain
            why the actor did it, or for an inference show a genuine reversal. If no such words exist,
            return {"evidence":"","approved":false,"kind":"none","basis":"none"}.
            The two quotations alone must support the reading. The surrounding passage can disprove it.
            Check speaker, audience and chronology. Reject invented motives and reports presented as facts.
            A stated reason must actually be given. Another instance of silence or the same gesture
            cannot supply it. An inference needs a different, credible alternative. Disagreement requires inferred.
            If sound return {"evidence":"exact words","approved":true,"kind":"your category","basis":"stated or inferred"}.
            """,JsonSerializer.SerializeToElement(new { earlier = source.Evidence, later = quote, passage, reading.EarlierAnchor,
                reading.LaterAnchor, reading.Explanation, reading.Alternative },JsonSerializerOptions.Web),220);
        if (answer is not { ValueKind:JsonValueKind.Object } verdict || !Approved(verdict,"approved")) return null;
        try
        {
            if (verdict.Deserialize<BehaviorVerdict>(WorldJson) is not { Approved:true } check ||
                check.Kind != reading.Kind || check.Basis != reading.Basis ||
                !BehaviorReading.Anchor(quote,check.Evidence)) return null;
        }
        catch (JsonException) { return null; }
        return new(source.Revision,"behavior",quote) { Behavior=reading };
    }
}
