namespace Numa.BookStudio;

internal static partial class LiteraryAnalysis
{
    private const string ComparisonPrompt = """
        NUMA_LITERARY_COMPARISON. Repeated wording has suggested possible references from later passages
        back to earlier ones. Most coincidences should be ignored. Look for an explicit link, including
        a corrected detail, remembered promise, identifier, previous test or a reported result.
        For each link, read the surrounding exchange. Check speaker, addressee, pronoun references, and
        who actually supplied the detail. Distinguish an individual recognising someone privately from
        that individual letting them know. If a third person is mentioned, do not assume that is the
        individual being addressed. Never infer that an event was planned merely because it was recalled.
        Return one JSON object with two string fields, "relation" and "interpretation".
        Require a direct textual connection. Use unresolved when none is established.
        Relation is confirmation, reinterpretation, disclosure, contradiction, consequence, change or unresolved.
        In interpretation name who learned what at the first event and who learned what at the later event.
        Mention actual changes in knowledge. Use the source language. Limit each explanation to
        320 characters. No choices, summaries or other fields.
        """;

    private const string ComparisonCritique = """
        NUMA_COMPARISON_CRITIQUE. As an independent skeptical editor, check each interpretation against
        both original exchanges. Did the right individual speak, know or correct this? Was a separate
        person merely mentioned? Is there evidence connecting these precise events beyond similar words?
        Reject invented intentions and unsupported causality. Return one JSON object with the boolean
        "supported" and string "reason". Use the source language and limit the reason to 240 characters.
        """;

    private const string LinkPrompt = """
        NUMA_LITERARY_CONNECTIONS. As a story editor reread these moments in chronological order.
        Look backward from later disclosures and consequences for a setup that was easy to miss.
        Compare what actually happened, testimony, suspicion, knowledge gained privately, knowledge
        communicated, promises made or broken, conflicting accounts, changing customs and material
        constraints. Distinguish the moment somebody learns a secret from the moment they disclose it.
        Check ordinary repeated gestures and changes in behaviour. Use quotes and context as evidence.
        Summaries, observers and importance are private working notes that can be wrong.
        Return {"links":[{"from":1,"to":2,"relation":"disclosure","interpretation":"private explanation",
        "title":"short descriptive title","kind":"brief general category","start":"earlier local observation",
        "end":"later local observation","participant":null,"choice":null,"alternative":null}]}.
        Use up to four distinct pairs of index values, from less than to. The later passage must have
        earlier=false. Relation is confirmation, reinterpretation, disclosure, contradiction, consequence,
        change or unresolved. Mark contested evidence unresolved. Never turn a hypothesis into fact.
        Use the source language. Only interpretation may compare both events with hindsight (320 characters).
        Title (160), kind (80), start and end (320 each) must be spoiler safe. Start and end are distinct
        statements licensed independently at the cited moments. Never expose a hidden motive, a later name,
        or knowledge exclusive to another person. Repetition alone does not establish a development.
        For two source observations supporting a meaningful choice followed by an earned consequence,
        provide "choice":{"opening":{"label":"...","aliases":["..."],"passage":"..."},
        "followup":{"label":"...","aliases":["..."],"passage":"..."}}.
        Give short specific actions and one or two natural paraphrases each (160 characters each).
        Write brief distinct local results in the narrator's own voice, tense and person. Followup must
        require the earlier optional act, such as comparing an observation, testing a claim, revisiting
        a prior refusal or keeping a commitment. Consider investigating, resisting, negotiating or waiting
        where plausible. Use a single participant name supported in both moments and consistent with
        each observer. Null participant is for impersonal narrative exploration only. Ensure labels and
        aliases cannot be confused. Alternative can be a second such pair only when it creates a real
        mutually exclusive path with its own later action. Never require either intervention to continue.
        No inventions about events, movement, transfers, outcomes offstage or access to secrets.
        If correction is supplied, return only corrected or requested missing links. Return [] for links
        when no supported development survives. All nullable fields must be included.
        """;

