namespace Numa.BookStudio;

internal static partial class AlternativeHistories
{
    private const string ContinuePrompt = """
        NUMA_HISTORY_CONTINUATION. Extend an approved alternative route in the language and voice of the given
        viewpoint. The committed act prevents the cited outcome. The reader can then choose either pursued or
        relented. Both paths reach the same reckoning, with the original endings still offered there.
        Look for independent encounters that could still happen and necessary consequences that now change.
        Omit an opportunity if it needs unsupported assumptions. If none are safe, return {"trail":null}.
        Return {"trail":{"stages":[{"position":1,"forward":TURN,"minutes":0,"investigate":null,
        "title":null,"passage":null}],"carryOn":null,"closing":null,"settle":null,"recall":null}}.
        TURN is {"label":"short command","aliases":["one natural paraphrase"],"passage":"immediate visible outcome"}.
        END is {"label":"decision","outcome":"immediate visible result","title":"closing title","passage":"final paragraph"}.
        Use position numbers in increasing order. For preserve, title and passage must be null. The exact
        original scene must still make sense, independent of both decisions, without its original world actions.
        For replace the original event is impossible. Give a new title and passage that follow from prevention.
        Each scene must be coherent whether or not the reader prepared, and whether they pursued or relented.
        Forward moves on. No invented transfers, hidden information, absent people, new powers or new locations.
        Do not disclose a reference event or a later surprise. Keep controls, consequences and prose distinct.
        Stages earlier than laterChapter occur before the reckoning. Their combined minutes may not exceed
        beforeMinutes. Later stages start only if the reader opts in at the reckoning. Allow at most 1440
        minutes in total after it. Use zero if uncertain.
        When there are later stages, give carryOn as a distinct TURN choosing to continue, closing as the
        final dilemma after the last forward action, settle as an END available to everyone. At most one
        stage can offer an optional local investigate TURN. Only then include recall as a second END earned
        by using that specific observation at the final dilemma. Only recall may assume the observation.
        If all stages precede the reckoning, omit investigations and use null for all four extra fields.
        Each title, command and alias at most 140 characters, each turn result under 400, each scene under 780.
        Use single paragraphs and only the fields in this contract. Do not copy reference notes into story text.
        """;

    private const string ContinueReview = """
        NUMA_HISTORY_CONTINUATION_REVIEW. Review this alternative timeline independently. Return a JSON object
        with exactly six booleans. Reject doubtful material. Use true only when every applicable check passes.
        {"independence":true,"continuity":true,"chronology":true,"viewpoint":true,"choices":true,"voice":true}
        independence: every preserved encounter remains possible as written without the prevented incident.
        continuity: every replacement genuinely removes that incident's effects. No invented custody,
        obligations, access, people or unsupported travel. Check the entire new route against both pursued
        and relented, with and without preparation. Each retained event must be safe without its original rules.
        chronology: stage order, durations and transitions before and after the reckoning work as written.
        viewpoint: no early disclosure, invisible thought, inaccessible clue or private source note.
        choices: the original endings still make sense. The reader can ignore the optional investigation
        and reach the ordinary resolution. The extra ending, when present, needs that precise observation.
        voice: preserve local language, point of view, tone and narrative distance. No game terminology.
        """;
}
