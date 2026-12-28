using System.Text.Json.Serialization;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal static partial class CharacterStudies
{
    private sealed record Reconstruction(int Number,CausalAssessment Causality);
    private sealed record Reconstructions(
        [property:JsonConverter(typeof(LiteraryRows<Reconstruction>))] List<Reconstruction?> Assessments);
    private const int PhraseLimit = 8;
    internal static string[] EvidenceKeys(string field)
    {
        var side = field is "observation" or "conclusion" ? "A" : "B";
        var keys = Enumerable.Range(1,PhraseLimit).Select(i => side+i).ToArray();
        return field == "actual" ? [..keys,"NONE"] : keys;
    }
    private sealed record EvidencePair(int Number,string? Kind,int Chapter,string Quote,int CounterChapter,string Counterexample,
        IReadOnlyDictionary<string,string> OriginalPhrases,IReadOnlyDictionary<string,string> OpposingPhrases);

    // Reconstruct from the actual source words alone. Withhold the prior
    // verdict, proposed explanation and cast notes to avoid leading the reader.
    private static async Task AssessCausesAsync(Inquiry inquiry,List<CharacterChallenge> decisions,
        List<CharacterChallenge> pending,StudioModelCalls reviewer,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var disputes = decisions.Select(d =>
        {
            var finding = inquiry.Study.Findings[d.Finding];
            var quote = finding.Evidence.Quote;
            var opposing = d.Counterexample.Quote;
            return new EvidencePair(d.Finding+1,finding.Perspective?.Kind,finding.Chapter,quote,d.CounterChapter,opposing,
                Phrases(quote,"A",finding.Perspective?.Cue,finding.Perspective?.Topic),
                Phrases(opposing,"B",d.Anchor,null));
        }).ToArray();
        Reconstructions result;
        try
        {
            result = await reviewer.ReadAsync<Reconstructions>("character causal evidence",StoryTask.Reasoning,
                CausalPrompt,new { viewpoint=inquiry.Timeline.Actor.Name,disputes },response =>
                    StudioSource.Require(response.Assessments is { Count:<=DebateFindings*2 },
                        "Supply one assessment per dispute."),
                token,maxTokens:100+disputes.Length*290,singleAttempt:true,structured:true);
        }
        catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex) || reviewer.CacheOnlyMode)
        {
            // A challenge remains unresolved until both checks are complete.
            return;
        }

        foreach (var (index,pair) in disputes.Index())
        {
            var matches = result.Assessments.OfType<Reconstruction>().Where(a => a.Number == pair.Number).ToArray();
            if (matches is not [{ Causality:{ } supplied }]) continue;
            var cause = Bind(pair,supplied);
            if (!cause.SupportedBy(pair.Quote,pair.Counterexample)) continue;
            var decision = decisions[index];
            var (outcome,known) = CausalAssessment.Resolve(pair.Kind,decision.Decision,decision.FactTrueThen,cause);
            var revised = decision with
            {
                Decision=outcome,FactTrueThen=known,Causality=cause,
                PriorDecision=outcome == decision.Decision ? null : decision.Decision
            };
            if (ValidChallenge(inquiry.Study.Findings[decision.Finding],revised))
                pending[pending.FindIndex(c => c.Finding == decision.Finding)] = revised;
        }
    }

    private static CausalAssessment Bind(EvidencePair pair,CausalAssessment provided)
    {
        static string Phrase(IReadOnlyDictionary<string,string> choices,string text)
        {
            if (choices.TryGetValue(text,out var phrase)) return phrase;
            // A wrong-side or nonexistent reference can never stand in for
            // literal book text. Plain JSON providers may cite a full span.
            if (text is ['A' or 'B', >= '0' and <= '9', ..] && text[1..].All(char.IsAsciiDigit)) return "";
            return text;
        }
        return provided with
        {
            Observation=Phrase(pair.OriginalPhrases,provided.Observation),
            Conclusion=Phrase(pair.OriginalPhrases,provided.Conclusion),
            Condition=Phrase(pair.OpposingPhrases,provided.Condition),
            Actual=provided.Actual is null or "NONE" or "null" ? null : Phrase(pair.OpposingPhrases,provided.Actual)
        };
    }

    // Give the model short references to intact spans, never an invented
    // description. Free quotations must pass the same single-occurrence check.
    private static Dictionary<string,string> Phrases(string text,string prefix,string? cue,string? topic)
    {
        var choices = new Dictionary<string,string>(StringComparer.Ordinal);
        void Add(string? candidate)
        {
            var phrase = candidate?.Trim();
            if (choices.Count == PhraseLimit || phrase == null || choices.ContainsValue(phrase) ||
                !PerspectiveEvidence.UniqueCue(text,phrase)) return;
            choices.Add(prefix+(choices.Count+1),phrase);
        }
        if (prefix == "A" && cue != null && PerspectiveEvidence.UniqueCue(text,cue))
        {
            var split = text.IndexOf(cue,StringComparison.Ordinal)+cue.Length;
            Add(text[..split]);
            Add(text[split..]);
        }
        foreach (var sentence in FullBookCompiler.Sentences(text)) Add(sentence);
        foreach (var focus in new[] { cue,topic })
        {
            if (focus == null || !PerspectiveEvidence.UniqueCue(text,focus)) continue;
            Add(focus);
            var at = text.IndexOf(focus,StringComparison.Ordinal);
            var end = at+focus.Length;
            Add(text[..end]);
            Add(text[end..]);
            Add(text[..at]);
        }
        return choices;
    }

    private const string CausalPrompt = """
        NUMA_CAUSAL_REVIEW. You have two passages per dispute. Reconstruct the facts at the
        moment of the original quote. Compare the original conclusion with the actual facts.
        Return one JSON object. Its assessments array must have ONE record per dispute.
        Each record has exactly two fields: "number" (copy the integer from the input field "number")
        and "causality" (a JSON object).
        In causality select the following eight values. Use ONLY short codes, NO quotations.
        observation: select one A code from originalPhrases for the apparent evidence.
        conclusion: select a second A code from originalPhrases for the resulting inference.
        condition: select one B code from opposingPhrases for the cause or constraint.
        actual: select a B code from opposingPhrases for what was really true THEN. Use NONE
        if it is not stated. Consider the last sentence. A defect alone is not the true value.
        mechanism: instrument, appearance, identity, document, access, testimony, intent or other.
        timing: already if the condition existed when the observation was made, later if the
        condition came into force afterwards, unknown if its start is unclear.
        feasibility: possible, impossible or unknown for the original conclusion at the time.
        effect: contradicts when incompatible with reality, undermines when unreliable but
        possibly correct, confirms when supported or independent when unrelated.
        Check that observation and conclusion BOTH begin with A and differ. Condition must
        begin with B. Each code has just two characters except NONE. Use lower case for
        mechanism, timing, feasibility and effect. An earlier condition discovered later
        still counts as already. A subsequent change does not contradict a past fact.
        """;
}
