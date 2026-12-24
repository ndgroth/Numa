using System.Text.Json;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class StoryWriter
{
    private const string WorldDirections = """

        If the opening introduces a lasting new person, nearby place or object, include up to three in
        "additions":[{"kind":"person|place|object","name":"short unique name","evidence":"exact supporting phrase from evidence",
        "observation":"exact sentence from passage","recall":"action label for remembering it","memory":"brief recollection in story voice"}].
        Repeat the name in observation, recall and memory. Distinguish inference from established facts. Require strong
        support from this setting, era and senses. No new speaker, hidden information, power, access or possession.
        Use remembered details as earlier observations only. Do not redeclare them. Omit additions otherwise.

        Exception to returning: only when permitDivergence is true and the reader's feasible personal decision would make a return contradictory,
        stop the opening BEFORE that decision. Put it in an explicit choice with "commitment":"exact irreversible
        change quoted from its outcome" and "next":[{"label":"action","outcome":"consequence"}].
        Only this choice starts a separate route. Its next choices are mutually exclusive. Continue with next as
        needed, ending each path with a complete original ending in an outcome without next. If activeCommitment
        exists, continue exclusively on that route, never undo the change, add no new commitment, and bring each
        path to its own ending. Use location on a choice only for a supported change of place on that route.
        For a longer story put "objective":"exact phrase in the outcome stating the new aim" beside commitment.
        If nextChapter is true, advance this branch by a chapter. Develop the current goal, its cost and a
        fresh decision in several paragraphs. Include "chapter":{"objective":"exact new aim from passage",
        "progress":"exact passage detail showing what changed about the previous objective"}.
        Use the supplied rhythm to guide length and pacing. Respect chapter history and earlier commitments.
        One or two choices per decision, up to four levels and eight choices total. Respect all other rules.

        For actionable additions include one matching interaction. Every interaction needs its own evidence
        quoted from observation or the visible evidence, establishing access, scale and feasibility.
        Place: "route":{"evidence":"...","go":{"label":"...","outcome":"..."},"back":{"label":"...",
        "outcome":"..."},"minutes":2}. Use a plausible reversible route with safe return. A route may have
        "requires":"exact name of an established carried object" or "blockedBy":["storm"] if supported.
        Object: "object":{"evidence":"...","take":option,"leave":option,"use":option,"consumed":false}.
        Each option has label and outcome. Include the object name in take and use labels. Outcomes perform
        only that item action, anywhere it could be used. Do not execute it now or duplicate a reserved prop.
        Person: "resident":{"evidence":"...","communication":{"speaks":["..."],"understands":["..."]}}.
        Each language name must occur in evidence. Use empty arrays for absent abilities. An established
        gesture may go in communication.signal. Only for mutual comprehension, resident may include
        "exchange":{"label":"...","question":"...","answer":"...","relationship":"exact answer excerpt"}.
        The exchange affects only the two participants. No new speaker in opening or ordinary choice prose.
        Add "at":"place name" to a person or object located at an earlier new route in this additions array.
        Otherwise they are here. Never use additions to bypass a restriction or a prepared action.
        """;

    private const string ReviewWorldDirections = """

        Require lasting new people, places and objects in the opening to be declared in additions. For nonempty
        additions include "additions":[true,false] with a verdict per entry in order. Check that the exact evidence
        supports a new detail consistent with this world, era and actor. Verify the observation and recall action
        and that memory only recalls it. Reject duplicates, invented capabilities, access, possessions and revelations.
        Omit the additions verdict field when none are proposed.
        Exception to returning: a commitment must be an explicit, feasible choice with a consequence making
        return contradictory. It must follow the reader's intent. The opening must leave it undecided. After that
        choice, or under activeCommitment, require mutually exclusive continuations respecting the commitment,
        including coherent independent endings on every leaf. No override of agency, existing conditions,
        object custody or protected actions. Include a choices verdict for EVERY nested choice, each parent
        immediately followed by its descendants in order, then its sibling. Never approve an incomplete path.
        The additions verdict must also cover every proposed interaction, including occupant location,
        communication evidence and language in each direction, relationship, reach, custody, use,
        consumption, access conditions, route and safe return. Only explicit later interactions may change
        a new object's custody. Reject anything implausible, reserved, uncertain or unsupported.
        Check any objective against the decision. For a chapter include "chapter":true only for actual
        progression from the active objective and previous chapters, with a coherent new objective and ending.
        """;

    private static int ChoiceCount(DetourChoice choice) => 1 + (choice.Next?.Sum(ChoiceCount) ?? 0);

    private static bool Verdicts(JsonElement review, string key, int count, out bool[] verdicts)
    {
        verdicts = [];
        if (!review.TryGetProperty(key,out var array) || array.ValueKind != JsonValueKind.Array ||
            array.GetArrayLength() != count ||
            array.EnumerateArray().Any(v => v.ValueKind is not (JsonValueKind.True or JsonValueKind.False))) return false;
        verdicts = array.EnumerateArray().Select(v => v.GetBoolean()).ToArray();
        return true;
    }

    private static readonly JsonSerializerOptions WorldJson = new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase, AllowDuplicateProperties=false,
        UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters=true, RespectNullableAnnotations=true
    };

    private static List<WorldDetail>? ReadAdditions(JsonElement field)
    {
        if (field.ValueKind != JsonValueKind.Array || field.GetArrayLength() is < 1 or > 3) return null;
        var details = new List<WorldDetail>();
        foreach (var item in field.EnumerateArray())
        {
            if (!Field(item,"kind",12,out var kind) || !Field(item,"name",80,out var name) ||
                !Field(item,"evidence",180,out var evidence) || !Field(item,"observation",360,out var observation) ||
                !Field(item,"recall",120,out var recall) || !Field(item,"memory",360,out var memory) ||
                name.Any(char.IsControl) || recall.Any(char.IsControl) ||
                kind == "place" && PhysicalLocation(name) is null) return null;
            try
            {
                if (item.Deserialize<WorldDetail>(WorldJson) is not { } detail || detail.Kind != kind ||
                    detail.Name != name || detail.Evidence != evidence || detail.Observation != observation ||
                    detail.Recall != recall || detail.Memory != memory) return null;
                details.Add(detail);
            }
            catch (JsonException) { return null; }
        }
        return details;
    }

    private static PersonalIntention? ReadIntention(JsonElement field)
    {
        // A malformed optional intention must never invalidate a safe local choice.
        try { return field.Deserialize<PersonalIntention>(WorldJson) is { Reflection:not null } value ? value : null; }
        catch (JsonException) { return null; }
    }

    private static List<DetourChoice>? ReadChoices(JsonElement array, SpeakerCandidate[] cast, bool independent, int depth,
        bool permitIntention = false)
    {
        if (depth > 4 || array.ValueKind != JsonValueKind.Array || array.GetArrayLength() is < 1 or > 2) return null;
        // A single verdict can authorize only one proposal. Descendants are on independent routes.
        permitIntention = permitIntention && array.EnumerateArray().Sum(c => c.ValueKind == JsonValueKind.Object
            ? c.EnumerateObject().Count(p => p.NameEquals("intention")) : 0) == 1;
        var actions = new List<DetourChoice>();
        foreach (var choice in array.EnumerateArray())
        {
            if (!Field(choice,"label",120,out var label) || !Field(choice,"outcome",900,out var outcome) ||
                choice.EnumerateObject().Any(p => p.Name is not ("label" or "outcome" or "speech" or "commitment" or "location" or "next" or "objective" or "intention")) ||
                !TrySpokenLines(choice,outcome,cast,out var speech) || label.Any(char.IsControl) ||
                label.ToLowerInvariant() is "return" or "return to the story" or "go back" ||
                actions.Any(c => c.Label.Equals(label,StringComparison.OrdinalIgnoreCase))) return null;
            string? commitment = null;
            if (choice.TryGetProperty("commitment",out _) && (independent || !Field(choice,"commitment",240,out commitment) ||
                commitment.Length < 3 || !commitment.Any(char.IsLetterOrDigit) ||
                !outcome.Contains(commitment,StringComparison.Ordinal))) return null;
            bool onBranch = independent || commitment is not null;
            string? location = null;
            if (choice.TryGetProperty("location",out _) && (!onBranch || !Field(choice,"location",120,out location) ||
                PhysicalLocation(location) is null)) return null;
            List<DetourChoice>? next = null;
            if (choice.TryGetProperty("next",out var following) &&
                (!onBranch || (next = ReadChoices(following,cast,true,depth+1)) is null)) return null;
            if (commitment is not null && next is null) return null;
            string? objective = null;
            if (choice.TryGetProperty("objective",out _) && (commitment == null || !Field(choice,"objective",240,out objective) ||
                !outcome.Contains(objective,StringComparison.Ordinal) || !objective.Any(char.IsLetterOrDigit))) return null;
            var intention = permitIntention && !onBranch && choice.TryGetProperty("intention",out var field)
                ? ReadIntention(field) : null;
            actions.Add(new(label,outcome) { Speech = speech, Commitment = commitment, Location = location,
                Next = next, Objective = objective, Intention = intention });
        }
        return actions;
    }
}
