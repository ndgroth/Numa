using Numa.Web.Services;

namespace Numa.Checks;

internal sealed partial class PrivateReadingFixture : IReadingEnjoymentStore
{
    private readonly Dictionary<(string Owner,Guid Reading,int Turn),EnjoymentAnswer> answers=[];
    public Task<IReadOnlyList<EnjoymentAnswer>> EnjoymentAsync(string owner,Guid reading,CancellationToken token)=>
        Task.FromResult<IReadOnlyList<EnjoymentAnswer>>(answers.Where(a=>a.Key.Owner==owner && a.Key.Reading==reading)
            .Select(a=>a.Value).ToArray());
    public async Task SaveEnjoymentAsync(string owner,Guid reading,int revision,EnjoymentAnswer answer,Guid expected,
        CancellationToken token)
    {
        if ((await GetAsync(owner,reading)).Revision!=revision ||
            (answers.GetValueOrDefault((owner,reading,answer.Turn))?.Version ?? Guid.Empty)!=expected)
            throw new InvalidOperationException("Stale response.");
        answers[(owner,reading,answer.Turn)]=answer;
    }

    public Task WithdrawEnjoymentAsync(string owner,Guid reading,Guid version,CancellationToken token)
    {
        foreach (var item in answers.Where(p=>p.Key.Owner==owner && p.Key.Reading==reading && p.Value.Version==version).ToArray())
            answers.Remove(item.Key);
        return Task.CompletedTask;
    }

    public Task<EnjoymentSummary> EnjoymentSummaryAsync(CancellationToken token)=>
        Task.FromResult(new EnjoymentSummary(answers.Keys.DistinctBy(k=>k.Reading).Count(),answers.Count,
            answers.Count==0 ? null : answers.Values.Average(a=>(decimal)a.Rating),answers.Values.Count(a=>a.Continue)));
}

internal static class ReadingEnjoymentChecks
{
    internal static async Task RunAsync()
    {
        var store=new PrivateReadingFixture();
        var library=await store.LibraryAsync();
        var start=await library.StartAsync("cabins");
        await Check.ThrowsAsync<InvalidOperationException>(()=>library.RateReadingAsync(start,Guid.Empty,3,true),
            "An opening received a rating before a break.");
        var end=await library.WithSnapshot(start).ChooseAsync(start.Id,start.Revision,"close",start.SubmissionId);
        Check.That((await library.ReadingFeedbackAsync(end)).Count==0 &&
            await store.EnjoymentSummaryAsync(default) is {Readings:0,Responses:0,Average:null},
            "Finishing a story or opening the survey invented a rating.");
        await library.RateReadingAsync(end,Guid.Empty,5,true);
        var first=(await library.ReadingFeedbackAsync(end)).Single();
        Check.That(await store.EnjoymentSummaryAsync(default) is {Readings:1,Responses:1,Average:5,WantToContinue:1},
            "An explicit response was missing from the aggregate.");
        await library.RateReadingAsync(end,first.Version,2,false);
        await Check.ThrowsAsync<InvalidOperationException>(()=>library.RateReadingAsync(end,first.Version,4,true),
            "A stale editor replaced the current answer.");
        var latest=(await library.ReadingFeedbackAsync(end)).Single();
        Check.That(latest.Rating==2 && !latest.Continue && latest.Version!=first.Version &&
            await store.EnjoymentSummaryAsync(default) is {Responses:1,Average:2,WantToContinue:0},
            "Revising an answer counted it twice.");
        await library.WithdrawFeedbackAsync(end,latest.Version);
        Check.That(await store.EnjoymentSummaryAsync(default) is {Readings:0,Responses:0,Average:null} &&
            (await library.GetAsync(end.Id)).Revision==end.Revision,
            "Withdrawing feedback changed a turn or left a reportable answer.");
        Console.WriteLine("Passed voluntary human feedback, revision safety, aggregate counts and withdrawal.");
    }
}
