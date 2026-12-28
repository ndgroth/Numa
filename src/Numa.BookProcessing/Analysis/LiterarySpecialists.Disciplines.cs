namespace Numa.BookStudio;

internal static partial class LiterarySpecialists
{
    // Search terms are hints for the private editorial index. They never assign a
    // motive, classify a character, interpret a reader command or enable a choice.
    private sealed record Discipline(string Id,string Label,string Kinds,string Hints,string Question);

    private static readonly Discipline[] Disciplines =
    [
        new("authority","Power, authority and hierarchy","institution constraint promise relationship",
            "authority rank order orders command permission superior hierarchy rules power pouvoir ordre autorité rang",
            """
            Identify who can grant, deny or enforce what, by what means, in which setting and with what
            limits. Compare a change in rank, dependence or audience with an alternative such as custom,
            professional duty or bluff. Distinguish a claim of power from demonstrated control.
            Would the result survive disobedience? Look for an independent means of enforcement.
            """),
        new("cruelty","Cruelty, sadism and motivation","event motive choice relationship",
            "cruel cruelty sadism hurt distress harm pain humiliation enjoying mock mocked punish cruelle souffrance douleur",
            """
            Distinguish causing or prolonging distress, indifference to it, taking pleasure in it, personally
            wanting to cause pain and using humiliation for an end. Test a practical motive against enjoyment
            of another's distress. A cruel outcome alone cannot establish pleasure or a sexual motive.
            Ask what the person still wants after a practical goal has been secured. Distinguish the
            anticipation of pain, enjoyment while watching it, relief at an outcome and later regret.
            """),
        new("intimacy","Adult sexuality, desire and intimacy","motive belief relationship choice",
            "sex sexuality intimacy desire affection attraction lover tenderness distance kiss désir intimité tendresse",
            """
            Consider adult intimacy only where adulthood and the reading have support. Separate attraction,
            affection, desire, sexual conduct, privacy, vulnerability and voluntary agreement. Test tenderness
            against friendship, duty, pressure or manipulation. Do not invent acts or infer mutual attraction.
            Separate the subject's own desire from feeling wanted, enjoying attention or seeking companionship.
            """),
        new("dominance","Dominance, submission and power exchange","relationship choice constraint promise",
            "domination dominance submission dominant obey submit femdom bdsm control agreed forbid limit negotiate coercion impose soumission obéir contrôle",
            """
            Test whether a particular person seeks another's submission, including female dominance if
            evidenced. Separate consensual adult power exchange and BDSM from status, duress or abuse.
            Compare scope, limits, withdrawal and the cost of refusal. Neither gender nor attire establishes
            a role. No act of submission implies agreement to another act.
            Would authority still be sought outside the job or without its external reward? A fantasy,
            a negotiated role and imposed control are different things. Do not infer free agreement from any role.
            """),
        new("fetishism","Fetishism and personal associations","object motive belief routine",
            "fetish fetishism fascination ritual touch scent texture fixation association fétiche odeur toucher rituel",
            """
            Whose attention returns to a particular thing, material or sensation and what does it mean to them?
            Compare adult erotic significance with craft, practicality, habit, fashion, obligation or an
            unwanted association. A material, repetition or an observer's reaction alone proves no preference.
            Test whether the feeling follows the object when the wearer, function or occasion changes.
            """),
        new("embodiment","Clothing, materials and physical embodiment","object constraint routine event",
            "clothing dress leather latex pvc patent stiletto stilettos heel heels gait shoes fitting fabric boot boots cuir talons robe",
            """
            Compare garment, material, finish, fit, footwear and movement across situations. Check whether
            dress was chosen, required or recalled. Test a physical constraint against a change of task or
            viewpoint. Distinguish latex, PVC, leather, patent finishes, stilettos and platforms only where
            specified. A sole, heel height or sound alone cannot identify a wearer or establish intent.
            Answer yes only for a stated physical effect or a comparison that isolates its cause.
            When surroundings or load could also explain a movement, answer unknown unless the
            text settles which cause mattered. Answer no only when the text rules out the garment.
            """),
        new("vice","Vice and moral psychology","motive belief choice promise",
            "vice shame guilt guilty temptation envy pride greed excuse regret betrayal avarice honte envie remords orgueil",
            """
            Examine temptation, reward, rationalisation, self-restraint and costs. Separate what the character
            values, what others condemn and what the narration shows. Compare a deliberate transgression
            with a survival strategy or a conflicting duty. Do not impose a universal moral label.
            Did the actor endorse the rule before the choice? Distinguish weighing a temptation, crossing
            a line, justifying it afterwards and later restitution. Remorse cannot undo an earlier decision.
            """),
        new("adaptation","Psychological consequences and adaptation","belief event routine revelation",
            "fear dread avoid habit remember coping remembered learned changed afraid numb peur évite souvient habitude",
            """
            Compare immediate reaction, later expectation, avoidance, coping and deliberate strategy.
            Test a lasting change against a temporary constraint or a different witness. Distinguish
            adaptation under pressure from freely chosen preference. Avoid diagnoses and presumed causation.
            A changed routine can outlast the threat. Check whether a new pattern continues without that
            pressure and whether the subject now judges an earlier action differently.
            """),
        new("symbolism","Symbolism, recurring motifs and sensory associations","clue routine object place",
            "sound echo again familiar scent smell colour color texture rhythm footsteps silence bruit odeur couleur encore",
            """
            Trace a particular recurring word, object, image, sound, texture or smell. Compare what it
            evokes for each observer when it returns with coincidence, routine or a literal explanation.
            A recurring image does not establish a shared meaning or the author's intention.
            """),
        new("boundaries","Relationship development and changing boundaries","relationship promise choice revelation",
            "trust refuse refused refusal consent withdraw promise agreement boundary boundaries loyalty confiance refus limites",
            """
            Compare the same directed relationship across encounters. Identify the specific invitation,
            refusal, condition, withdrawal, broken confidence or repair. Test a change of trust against
            circumstance or a different person's account. A changed boundary never establishes consent.
            First locate the person's actual response to this request. If they could not be contacted,
            have not answered, or someone else is guessing, report unknown. Permission is absent, but
            no refusal has been expressed. Reserve no for evidence of refusal, withdrawal, incapacity,
            exclusion by an explicit limit or pressure incompatible with free agreement. Reserve yes
            for an affirmative response to this particular request under the present conditions.
            """)
    ];

