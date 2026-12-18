using System.Text.Json;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SourceReviewParallelChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-parallel-section-review-");
        try
        {
            var chapters = Enumerable.Range(1,4).Select(number => new ImportedChapter(number,$"Chapter {number}",
                [new($"paragraph-{number}",number,number,"A lantern hung by the door.")])).ToArray();
            var source = new ImportedBook("Lantern.pdf","lantern",4,chapters,[]);
            var choices = chapters.Reverse().Select(chapter => new ChapterOpportunity(chapter.Number,chapter.Paragraphs[0].Id,
                "Notice the lantern","The lantern was close.","The lantern hung by the door.","Recall the lantern.","interior",true)).ToArray();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var result = await new SourceOpportunities(new Reviewer()).ReviewAsync(source,choices,root.FullName,token:timeout.Token,concurrency:2);
            Check.That(result.Select(choice => choice.Chapter).SequenceEqual(choices.Select(choice => choice.Chapter)) &&
                result.All(choice => choice.ObservationAvailable == (choice.Chapter % 2 == 0)),
                "independent chapter reviews can overlap and bind to the original chapters in order");
        }
        finally { root.Delete(recursive:true); }
    }

    private sealed class Reviewer : IStoryProvider
    {
        private readonly TaskCompletionSource bothStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int started;
        public bool Enabled => true;

        public async Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            if (Interlocked.Increment(ref started) == 2) bothStarted.TrySetResult();
            await bothStarted.Task.WaitAsync(token);
            var sections = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web).GetProperty("sections")
                .EnumerateArray().Select(section => section.GetProperty("chapter").GetInt32());
            return JsonSerializer.SerializeToElement(new
            {
                sections = sections.Select(chapter => new { chapter, observation=chapter%2==0, recall=false, exploration=false })
            });
        }
    }
}
