using Numa.Core;
using Numa.Web.Services;
using System.Text.Json.Serialization;

namespace Numa.BookStudio;

// Private, directional evidence. Only a speaker's own reviewed awareness or
// a listener's own change in trust can separately qualify for a role scene.
public sealed record InfluenceStudy(int Version,int Considered,int Incomplete,IReadOnlyList<InfluenceEpisode> Episodes)
{
    public string EvidenceHash { get; init; } = "";
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ConsequenceCoverage? FollowUp { get; init; }
}
public sealed record ConsequenceCoverage(int Selected,int Compared,int Added);

public sealed record InfluenceEpisode(string ActorId,string RecipientId,string Topic,string IntendedBelief,
    InfluenceCitation Attempt,IReadOnlyList<InfluenceStep> Steps)
{
    [JsonIgnore]
    public string Outcome => Steps.LastOrDefault(s => s.Kind == "response" && s.Value != "heard")?.Value ??
        (Steps.Any(s => s.Kind == "response") ? "heard" : "unknown");
}
public sealed record InfluenceStep(string Kind,string ActorId,string Value,InfluenceCitation Citation)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Witness { get; init; }
}
public sealed record InfluenceCitation(int Chapter,StudioEvidence Evidence,string Cue);

internal static partial class CharacterStudies
{
    private const int InfluenceLimit = 4;
    private const int InfluenceSources = 16;
    private const int InfluenceSteps = 12;
    private sealed record Attempt(Timeline Actor,Timeline Recipient,CharacterFinding Finding,Moment Origin);
    private sealed record Witness(CastProfile Actor,Moment Moment);
    internal sealed record ProposedStep(int Source,string Kind,string Value,string Cue);
    private static readonly Dictionary<string,string[]> InfluenceCodes = new(StringComparer.Ordinal)
    {
        ["response"]=["heard","accepted","doubted","rejected"],
        ["trust"]=["rose","fell"],
        ["benefit"]=["gained"],
        ["awareness"]=["suspects","knows"],
        ["adaptation"]=["deflects","persists","admits","withdraws"]
    };
    internal static IEnumerable<string> StepKinds => InfluenceCodes.Keys;
    internal static IEnumerable<string> StepValues => InfluenceCodes.Values.SelectMany(v => v);
    private sealed record InfluenceProposal(string? IntendedBelief,
        [property:JsonConverter(typeof(LiteraryRows<ProposedStep>))] List<ProposedStep?> Steps,
        string? Topic=null,string? Cue=null);
    internal sealed record StepCheck(int Number,string Value,string? Evidence=null);
    private sealed record InfluenceApproval(bool Intent,List<StepCheck> Checks);

