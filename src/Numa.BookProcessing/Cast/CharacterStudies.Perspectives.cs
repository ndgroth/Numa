using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.BookStudio;

// Only this classification and a verbatim subject can be published. Direction
// and evidence come from the parent finding, never from a second free-text field.
public sealed record CharacterPerspective(string Kind,string Topic,string Cue);

// A malformed optional direction or link cannot create a response policy or
// establish an earlier connection. Required links are still checked by Resolve.
internal sealed class OptionalStudyField<T> : JsonConverter<T>
{
    public override T? Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options)
    {
        var element = JsonElement.ParseValue(ref reader);
        try { return element.Deserialize<T>(StudioModelCalls.Options); }
        catch (JsonException) { return default; }
    }

    public override void Write(Utf8JsonWriter writer,T value,JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer,value,options);
}

internal sealed class PerspectiveApprovals : JsonConverter<List<int>>
{
    public override List<int> Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options)
    {
        var element = JsonElement.ParseValue(ref reader);
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() > CharacterStudies.FindingLimit)
            return [];
        return element.EnumerateArray().Where(n => n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out _))
            .Select(n => n.GetInt32()).ToList();
    }

    public override void Write(Utf8JsonWriter writer,List<int> value,JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer,value,options);
}

internal static partial class CharacterStudies
{
    private static HashSet<int> ApprovedPerspectives(Review review)
    {
        if (review.Perspectives is not { Count:>0 } numbers) return [];
        var accepted = review.Accepted.ToHashSet();
        return numbers.Where(accepted.Contains).CountBy(n => n).Where(pair => pair.Value == 1)
            .Select(pair => pair.Key).ToHashSet();
    }

    private static CharacterPerspective? Projection(Timeline timeline,Claim claim,Moment moment)
    {
        var quote = moment.Observation.Evidence.Quote;
        if (claim.Perspective is not { } entry || claim.Basis != "source" || !moment.Observed ||
            moment.Observation.Basis != "source" ||
            !PerspectiveEvidence.Valid(entry.Kind,entry.Topic,quote) ||
            !PerspectiveEvidence.SupportsCue(quote,entry.Topic,entry.Cue) ||
            PerspectiveEvidence.Directed(entry.Kind) != (claim.Toward != null)) return null;
        if (claim.Earlier is int prior)
        {
            var before = timeline.Moments[prior-1];
            if (!before.Observed || before.Observation.Basis != "source" ||
                before.Observation.Chapter >= moment.Observation.Chapter) return null;
        }
        return Aspect(entry.Kind) == claim.Aspect ? entry : null;
    }

    private static string? Aspect(string kind) => kind switch
    {
        "knows" => "knowledge",
        "believes" or "suspects" or "estimates" => "belief",
        "intends" => "intention",
        "pretends" or "withholds" => "deceive",
        "tells" or "heard" => "disclosure",
        "retracts" => "change",
        _ => null
    };

