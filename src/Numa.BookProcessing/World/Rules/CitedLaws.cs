namespace Numa.BookStudio;

public sealed partial record CitedSceneWorld
{
    internal const string LawInstructions = """

        In world.laws optionally include cited rules of this book's setting. Use the same rule/basis/evidence
        wrapper and shared budget as the other world entries. Include only established principles this actor can
        know here. Consider physical, cultural, institutional, biological, technical and speculative constraints.
        Never assume modern conventions or ordinary human abilities. A rule has key (short stable subject)
        and principle (one short public sentence in the book's language). It can constrain existing choices with
        governs (array of exact choice labels) and requiresTool (ID held outside storage), requiresSense,
        requiresSkill (local development key) or blockedBy (one weather condition). Omit absent fields.
        Where evidence entails a repeatable physical change, optionally give an operation with targets (array
        of local supported item IDs), condition (short new state), passage (result in the book's voice containing
        literal {item}), minutes, and optionally command (short imperative containing literal {item}).
        The principle must give the cause and effect. Omit command to let the reader discover a method.
        Only if a relative difficulty and all three consequences have real support, include trial inside operation
        with integer chance and partialChance (positive, total below 100), partialCondition, partialPassage and
        failurePassage (both containing {item}), optionally helpfulSkill or adverseEnvironment.
        Mark all estimates inferred. Do not invent a probability by default. Never change identity, custody,
        destination or knowledge in a condition. Avoid a change contradicted by unadaptable fixed text.
        For a recurring change to a quantity belonging to this actor, an alternative to operation is adjustment
        with situationId (exact key of this scene's numeric situation), delta, minutes, passage and optional
        command. Require a clear, repeatable amount, a supported limit in the direction of change and no other
        effects. Do not hard-code the resulting balance in passage. Omit if uncertain.
        """;
    internal const string LawReview = """

        Verify each world law independently. Require its quoted evidence at this point, a principle known to
        this actor, exact local target and tool identities, valid choice bindings, plausible capabilities, and
        consistent authored routes. Check each outcome and the grounds for any uncertainty. Reject unsupported
        cultural assumptions, future disclosures, effects outside the specified change and arbitrary chances.
        """;
}
