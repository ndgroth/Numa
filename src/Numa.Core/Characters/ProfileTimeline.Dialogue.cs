using System.Text.Json.Serialization;

namespace Numa.Core;

// This is a private record of the rule that supplied an actual answer.
// It carries neither a prompt nor text extracted from the manuscript.
public sealed record ProfileFactor(string Trait, int Value, bool Directed)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Usual { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Context { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ContextRevision { get; init; }
}
public sealed record ProfileReaction(string Rule, int Minute, bool Pressure, IReadOnlyList<ProfileFactor> Factors)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ProfileStrategy? Strategy { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Objective { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EpisodeRevision { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Impression { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Conflict { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<int>? Causes { get; init; }
    [JsonIgnore]
    public string Summary => Rule switch
    {
        "strategy" => Strategy?.Alternatives.FirstOrDefault()?.Explanation ?? "A prior experience changed the response.",
        "goal" => Objective switch
        {
            "boundary" => "An unresolved encounter makes protecting a boundary more important.",
            "caution" => "A perceived slight makes the listener cautious.",
            "clarification" => "A change in the speaker’s recent words prompts a question.",
            "privacy" or "standing" => "The listener prefers discretion in company.",
            "cooperation" => "Earlier support makes cooperation more attractive.",
            "influence" => "The listener tries to steer the exchange.",
            "interest" => "The listener wants to clarify the stakes.",
            "verify" => "An earlier incident prompted a private follow-up.",
            "recover-tool" => "A missing tool interrupted scheduled work.",
            "compare-account" => "A later observation prompted a private check with the original source.",
            "reopen-inquiry" => "An earlier question was heard but never answered.",
            "limit" => "The listener wants to address an unsettled demand.",
            "reciprocate" => "Earlier support prompted an offer to reciprocate.",
            "reconsider" => "An unexpected response changed what the listener anticipated.",
            _ => "The listener wants to keep the initiative."
        },
        "tension" => ProfileTimeline.ConflictSummary(Conflict),
        "guarded" => "An unresolved loss of trust or respect prompts a more careful answer.",
        "rebuilding" => "Recent support tempers the memory of an earlier breach.",
        "modulate" => "Earlier exchanges in this setting favour a more restrained refusal.",
        "misunderstanding" => "The speaker's stated self-image and expected impression differ. Self-control favours a measured answer.",
        "presentation" => "The speaker previously expressed a wish to soften this impression.",
        "assert" => "A direct challenge to authority leads the listener to take control of the question.",
        "redirect" => "A request for proof meets an effort to steer the exchange.",
        "withhold" => "The listener sets a limit on discussing a sensitive risk.",
        "evidence" => "Interest in checking a claim outweighs a general wish to keep the conversation short.",
        "precaution" => "A direct question about risk prompts a careful check before going further.",
        "reopened" => "The speaker returned to the same unanswered question after a separation.",
        "anticipate" => "Earlier comparable exchanges suggest caution before answering.",
        "conflict" => "Competing signals favour a cautious question.",
        "deflect" => "The listener masks their contempt by turning the question back on the speaker.",
        "composed" => "Self-control keeps a refusal measured despite a strong impulse to dismiss the speaker.",
        "reserve" => "The listener withholds a reaction while others are present.",
        "conflicted" => "A wish to keep the peace competes with resentment.",
        "deliberate" => "The listener considers the consequences before acting on a strong impulse.",
        "dismiss" => "The listener favours a brief refusal.",
        "rebuff" => "The listener brushes off an appeal for help.",
        "challenge" => "The listener challenges the speaker to justify the request.",
        "distance" => "The listener keeps the exchange at a distance.",
        "hold" => "Restraint tempers the impulse to snap back.",
        "snap" => "Anger prompts a short refusal.",
        "engage" => "The listener is inclined to hear more.",
        "repair" => "Willingness to forgive tempers the earlier resentment.",
        "mixed" => "A personal attachment and competing feelings make the listener hesitate.",
        "caution" => "Conflicting impulses make the listener ask about the risk.",
        "probe" => "The listener takes the lead with a question.",
        "clarify" => "The listener asks for clarification before going further.",
        "temper" => "An order or repeated question could prompt a refusal.",
        _ => "The usual conversation rules apply."
    };
}

public static partial class ProfileTimeline
{
    private sealed record Inclination(SocialDecision? Decision, ProfileReaction Reaction);

    public static string Explain(BookEdition book, Reading state, string actorId, string? targetId)
    {
        var hint = InclinationAt(book, state, actorId, targetId, false, null)?.Reaction;
        if (hint == null) return "No active dialogue adjustment here. The usual conversation rules apply.";
        return hint.Summary + " " + string.Join(", ", hint.Factors.Select(f =>
            $"{Display(f.Trait)} {f.Value}%")) + ".";

        static string Display(string key) => string.Concat(key.Select(c =>
            char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString()));
    }

