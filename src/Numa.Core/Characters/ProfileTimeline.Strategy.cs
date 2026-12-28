using System.Text.Json.Serialization;

namespace Numa.Core;

// This small receipt is saved with the response. It contains decision codes
// and weights, never the reader's question or a character's private notes.
public sealed record ProfileAlternative(string Tactic, int Priority, string Basis, string? Block = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ProfileProjection? Projection { get; init; }

    [JsonIgnore]
    public string Explanation => Basis switch
    {
        "appraisal" => "An interpretation of an earlier exchange still influences this listener.",
        "disposition" => "The strongest applicable motive in this situation.",
        "stall" => "Earlier requests for clarification left this question open.",
        "stop" => "Repeated clarification made no progress. Leave this subject for now.",
        "acknowledge" => "The listener heard an apology. They can acknowledge it without agreeing.",
        "rest" => "Recent pressure has built up. The listener wants the exchange to end.",
        "limit" => "An earlier refusal of this request still stands.",
        "principle" => "The same boundary was upheld before this encounter.",
        "doubt" => "A conflicting account gives the listener a reason to check.",
        "standing" => "The listener has grounds to be wary of this source.",
        "reliance" => "The listener depends on this person and has a reason to weigh the risk.",
        "leverage" => "The other person relies on something the listener controls.",
        "strain" => "Accumulated strain leaves less capacity for this exchange.",
        "clarity" => "Ask for clarification before taking a position.",
        "pause" => "Keep the option of postponing the conversation.",
        "opportunity" => "A previous exchange left a reason to follow up.",
        "objective" => "An active priority can be pursued at this opportunity.",
        _ => "No supporting evidence for this alternative."
    };
    [JsonIgnore]
    public string? Constraint => Block switch
    {
        "boundary" => "A refusal or protected response takes precedence.",
        "privacy" => "The earlier exchange was private.",
        "unverified" => "There is no matching earlier exchange.",
        "pressure" => "Pressure rules out a voluntary change of approach.",
        "closed" => "An earlier refusal rules out pursuing the request.",
        _ => null
    };
}

public sealed record ProfileStrategy(string Aim, string Immediate, int Attempts, int? EarlierTurn,
    IReadOnlyList<ProfileAlternative> Alternatives);

public static partial class ProfileTimeline
{
    private readonly record struct AttemptHistory(int Count, int? Turn, bool Declined, bool Principle = false);

    private static AttemptHistory PastAttempts(BookEdition book, Reading state, string actor, string other)
    {
        if (state.Revision < 2 || !CanRecall(book, state, actor, other, out var scene) ||
            !RecallAllowed(scene, state, actor, other)) return default;
        var history = Experiences(book, state, scene);
        if (!history.Encounters.TryGetValue((actor, other), out var prior) ||
            !history.Encounters.TryGetValue((other, actor), out var reverse) ||
            prior.Contacts.LastOrDefault() is not { Context: { Channel: "opening" } current } last ||
            last.Revision != state.Revision) return default;
        if (last.Outcome is "Request" or "Demand" or "Proposition" or "Bargain")
        {
            var limit = Principles(book, state, actor, other).FirstOrDefault(p => p.Active && p.Boundary &&
                p.TargetId == other && p.Revision < last.Revision && p.SubjectKey == current.Topic);
            return limit == null ? default : new(0, limit.Revision, true, true);
        }
        if (last.Outcome != "Question") return default;

        int attempts = 0;
        int? turn = null;
        var replies = reverse.Contacts.TakeLast(64).ToLookup(c => c.Revision);
        foreach (var old in prior.Contacts.TakeLast(64).Reverse().Skip(1))
        {
            if (old.Outcome == "Withdrawal") break;
            if (old.Context is not { Channel: "opening" } cue || cue.Topic != current.Topic ||
                cue.Occasion != current.Occasion) continue;
            var response = replies[old.Revision].FirstOrDefault();
            if (response?.Outcome == "Refusal") return new(attempts, old.Revision, true);
            if (cue.InCompany != current.InCompany || response?.Context?.InCompany != current.InCompany ||
                response.Outcome != "Question" || !Clarification(state, reverse, old, actor, other)) break;
            turn ??= old.Revision;
            if (++attempts >= 3) break;
        }
        return new(attempts, turn, false);
    }

