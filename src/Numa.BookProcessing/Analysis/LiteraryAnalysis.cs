using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Independently selected server-side providers. Do not let a manuscript
// or a model response select the reviewer.
internal sealed class EditorialModels(IStoryProvider writer,IStoryProvider reviewer) : IStoryProvider
{
    internal IStoryProvider Reviewer { get; } = reviewer;
    internal EditorialSpecialist? Specialist { get; init; }
    public bool Enabled => writer.Enabled;
    public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
        CancellationToken cancellationToken=default) =>
        writer.AskAsync(task,instruction,input,maxTokens,cancellationToken);
    public Task<JsonElement?> AskStructuredAsync(StoryTask task,string instruction,object input,JsonElement schema,
        int maxTokens,CancellationToken cancellationToken=default) =>
        writer.AskStructuredAsync(task,instruction,input,schema,maxTokens,cancellationToken);
}

internal static partial class LiteraryAnalysis
{
    internal static IStoryProvider Extractor(IStoryProvider provider) =>
        provider is OpenRouterClient router ? router.ForLiteraryAnalysis(critique: false) : provider;

    internal static IStoryProvider Critic(IStoryProvider provider) =>
        provider is EditorialModels pair ? pair.Reviewer :
            provider is OpenRouterClient router ? router.ForLiteraryAnalysis(critique: true) : provider;