    internal static IReadOnlyList<(string Id,string Label)> ThemeAreas { get; } =
        Disciplines.Select(d=>(d.Id,d.Label)).ToArray();

    internal static IEnumerable<(string Term,string Id)> SearchTerms() =>
        Disciplines.SelectMany(d=>StudioSource.Key(d.Hints).Split(' ').Distinct().Select(word=>(word,d.Id)));

    internal static string[] ThemeSelection(IReadOnlyList<string> requested)
    {
        var known=ThemeAreas.Where(t=>requested.Contains(t.Id)).Select(t=>t.Id).ToArray();
        if (known.Length!=requested.Count)
            throw new InvalidDataException("Choose each available theme specialist at most once.");
        return known;
    }

    private static string ThemeLens(string area)
    {
        var topic=Disciplines.Single(d=>d.Id==area);
        return $"""
            Private editorial comparison of {topic.Label}.
            {topic.Question}
            Anchor the interpretation to both passages. Specify whose actions or perceptions support it,
            how the situation or perspective differs and what remains uncertain. Distinguish witnessed fact,
            hearsay, fear, memory and inference. Give a genuinely competing explanation accounting for the
            same cues. Decline an unsupported comparison. Never infer consent from silence, fear, compliance,
            appearance, desire or earlier agreement. No diagnosis or invented private state.
            Respect the kind of narrative. A witness, satirist, diary, dream, stage role or unreliable narrator
            can attribute a feeling without establishing it. Test what would differ under the rival explanation.
            Do not claim a hypothetical event actually occurred.
            Question to test — {ThemeQuestion(area)}
            """;
    }
}