    internal static SocialDecision? Reply(BookEdition book, Reading state, string actor, string target,
        bool underPressure) => Reply(book, state, actor, target, underPressure, out _);

    // Call only after delivery. A preference can never grant an agreement,
    // supply a secret or supersede an explicit response policy.
    internal static SocialDecision? Reply(BookEdition book, Reading state, string actor, string target,
        bool underPressure, out ProfileReaction? reaction, string? words = null)
    {
        reaction = null;
        if (!Enabled(book, state) || ReaderIntentions.Freedom(state) != NarrativeFreedom.Free ||
            book.FindScene(state.SceneId) is not { } here || here.ViewpointId != target ||
            !ReaderIntentions.Available(here, state)) return null;
        var hint = InclinationAt(book, state, actor, target, underPressure, words);
        if (hint?.Decision == null) return null;
        reaction = hint.Reaction;
        if (!underPressure && words != null && reaction.Rule is "dismiss" or "clarify" or "probe" &&
            Reopened(book, state, actor, target, words) is int prior)
            reaction = reaction with { Rule = "reopened", EpisodeRevision = prior };
        if (words == null) return hint.Decision;
        var chosen = Deliberate(book, state, actor, target, hint with { Reaction = reaction }, underPressure);
        reaction = chosen.Reaction;
        return chosen.Decision;
    }

    private sealed record Signal(ProfileFactor First, ProfileFactor? Second = null)
    {
        internal int Strength { get; init; } = First.Value;
    }

    // One pronounced score or two reinforcing ones. Missing scores make
    // no contribution. Return only the factors used by the winning rule.
    private static Signal? Strongest(ActiveProfile profile, params ReadOnlySpan<string> traits)
    {
        ProfileFactor? first = null, second = null;
        foreach (var key in traits)
        {
            if (profile.Value(key) is not int value || value < 65) continue;
            var factor = new ProfileFactor(key, value, profile.Directed(key) != null);
            if (first == null || value > first.Value) (second, first) = (first, factor);
            else if (second == null || value > second.Value) second = factor;
        }
        if (first == null) return null;
        return first.Value >= 75 ? new(first) : second != null ? new(first, second) : null;
    }

