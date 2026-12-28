using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed record EditorialEvidence(string EarlierWords,string LaterWords,string Difference,
    bool Chronology,bool Quantities,bool Ownership,bool Participants,bool Causality,bool Distinct,bool Grounded,
    string Reason)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool Indexed { get; init; }
    internal bool Passed => Chronology && Quantities && Ownership && Participants && Causality && Distinct && Grounded;
}

internal static partial class EditorialEvidenceChecks
{
    internal sealed record Claim(int Id,string Category,string Interpretation,string Alternative,
        string Earlier,string Later,string Justification)
    {
        [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
        public string? Counterevidence { get; init; }
    }
    private sealed record Answer(int Id,EditorialEvidence Check);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
    private sealed record AnswerId(int Id);
    private sealed class AnswerRowsAttribute : JsonConverterAttribute
    {
        public override JsonConverter CreateConverter(Type typeToConvert) => new LiteraryRows<Answer>
        {
            RejectAbove=6, UniqueId=row=>row.Deserialize<AnswerId>(StudioModelCalls.Options)?.Id
        };
    }
    private sealed record Results([property:AnswerRows] List<Answer?> Checks);

    private const string Instructions = """
        NUMA_TEXTUAL_EVIDENCE. Check each claim from scratch against ONLY its own ordered excerpts.
        Do not assume the previous reviewer is right. Return one check per id. Use the source language.
        earlierWords and laterWords are exact continuous, discriminating phrases copied from the respective
        excerpts, up to 160 characters each. Use an empty earlierWords only when earlier is empty.
        chronology: distinguish when events occurred, were recalled or learned. Never grant later knowledge early.
        quantities: check each count, unit, comparison and direction of change, including numbers written out in words.
        ownership: distinguish owner, user, custodian, lender, transfer and intention. Check which object it was.
        participants: check actor, speaker, listener and observer separately. Testimony does not establish truth.
        causality: distinguish sequence or resemblance from demonstrated cause, doing from undoing an action.
        distinct: do the two readings make different claims? Reject synonyms, restatements and unsupported inventions.
        difference: state the point of disagreement in one sentence. If alternative is empty use "" and distinct=true.
        grounded: are both passages really needed and correctly cited? Check interpretation AND justification.
        Optional counterevidence can support the critic's objection or qualification. It cannot replace either citation.
        Reject factual assertions, claims of contradiction or attribution of motive beyond the evidence.
        Set a test true when satisfied or inapplicable. If in doubt set false. Give a reason under 220 characters.
        Return {"checks":[{"id":1,"check":{"earlierWords":"...","laterWords":"...","difference":"...",
        "chronology":true,"quantities":true,"ownership":true,"participants":true,"causality":true,
        "distinct":true,"grounded":true,"reason":"..."}}]}. Use only the requested ids.
        """;

    internal static async Task<Dictionary<int,EditorialEvidence>> VerifyAsync(IReadOnlyList<Claim> claims,
        StudioModelCalls critic,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (claims.Count > 18 || claims.DistinctBy(c=>c.Id).Count()!=claims.Count)
            throw new InvalidDataException("An evidence review needs up to 18 distinct claims.");
        var result = new Dictionary<int,EditorialEvidence>();
        int recoveries=0;
        foreach (var group in claims.Chunk(3))
        {
            token.ThrowIfCancellationRequested();
            List<Claim> damaged=[];
            try
            {
                var response = await critic.ReadAsync<Results>("textual evidence",StoryTask.Reasoning,Instructions,
                    new { claims=group },_=>{},token,maxTokens:1800,singleAttempt:true,structured:true);
                // LiteraryRows bounds the envelope. A deliberately empty
                // or oversized list cannot authorize an additional request.
                if (response.Checks is not { Count:>0 }) continue;
                var rows = response.Checks.OfType<Answer>().ToLookup(r => r.Id);
                foreach (var claim in group)
                {
                    // A missing, duplicated or refused row cannot be treated
                    // as permission to seek a second verdict.
                    if (rows[claim.Id].ToArray() is not [{ Check:{ } evidence }]) continue;
                    if (Valid(evidence,claim.Earlier,claim.Later,claim.Alternative))
                        result.Add(claim.Id,evidence with {Indexed=false});
                    else if (evidence.Passed && Overlong(claim,evidence)) damaged.Add(claim);
                }
            }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex,true))
            {
                damaged.AddRange(group);
            }
            if (damaged.Count>0 && recoveries<RecoveryLimit)
            {
                token.ThrowIfCancellationRequested();
                if (await RecoverAsync(damaged,critic,result,token)) recoveries++;
            }
        }
        return result;
    }

    private static bool Exact(string text,string words,int limit=160)
    {
        if (!StudioSource.Short(words,limit) || words.Trim().Length < Math.Min(text.Trim().Length,6)) return false;
        int offset = text.IndexOf(words,StringComparison.Ordinal);
        return offset >= 0 && offset == text.LastIndexOf(words,StringComparison.Ordinal);
    }

    internal static bool Valid(EditorialEvidence e,string earlier,string later,string alternative) =>
        (earlier.Length == 0 ? e.EarlierWords == "" : Exact(earlier,e.EarlierWords)) && Exact(later,e.LaterWords) &&
        StudioSource.Short(e.Reason,300) && (alternative.Length == 0 ? e.Difference == "" : StudioSource.Short(e.Difference,300));

    // Reject a quoted figure that occurs at neither endpoint, including
    // a substring of a different quantity. Units, word forms and direction
    // still require a critic.
    private static readonly Regex Figures = new(@"\p{Nd}+(?:[.,]\p{Nd}+)*",RegexOptions.NonBacktracking);
    internal static bool HasSourceFigures(string reading,string earlier,string later,EditorialEvidence? proof=null)
    {
        if (!Figures.IsMatch(reading)) return true;
        // The independent indexed challenge sees only the selected phrases.
        // A figure elsewhere in either excerpt cannot substantiate the claim.
        if (proof is { Indexed:true }) (earlier,later)=(proof.EarlierWords,proof.LaterWords);
        var numbers = Figures.Matches(earlier+" "+later).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
        return Figures.Matches(reading).All(m => numbers.Contains(m.Value));
    }

    internal static async Task<LiteraryReading> CheckCloseAsync(LiteraryReading original,LiteraryReading assessed,
        IStoryProvider provider,string cache,CancellationToken token)
    {
        if (assessed.Assessment is not { Findings.Count:>0 } assessment || assessment.Version != 1) return assessed;
        var claims = assessment.Findings.Select((f,i) => new Claim(i+1,f.Aspect,f.Interpretation,"",
            f.Earlier?.Quote ?? "",f.Evidence.Quote,"")).ToArray();
        var critic = new StudioModelCalls(LiteraryAnalysis.Critic(provider),cache);
        var reviews = await VerifyAsync(claims,critic,token);
        var findings = new List<ReadingInsight>();
        foreach (var claim in claims)
        {
            var finding = assessment.Findings[claim.Id-1];
            if (reviews.TryGetValue(claim.Id,out var check) && check.Passed &&
                HasSourceFigures(claim.Interpretation,claim.Earlier,claim.Later,check))
                findings.Add(finding with { Verification=check });
        }
        return CloseReading.Apply(original,assessment with { Version=2,Findings=findings.ToArray(),
            RejectedFindings=assessment.RejectedFindings+claims.Length-findings.Count });
    }
}
