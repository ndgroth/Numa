using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.BookStudio;

public sealed record CitedSocialRules
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CitedWorldRule<PayPeriod>? PayPeriod { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CitedWorldRule<AttentionRule>>? Attention { get; init; }
    public IReadOnlyList<CitedWorldRule<CharacterShift>> Profiles { get; init; } = [];
    public IReadOnlyList<CitedWorldRule<ConversationRule>> Conversations { get; init; } = [];
    public IReadOnlyList<CitedWorldRule<SocialExperience>> Experiences { get; init; } = [];
    public IReadOnlyList<CitedWorldRule<SocialGate>> Requirements { get; init; } = [];

    internal SocialRules Publish(Func<string,string>? action = null) => new()
    {
        PayPeriod = PayPeriod?.Rule,
        Attention = Attention?.Select(c => c.Rule).ToArray(),
        Profiles = Profiles.Select(c=>c.Rule).ToArray(),
        Experiences = Experiences.Select(c=>action==null ? c.Rule :
            c.Rule with { ActionId=action(c.Rule.ActionId) }).ToArray(),
        Conversations = Conversations.Select(c=>action != null && c.Rule.ActionId is { } id
            ? c.Rule with { ActionId=action(id) } : c.Rule).ToArray(),
        Requirements = Requirements.Select(c=>action==null ? c.Rule :
            c.Rule with { ActionId=action(c.Rule.ActionId) }).ToArray()
    };

    internal bool Retain(Func<string,bool> exists) =>
        Experiences.All(c=>exists(c.Rule.ActionId)) &&
        Conversations.All(c=>c.Rule.ActionId == null || exists(c.Rule.ActionId)) &&
        Requirements.All(c=>exists(c.Rule.ActionId));
}

