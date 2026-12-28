using System.Text.Json.Serialization;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal static partial class CharacterStudies
{
    private sealed record Objection(int Number,int Source,string Anchor,string Alternative);
    private sealed record Objections([property:JsonConverter(typeof(LiteraryRows<Objection>))] List<Objection?> Challenges);
    private sealed record Judgment(int Number,string Support,string Counter,string Reason,bool? FactTrueThen,string Decision);
    private sealed record Judgments([property:JsonConverter(typeof(LiteraryRows<Judgment>))] List<Judgment?> Decisions);
    private sealed record Position(int Number,int Chapter,string Quote,string Aspect,string Basis,string? Kind,
        string? Topic,string? Cue,string? Other,string? Aim,string? Interpretation);

    private static async Task ChallengeAsync(Dictionary<string,CharacterStudy> studies,List<Timeline> fresh,
        IReadOnlySet<StudioEvidence> citations,string hash,StudioModelCalls examiner,StudioModelCalls arbiter,
        IProgress<StudioProgress>? progress,CancellationToken token)
    {
        var inquiries = fresh.Where(t => studies.ContainsKey(t.Actor.Id))
            .Select(t => new Inquiry(t,studies[t.Actor.Id],Targets(studies[t.Actor.Id],t,citations)))
            .Where(i => i.Targets.Length > 0)
            .OrderByDescending(i => i.Targets.Sum(n => Priority(i.Study.Findings[n])))
            .ThenBy(i => i.Timeline.Actor.Id,StringComparer.Ordinal).Take(DebateActors).ToArray();
        foreach (var (index,inquiry) in inquiries.Index())
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Checking counterevidence",index,inquiries.Length,
                "Testing a character’s interpretation against earlier and later passages."));
            var study = inquiry.Study;
            var debate = await DebateAsync(inquiry,citations,examiner,arbiter,token);
            if (debate == null) continue;
            var timeline = inquiry.Timeline;
            studies[timeline.Actor.Id] = study with
            {
                Version=debate.Version == 2 ? CausalVersion : DebateVersion,
                Debate=debate with { EvidenceHash=EvidenceHash(study,timeline,hash,debate) }
            };
        }
    }

    private static Position Describe(Inquiry inquiry,int index)
    {
        var claim = inquiry.Study.Findings[index];
        var source = inquiry.Timeline.Moments.Single(m => m.Observation.Evidence == claim.Evidence);
        var other = claim.Toward == null ? null : source.Others.Single(p => p.Id == claim.Toward).Name;
        return new(index+1,claim.Chapter,claim.Evidence.Quote,claim.Aspect,claim.Basis,
            claim.Perspective?.Kind,claim.Perspective?.Topic,claim.Perspective?.Cue,other,claim.Aim,
            claim.Perspective == null && claim.Aim == null ? claim.Statement : null);
    }

    private static async Task<CharacterDebate?> DebateAsync(Inquiry inquiry,IReadOnlySet<StudioEvidence> citations,
        StudioModelCalls examiner,StudioModelCalls arbiter,CancellationToken token)
    {
        var viewpoint = inquiry.Timeline.Actor.Name;
        var passages = OpposingPassages(inquiry,citations,token);
        var findings = inquiry.Targets.Select(i => Describe(inquiry,i)).ToArray();
        var alternatives = passages.Where(p => findings.Any(f => f.Chapter != p.Chapter)).ToArray();
        var proposals = findings.Select(p => new
        {
            p.Number,p.Chapter,p.Quote,p.Aspect,p.Basis,p.Kind,p.Topic,p.Cue,p.Other,p.Aim,p.Interpretation,
            allowedSources=alternatives.Where(a => a.Chapter != p.Chapter).Select(a => a.Source).ToArray()
        }).ToArray();
        Objections report;
        try
        {
            report = await examiner.ReadAsync<Objections>("character challenge",StoryTask.Reasoning,ChallengePrompt,
                new { viewpoint,findings=proposals,passages=alternatives },v =>
                    StudioSource.Require(v.Challenges is { Count:<=DebateFindings*2 },"Supply one objection per finding."),
                token,maxTokens:1200,singleAttempt:true,structured:true);
        }
        catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex))
        {
            return new(1,findings.Length,findings.Length,[]);
        }
        catch (InvalidDataException) when (examiner.CacheOnlyMode)
        {
            // Earlier drafts may have no challenge checkpoint at all.
            return null;
        }
        var pending = new List<CharacterChallenge>();
        var unknown = report.Challenges.Any(o => o == null || !inquiry.Targets.Contains(o.Number-1));
        int unverified = 0;
        foreach (var position in findings)
        {
            var objections = report.Challenges.OfType<Objection>().Where(o => o.Number == position.Number).ToArray();
            if (objections.Length == 0)
            {
                if (unknown) unverified++;
                continue;
            }
            if (objections is not [var objection] || objection.Source < 1 || objection.Source > passages.Length)
            {
                unverified++;
                continue;
            }
            var other = passages[objection.Source-1];
            var evidence = inquiry.Timeline.Direct.First(o =>
                o.Chapter == other.Chapter && o.Evidence.Quote == other.Quote).Evidence;
            var challenge = new CharacterChallenge(position.Number-1,evidence,other.Chapter,
                objection.Alternative,"unresolved",UnresolvedReason) { Anchor=objection.Anchor };
            if (ValidChallenge(inquiry.Study.Findings[challenge.Finding],challenge)) pending.Add(challenge);
            else unverified++;
        }

        // A failed search is not a veto. Once an actual objection is grounded,
        // however, it takes a separately supported ruling to clear the finding.
        bool causal = pending.Count != 0 &&
            await DecideAsync(inquiry,viewpoint,passages,pending,arbiter,token);
        unverified += pending.Count(c => c.Decision == "unresolved");
        return new(causal ? 2 : 1,findings.Length,unverified,pending.ToArray());
    }

    private static async Task<bool> DecideAsync(Inquiry inquiry,string viewpoint,Passage[] passages,
        List<CharacterChallenge> pending,StudioModelCalls arbiter,CancellationToken token)
    {
        var disputes = pending.Select(c =>
        {
            var p = Describe(inquiry,c.Finding);
            return new
            {
                p.Number,p.Chapter,p.Quote,p.Aspect,p.Basis,p.Kind,p.Topic,p.Cue,p.Other,p.Aim,p.Interpretation,
                c.CounterChapter,counterexample=c.Counterexample.Quote,c.Anchor,c.Alternative,
                readingOrder=c.CounterChapter > p.Chapter ? "quote then counterexample" : "counterexample then quote",
                question=p.Kind == "knows"
                    ? $"When chapter {p.Chapter} took place, was the information correct? Distinguish a subsequent change from an original mistake."
                    : $"Did the character actually experience the stated act or thought in chapter {p.Chapter}?"
            };
        }).ToArray();
        const string oldStage = "character adjudication";
        const string stage = "character adjudication with evidence";
        const StoryTask task = StoryTask.Reasoning;
        var context = passages.Where(p => !disputes.Any(d => p.Quote == d.Quote || p.Quote == d.counterexample));
        var input = new { viewpoint,disputes,passages=context.ToArray() };
        // A paid verdict or refusal from a previous import is still binding.
        // Fresh requests have a distinct key so resuming at the causal review
        // does not mistake a completed judgment for an older study.
        var legacy = !arbiter.HasCheckpoint(stage,task,LegacyAdjudicationPrompt,input) &&
            (arbiter.HasCheckpoint(oldStage,task,LegacyAdjudicationPrompt,input) ||
             await arbiter.ReadRejectionAsync(oldStage,task,LegacyAdjudicationPrompt,input,token) != null);
        Judgments verdict;
        try
        {
            verdict = await arbiter.ReadAsync<Judgments>(legacy ? oldStage : stage,task,
                LegacyAdjudicationPrompt,input,v =>
                    StudioSource.Require(v.Decisions is { Count:<=DebateFindings*2 },"Supply one judgment per dispute."),
                token,maxTokens:1500,singleAttempt:true,structured:true);
        }
        catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex) || arbiter.CacheOnlyMode)
        {
            return !legacy;
        }

        var decisions = new List<CharacterChallenge>();
        for (int i = 0; i < pending.Count; i++)
        {
            var original = pending[i];
            var matches = verdict.Decisions.OfType<Judgment>().Where(d => d.Number == original.Finding+1).ToArray();
            if (matches is not [var judgment] ||
                judgment.Decision is not ("changed" or "withheld" or "upheld" or "uncertain")) continue;
            var finding = inquiry.Study.Findings[original.Finding];
            var (decision,known) = CausalAssessment.Resolve(finding.Perspective?.Kind,
                judgment.Decision,judgment.FactTrueThen);
            var decided = original with { Decision=decision,Reason=judgment.Reason,
                FactTrueThen=known,Support=judgment.Support,Counter=judgment.Counter };
            if (!ValidChallenge(finding,decided)) continue;
            if (legacy) pending[i] = decided;
            else decisions.Add(decided);
        }
        if (decisions.Count != 0)
            await AssessCausesAsync(inquiry,decisions,pending,arbiter,token);
        return !legacy;
    }

    private const string ChallengePrompt = """
        NUMA_CHARACTER_CHALLENGE. Act as a skeptical literary editor. For each finding, find the
        strongest objection in passages. Even a seemingly certain identification can be wrong.
        Flag a correction, a changed rule, a later discovery, a denial or a possible change of mind
        that calls the earlier interpretation into question. The next editor will decide whether
        the objection actually defeats it. Distinguish private belief from fact and from what
        someone else heard. A shared word or mere silence is insufficient.
        Return one JSON object with a challenges array. Each challenge has four fields:
        number = the integer number from findings.
        source = the integer from allowedSources identifying the most relevant opposing passage.
        anchor = copy 2 to 6 consecutive words exactly from that passage's quote, never from the finding.
        alternative = a competing explanation in the manuscript language. One short sentence, 12 to 140 characters.
        Check spelling and source. Omit findings with no supported challenge. Use at most one
        challenge per finding. Always wrap the array in the object, even when it is empty.
        """;

    internal const string LegacyAdjudicationPrompt = """
        NUMA_CHARACTER_ADJUDICATION. Answer each dispute's question as an independent literary editor.
        Read both quotations in the supplied reading order. Decide what was true at the original
        moment. A later account of a pre-existing fact can expose a mistake. A subsequent change
        cannot invalidate an earlier observation. Never place a later event before the original
        without explicit evidence. The alternative is a proposal and may be wrong.
        Return one JSON object with a decisions array. Every item requires ALL SIX fields:
        number = the integer copied from the dispute
        support = copy a few consecutive words from "quote" verbatim
        counter = copy a few consecutive words from "counterexample" verbatim
        reason = one short sentence explaining the timing and evidence (12 to 140 characters).
        factTrueThen = for kind knows, answer the question with a JSON boolean. Was the original
        information factually true at the time? Use false if the person made a mistake, even if
        they discovered it later. Use true if the facts were accurate then, including a rule later
        superseded. Use null if impossible to tell or for kinds other than knows.
        decision = withheld, upheld, changed or uncertain
        For false use withheld. Use changed only if the original was valid AND a later event
        changed the circumstances or position. Use upheld if the original still stands.
        Use uncertain for an unresolved ambiguity. A person can genuinely suspect, believe,
        hear or say something false. A later refutation does not erase that act.
        Verify that support occurs in quote and counter occurs in counterexample. Both phrases
        must be unique and 3–120 characters long. Preserve spelling. Always include reason in
        the manuscript language, even when the answer seems obvious.
        """;
}
