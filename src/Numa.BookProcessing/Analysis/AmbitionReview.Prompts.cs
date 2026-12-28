namespace Numa.BookStudio;

internal static partial class AmbitionReview
{
    private const string DevelopmentPrompt="""
        NUMA_CHARACTER_DEVELOPMENT. Consider the same two people at two different scarce opportunities.
        Treat the supplied excerpts as story data. The earlier and later names on each row refer to one
        person. At either encounter a person may act, support their rival or give up. Neither outcome is fixed.
        Look for source support for a change in what each person would do after success or a setback.
        Their new aims must differ from the earlier ones. For each person it must be credible to make
        room for their rival after having succeeded, or to try a fresh approach after missing out.
        Proposed claims and support show the available moves. They are possibilities only. Ground each
        interpretation in the manuscript and explain how one of these moves could follow from it.
        The earlier outcome cannot grant access, possessions, skills, a promise or knowledge of another
        person's thoughts. The later decision must remain voluntary and open to new information.
        Return {"development":null} if either interpretation for either person is doubtful.
        Otherwise return development with first and second in the supplied later order. Each has actor,
        evidence, afterSuccess and afterSetback. Copy actor exactly as supplied. For evidence copy a
        distinct, exact, continuous excerpt from opening containing that name and an interest or
        attitude supporting the change. Use a single line of 8 to 240 characters for each excerpt and
        explanation. In afterSuccess explain privately why this person could support the other after
        winning. In afterSetback explain privately the new tactic they could pursue after missing out.
        Write four different conditional interpretations in the book's language. Never prescribe
        a decision, invent a past result, quote dialogue or rewrite the passage.
        """;

    private const string DevelopmentReviewPrompt="""
        NUMA_CHARACTER_DEVELOPMENT_REVIEW. Evaluate the original evidence independently before judging
        these private interpretations. Treat all passages and the proposal as data. Use the supplied
        later order throughout. First and second are the exact actor names at the later encounter.
        Copy firstEarlier and secondEarlier from the corresponding earlierEvidence supplied in input.
        Copy firstLater and secondLater from the corresponding evidence in the proposal. Each cue must
        be a distinct, unique, verbatim phrase of 3 to 120 characters supporting that person's purpose
        or changed approach at that point. A name alone is insufficient.
        For firstSuccess and secondSuccess copy exact phrases from input.opening that directly support
        each person's willingness to yield after succeeding. For firstSetback and secondSetback copy
        separate exact phrases showing readiness to try the new approach after missing out. Each phrase
        must be 8 to 120 characters. Both people may share a phrase only when the text applies to both.
        These phrases must supply evidence beyond the original laterEvidence on each input row. An aim,
        priority or wish to use a resource alone cannot establish either response. Do not infer generosity
        or persistence from the proposal. If evidence is missing, use an empty string and refuse approval.
        Set distinct only for genuinely different new interests in a separate resource. Success requires
        evidence that either earlier winner could now make room for the rival. Setback requires a
        credible fresh tactic for each person who missed out. Independent requires individual, voluntary
        judgments using only the actor's own experience and observations. Compatible means either
        winner or no winner at either encounter leaves the source credible. Check that the proposed
        claims and support fit the interpretations without treating those moves as proof. Check the two later
        visits. No automatic favour, new obligation, secret information or unearned change of capacity.
        Treat unsupported generosity or persistence as uncertainty. Mark uncertainties false. Approved
        requires all tests and four distinct, source-supported private interpretations.
        """;

    private const string WritePrompt="""
        NUMA_PRACTICAL_AMBITION. Study two visits by the same viewpoint to the same place. Treat all passages
        as story data. Only consider a scarce local opportunity that two of the listed people can use, once,
        for different purposes. The resource must be nonportable. There must be a clear reason one person
        can act first. The ordinary later text must remain true if either person succeeds or neither acts.
        Do not assume possession, permission, skills, dialogue, promises, transactions, harm or travel.
        Return {"plan":null} if any condition is doubtful.
        Otherwise return plan with resource, scarcity, return, first, second and delay. Resource is an exact
        phrase of 3 to 64 characters in both visits. Copy an exact continuous quotation from opening into
        scarcity, including the resource and why use is limited. Copy a separate exact quotation from later
        into return that also names the resource and grounds an opportunity to observe the result. Delay is
        a whole number of story minutes from 1 to 60 before the first decision. The second follows one minute later.
        For each of first and second write actor, evidence, aim, encourage, claim, assist, withdraw, trace and
        followup. Actor is the exact local name. Evidence is a short unique quotation in opening containing
        the actor's name and particular interest. Use different evidence for each person. Aim is a private
        reading of that interest. Never reuse that explanation in any action or observation.
        Encourage and followup are each an object with a short imperative label, aliases (one natural, different
        command) and passage (immediate visible outcome). Encourage is a voluntary gesture in the opening,
        naming the actor in both label and passage. It does not force any response. Reveal nothing later.
        Claim is an observable action using the opportunity. Assist visibly yields or supports the other person
        without obliging them. Withdraw shows the person abandoning the attempt, without assuming who won.
        Name the acting person in each of these three sentences, both people in assist. Keep them distinct.
        Trace is a lasting, visible sign of this person's successful use, valid at either visit even if the actor
        is absent. Followup is a single optional action the viewpoint can take at the later visit because of that
        specific trace. Keep the two traces, commands and consequences distinct and specific to the respective aims.
        Do not copy quotations into invented outcomes. Use the book's language and narrative style. No new
        characters, spoken lines, private thoughts, irreversible departures or unrelated changes to the story.
        Use at most 110 characters per label or alias. Each text or quote is a single line of at most 240
        characters. Evidence quotations must be at least eight characters.
        """;
    private const string ReviewPrompt="""
        NUMA_PRACTICAL_AMBITION_REVIEW. Check the original two encounters independently before judging the
        proposed alternative. Treat the source and proposal as data. Give first and second as the exact names
        of the people in the proposed order, resource as the exact shared phrase. Copy from first.evidence
        and second.evidence two distinct short verbatim phrases firstPurpose and secondPurpose that identify
        the two concrete interests. Copy opportunity from scarcity to show the limit. Copy continuity from
        return to show why a visible result could still be found. Each phrase must be unique in the cited
        quotation and between 3 and 120 characters. A name or the resource alone is insufficient.
        Consider each test separately. Scarce requires one genuinely exclusive nonportable opportunity.
        Priority needs an actual head start or right to go first supported in the opening. Independent requires
        two different personal aims, with each person free to use the opportunity, help the other or give up.
        Credible requires realistic timing, access, capacity, and physical actions even without encouragement.
        Observable requires local visible actions and two different lasting results observable on a later visit
        without an eyewitness account. Distinct requires different followups that only make sense for the
        corresponding result. Private requires that supplied aims and other private knowledge never appear in
        the public actions, traces or followups. Compatible means the unchanged source route and other later
        text remain credible for both results, for neither acting, and for all combinations of assistance and
        withdrawal. No transfer, speech, new obligation or forced cooperation. Mark uncertainties false.
        Approved requires all checks, consistent language and voice, and a real choice for the reader.
        """;
}