    private static Inclination? InclinationAt(BookEdition book, Reading state, string actor, string? target,
        bool underPressure, string? words)
    {
        var profile = Active(book, state, actor, target);
        if (!profile.Enabled) return null;
        Signal? Strong(params ReadOnlySpan<string> traits) => Strongest(profile, traits);
        Signal? Low(string key) => profile.Value(key) is <= 25 and var v
            ? new(new(key, v, profile.Directed(key) != null)) : null;
        Inclination Answer(SocialDecision? answer, string rule, Signal first, Signal? second = null)
        {
            var factors = new[] { first.First, first.Second, second?.First, second?.Second }
                .OfType<ProfileFactor>().DistinctBy(f => f.Trait).ToArray();
            return new(answer, new(rule, Elapsed(book, state), underPressure, factors));
        }

        var situation = Situation(book, state, actor, target, underPressure);
        var motives = new Motives(book, state, actor, target, profile, situation);
        var receptive = motives.Strong("cooperation");
        var impulse = motives.Strong("impulse");
        var restraint = motives.Strong("restraint");
        var distant = motives.Strong("distance");
        var wary = Low("trust") ?? motives.Strong("caution");

        // Only an audible appeal supplies this context. Never inspect a
        // speaker's unseen physical condition or invent harm in response.
        if (words != null && Appeal(StoryEngine.NormalizeWords(words)) &&
            Strong("cruelty", "sadism", "desireToInflictPain") is { } harsh &&
            (Strong("lackOfCompassion", "humiliation") ?? Low("compassion")) is { } indifferent)
            return receptive != null ? Answer(SocialDecision.WeighRisk, "conflict", receptive, harsh) :
                Answer(SocialDecision.Decline, "rebuff", harsh, indifferent);

        // Restraint can slow a response without removing the boundary. An
        // unusually intense impulse can break through weaker restraint.
        bool controlled = restraint != null && (impulse == null || restraint.Strength + 10 >= impulse.Strength);
        var hostile = distant ?? (controlled ? null : impulse);
        if (target != null && words != null && situation.Present && !situation.Interrupted &&
            !situation.UnderPressure && UsesBaseline(state, actor, target))
        {
            if (distant != null && state.Revision > 0 &&
                RestrainedReply(book, state, actor, target, distant) is { } tempered) return tempered;
            if ((distant == null && impulse == null || profile.Directed("dependence") >= 75 ||
                profile.Directed("emotionalDependence") >= 75) &&
                ResolveConflict(profile, words, Elapsed(book, state)) is { } mixed) return mixed;
            // An authored refusal, a repeated demand or a decision to
            // withdraw is handled upstream. Competing interests can shape
            // only the first voluntary answer in an accessible channel.
            if (distant != null && !situation.InCompany && !controlled &&
                SocialInteractions.QuestionPurpose(words) is { } purpose &&
                !Episodes(book, state, actor, target).Any(e => !e.Resolved && e.Kind is "pressure" or "breach") &&
                !Episodes(book, state, target, actor).Any(e => e.Kind == "rebuff" && e.SceneId == state.SceneId))
            {
                // The strongest distancing trait determines the boundary.
                // Two independent priorities can change how it is defended.
                if (purpose == "authority" && Strong("authority") is { } standing &&
                    Strong("coerciveness", "pride", "confidence") is { } insist)
                    return Answer(SocialDecision.Probe, "assert", standing, insist);
                if (purpose == "evidence" && Strong("manipulation", "deception") is { } steering &&
                    Strong("secrecy", "authority") is { } guard)
                    return Answer(SocialDecision.Probe, "redirect", steering, guard);
                if (purpose == "risk" && Strong("secrecy") is { } secret)
                    return Answer(SocialDecision.Defer, "withhold", secret, distant);
                if (purpose == "evidence" && Strong("skepticism", "deduction", "attention", "intelligence") is { } check &&
                    check.Strength + 10 >= distant.First.Value)
                    return Answer(SocialDecision.AskForEvidence, "evidence", check, distant);
                if (purpose == "risk" && Strong("protectiveness", "wisdom", "duty", "fear", "anxiety") is { } care &&
                    care.Strength + 10 >= distant.First.Value)
                    return Answer(SocialDecision.WeighRisk, "precaution", care, distant);
            }
            if (hostile == null && RememberedReply(book, state, actor, target, profile, situation) is { } earlier)
                return earlier;
            if (hostile == null && !situation.InCompany && state.Revision >= 2 &&
                Anticipation(book, state, actor, target) is { Emotion: "fear" or "anxiety", Intensity: >= 55 } outlook)
                return new(SocialDecision.WeighRisk, new("anticipate", Elapsed(book, state), false, [])
                    { EpisodeRevision = outlook.Revision });
        }
        if (receptive != null && (hostile ?? wary) is { } conflict)
            return Answer(SocialDecision.WeighRisk, "conflict", receptive, conflict);
        if (!situation.UnderPressure && impulse == null && Strong("contempt") is { } disdain &&
            Strong("manipulation", "deception") is { } indirect)
            return Answer(SocialDecision.Probe, "deflect", disdain, indirect);
        if (distant != null && controlled)
            return Answer(SocialDecision.Decline, "composed", distant, restraint);
        if (hostile != null)
            return Answer(SocialDecision.Decline, distant == null ? "snap" : "dismiss", hostile);
        if (impulse != null && controlled)
            return Answer(SocialDecision.Clarify, "hold", impulse, restraint);
        if (situation.InCompany && !underPressure && motives.Strong("privacy") is { } discretion)
            return Answer(SocialDecision.Defer, "reserve", discretion, wary);
        if (Strong("submissiveness") is { } deference && Strong("resentment") is { } grievance)
            return Answer(SocialDecision.Clarify, "conflicted", deference, grievance);
        if (target != null && words != null &&
            GoalReply(book, state, actor, target, profile, words, underPressure) is { } goal)
            return goal;
        if (wary?.First.Trait == "resentment" && Strong("forgiveness") is { } repair)
            return Answer(SocialDecision.Clarify, "repair", wary, repair);
        if (wary == null && Strong("jealousy") is { } jealousy && Strong("attraction") is { } attraction)
            return Answer(SocialDecision.Clarify, "mixed", jealousy, attraction);
        if (wary != null) return Answer(SocialDecision.AskForEvidence, "challenge", wary);
        if (receptive != null) return Answer(SocialDecision.Invite, "engage", receptive);
        if (Strong("prejudice", "envy") is { } bias && Strong("rivalry", "jealousy", "resentment") is { } rivalry)
            return Answer(SocialDecision.Defer, "distance", bias, rivalry);

        var direct = motives.Strong("authority");
        var hesitant = motives.Strong("safety");
        if (hesitant != null && motives.Strong("resolve") is { } resolve)
            return Answer(SocialDecision.WeighRisk, "deliberate", hesitant, resolve);
        if (direct != null && hesitant != null) return Answer(SocialDecision.WeighRisk, "caution", direct, hesitant);
        if (direct != null) return Answer(SocialDecision.Probe, "probe", direct);
        if (hesitant != null) return Answer(SocialDecision.Clarify, "clarify", hesitant);
        return Strong("quickTemper") is { } temper ? Answer(null, "temper", temper) : null;
    }

    private static bool Appeal(string words) => words is "help me" or "please help me" or
        "aide moi" or "aidez moi" or "peux tu m aider" or "pouvez vous m aider" ||
        new[] { "can you help me", "could you help me", "will you help me", "would you help me" }
            .Any(s => words == s || words.StartsWith(s + " with ", StringComparison.Ordinal));
}