    private const string PerspectivePrompt = """
        NUMA_CHARACTER_STUDIES. Read each actor's moments in order. Return one JSON object with up to
        18 findings in total. Record the strongest evidence and changes in the manuscript language.
        First cover directly stated thoughts, decisions and communications at observed=true moments.
        Use basis "source" when the quote states the act or thought explicitly. A stated suspicion is
        source evidence of suspecting something, regardless of whether the suspicion is correct.
        For each such finding include perspective.kind, perspective.topic and perspective.cue.
        Cue is a short exact phrase from this quote showing the act or thought, including the verb
        (3–120 characters). Topic is the recurring subject (3–80 characters). Copy both verbatim
        from the same quote, including the original spelling. Match aspect and kind as follows.

        Private, toward null:
        knowledge / knows = established knowledge from direct evidence
        belief / suspects = explicit suspicion or doubt
        belief / believes = personal conviction, possibly mistaken
        intention / intends = explicit plan
        change / retracts = withdrawal of an earlier position, cite earlier
        Directed, toward must be the other person's ID from this moment's others:
        deceive / pretends = deliberate false display
        deceive / withholds = deliberate concealment beyond mere silence
        disclosure / tells = actor tells the other person
        disclosure / heard = actor hears a report from the other person
        belief / estimates = what the actor thinks the other person knows

        For topic copy the shortest distinctive noun phrase, usually 1–4 words. Leave out names,
        verbs and surrounding clauses. For example "the mill" can be the same topic in three
        different claims. An actor thinking someone else knows requires estimates and toward.
        Use the actor ID and its own source number, never chapter. Check the source against cue.
        The same moment can appear for other actors. Use observed=true for every perspective.
        Never assign belief or knowledge to a bystander. Keep hearing separate from believing.
        Use null for earlier unless an earlier moment by this actor is directly connected. Cite
        its source number, smaller than source, in a prior chapter. Require the same counterpart
        except that a later disclosure can revisit a private recognition with no recipient present.
        Reuse topic wording for the same subject when possible. Keep simultaneous knowledge and
        concealment separate. One finding per actor, source, aspect and direction. Do not backdate.

        Also consider desire, fear, boundary, loyalty, trigger, attitude, manipulate, help, interfere
        and conflict. For a character under pressure also consider value, insecurity, coping, prejudice,
        history, vulnerability, pressure, contradiction and ambition. Separate a reported past from
        confirmed events. Compare what is said with what is done. Never diagnose a person.
        Use toward for attitude, manipulate, help and interfere. Conflict, change, contradiction,
        coping and prejudice require earlier. Use inference for implied motives or hypothesis for uncertainty. Never
        increase the certainty of the cited evidence or generalize an isolated act into biography.
        Leave perspective null for inferences, hypotheses and moments not observed by this actor.
        Only for a locally demonstrated conversational aim toward someone, you may add aim protect,
        probe, support, distance or verify. Omit for knowledge, belief, disclosure, earlier links,
        hypotheses and non-source moments. Keep statement private, concise and at most 240 characters.

        Earlier must be a plain integer or null. Aim must be a plain string or null. Neither
        can be an object. Leave aim null unless the source explicitly states a conversational goal.
        Example for "I plan to reopen the mill" and "I told him about the mill":
        {"findings":[{"actor":"actor ID","source":3,"aspect":"intention","basis":"source",
        "statement":"The speaker plans to reopen the mill.","toward":null,"earlier":null,
        "aim":null,"perspective":{"kind":"intends","topic":"the mill","cue":"plan to reopen"}},
        {"actor":"actor ID","source":4,"aspect":"disclosure","basis":"source",
        "statement":"The speaker told a neighbour about the mill.","toward":"neighbour ID",
        "earlier":3,"aim":null,"perspective":{"kind":"tells","topic":"the mill","cue":"told him"}}]}.
        Use null for inapplicable fields. Omit unsupported findings. An empty list is allowed.
        """;

    private const string PerspectiveReview = """
        NUMA_CHARACTER_EVIDENCE_REVIEW. Reject diagnoses, generalizations from an isolated act,
        and accounts that turn social pressure into willingness or a recollection into certain fact.
        Check findings independently against the supplied actor's
        moments. Return {"accepted":[],"uncertain":[],"perspectives":[]} using only the number field
        on each finding. Never use source or chapter as a finding number.
        Put directly supported findings and sound interpretations in accepted. Use uncertain for
        plausible but tentative findings. The two arrays must be disjoint. Omit rejected findings.
        Reject hindsight, invented motives, unsupported aims, ambiguous identities, claims about
        a whole life from one encounter and any increase in certainty over the evidence.
        In perspectives, repeat each accepted number that also passes ALL the following tests.
        It has a non-null perspective, observed=true and source evidence. Its exact topic and cue
        occur in the quotation. The cue itself shows this act or thought. Check the actor, kind,
        direction, audience and any earlier link against the cited source.
        A private recognition can precede the presence of the recipient of a later disclosure.
        Hearing is not agreement. Require direct evidence for knowledge, suspicion, belief, intention,
        pretense, concealment, withdrawal and estimates of another person's awareness. Never infer
        delivery or knowledge from a bystander's presence. Distinguish conflicting testimony from
        established fact. One quote may show both a private position and a public act.
        Example if only finding 2 is directly quotable: {"accepted":[1,2],"uncertain":[3],"perspectives":[2]}.
        """;
}
