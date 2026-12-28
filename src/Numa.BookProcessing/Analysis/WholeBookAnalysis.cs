using System.Text.Json.Serialization;
using Numa.Web.Services;

namespace Numa.BookStudio;

public static partial class WholeBookAnalysis
{
    internal static async Task<LiteraryAnalysis.Result> ReadAsync(ImportedBook source,LiteraryReading reading,
        IStoryProvider provider,string cache,string? priority,IProgress<StudioProgress>? progress,CancellationToken token,
        string depth="standard")
    {
        reading = await EvidenceGaps.RevisitAsync(source,reading,provider,cache,progress,token);
        var close = await CloseReading.AssessAsync(source,reading,provider,cache,priority,progress,token);
        reading = await EditorialEvidenceChecks.CheckCloseAsync(reading,close,provider,cache,token);
        reading = await AssessAsync(source,reading,provider,cache,progress,token,depth);
        return await LiteraryAnalysis.AnalyzeAsync(source,reading,provider,cache,progress,token);
    }

    internal sealed record Proposal(string Category,int Earlier,int Later,string Interpretation,string Alternative);
    private sealed record Draft([property:JsonConverter(typeof(LiteraryRows<Proposal>))] List<Proposal?> Findings);
    private sealed record Candidate(int Id,Proposal Finding);
    internal sealed record Verdict(int Id,string Decision,string Reason,int Challenge=0);
    private sealed record Decisions([property:JsonConverter(typeof(LiteraryRows<Verdict>))] List<Verdict?> Verdicts);
    private sealed record Correction(Candidate Original,string Objection);
    private sealed record Revision(int Id,string Interpretation,string Alternative);
    private sealed record Changes([property:JsonConverter(typeof(LiteraryRows<Revision>))] List<Revision?> Revisions);

    private const string Read = """
        NUMA_WHOLE_BOOK. Read the ordered excerpts in the manuscript's language as an independent literary editor.
        Consider the beginning, turning points and ending together. Use only requested categories.
        For each category, find the two passages that best demonstrate the pattern, even when vocabulary changes.
        Explain precisely how the later passage changes or complicates the earlier reading. Distinguish testimony,
        narrator and viewpoint from established events. Treat narrative purpose as a tentative reading of the text.
        Never infer a real author's state of mind. Never give a character later knowledge at the earlier moment.
        Use one-based excerpt indices, earlier < later, preferably different chapters. Give a materially different
        plausible alternative for each claim. State which implication would be different. A synonym or restatement
        is not a competing reading. No new events. Omit unsupported claims. Empty findings are allowed.
        Return {"findings":[{"category":"theme","earlier":1,"later":5,"interpretation":"...","alternative":"..."}]}.
        Consider all four categories separately and give one finding per supported category, up to four.
        Interpretation <= 360 characters, alternative <= 300.
        """;
    private const string JudgeRules = """
        NUMA_WHOLE_CRITIC. Independently test each proposed interpretation against the complete supplied selection.
        Search the other excerpts for a counterexample. Verify that BOTH named excerpts support the claimed change,
        that speaker, object, chronology and knowledge are correct and no event or psychology was invented.
        Similar words alone do not prove a pattern. Distinguish an intentional echo from a plausible coincidence.
        Return one verdict per supplied id. "supported" needs a persuasive reading that fits both passages better
        than the alternative. Use "ambiguous" for competing defensible readings or uncertain narrative intent.
        Use "revise" only for repairable wording with valid citations. Use "withheld" for unsupported claims.
        Challenge is the index of a DISTINCT excerpt complicating the claim, or 0 if none. Explain your judgment
        concretely in the manuscript's language in <= 360 characters. Use no more than one sentence.
        """;
    private const string Judge = JudgeRules + "\n" +
        """Return {"verdicts":[{"id":1,"decision":"ambiguous","reason":"...","challenge":0}]}.""";
    private const string Correct = """
        NUMA_WHOLE_REVISION. Revisit only the disputed readings in light of each objection. Preserve the category,
        earlier and later indices. Reduce the interpretation to the precise change supported by BOTH excerpts.
        Each reading should take one short sentence. Correct only the alternative if the main claim is sound.
        Avoid explanatory details from outside the two excerpts. The competing reading must change the conclusion,
        not invent an event. If the cause is unknown, contrast the plausible implications of an observed detail.
        Use the manuscript's language. Omit unsupported claims. Use only the original id for each correction.
        Return {"revisions":[{"id":1,"interpretation":"...","alternative":"..."}]}.
        """;