    // The original prompt above is retained only for completed, reusable
    // analysis checkpoints. New requests use one unambiguous response shape.
    private const string BehaviorLinkPrompt = """
        NUMA_LITERARY_CONNECTIONS. As a story editor compare earlier and later evidence chronologically.
        Return one JSON object with a links array. Each link has the following form:
        {"links":[{"from":1,"to":2,"relation":"disclosure","interpretation":"private interpretation",
        "title":"short title","kind":"general category","start":"earlier observation","end":"later observation",
        "participant":null,"choice":null,"alternative":null,"behavior":{"kind":"purpose-revealed",
        "basis":"stated","earlierAnchor":"exact phrase","laterAnchor":"exact phrase",
        "explanation":"one sentence for the reader","alternative":null}}]}

        Give up to four distinct earlier and later index pairs. Use the actual numbers. From must precede
        to, and earlier must be false on the later moment. Read context for attribution. Treat summaries
        and importance as fallible private notes. Check which person knew what, when they revealed it,
        and to whom. Look for an earlier gesture, promise, clue or cost whose meaning changes.
        Check testimony, motives, loyalties, evidence, customs, physical custody and material constraints.
        Use the source language. Relation is confirmation, reinterpretation, disclosure, contradiction,
        consequence, change or unresolved. Repetition alone is insufficient. Keep doubts unresolved.
        Only the private interpretation compares the events with hindsight (320 characters). The title
        (160), category (80), start and end (320 each) must each be spoiler safe at their own moment.

        For an earlier optional act that earns a later choice give a participant named at both events
        consistent with the observers, or null for impersonal narrative exploration only. Require two
        source observations. Set choice to {"opening":{"label":"action","aliases":["paraphrase"],
        "passage":"result"},"followup":{"label":"action","aliases":["paraphrase"],"passage":"result"}}.
        Use concrete actions and one or two distinct paraphrases (160 characters each), short local
        results in the same tense, voice and person. Consider resistance, negotiation, waiting, keeping
        a commitment or comparing observations. Alternative can be a mutually exclusive second path
        in the same form. Never require either act. Invent no movement, outcomes offstage, secrets,
        custody changes or abilities. No usable choice means participant, choice and alternative are null.

        Independently of choices, give a behavior explanation when the second quote explains the first.
        Base behavior ONLY on the two verbatim quotes. Copy 5–120 distinctive characters from each.
        In 12–240 characters explain the changed meaning in the reader's language. Start with a name
        in the quotes or a pronoun. Attribute reports. Never copy private interpretation or add outside details.
        Use recognition-disclosed for private recognition later acknowledged, concealment for explicitly
        hiding something, purpose-revealed for a newly explained reason. These require stated basis.
        Use changed-mind for a reversal, changed-circumstances for an external constraint, and
        conflicting-accounts for incompatible accounts without proof of a lie. Conflicting accounts
        require inferred basis. For stated, alternative is null. For inferred, give a second plausible
        reading (8–180 characters). Use null behavior when the quotes alone do not support it.
        If correction is supplied return only corrected or requested missing links. Return {"links":[]}
        when no supported development survives. Always return a JSON object and include nullable fields.
        """;

    private const string BehaviorReviewPrompt = """

        Independently decide whether each proposed behavior comparison is safe to show a reader.
        For this separate test rely exclusively on the two quote fields identified by from and to.
        Ignore surrounding context, private commentary, summaries, other rows and unplayed choices.
        Add the boolean "approveBehavior" to the corresponding verdict. Approve only if both exact
        anchors support the explanation, the actors, timing and audience are correct and no statement
        goes beyond the two quotations. Reject copying from any private note or introduction of a
        detail a reader could learn only elsewhere. A later disclosure does not mean everyone knew
        earlier. Silence alone cannot show intent, conflicting accounts cannot prove a lie and an
        external constraint can explain a reversal. Require an explicit later explanation for stated
        basis. For inferred basis require a qualified reading and a distinct credible alternative.
        Use false when uncertain. Keep a safe underlying link even if its comparison fails this test.
        """;

    private const string ReviewPrompt = """
        NUMA_LITERARY_CRITIQUE. As an independent skeptical editor, audit each proposed link against
        the numbered original quotes and their immediate context. Do not rely on suggested interpretations.
        Reread the early scene in light of later evidence while keeping its earlier viewpoint intact.
        Check chronology, alias confusion, alternative explanations, contradictions, what is still unknown,
        the difference between recognition and disclosure, and who could know each fact. Check the title,
        category, descriptions, labels, aliases and outcomes for hindsight or private knowledge. Test what
        happens if a reader skips the first action or tried the alternative. Reject any action that presumes
        access, adds an unsupported fact or yields a follow-up that could happen without the first action.
        Return {"verdicts":[{"link":1,"decision":"accept","reason":"brief evidence-based reason"}],"missed":null}.
        Number links starting at 1 in supplied order. Give one verdict per link. Use accept for an entirely
        supported pair with safe, consequential choices. Use arc for sound descriptions without usable choices.
        Use withhold for unsupported or ambiguous material. Use revise for a specific fixable problem and
        describe the necessary correction, unless final, when unresolved issues must be withheld.
        Look for one overlooked meaningful pair even if links is empty. If found and not final, supply
        "missed":{"from":1,"to":2,"reason":"what should be reconsidered"} using distinct passage indices
        in order and ending on a passage with earlier=false. Otherwise missed must be null. Limit each
        reason to 320 characters in the language of the source.
        """;
}
