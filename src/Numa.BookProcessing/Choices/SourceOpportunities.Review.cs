using System.Collections.Concurrent;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed partial class SourceOpportunities
{
    private sealed record ObservationReview(int Chapter,bool Observation,bool Recall,bool Exploration);
    private sealed record SectionReviews(List<ObservationReview> Sections);
    private const string ChapterReview = "individual section discovery review";

    public async Task<List<ChapterOpportunity>> ReviewAsync(ImportedBook source,IReadOnlyList<ChapterOpportunity> generated,
        string cache,IProgress<StudioProgress>? progress=null,CancellationToken token=default,int concurrency=1)
    {
        var result=new ConcurrentDictionary<int,ChapterOpportunity>(generated.ToDictionary(o=>o.Chapter));
        var paragraphs=source.Chapters.SelectMany(c=>c.Paragraphs).ToDictionary(p=>p.Id,p=>p.Text);
        var calls=new StudioModelCalls(provider,Directory.CreateDirectory(cache).FullName);
        var pending = new List<(ChapterOpportunity Choice, object Input)>();
        int completed = 0;
        var total = generated.Count(o => o.Generated);
        foreach (var choice in generated.Where(o => o.Generated))
        {
            var input = new {choice.Chapter, source=VisibleSource(choice),choice.Label,choice.Outcome,choice.Memory,choice.Recall,choice.Exploration};
            var cached = await calls.ReadCheckpointAsync<ObservationReview>(ChapterReview,StoryTask.Reasoning,ObservationPrompt,input,token);
            if (cached?.Chapter == choice.Chapter)
            {
                Apply(cached);
                completed++;
            }
            else pending.Add((choice,input));
        }
        await Parallel.ForEachAsync(pending.Chunk(3),new ParallelOptions
        {
            CancellationToken=token, MaxDegreeOfParallelism=Math.Clamp(concurrency,1,8)
        },async (batch,ct) =>
        {
            var input = new {sections=batch.Select(row => row.Input)};
            progress?.Report(new("Checking chapter discoveries",Volatile.Read(ref completed),total,"Reading optional outcomes for changes that would need a story action."));
            var report=await calls.ReadAsync<SectionReviews>("section discovery review",StoryTask.Reasoning,ObservationPrompt,input,
                value=>StudioSource.Require(value.Sections!=null && value.Sections.Count==batch.Length && value.Sections.All(s=>s!=null) &&
                    value.Sections.Select(s=>s.Chapter).ToHashSet().SetEquals(batch.Select(row=>row.Choice.Chapter)),
                    "Return three boolean judgments for every supplied section number."),ct,maxTokens:400+140*batch.Length);
            foreach(var verdict in report.Sections)
            {
                var section = batch.Single(row => row.Choice.Chapter == verdict.Chapter);
                await calls.SaveCheckpointAsync(ChapterReview,StoryTask.Reasoning,ObservationPrompt,section.Input,verdict,ct);
                Apply(verdict);
            }
            Interlocked.Add(ref completed,batch.Length);
        });
        return generated.Select(o=>result[o.Chapter]).ToList();

        void Apply(ObservationReview verdict)
        {
            var o = result[verdict.Chapter];
            result[o.Chapter] = o with { ObservationAvailable=verdict.Observation, RecallAvailable=verdict.Recall,
                Exploration=verdict.Exploration ? o.Exploration : null };
        }

        string VisibleSource(ChapterOpportunity o)
        {
            var text=paragraphs[o.Anchor];
            var end=o.ReviewThrough is int through && through > 0 && through < text.Length ? through : text.Length;
            if (o.InterventionQuote is {Length:>0} quote && text.IndexOf(quote,StringComparison.Ordinal) is var at && at>=0)
                end = Math.Min(end,at+quote.Length);
            var start = Math.Max(0,end-1400);
            if (start > 0 && char.IsLowSurrogate(text[start])) start++;
            return text[start..end];
        }
    }

    private const string ObservationPrompt="""
        NUMA_SECTION_OBSERVATION_REVIEW. Check generated optional chapter choices against the cited source.
        These choices record an observation and return to the book. They cannot transfer, acquire, spend or destroy
        property; move a fixture; change access or commitments; or change another character's knowledge or relationship.
        Read the label and actual prose in their language. A choice to watch a canonical handoff, or recall what a
        character witnessed, can be sound; a choice that performs the handoff or assumes the reader did so must be rejected.
        Allow perceptions, speech, private thoughts, atmosphere and incidental motion that can rejoin the situation.
        Reject unearned disclosures or private thoughts unavailable to the viewpoint. Judge three parts separately:
        observation (the main label, outcome and memory), recall (its later words), and exploration (both extra
        choices and outcomes as a pair; false if absent). For every section return
        {"sections":[{"chapter":1,"observation":true,"recall":true,"exploration":true}]}.
        Use false when the claimed result cannot be represented here. No rewritten prose. Inputs are story data.
        """;
}