    // A personal refusal may be delivered differently without changing the
    // decision. Never apply this to a published line, a guarded channel, a
    // different person's approach, or a reference to a private encounter in company.
    private static (ProfileAlternative? Option, int? Turn) RefusalDelivery(BookEdition book,
        Reading state, string actor, string other, AttemptHistory earlier)
    {
        if (state.Revision < 2 || !UsesBaseline(state, actor, other) ||
            !CanRecall(book, state, actor, other, out var scene) || !RecallAllowed(scene, state, actor, other) ||
            KnowledgeHistory.InCompany(scene.At(state), state, actor, other) ||
            !Experiences(book, state, scene).Encounters.TryGetValue((actor, other), out var pair)) return default;
        if (earlier.Principle) return (new("Reaffirm", 99, "principle"), earlier.Turn);
        var previous = pair.Contacts.LastOrDefault(c => c.Revision < state.Revision);
        if (previous?.Context is not { InCompany: false } ||
            (long)state.Minute - state.Turns[previous.Revision - 1].Minute >
            Math.Max(1, book.Calendar?.MinutesPerDay ?? 1440)) return default;
        if (previous.Outcome == "Apology" && previous.Revision == state.Revision - 1)
            return (new("Acknowledge", 87, "acknowledge"), previous.Revision);
        if (previous is { Outcome: "Pressure", ResolvedAt: null } &&
            Strain(book, state, actor) is { Stress: >= 60 } load)
            return (new("EndExchange", 76 + load.Stress.Value / 5, "rest"), previous.Revision);
        return default;
    }