    // The full cast pass has already scanned each window. These two readers
    // are independent: neither sees the other's claims or any answer key.
    internal static async Task<LiteraryReading> AssessAsync(ImportedBook source,LiteraryReading reading,
        IStoryProvider provider,string cache,IProgress<StudioProgress>? progress,CancellationToken token,
        string depth="standard")
    {
        token.ThrowIfCancellationRequested();
        if (LiteraryAnalysis.Problems(reading,source) is [var fault,..]) throw new InvalidDataException(fault);
        if (reading.WholeBook != null) return reading;
        depth=WholeBookHierarchy.Normalize(depth);
        var panels=Select(source,reading,token,depth);
        if (panels[0].Length==0) return reading;
        var sequences=new List<SequenceReading>();
        var findings=new List<WholeBookFinding>();
        var seen=new HashSet<(string,string,string)>();
        int rejected=0;
        foreach (var (number,passages) in panels.Index())
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Comparing narrative sequences",number,panels.Length,
                $"{depth} review · {passages.Length} excerpts in this selection. Each selection allows two initial readings and bounded verification."));
            var ids=passages.Select(p=>p.Evidence.ParagraphId).ToArray();
            if (ids.Length<2)
            {
                sequences.Add(new(ids,0,0,0));
                continue;
            }
            var report=await AssessPanelAsync(source,passages,provider,cache,progress,token,seen,number>0);
            findings.AddRange(report.Findings);
            rejected+=report.Rejected;
            sequences.Add(new(ids,report.Proposals,report.Findings.Count,report.Unverified));
        }
        var selected=panels.SelectMany(p=>p).DistinctBy(p=>p.Evidence.ParagraphId).ToDictionary(p=>p.Evidence.ParagraphId);
        var evidence=source.Chapters.SelectMany(c=>c.Paragraphs).Where(p=>selected.ContainsKey(p.Id))
            .Select(p=>selected[p.Id].Evidence).ToArray();
        var review=new WholeBookReview(2,source.Sha256,source.Chapters.Count,selected.Values.DistinctBy(p=>p.Chapter).Count(),
            evidence.Length,sequences.Sum(p=>p.Proposals),rejected,sequences.Sum(p=>p.Unverified),findings) {Evidence=evidence};
        return Apply(reading,review with {Hierarchy=WholeBookHierarchy.Build(source,reading,review,depth,sequences,token)});
    }

    private static async Task<WholeBookReview> AssessPanelAsync(ImportedBook source,Passage[] passages,
        IStoryProvider provider,string cache,IProgress<StudioProgress>? progress,CancellationToken token,
        HashSet<(string,string,string)> seen,bool sequence)
    {
        var entries = passages.Select((p,i) => new Entry(i+1,p.Chapter,p.Evidence.Quote)).ToArray();
        var writer = new StudioModelCalls(LiteraryAnalysis.Extractor(provider),Directory.CreateDirectory(cache).FullName);
        var critic = new StudioModelCalls(LiteraryAnalysis.Critic(provider),cache);
        var candidates = new List<Candidate>();
        var decisions = new Dictionary<int,WholeBookFinding>();
        var changes = new List<Correction>();
        int rejected = 0, unverified = 0;
        var perspectives = new[]
        {
            new { categories=new[] { "theme","motif","foreshadowing","intent" },
                focus=sequence ? "Compare the sequence with its distant anchors. Test symbols, setup, payoff, changing stakes and unresolved questions." :
                    "Track recurring images, the underlying question, early signals with a later payoff and possible narrative purpose." },
            new { categories=new[] { "subtext","reliability","ambiguity","conflict" },
                focus=sequence ? "Compare parallel journeys and contradictions. Separate flashback, report or memory from when the event occurred or became known." :
                    "Test speech against conduct, conflicting accounts, narrators, competing loyalties and unresolved alternatives." }
        };

        // Single attempts include a reusable rejection checkpoint. Recover
        // good rows independently without transferring a verdict between IDs.
        async Task<T?> Request<T>(StudioModelCalls calls,string stage,string prompt,object input,
            Func<T,bool> fits,int maxTokens) where T:class
        {
            try
            {
                return await calls.ReadAsync<T>(stage,StoryTask.Reasoning,prompt,input,item =>
                {
                    if (!fits(item)) throw new InvalidDataException("The whole-book review exceeds its evidence budget.");
                },token,maxTokens:maxTokens,singleAttempt:true,structured:true);
            }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex,true))
            {
                unverified++;
                return null;
            }
        }

        var retry = new List<string>();
        void Collect(Draft draft,string[] categories)
        {
            foreach (var p in draft.Findings)
            {
                if (p == null || !categories.Contains(p.Category) || p.Earlier < 1 || p.Later > entries.Length ||
                    p.Earlier >= p.Later || !DistinctReadings(p.Interpretation,p.Alternative))
                    { rejected++; continue; }
                if (!seen.Add((p.Category,Cite(p.Earlier).ParagraphId,Cite(p.Later).ParagraphId))) continue;
                candidates.Add(new(candidates.Count+1,p));
            }
        }
        foreach (var lens in perspectives)
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Reviewing the whole book",candidates.Count,2*PerPass,lens.focus));
            var draft = await Request<Draft>(writer,"whole-book interpretations",Read,
                new { source.Sha256,lens.categories,lens.focus,entries },d => d.Findings is { Count: <= PerPass },1500);
            if (draft == null || draft.Findings.Count == 0) continue;
            int before = candidates.Count;
            Collect(draft,lens.categories);
            if (before == candidates.Count) retry.AddRange(lens.categories);
        }
        // A completely malformed batch earns one compact reread from
        // original evidence. Never retry a valid empty set or a refusal.
        if (retry.Count > 0)
        {
            var prompt = Read + "\nThe earlier rows failed validation. Use one short sentence per field " +
                "(under 180 characters). Check that the earlier number is smaller. Prefer the clearest examples.";
            var recovered = await Request<Draft>(writer,"whole-book evidence recovery",prompt,
                new { source.Sha256,categories=retry,entries },d => d.Findings is { Count: <= PerPass },1150);
            if (recovered != null) Collect(recovered,retry.ToArray());
        }

        StudioEvidence Cite(int index) => passages[index-1].Evidence;
        async Task ReviewAsync(IReadOnlyList<Candidate> items,bool revised,bool missing=false)
        {
            if (items.Count == 0) return;
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Checking interpretations",0,items.Count,
                revised ? "Rechecking corrected interpretations." : "Looking for contrary evidence across chapters."));
            var prompt = missing || revised
                ? JudgeRules + "\n" + (missing ? "The previous check omitted these IDs. " : "Check the corrected text independently. ") +
                    "Return exactly " + items.Count +
                    " objects in the verdicts array, one for each of " + string.Join(", ",items.Select(i => i.Id)) +
                    ". Each object requires id, decision, reason and challenge. Copy each original id once."
                : Judge;
            var reply = await Request<Decisions>(critic,"whole-book judgments",prompt,
                new { source.Sha256,entries,items,revised },d => d.Verdicts is { Count: <= 2*PerPass },2200);
            if (reply == null) return;
            var rows = reply.Verdicts.OfType<Verdict>().ToLookup(v => v.Id);
            rejected += reply.Verdicts.Count(v => v == null || !items.Any(i => i.Id == v.Id));
            var omitted = new List<Candidate>();
            foreach (var item in items)
            {
                var p = item.Finding;
                if (!revised && !missing && !rows.Contains(item.Id))
                {
                    omitted.Add(item);
                    continue;
                }
                if (rows[item.Id].ToArray() is not [var v] || !StudioSource.Short(v.Reason,360) ||
                    v.Decision is not ("supported" or "ambiguous" or "withheld" or "revise") ||
                    v.Challenge < 0 || v.Challenge > entries.Length || v.Challenge == p.Earlier || v.Challenge == p.Later)
                {
                    rejected++;
                    continue;
                }
                var decision = v.Decision;
                if (decision == "revise")
                {
                    if (!revised) changes.Add(new(item,v.Reason));
                    decision = "withheld";
                }
                if (decision == "supported" && p.Category is "intent" or "ambiguity") decision = "ambiguous";
                decisions[item.Id] = new(p.Category,p.Interpretation,p.Alternative,decision,v.Reason,
                    Cite(p.Earlier),Cite(p.Later),v.Challenge == 0 ? null : Cite(v.Challenge),revised);
            }
            // Retry omitted IDs only once. Never submit a refused, disputed,
            // duplicated or already reviewed ID for another opinion.
            if (omitted.Count > 0) await ReviewAsync(omitted,false,missing:true);
        }
        async Task CheckEvidenceAsync(bool revised)
        {
            var claims = decisions.Where(p => p.Value.Revised == revised && p.Value.Decision != "withheld").Select(p =>
                new EditorialEvidenceChecks.Claim(p.Key,p.Value.Category,p.Value.Interpretation,p.Value.Alternative,
                    p.Value.Earlier.Quote,p.Value.Later.Quote,p.Value.Reason)
                    { Counterevidence=p.Value.Challenge?.Quote }).ToArray();
            var checks = await EditorialEvidenceChecks.VerifyAsync(claims,critic,token);
            foreach (var claim in claims)
            {
                var item = decisions[claim.Id] with { Verification=checks.GetValueOrDefault(claim.Id) };
                if (!Verified(item))
                {
                    if (item.Verification == null) rejected++;
                    item = item with { Decision="withheld",Reason=item.Verification switch
                    {
                        null => "The critic did not supply verifiable wording for both passages.",
                        { Passed:false } failed => failed.Reason,
                        _ => "The reading refers to a figure missing from the cited passages."
                    }};
                    // The initial review must have permitted this pair. Neither an
                    // explicit refusal nor missing evidence authorizes a rewrite.
                    if (!revised && item.Verification is {Indexed:false})
                        changes.Add(new(candidates.Single(c => c.Id == claim.Id),item.Reason));
                }
                decisions[claim.Id] = item;
            }
        }

        await ReviewAsync(candidates,false);
        await CheckEvidenceAsync(false);
        if (changes.Count > 0)
        {
            var corrections = changes.Select(c => new
            {
                c.Original.Id, c.Original.Finding, c.Objection,
                earlier=Cite(c.Original.Finding.Earlier).Quote, later=Cite(c.Original.Finding.Later).Quote
            }).ToArray();
            var revision = await Request<Changes>(writer,"whole-book corrections",Correct,
                new { source.Sha256,changes=corrections },r => r.Revisions is { Count: <= 2*PerPass },2300);
            if (revision != null)
            {
                var repairs = new List<Candidate>();
                foreach (var group in revision.Revisions.GroupBy(r => r?.Id))
                {
                    if (group.ToArray() is not [{ } row] || !DistinctReadings(row.Interpretation,row.Alternative) ||
                        changes.Find(c => c.Original.Id == row.Id)?.Original is not { } old ||
                        StudioSource.Key(row.Interpretation) == StudioSource.Key(old.Finding.Interpretation) &&
                        StudioSource.Key(row.Alternative) == StudioSource.Key(old.Finding.Alternative))
                    { rejected += group.Count(); continue; }
                    repairs.Add(new(row.Id,old.Finding with { Interpretation=row.Interpretation,Alternative=row.Alternative }));
                }
                await ReviewAsync(repairs,true);
                await CheckEvidenceAsync(true);
            }
        }
        var findings = decisions.OrderBy(pair => pair.Key).Select(pair => pair.Value).ToArray();
        var review = new WholeBookReview(2,source.Sha256,source.Chapters.Count,entries.DistinctBy(e => e.Chapter).Count(),
            entries.Length,candidates.Count,rejected,unverified,findings) { Evidence=passages.Select(p => p.Evidence).ToArray() };
        return review;
    }

    internal static LiteraryReading Apply(LiteraryReading reading,WholeBookReview review)
    {
        // Only raise the retrieval priority of an already grounded source
        // observation. Do not copy the finding into dialogue or story facts.
        var supported = review.Findings.Where(f => f.Decision == "supported")
            .SelectMany(f => new[] { f.Earlier,f.Later }).ToLookup(e => e.ParagraphId);
        return reading with
        {
            WholeBook = review,
            Observations = reading.Observations.Select(o => o.Basis == "source" &&
                supported[o.Evidence.ParagraphId].Any(e => e.Quote.Contains(o.Evidence.Quote,StringComparison.Ordinal))
                ? o with { Importance=3 } : o).ToArray()
        };
    }
}
