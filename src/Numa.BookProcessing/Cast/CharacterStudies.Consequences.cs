using Numa.Core;
using Numa.Web.Services;
using System.Text.Json.Serialization;

namespace Numa.BookStudio;

internal static partial class CharacterStudies
{
    private const int ConsequenceLimit = 8;
    private sealed record Consequence(int Episode,Attempt Attempt,Witness Person,Witness[] Later,
        string Kind,StudioEvidence? Acceptance=null)
    {
        internal LiteraryObservation Source => Person.Moment.Observation;
        internal string[] Choices => Kind == "trust" ? ["rose","fell","relies-more","relies-less"] : InfluenceCodes[Kind];
    }

    // These are questions about an observable consequence. An account by a
    // narrator can establish a gain without establishing anyone's knowledge.
    private static IEnumerable<Consequence> Consequences(int index,InfluenceEpisode episode,Attempt target,Witness[] later,
        AttemptCoverage? coverage=null)
    {
        Witness? acceptance = null;
        foreach (var witness in later)
        {
            var m = witness.Moment;
            var evidence = m.Observation.Evidence;
            var id = witness.Actor.Id;
            if (id == episode.ActorId) continue;
            bool Named(string peer) => m.Others.Any(p => p.Id == peer &&
                BookProjectImporter.ContainsPhrase(evidence.Quote,p.Name));
            if (id == episode.RecipientId)
            {
                var response = episode.Steps.FirstOrDefault(s => s.Kind == "response" &&
                    s.Citation.Evidence == evidence && s.Value != "heard");
                if (response != null) acceptance = response.Value == "accepted" ? witness : null;
                if (m.Observed && coverage?.UnresolvedResponses.Contains(evidence) == true)
                    yield return new(index,target,witness,later,"response");
                else if (m.Observed && Named(episode.ActorId) &&
                    m.Observation.Kind is "relationship" or "event" or "choice" or "belief" or "motive" or "routine")
                    yield return new(index,target,witness,later,"trust");
            }
            else if (acceptance != null && Follows(m,acceptance.Moment) && Named(episode.RecipientId) &&
                m.Observation.Kind is "event" or "choice" or "relationship" or "revelation")
                yield return new(index,target,witness,later,"benefit",acceptance.Moment.Observation.Evidence);
        }
    }

    internal sealed record ConsequenceAnswer(int Number,string Value,string Evidence);
    private sealed record ConsequenceReview(
        [property:JsonConverter(typeof(LiteraryRows<ConsequenceAnswer>))] List<ConsequenceAnswer?> Rows);
    internal static IEnumerable<string> ConsequenceValues =>
        [..InfluenceCodes["benefit"],..InfluenceCodes["response"],..InfluenceCodes["trust"],"relies-more","relies-less","unknown"];