public sealed partial record CitedSceneWorld
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CitedSocialRules? Social { get; init; }
    [JsonIgnore]
    public bool HasSocial => Social != null;
    [JsonIgnore]
    public bool HasAttentionRules => Social?.Attention != null || Social?.PayPeriod != null;
    [JsonIgnore]
    public bool HasAnswerRules => Social?.Conversations.Any(c => c.Rule.Answers != null ||
        c.Rule.Believes?.MinimumSources != null) == true ||
        Plans?.Any(plan => plan.Rule.Options.Any(o => o.Forecast?.Outcomes.Any(effect =>
            effect.Belief?.MinimumSources != null) == true)) == true;
    [JsonIgnore]
    public bool HasDialoguePolicy => Social?.Conversations.Any(c=>c.Rule.HasDialoguePolicy) == true;

    internal const string SocialInstructions = """

        You may also propose a world.social object. Omit unless this encounter establishes how a profile,
        relationship or independent initiative could change. Each array uses the same cited entries with rule,
        basis and a local evidence quote. Use at most three social entries per scene. Mark inferences.
        * attention: cite the exact words available in this scene supporting an observerId and optionally a
          speakerId, distance (close, near, far), barrier (glass, door, wall), distracted (true) or noise
          (existing weather kinds). A fragment has the exact line and a shorter continuous excerpt in words.
          Set rule.evidence to the citation quote. Omit unsupported restrictions, words or partial hearing.
        * payPeriod: a single cited rule with paidDaysPerWeek (1 to 7) and evidence identical to the exact
          quote, only if the number of paid days in the week is explicitly stated in this scene.
        * profiles: {"actorId":"present ID","track":"local development key","detail":"brief current self-description",
          "communication":{"speaks":[],"understands":["language"],"signal":"observable gesture"}}.
          Tie only to an evidenced local development threshold of this actor. Optionally set below to true to apply
          only below threshold. Omit unsupported components. Only for the viewpoint, capabilities can provide a
          complete updated profile with abilities, limits, canCarry, canExchange, canUseStorage. Never derive from
          appearance or demographics. Use only evidence through the current passage.
        * conversations: {"key":"local key","topic":"public subject","goal":"private objective","delay":2,"beats":[
          {"speakerId":"other participant ID","toId":"listener ID","form":"say","text":"words without quotation marks"}]}.
          Use one trigger only: an independent goal with optional delay in story minutes, whenAddressed:true to answer
          a reader addressing this speaker, or actionId for one exact existing local choice that stays in this scene.
          For a reply, use a public subject likely to occur in the question. Where supported, include e.g.
          "reply":{"outcome":"partial","aliases":["the crossing"],"form":"when"}. Outcomes are answered, partial,
          deferred, evaded or refused. Optionally require a previous unresolved response with "after":"partial".
          Supported forms include who, when, where, why, how, what, whether and request. Omit unsupported details.
          When this speaker asks the reader a question, optional answers can bind exact phrases to an outcome
          of answered, partial, evaded, refused or misleading. Use signal:true for a cited gesture, explanation
          for a supported motive on the same topic and reply for an existing local conversation key with the
          same speaker and topic. Require the player's actual response. Keep the speaker's interpretation private.
          A spoken beat can give its direct listener a private "inference" about the speaker using
          {"subjectId":"speaker ID","aspect":"belief","topic":"subject","text":"supported estimate"}.
          Use aboutId for what the speaker believes about another participant. An aspect can also be knowledge,
          suspicion, desire or intention. Only use a conversation's "estimates" array when the initiating actor
          already has the corresponding inference or has made or heard the corresponding report.
          afterDevelopment may require the initiating actor's local threshold. Use one to four beats by present people,
          never speaking for the reader. Forms: say, interrupt, overlap, indirect, gesture, silence, whisper, strain,
          hesitate or shout. Use the book's natural language. Name gestures and silence in complete observable prose.
          Only spoken lines may carry an evidenced intent of inform, deceive, persuade, manipulate, support, betray,
          vouch, accuse or correct. Use aboutId for the subject of vouch or accuse. Omit unknown intent. Where supported,
          association captures the listener's private emotional association, misunderstoodAs their private interpretation.
          Keep speech accessible to the viewpoint. No later knowledge, translation, invented history or changes in custody.
        * experiences: {"actionId":"exact local choice label","observerId":"other participant ID",
          "association":"one private emotional association","trust":1}. Only propose for an observer who receives
          the action. Optionally adjust trust, loyalty, suspicion or reputation by 1 or -1 with evidence.
        * requirements: {"actionId":"exact local choice label","requires":{"subjectId":"other participant ID",
          "aspect":"trust","minimum":1}} checks the viewpoint's own trust, suspicion, loyalty or reputation toward
          that participant. Use only with a reachable effect. Leave an unguarded path forward.
        """;

    internal const string SocialReview = """

        Check every social citation, the active profile before and after each threshold, the identity and current
        knowledge of each speaker, language, audience and delivery. Check motivation, initiative, timing, each
        expressed intention and private interpretation independently. Check each topic, alternative wording and
        outcome against the exchange. Trace a belief about another person to evidence available to its observer.
        Reject unsupported persuasion, disclosure,
        relationships, hidden facts in spoken words, gestures treated as consent, or any line spoken for the reader.
        """;

    internal IEnumerable<string> SocialText()
    {
        foreach (var (experience,_,_) in Social?.Experiences ?? []) yield return experience.Association;
        foreach (var (profile,_,_) in Social?.Profiles ?? [])
        {
            yield return profile.Detail;
            foreach (var ability in profile.Capabilities?.Abilities ?? []) yield return ability;
            foreach (var limit in profile.Capabilities?.Limits ?? []) yield return limit;
            if (profile.Communication?.Signal is { } signal) yield return signal;
        }
        foreach (var (conversation,_,_) in Social?.Conversations ?? [])
        {
            foreach (var option in conversation.Answers ?? [])
            {
                foreach (var phrase in option.Phrases) yield return phrase;
                if (option.Explanation != null) yield return option.Explanation;
            }
            if (conversation.Goal != null) yield return conversation.Goal;
            if (conversation.Motive != null) yield return conversation.Motive.Explanation;
            yield return conversation.Topic;
            foreach (var alias in conversation.Reply?.Aliases ?? []) yield return alias;
            foreach (var estimate in conversation.Estimates ?? []) yield return estimate.Text;
            foreach (var beat in conversation.Beats)
            {
                yield return beat.Text;
                if (beat.Inference != null) yield return beat.Inference.Text;
                if (beat.MisunderstoodAs != null) yield return beat.MisunderstoodAs;
                if (beat.Association != null) yield return beat.Association;
            }
        }
    }

    private IEnumerable<(string Label,string Description,string Basis,StudioEvidence Evidence)> ReviewSocial(
        IReadOnlyDictionary<string,string>? names)
    {
        string Name(string id) => names?.GetValueOrDefault(id) ?? id;
        if (Social?.PayPeriod is { } period)
            yield return ("Pay period",$"{period.Rule.PaidDaysPerWeek} paid days each week",period.Basis,period.Evidence);
        foreach (var (rule,basis,evidence) in Social?.Attention ?? [])
            yield return ($"Attention · {Name(rule.ObserverId)}",rule.Evidence,basis,evidence);
        string Estimate(MentalEstimate estimate) =>
            $"{Name(estimate.SubjectId)} · {estimate.Aspect} · {estimate.Topic}" +
            (estimate.AboutId == null ? "" : $" · about {Name(estimate.AboutId)}") + $" · {estimate.Text}";
        foreach (var (e,basis,evidence) in Social?.Experiences ?? [])
            yield return ($"{Name(e.ObserverId)} · {e.ActionId}",
                $"{e.Association} · trust {e.Trust} · loyalty {e.Loyalty} · suspicion {e.Suspicion} · reputation {e.Reputation}",
                basis,evidence);
        foreach (var (profile,basis,evidence) in Social?.Profiles ?? [])
        {
            var details = new List<string> { profile.Detail };
            if (profile.Communication?.Speaks is { } speaks) details.Add($"Speaks · {(speaks.Count==0 ? "none" : string.Join(", ",speaks))}");
            if (profile.Communication?.Understands is { } knows) details.Add($"Understands · {(knows.Count==0 ? "none" : string.Join(", ",knows))}");
            if (profile.Communication?.Signal is { } signal) details.Add(signal);
            details.AddRange(profile.Capabilities?.Abilities ?? []);
            details.AddRange(profile.Capabilities?.Limits ?? []);
            yield return ($"{Name(profile.ActorId)} · {(profile.Below ? "below" : "after")} {profile.Track}",
                string.Join(" · ",details),basis,evidence);
        }
        foreach (var (rule,basis,evidence) in Social?.Conversations ?? [])
        {
            var trigger = rule.Goal is { } goal ? $"{goal} · {rule.Delay} min" : rule.ActionId ?? "When addressed";
            if (rule.Reply is { } reply)
                trigger = string.Join(" · ", new[] { trigger,reply.Form,reply.After == null ? null : "after " + reply.After,
                    reply.Outcome }.OfType<string>().Concat(reply.Aliases));
            yield return ($"{Name(rule.Beats[0].SpeakerId)} · {rule.Topic}",trigger,basis,evidence);
            foreach (var estimate in rule.Estimates ?? [])
                yield return ($"{Name(rule.Beats[0].SpeakerId)} expects",Estimate(estimate),basis,evidence);
            foreach (var beat in rule.Beats)
            {
                yield return ($"{Name(beat.SpeakerId)} → {Name(beat.ToId)} · {beat.Form}",
                    string.Join(" · ",new[]{ beat.Text,beat.Intent,beat.Association,beat.MisunderstoodAs }.OfType<string>()),basis,evidence);
                if (beat.Inference != null)
                    yield return ($"{Name(beat.ToId)} infers",Estimate(beat.Inference),basis,evidence);
            }
        }
        foreach (var (gate,basis,evidence) in Social?.Requirements ?? [])
            yield return (gate.ActionId,$"{Name(gate.Requires.SubjectId)} · {gate.Requires.Aspect} {gate.Requires.Minimum}–{gate.Requires.Maximum}",
                basis,evidence);
    }
}
