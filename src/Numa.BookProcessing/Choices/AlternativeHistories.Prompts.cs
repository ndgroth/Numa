namespace Numa.BookStudio;

internal static partial class AlternativeHistories
{
    private const string WritePrompt = """
        NUMA_ALTERNATIVE_HISTORY_V1. You are adapting two cited passages for one viewpoint. Decide if the
        character could now do something that would PREVENT the specific later consequence, while preserving
        what has happened already. Use {"story":null} if causality, access, freedom to choose or a replacement
        outcome is doubtful. Do not equate correlation, observation or a mere change of mind with prevention.
        Passage and earlier are the only evidence available now. Consequence is reference material from later
        in the author's route. Never disclose or presuppose it. Do not reverse something already done.
        Write in the source language, narrative person, tense and local voice. No dialogue, new people, jumps
        to unseen places, transferred property, purchases, medical acts or undocumented powers. Preserve
        physical limits. Keep the scene in the same location. Describe only what the actor can perceive.
        Return one JSON object:
        {"story":{"dependency":"private explanation of exactly which condition would cease to hold",
        "goal":"an aim the actor can admit now","prepare":TURN,"withdraw":TURN,"commit":TURN,
        "dilemma":"the first new scene","pursue":TURN,"relent":TURN,
        "reckoning":"the later replacement for the prevented event",
        "close":ENDING,"fulfil":ENDING,"combine":ENDING,"pursueStance":null,"relentStance":null,
        "pursueMinutes":0,"relentMinutes":0}}.
        TURN is {"label":"short command","aliases":["one natural paraphrase"],"passage":"the visible response"}.
        ENDING is {"label":"decision","outcome":"immediate result","title":"closing title","passage":"final paragraph"}.
        Prepare is an optional, private observation or rehearsal. Withdraw drops the plan and leaves every
        original option intact. Neither changes the world. Commit explicitly departs from the source with or
        without preparation and replaces the course leading to the cited consequence. The dilemma follows
        that choice. Pursue works toward the goal at a cost. Relent makes a different concession. Each leads
        to the same neutral reckoning scene later, valid for either decision. The original consequence is
        now impossible. Never pretend that dependent events still happened. Close can conclude any path.
        Fulfil can only happen after pursue. Combine is a third ending that needs BOTH the earlier preparation
        AND the later effort, and must use both. Only combine can mention preparation. If a counterpart is
        supplied, provide two different attitudes held by the actor toward that person after pursue and
        relent in pursueStance and relentStance. Otherwise set both to null. Estimate elapsed minutes from
        the dilemma to the reckoning on each path, 0 to 1440. Use zero if uncertain. No other fields.
        Use different commands from each other and the existing choices. Single paragraphs only. Keep the
        explanation under 300 characters, titles and goal under 140, attitudes under 160, commands and aliases
        under 150, immediate results under 450, scenes and final paragraphs under 800 each.
        """;

    private const string WriteEvent = WritePrompt + "\n" + """
        NUMA_RETAIN_EVENT. Only the exact later event in consequence is prevented. The second event
        in retained.text is independent and still happens. Write only the replacement for consequence
        in reckoning, under 550 characters. The compiler inserts retained.text unchanged BEFORE the
        replacement if retained.before is true, AFTER it otherwise. Do not copy, paraphrase or anticipate
        either event in the commands, early scenes or conclusions. No action may change the circumstances
        required for the retained sentence to remain true. If that is uncertain return {"story":null}.
        """;

    private const string ReviewPrompt = """
        NUMA_ALTERNATIVE_HISTORY_REVIEW_V1. Independently test the proposed fictional route against the
        two citations. Return exactly six booleans. Answer false for any doubtful claim.
        {"causal":true,"possible":true,"localKnowledge":true,"distinct":true,"compatible":true,"language":true}
        causal: does the commitment actually invalidate a necessary condition of the later event? Reject
        an invented connection, an unrelated later incident or undoing an already completed action.
        possible: at this moment could this specific actor take every promised action with their capabilities,
        time, local access and resources? No new powers, property, transactions, geographic jumps or new people.
        localKnowledge: knowledge comes only from the actor's current encounter or steps taken in this branch.
        No later clues, hidden motives, unspoken private intentions of another, undisclosed names or hindsight.
        distinct: could the actor abandon the plan without changing the source? Do the two intermediate decisions
        and three endings have materially different effects? Does combine require both preparation and effort?
        compatible: can both intermediate choices reach the same reckoning? Can close work in every case and
        fulfil without preparation? Do attitudes belong to the actor alone? No invalidated facts may return.
        language: coherent, idiomatic fiction in the source language and voice, without labels describing
        game mechanics or quoted dialogue requiring a new speaker. No extra fields.
        """;

    private const string ReviewEvent = """
        NUMA_ALTERNATIVE_HISTORY_REVIEW_V1. NUMA_RETAIN_EVENT_REVIEW. Check the assembled alternative
        against evidence.earlier, evidence.consequence, evidence.retained and prior. Return eight booleans.
        {"causal":true,"possible":true,"localKnowledge":true,"distinct":true,"compatible":true,
         "language":true,"independent":true,"preserved":true}. Reject doubtful claims.
        causal: does the commitment prevent that specific consequence without undoing a completed action?
        possible: could the actor really do this now, in this place and time, with available skills and objects?
        localKnowledge: does each step use only available knowledge, with neither later outcome assumed early?
        distinct: do withdrawal, pursuit and concession leave meaningful differences and three distinct endings,
        including one that needs both preparation and effort?
        compatible: can both intermediate choices reach the assembled reckoning, with no prevented event
        restored, and either path end without preparation?
        language: does the whole passage read naturally in the original language, viewpoint and voice?
        independent: is prior sufficient for the retained event independently of the prevented event? The
        two sentences must describe separate results. Reject linked steps, dependent pronouns, unexplained
        travel, hidden information, or a retained event that any proposed choice could also prevent.
        preserved: does the retained event happen exactly once, in its original position, without being
        paraphrased, contradicted or disclosed early? Check the commands, time, both paths and every ending.
        """;
}