    private static async Task<ConsequenceCoverage?> ReviewConsequencesAsync(List<InfluenceEpisode> episodes,List<Consequence> gaps,
        StudioModelCalls writer,StudioModelCalls critic,IProgress<StudioProgress>? progress,CancellationToken token)
    {
        // One batch per import. Give each episode and type a first look
        // before filling remaining slots with later or stronger evidence.
        var ranked = gaps.Where(c => episodes[c.Episode].Steps.Count < InfluenceSteps)
            .OrderByDescending(c => c.Source.Kind == "relationship")
            .ThenByDescending(c => c.Source.Importance).ThenByDescending(c => c.Person.Moment.Order).ToArray();
        var selected = ranked.DistinctBy(c => (c.Episode,c.Kind)).Concat(ranked)
            .DistinctBy(c => (c.Episode,c.Source.Evidence)).Take(ConsequenceLimit)
            .OrderBy(c => c.Episode).ThenBy(c => c.Person.Moment.Order).ThenBy(c => c.Person.Moment.Offset).ToArray();
        if (selected.Length == 0) return null;
        progress?.Report(new("Checking later consequences",0,selected.Length,
            "Checking whether reliance changed or someone benefited from a misunderstanding."));
        var passages = selected.Select((c,i) => new
        {
            number=i+1,actor=c.Attempt.Actor.Actor.Name,recipient=c.Attempt.Recipient.Actor.Name,
            report=c.Attempt.Finding.Evidence.Quote,acceptance=c.Acceptance?.Quote,
            person=c.Person.Actor.Name,question=c.Kind,choices=c.Choices.Append("unknown").ToArray(),
            c.Source.Chapter,c.Source.Evidence.Quote
        }).ToArray();

        async Task<Dictionary<int,ConsequenceAnswer>> ReadAsync(StudioModelCalls calls,string stage,string prompt)
        {
            var result = await calls.ReadAsync<ConsequenceReview>(stage,StoryTask.Reasoning,prompt,
                new { passages },r => StudioSource.Require(r.Rows is { Count:<=ConsequenceLimit },
                    "Answer only the numbered questions."),token,maxTokens:850,singleAttempt:true,structured:true);
            return ConsequenceAnswers(selected,result);
        }

        try
        {
            var proposals = await ReadAsync(writer,"later social consequences",ConsequencePrompt);
            if (proposals.Values.All(v => v.Value == "unknown")) return new(selected.Length,0,0);
            // Keep the entire batch so even the selection of questions does
            // not reveal the first reader's conclusions to the other reader.
            var decisions = await ReadAsync(critic,"independent consequence check",ConsequenceCheck);
            int added = 0;
            foreach (var (number,proposal) in proposals.OrderBy(p => p.Key))
            {
                if (!decisions.TryGetValue(number,out var decision) || decision.Value != proposal.Value) continue;
                var c = selected[number-1];
                var episode = episodes[c.Episode];
                if (episode.Steps.Count >= InfluenceSteps || !c.Choices.Contains(decision.Value)) continue;
                if (c.Kind == "benefit" && !Consequences(c.Episode,episode,c.Attempt,c.Later)
                    .Any(g => g.Source.Evidence == c.Source.Evidence && g.Acceptance == c.Acceptance)) continue;
                var value = proposal.Value switch { "relies-more" => "rose", "relies-less" => "fell", _ => proposal.Value };
                var step = BindStep(episode,c.Person,c.Kind,value,proposal.Evidence);
                if (step == null) continue;
                var witness = !c.Person.Moment.Observed ? "narrated" :
                    decision.Value is "relies-more" or "relies-less" ? "conduct" : null;
                var ordered = episode.Steps.Append(step with { Witness=witness })
                    .OrderBy(s => Array.FindIndex(c.Later,w => w.Moment.Observation.Evidence == s.Citation.Evidence));
                episodes[c.Episode] = episode with { Steps=ordered.ToArray() };
                added++;
            }
            return new(selected.Length,proposals.Keys.Count(decisions.ContainsKey),added);
        }
        catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex) ||
            writer.CacheOnlyMode || critic.CacheOnlyMode)
        {
            // Missing optional checks never overwrite an approved episode.
            return new(selected.Length,0,0);
        }
    }

    private static Dictionary<int,ConsequenceAnswer> ConsequenceAnswers(Consequence[] selected,ConsequenceReview review)
    {
        var bound = new List<ConsequenceAnswer>();
        foreach (var row in review.Rows.OfType<ConsequenceAnswer>().GroupBy(v => v.Number)
            .Where(g => g.Count() == 1).Select(g => g.First()))
        {
            if (row.Number < 1 || row.Number > selected.Length) continue;
            if (row.Value == "unknown")
            {
                bound.Add(row);
                continue;
            }
            int at = row.Number-1;
            if (!PerspectiveEvidence.UniqueCue(selected[at].Source.Evidence.Quote,row.Evidence))
            {
                // A reader may renumber its positive answers. A short cue
                // cannot relocate a decision. Require the complete, unique
                // passage within this same exchange, including punctuation.
                if (row.Evidence is not { Length: >= 16 and <= 120 }) continue;
                var matches = selected.Index().Where(p =>
                    p.Item.Source.Evidence.Quote.Contains(row.Evidence,StringComparison.Ordinal)).ToArray();
                if (matches is not [var match] || match.Item.Episode != selected[at].Episode ||
                    match.Item.Source.Evidence.Quote != row.Evidence) continue;
                at = match.Index;
            }
            if (selected[at].Choices.Contains(row.Value)) bound.Add(row with { Number=at+1 });
        }
        return bound.GroupBy(v => v.Number).Where(g => g.Count() == 1).ToDictionary(g => g.Key,g => g.First());
    }

    private const string ConsequenceTask = """
        Each numbered passage is a separate question about a report from actor to recipient.
        For value, copy exactly ONE word from that passage's choices. Never put a sentence in value.
        For response select heard for receipt alone, accepted for belief, doubted for suspicion,
        rejected for explicit rejection. Silence and compliance are unknown.
        For benefit, choose gained only when person obtained a concrete advantage BECAUSE
        the recipient acted on the mistaken belief in acceptance. Helping, being present,
        unrelated earnings and pre-existing entitlements are unknown. No knowledge is implied.
        For trust, judge the recipient's trust in actor. Use rose or fell for a stated change
        in trust. Use relies-more or relies-less only if the recipient's own conduct clearly
        changes reliance on actor because of this affair. Require a contrast with earlier
        reliance or a clear reversal. A routine requirement, one precaution, compliance, doubt
        about a fact or silence alone is unknown. Choose unknown if unsure.
        Return JSON only. Example shape for two numbered passages:
        {"rows":[{"number":1,"value":"unknown","evidence":""},{"number":2,"value":"gained","evidence":"won the prize"}]}.
        For each positive answer copy a short exact, continuous phrase from that number's quote
        into evidence. Preserve all words within that phrase, including names. No explanations.
        """;
    private const string ConsequencePrompt = """
        NUMA_INFLUENCE_CONSEQUENCES. Read for causation. For each question ask whether a duty
        or a separate agreement already explains the result. If it does, return unknown.
        Require words in this passage connecting the person's gain or changed reliance to
        the deception. Give one answer for every number in order.
        """ + "\n" + ConsequenceTask;
    private const string ConsequenceCheck = """
        NUMA_INFLUENCE_CONSEQUENCE_CHECK. Independently test each possible attribution.
        Consider ordinary duties, a different cause and a different beneficiary first.
        If these explain the passage equally well, answer unknown.
        """ + "\n" + ConsequenceTask;
}