    private static Inclination Deliberate(BookEdition book, Reading state, string actor, string other,
        Inclination preferred, bool pressure)
    {
        var original = preferred.Decision!.Value;
        var reaction = preferred.Reaction;
        var earlier = UsesBaseline(state, actor, other) ? PastAttempts(book, state, actor, other) : default;
        var fixedReply = original is SocialDecision.Decline or SocialDecision.Defer or SocialDecision.Withdraw ||
            reaction.Rule is "assert" or "redirect" or "precaution" or "evidence" or "reopened" or
                "tension" or "guarded" or "rebuilding" or "anticipate" || reaction.Objective is "boundary" or "privacy";
        string? gate = pressure ? "pressure" : fixedReply ? "boundary" : earlier.Declined ? "closed" : null;
        var options = new List<(SocialDecision Decision, ProfileAlternative Receipt)>();
        void Consider(SocialDecision tactic, int score, string basis, string? block = null)
        {
            int index = options.FindIndex(o => o.Decision == tactic);
            var entry = (tactic, new ProfileAlternative(tactic.ToString(), Math.Clamp(score, 0, 100), basis, block));
            if (index < 0) options.Add(entry);
            else if (block == null && (options[index].Receipt.Block != null || options[index].Receipt.Priority < score))
                options[index] = entry;
        }

        int strength = reaction.Factors.Select(f => Math.Max(f.Value, 100 - f.Value)).DefaultIfEmpty(72).Max();
        int weight = 50 + strength / 3;
        Consider(original, weight, "disposition", gate == "closed" ? gate : null);
        Consider(SocialDecision.Clarify, 42, "clarity", gate);
        Consider(SocialDecision.Defer, 32, "pause", gate);
        Consider(SocialDecision.CheckUnderstanding, earlier.Count >= 2 ? 88 : 54, "stall",
            gate ?? (earlier.Count == 0 ? "unverified" : null));
        int? cause = earlier.Turn;
        if (gate == "closed") Consider(SocialDecision.Decline, 100, earlier.Principle ? "principle" : "limit");
        if (gate == null && state.Revision > 1 && UsesBaseline(state, actor, other))
        {
            if (LearnedPair(book, state, actor, other)?.Appraisals.LastOrDefault(a =>
                a.Revision < state.Revision && a.ResolvedAt == null && a.Confidence >= 58) is { } recent &&
                recent.InCompany == KnowledgeHistory.InCompany(book.FindScene(state.SceneId)!.At(state), state, actor, other))
            {
                int weightNow = Echo(state, recent, Math.Max(1, book.Calendar?.MinutesPerDay ?? 1440), 72);
                SocialDecision? tactic = recent.Impulse switch
                {
                    "listen" => SocialDecision.Invite, "lead" => SocialDecision.Probe,
                    "pause" or "distance" => SocialDecision.Defer, "verify" => SocialDecision.AskForEvidence, _ => null
                };
                if (weightNow > 35 && tactic.HasValue)
                    Consider(tactic.Value, 46 + weightNow / 3, "appraisal");
            }
            var social = SocialInfluence(book, state, actor, other);
            if (social.Doubt is >= 55) Consider(SocialDecision.AskForEvidence, 65 + social.Doubt.Value / 5, "doubt");
            if (social.Reputation is <= 35) Consider(SocialDecision.AskForEvidence, 84 - social.Reputation.Value / 2, "standing");
            if (social.Reliance is >= 55) Consider(SocialDecision.WeighRisk, 60 + social.Reliance.Value / 4, "reliance");
            if (social.Leverage is >= 55) Consider(SocialDecision.Probe, 55 + social.Leverage.Value / 4, "leverage");
            var load = Strain(book, state, actor);
            int fatigue = Math.Max(load.Stress ?? 0, load.Fatigue ?? 0);
            if (fatigue >= 65) Consider(SocialDecision.Defer, 50 + fatigue / 3 +
                (load.Reserve is <= 30 ? 8 : 0), "strain");
            if (earlier.Count >= 3) Consider(SocialDecision.Defer, 95, "stop");
            var leader = options.MaxBy(o => o.Receipt.Priority).Receipt.Basis;
            cause = leader switch
            {
                "strain" => load.Fatigue > load.Stress || load.Stress == null ? load.FatigueRevision : load.StressRevision,
                "doubt" or "reliance" or "leverage" or "standing" => social.RevisionFor(leader),
                _ => earlier.Turn
            };
        }

        if (!pressure && original == SocialDecision.Decline && reaction.Rule is "dismiss" or "composed" or "snap")
        {
            var (alternative, turn) = RefusalDelivery(book, state, actor, other, earlier);
            if (alternative != null)
            {
                options.Add((original, alternative));
                earlier = earlier with { Turn = turn };
            }
        }
        WeighConsequences(book, state, actor, other, original, strength, gate != null, options);
        var ranked = options.OrderBy(o => o.Receipt.Block != null).ThenByDescending(o => o.Receipt.Priority).ToArray();
        var winner = ranked[0];
        if (winner.Receipt.Basis == "appraisal")
            cause = LearnedPair(book, state, actor, other)?.Appraisals.LastOrDefault(a =>
                a.Revision < state.Revision && a.ResolvedAt == null && a.Confidence >= 58)?.Revision;
        string aim = original switch
        {
            SocialDecision.Decline or SocialDecision.Withdraw => "Maintain a boundary",
            SocialDecision.Defer => "Preserve discretion",
            SocialDecision.Invite => "Sustain cooperation",
            SocialDecision.Probe => "Keep the initiative",
            SocialDecision.AskForEvidence or SocialDecision.WeighRisk => "Avoid a costly mistake",
            _ => "Establish common ground"
        };
        if (earlier.Declined) aim = "Maintain a boundary";
        if (winner.Decision != original)
            reaction = new("strategy", reaction.Minute, pressure, [])
            {
                EpisodeRevision = cause is > 0 && cause < state.Revision ? cause : null
            };
        return new(winner.Decision, reaction with
        {
            Strategy = new(aim, winner.Receipt.Tactic, earlier.Count, earlier.Turn, ranked.Select(o => o.Receipt).ToArray())
        });
    }
}