    private static async Task<InfluenceStudy?> InfluenceAsync(IReadOnlyDictionary<string,CharacterStudy> studies,
        IReadOnlyDictionary<string,Timeline> timelines,IEnumerable<Timeline> fresh,IReadOnlySet<StudioEvidence> citations,
        LiteraryReading reading,string hash,StudioModelCalls writer,StudioModelCalls critic,IProgress<StudioProgress>? progress,CancellationToken token)
    {
        // Look past a few attempts with no later witnesses, bounding both
        // the search through the manuscript and the actual model calls.
        var attempts = Attempts(studies,timelines,fresh,citations).Take(3*InfluenceLimit).ToArray();
        if (attempts.Length == 0) return null;
        var history = Witnesses(timelines,studies,citations,includeNarration:true);
        var episodes = new List<InfluenceEpisode>();
        var gaps = new List<Consequence>();
        int considered = 0, incomplete = 0;
        var supported = attempts.Select(a => (Target:a,Later:FollowUps(a,history,reading)))
            .Where(item => item.Later.Length > 0).Take(InfluenceLimit).ToArray();
        foreach (var (target,later) in supported)
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Reviewing social influence",considered,supported.Length,
                "Comparing an intended impression with what each person later observed."));
            try
            {
                var coverage = new AttemptCoverage();
                var episode = await StudyAttemptAsync(target,later.Where(w => w.Moment.Observed).ToArray(),
                    coverage,writer,critic,token);
                if (episode != null)
                {
                    gaps.AddRange(Consequences(episodes.Count,episode,target,later,coverage)
                        .Where(c => !coverage.Decided.Contains(c.Source.Evidence)));
                    episodes.Add(episode);
                }
            }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex)) { incomplete++; }
            catch (InvalidDataException) when (writer.CacheOnlyMode || critic.CacheOnlyMode)
            {
                // Older studies have no checkpoint for this optional review.
                continue;
            }
            considered++;
        }
        if (considered == 0) return null;
        var followUp = await ReviewConsequencesAsync(episodes,gaps,writer,critic,progress,token);
        var result = new InfluenceStudy(2,considered,incomplete,episodes.ToArray()) { FollowUp=followUp };
        return result with { EvidenceHash=InfluenceHash(hash,result) };
    }

    private sealed class AttemptCoverage
    {
        internal HashSet<StudioEvidence> Decided { get; } = [];
        internal HashSet<StudioEvidence> UnresolvedResponses { get; } = [];
    }

    private static async Task<InfluenceEpisode?> StudyAttemptAsync(Attempt target,Witness[] later,AttemptCoverage coverage,
        StudioModelCalls writer,StudioModelCalls critic,CancellationToken token)
    {
        var actor = target.Actor.Actor.Name;
        var recipient = target.Recipient.Actor.Name;
        var premise = target.Finding.Perspective;
        var topic = premise?.Topic;
        var attempt = new { target.Finding.Chapter, target.Finding.Evidence.Quote, cue=premise?.Cue };
        var passages = later.Select((w,i) => new
        {
            source=i+1,w.Moment.Observation.Chapter,observer=w.Actor.Name,
            role=w.Actor.Id == target.Actor.Actor.Id ? "actor" :
                w.Actor.Id == target.Recipient.Actor.Id ? "recipient" : "other",
            w.Moment.Observation.Evidence.Quote
        }).ToArray();
        // A private study may label a pretense using the narrator's words.
        // If that label never recurs, show a single shared expression from
        // the participants instead. The reviewed label still governs links.
        var subject = topic;
        if (topic != null && !passages.Any(p => p.Quote.Contains(topic,StringComparison.Ordinal)))
        {
            var related = later.Where(w => w.Actor.Id == target.Recipient.Actor.Id)
                .Select(w => w.Moment).Prepend(target.Origin).ToArray();
            if (related.Length >= 3 && Topics(target.Actor,related)[0]
                .Where(t => related.Skip(1).Count(m => PerspectiveEvidence.UniqueCue(m.Observation.Evidence.Quote,t)) >= 2)
                .ToArray() is [var repeated]) subject = repeated;
        }
        InfluenceEpisode? Interpret(InfluenceProposal value)
        {
            if (value.IntendedBelief is not { } belief) return null;
            var cue = premise?.Cue ?? value.Cue;
            if (subject != null && subject != topic && topic != null && cue != null &&
                !PerspectiveEvidence.UniqueCue(attempt.Quote,belief) && belief.EndsWith(topic,StringComparison.Ordinal))
                belief = RepeatedClaim(target,later,belief,cue,subject);
            return BindAttempt(target,belief,topic ?? value.Topic,cue);
        }
        var proposal = await writer.ReadAsync<InfluenceProposal>("social influence",StoryTask.Reasoning,
            InfluencePrompt,new { actor,recipient,topic=subject,attempt,passages },v =>
                StudioSource.Require(v.Steps is { Count:<=InfluenceSteps } &&
                    (v.IntendedBelief == null ? v.Steps.Count == 0 : Interpret(v) != null),
                    "Cite a supported intended belief and up to twelve steps."),
            token,maxTokens:1200,singleAttempt:true,structured:true);
        var start = Interpret(proposal);
        if (start == null) return null;

        var candidates = proposal.Steps.OfType<ProposedStep>()
            .GroupBy(s => (s.Source,s.Kind)).Where(g => g.Count() == 1).Select(g => g.First())
            .Where(s => s.Source >= 1 && s.Source <= later.Length && s.Cue != null)
            .OrderBy(s => s.Source).ThenBy(s => later[s.Source-1].Moment.Observation.Evidence.Quote
                .IndexOf(s.Cue,StringComparison.Ordinal));
        var proposed = new List<(int Source,InfluenceStep Step)>();
        foreach (var candidate in candidates)
        {
            var witness = later[candidate.Source-1];
            if (BindStep(start,witness,candidate.Kind,candidate.Value,candidate.Cue) is { } step &&
                (step.Kind != "adaptation" || proposed.Any(p => p.Step.Kind == "awareness" &&
                    Follows(witness.Moment,later[p.Source-1].Moment))))
            {
                proposed.Add((candidate.Source,step));
                coverage.Decided.Add(step.Citation.Evidence);
            }
            // A bad quotation or a speaker-only label for the listener
            // leaves their response undecided. Ask both readers afresh.
            else if (witness.Actor.Id == start.RecipientId &&
                candidate.Kind is "response" or "awareness" or "adaptation")
                coverage.UnresolvedResponses.Add(witness.Moment.Observation.Evidence);
            else if (candidate.Kind is not ("trust" or "benefit"))
                coverage.Decided.Add(witness.Moment.Observation.Evidence);
        }
        // Ask the second reader to classify the same dimension independently.
        // Neither the proposed answer nor the writer's selected cue travels.
        var steps = proposed.Select((p,i) => new
        {
            number=i+1,p.Step.Kind,choices=InfluenceCodes[p.Step.Kind],
            observer=later[p.Source-1].Actor.Name,passages[p.Source-1].role,p.Step.Citation.Evidence.Quote
        }).ToArray();
        var decision = await critic.ReadAsync<InfluenceApproval>("social influence review",StoryTask.Reasoning,
            InfluenceReviewPrompt,new {actor,recipient,start.Topic,attempt,start.IntendedBelief,steps},v =>
                StudioSource.Require(v.Checks is { Count:<=InfluenceSteps } &&
                    v.Checks.All(c => c != null && c.Number >= 1 && c.Number <= proposed.Count) &&
                    v.Checks.DistinctBy(c => c.Number).Count() == v.Checks.Count &&
                    (v.Intent || v.Checks.All(c => c.Value == "unknown")),
                    "Judge each step once using the printed number."),
            token,maxTokens:880,singleAttempt:true,structured:true);
        if (!decision.Intent) return null;

        var approved = new List<InfluenceStep>();
        Moment? awareness = null;
        foreach (var (index,item) in proposed.Index())
        {
            var moment = later[item.Source-1].Moment;
            if (decision.Checks.SingleOrDefault(c => c.Number == index+1) is { Evidence:{ } proof } check &&
                check.Value == item.Step.Value &&
                PerspectiveEvidence.UniqueCue(item.Step.Citation.Evidence.Quote,proof) && (item.Step.Kind != "adaptation" ||
                awareness != null && Follows(moment,awareness)))
            {
                approved.Add(item.Step);
                if (item.Step.Kind == "awareness") awareness ??= moment;
            }
        }
        return start with { Steps=approved.ToArray() };
    }

    private const string InfluencePrompt = """
        NUMA_INFLUENCE_STUDY. Read every numbered passage in order. Examine one person's attempt
        to shape another person's belief. First copy intendedBelief from attempt.quote: the words
        expressing what the actor wants the recipient to believe. Copy ONLY the proposition,
        excluding names of speakers, reporting verbs, framing, trailing punctuation and anything
        that gives away the pretense. End before a comma introducing another clause. Use null
        and no steps if the intended impression is absent.
        Then classify EACH supported passage using the observer's own words or deeds. Use source,
        never chapter. Preserve reversals. Keep all quotations verbatim. Omit unsupported steps.
        Allowed kind/value pairs:
        response/heard = recipient receives a report without agreeing
        response/accepted = recipient believes the claim
        response/doubted = recipient suspects the claim is false
        response/rejected = recipient rejects the claim
        trust/rose or trust/fell = explicit change of recipient's trust in actor
        benefit/gained = observer benefits because of the misunderstanding
        awareness/suspects or awareness/knows = actor thinks recipient has discovered the truth
        adaptation/deflects, adaptation/persists, adaptation/admits, adaptation/withdraws =
        actor's reaction AFTER suspecting discovery. Admission must be addressed to this recipient.
        Return one JSON object. Use short exact phrases for the topic and cues. Copy a step's cue
        from its own quote. At most 12 steps. Example shape for two responses to a false claim:
        {"intendedBelief":"the painting was genuine","topic":"painting","cue":"pretended",
        "steps":[{"source":1,"kind":"response","value":"heard","cue":"heard"},
        {"source":2,"kind":"response","value":"doubted","cue":"began to doubt"}]}
        """;

    private const string InfluenceReviewPrompt = """
        NUMA_INFLUENCE_REVIEW. Independently classify each numbered social event in order.
        Set intent true only if the actor clearly tried to make this recipient believe the stated
        impression. It may be a lie. If intent is false return an empty checks array.
        For EACH step select the single value from choices that its quote explicitly supports,
        or unknown when none applies or the connection is doubtful. Use evidence = a few words
        copied EXACTLY from that quote. Keep later reversals separate from earlier reactions.
        response: heard for receiving a report, accepted for believing it, doubted for suspicion,
        rejected for rejecting it. Silence or compliance alone cannot show acceptance.
        trust: rose or fell only for explicit changes of trust in the actor.
        benefit: gained only if the observer profited from the misunderstanding.
        awareness: suspects or knows about discovery only from the actor's own evidence.
        adaptation: deflects, persists, admits or withdraws as a response to perceived discovery.
        Return one JSON object with intent and checks. Example format:
        {"intent":true,"checks":[{"number":1,"value":"heard","evidence":"heard"},
        {"number":2,"value":"doubted","evidence":"began to doubt"}]}
        """;
}