    internal sealed record Result(LiteraryReading Reading, List<ManuscriptThread> Threads);
    private sealed record Link(int From, int To, string Relation, string Interpretation,
        string Title, string Kind, string Start, string End, string? Participant = null,
        PreparedExploration? Choice = null, PreparedExploration? Alternative = null)
    {
        [JsonConverter(typeof(OptionalBehavior)), JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
        public BehaviorReading? Behavior { get; init; }
    }

    private sealed record Proposals([property:JsonConverter(typeof(LiteraryRows<Link>))] List<Link?> Links);
    private sealed record Proposal(Link[] Links,int Rejected);
    private sealed record Verdict(int Link, string Decision, string Reason, JsonElement? ApproveBehavior = null);
    private sealed record Omission(int From, int To, string Reason);
    private sealed record VerdictRows(JsonElement[] Verdicts, JsonElement? Missed = null);
    private sealed record Critique(List<Verdict> Verdicts,Omission? Missed,int Rejected);
    private sealed record Candidate(ManuscriptThread Thread, DevelopmentReview Review, int Weight);

    internal static bool Relation(string? value) => value == "unresolved" || LiteraryLink.SupportedRelation(value);

    internal static async Task<Result> AnalyzeAsync(ImportedBook source, LiteraryReading reading,
        IStoryProvider provider, string cache, IProgress<StudioProgress>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Problems(reading,source) is [var first, ..]) throw new InvalidDataException(first);
        var validate = StudioStoryThreads.ValidateAgainst(source);
        var writer = new StudioModelCalls(provider, Directory.CreateDirectory(cache).FullName);
        var reviewer = new StudioModelCalls(Critic(provider), cache);
        var candidates = new List<Candidate>();
        var findings = new List<DevelopmentReview>();
        int done = 0, unverified = 0, partial = 0, rejected = 0;
        var pairs = RecurringPassages.Find(source,token,reading.Observations);
        var extra = pairs.SelectMany(p => new[]{p.First,p.Last}).ToArray();
        var total = reading.Observations.Count + extra.Length;
        foreach (var batch in Batches(source, reading, token))
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Reviewing earlier events",done,total,
                "Comparing source evidence, private knowledge and possible consequences."));
            done += batch.Passages.Count(p => !p.Earlier);
            if (batch.Items.Length < 2) continue;
            try { await ExamineAsync(batch); }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex))
            {
                // Two invalid attempts cannot authorize a decision. Preserve other
                // independently checked groups and the underlying authored route.
                // Never convert credit, transport or cancellation failures to success.
                unverified++;
            }
        }
        foreach (var (pair,input) in Comparisons(source,pairs))
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Checking recurring details",done,total,"Rereading the surrounding exchanges."));
            try { await CompareAsync(input,pair,writer,reviewer,findings,token); }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex)) { unverified++; }
            done += 2;
        }

        async Task ExamineAsync(EvidenceBatch batch)
        {
            int rejectedHere = 0;
            var proposal = await ProposeAsync(batch, writer, validate, null, null, token);
            var review = await ReviewAsync(batch, proposal, reviewer, false, token);
            rejectedHere += proposal.Rejected + review.Rejected;
            Collect(batch, proposal, review, candidates, findings);
            var revise = review.Verdicts.Where(v => v.Decision == "revise")
                .Select(v => new { original = proposal.Links[v.Link-1], v.Reason }).ToArray();
            var requested = revise.Select(v=>(v.original.From,v.original.To)).ToHashSet();
            if (review.Missed is {} missed) requested.Add((missed.From,missed.To));
            if (requested.Count>0)
            {
                // One bounded repair cycle. No repair may substitute a new or
                // previously rejected pair for the one the critic requested.
                var revision = await ProposeAsync(batch,writer,validate,new { revise, review.Missed },requested,token);
                rejectedHere += revision.Rejected;
                if (revision.Links.Length>0)
                {
                    var checkedRevision = await ReviewAsync(batch,revision,reviewer,true,token);
                    rejectedHere += checkedRevision.Rejected;
                    Collect(batch,revision,checkedRevision,candidates,findings);
                }
            }
            if (rejectedHere>0) { partial++; rejected+=rejectedHere; }
        }

        // Choose among the entire book, including its ending. The compiler supports
        // at most 64 developments. Never claim that every proposal became playable.
        var ranked = candidates.OrderByDescending(c => c.Weight)
            .DistinctBy(c => c.Thread.Id).ToArray();
        var accepted = ranked.Take(64).ToArray();
        var retained = accepted.Select(c => c.Review)
            .Concat(findings)
            .Concat(ranked.Skip(64).Select(c => c.Review with
                { ThreadId=null, Decision="omit", Behavior=null, Reason="The edition has reached its limit of 64 developments." }))
            .Take(ReviewLimit).ToArray();
        progress?.Report(new("Literary review complete", done, total,
            $"{accepted.Length} developments retained, {accepted.Count(c => c.Thread.Connection != null)} with reviewed follow-ups."));
        return new(reading with { Comparisons=extra, Reviews=retained, UnverifiedGroups=unverified,
                PartialGroups=partial, RejectedLinks=rejected,
                OmittedThreads=Math.Max(0, ranked.Length - accepted.Length) },
            accepted.Select(c => c.Thread).ToList());
    }

    private static async Task<Proposal> ProposeAsync(EvidenceBatch batch, StudioModelCalls calls,
        Func<ManuscriptThread,string?> validate, object? correction, HashSet<(int,int)>? requested, CancellationToken token)
    {
        const string stage = "literary connections";
        var input = new { batch.Passages, correction };
        // Old checkpoints remain replayable without requesting new work.
        // Their reviews never authorize a public explanation.
        var legacy = calls.HasCheckpoint(stage,StoryTask.Reasoning,LinkPrompt,input);
        var prompt = legacy ? LinkPrompt : BehaviorLinkPrompt;
        var result=await calls.ReadAsync<Proposals>(stage, StoryTask.Reasoning, prompt, input, proposal =>
        {
            if (proposal.Links is not { Count: <= 4 })
                throw new InvalidDataException("Supply at most four compact developments.");
            // Optional commentary must fit within the existing request budget.
            if (JsonSerializer.SerializeToUtf8Bytes(proposal,JsonSerializerOptions.Web).Length > 32*1024)
            {
                for (int i=0;i<proposal.Links.Count;i++)
                    if (proposal.Links[i] is { Behavior:not null } link) proposal.Links[i]=link with { Behavior=null };
                if (JsonSerializer.SerializeToUtf8Bytes(proposal,JsonSerializerOptions.Web).Length > 32*1024)
                    throw new InvalidDataException("Supply at most four compact developments.");
            }
            var pairs = proposal.Links.OfType<Link>().ToLookup(l=>(l.From,l.To));
            for (int i=0;i<proposal.Links.Count;i++)
            {
                var link=proposal.Links[i];
                if (link == null || !Ordered(batch,link.From,link.To) || pairs[(link.From,link.To)].Count()!=1 ||
                    requested?.Contains((link.From,link.To))==false ||
                    !Relation(link.Relation) || !StudioSource.Short(link.Interpretation,320))
                {
                    proposal.Links[i]=null;
                    continue;
                }
                if (link.Behavior is { } reading && (legacy || link.Relation == "unresolved" ||
                    batch.Items[link.From-1].Basis != "source" || batch.Items[link.To-1].Basis != "source" ||
                    !reading.SupportedBy(batch.Items[link.From-1].Evidence.Quote,batch.Items[link.To-1].Evidence.Quote)))
                    link=link with { Behavior=null };
                if (link.Choice is null && (link.Alternative != null || link.Participant != null) ||
                    link.Choice is { IsValid: false } || link.Alternative is { IsValid: false } ||
                    validate(Thread(batch,link)) != null)
                {
                    // A malformed optional action cannot authorize play. A
                    // separately grounded, unassigned pair can still go to
                    // the critic as an observation with no actions attached.
                    var plain = link with { Choice=null, Alternative=null };
                    proposal.Links[i] = link.Behavior != null && link.Participant == null &&
                        validate(Thread(batch,plain)) == null ? plain : null;
                }
                else proposal.Links[i]=link;
            }
            if (proposal.Links.Count>0 && proposal.Links.All(l=>l==null))
                throw new InvalidDataException("Use distinct requested passage pairs in order, supported interpretations and valid optional choices.");
        }, token, structured:!legacy);
        var links = result.Links.OfType<Link>().ToArray();
        return new(links,result.Links.Count-links.Length);
    }

    private static bool Ordered(EvidenceBatch batch, int from, int to)
    {
        if (from < 1 || from >= to || to > batch.Items.Length || batch.Passages[to-1].Earlier) return false;
        return batch.Items[from-1].Evidence != batch.Items[to-1].Evidence;
    }

    private static async Task<Critique> ReviewAsync(EvidenceBatch batch, Proposal proposal, StudioModelCalls calls,
        bool final, CancellationToken token)
    {
        const string stage = "literary critique";
        var passages = ReviewPassages(batch,proposal);
        object input = new { passages, links = proposal.Links.Select((proposal,i) => new { link=i+1,proposal }).ToArray(), final };
        // Only a singleton or an intact old checkpoint can use ordinal labels.
        // For new batches derive unique keys from the two source indices, each
        // below 100. An omitted or malformed sibling cannot shift these keys.
        bool legacy = proposal.Rejected==0 && (proposal.Links.Length<=1 ||
            calls.HasCheckpoint(stage,StoryTask.Reasoning,ReviewPrompt,input));
        var numbers = proposal.Links.Index().ToDictionary(row=>legacy ? row.Index+1 :
            row.Item.From*100 + row.Item.To, row=>row.Index+1);
        var prompt=ReviewPrompt;
        if (!legacy)
        {
            input = new { passages,links=numbers.Select(p=>new { link=p.Key, proposal=proposal.Links[p.Value-1] }),final };
            prompt=ReviewPrompt.Replace("Number links starting at 1 in supplied order.",
                "Copy the exact supplied link number from each row, never its position.",StringComparison.Ordinal);
            if (!calls.HasCheckpoint(stage,StoryTask.Reasoning,prompt,input))
                prompt=prompt.Replace("\"link\":1,","\"link\":"+numbers.Keys.First()+",",StringComparison.Ordinal)+
                    "\nUse these exact link numbers once each: "+string.Join(", ",numbers.Keys)+".";
        }
        if (proposal.Links.Any(link => link.Behavior != null))
            prompt = prompt.Replace("\"reason\":\"brief evidence-based reason\"",
                "\"reason\":\"brief evidence-based reason\",\"approveBehavior\":true",StringComparison.Ordinal) + BehaviorReviewPrompt;
        var clean = new List<Verdict>();
        var result=await calls.ReadAsync<VerdictRows>(stage, StoryTask.Reasoning, prompt, input, review =>
        {
            clean.Clear();
            if (review.Verdicts is not { Length: <=8 }) throw new InvalidDataException("Supply at most one decision per proposed link.");
            static int Key(JsonElement row) => row.ValueKind==JsonValueKind.Object &&
                row.TryGetProperty("link",out var number) && number.ValueKind==JsonValueKind.Number &&
                number.TryGetInt32(out int n) ? n : 0;
            foreach (var group in review.Verdicts.GroupBy(Key))
            {
                if (group.Count()!=1 || !numbers.TryGetValue(group.Key,out var index)) continue;
                var verdict = ReadRow<Verdict>(group.Single());
                if (verdict is { Decision:"accept" or "arc" or "withhold" or "revise" } &&
                    verdict.Link==group.Key && StudioSource.Short(verdict.Reason,320))
                    clean.Add(verdict with { Link=index });
            }
            if (clean.Count==0 && (numbers.Count>0 || review.Verdicts.Length>0))
                throw new InvalidDataException(numbers.Count==0 ? "Return an empty verdicts array." :
                    "Copy these link numbers exactly once each with short reasons: "+string.Join(", ",numbers.Keys)+".");
        }, token, maxTokens: 1600);
        int rejected = Math.Max(result.Verdicts.Length,numbers.Count)-clean.Count;
        var omitted = result.Missed is {} row ? ReadRow<Omission>(row) : null;
        if (result.Missed!=null && (omitted==null || final || !Ordered(batch,omitted.From,omitted.To) ||
            !StudioSource.Short(omitted.Reason,320) || proposal.Links.Any(l=>l.From==omitted.From && l.To==omitted.To)))
        {
            omitted=null;
            rejected++;
        }
        return new(clean,omitted,rejected);

        static T? ReadRow<T>(JsonElement element) where T:class
        {
            try { return element.Deserialize<T>(StudioModelCalls.Options); }
            catch (JsonException) { return null; }
        }
    }

    private static ManuscriptThread Thread(EvidenceBatch batch, Link link)
    {
        var a = batch.Items[link.From-1];
        var b = batch.Items[link.To-1];
        var id = "development-" + ManuscriptCast.Hash(new { earlier=a.Evidence, later=b.Evidence })[..20];
        var thread = new ManuscriptThread(id, link.Kind, link.Title,
            [new(a.Chapter, link.Start, a.Evidence), new(b.Chapter, link.End, b.Evidence)]);
        if (link.Choice == null) return thread;
        return thread with
        {
            Connection = new(a.Evidence.ParagraphId, b.Evidence.ParagraphId, link.Choice.Opening, link.Choice.Followup)
            {
                Participant=link.Participant, Alternative=link.Alternative,
                FromQuote=a.Evidence.Quote, ToQuote=b.Evidence.Quote
            }
        };
    }

    private static void Collect(EvidenceBatch batch, Proposal proposal, Critique critique,
        List<Candidate> candidates, List<DevelopmentReview> findings)
    {
        foreach (var verdict in critique.Verdicts)
        {
            var link = proposal.Links[verdict.Link-1];
            var a = batch.Items[link.From-1];
            var b = batch.Items[link.To-1];
            var decision = verdict.Decision;
            var reason = verdict.Reason;
            if (decision is "accept" or "arc")
            {
                if (a.Basis != "source" || b.Basis != "source" || link.Relation == "unresolved")
                {
                    decision = "withhold";
                    reason = "This comparison relies on an interpretation, proposed interaction or unresolved claim. " + reason;
                }
                else if (decision == "accept" && (link.Choice == null || !SamePerspective(a,b,link.Participant)))
                {
                    decision = "arc";
                    if (link.Choice != null) reason = "No shared acting perspective is established at both ends. " + reason;
                }
            }
            var thread = Thread(batch,link);
            var keep = decision is "accept" or "arc";
            var review = new DevelopmentReview(keep ? thread.Id : null, decision,
                reason[..Math.Min(reason.Length,320)], a.Evidence, b.Evidence, link.Relation, link.Interpretation);
            if (!keep)
            {
                if (findings.Count < ReviewLimit) findings.Add(review);
                continue;
            }
            if (link.Behavior != null && verdict.ApproveBehavior is { ValueKind:JsonValueKind.True })
            {
                var notes = batch.Items.Select(o => o.Summary).Concat(proposal.Links.Select(l => l.Interpretation))
                    .Concat(critique.Verdicts.Select(v => v.Reason));
                review = (review with { Behavior=link.Behavior }).CheckBehavior(notes);
            }
            if (decision == "arc") thread = thread with { Connection=null };
            var weight = a.Importance + b.Importance + (thread.Connection is null ? 0 : 4) + (a.Chapter == b.Chapter ? 0 : 1);
            candidates.Add(new(thread, review, weight));
        }
    }

    private static bool SamePerspective(LiteraryObservation first, LiteraryObservation last, string? actor)
    {
        if (actor == null) return first.Observer == null && last.Observer == null;
        bool Supports(LiteraryObservation moment) => moment.People.Contains(actor,StringComparer.Ordinal) &&
            (moment.Observer is null || moment.Observer == actor);
        return Supports(first) && Supports(last);
    }
}
