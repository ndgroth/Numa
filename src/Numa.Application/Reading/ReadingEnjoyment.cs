namespace Numa.Web.Services;

public sealed record EnjoymentSummary(int Readings,int Responses,decimal? Average,int WantToContinue);
public sealed record EnjoymentAnswer(Guid Version,int Turn,int Chapter,string Scope,int Rating,bool Continue);
public interface IReadingEnjoymentStore
{
    Task<IReadOnlyList<EnjoymentAnswer>> EnjoymentAsync(string owner,Guid reading,CancellationToken token);
    Task SaveEnjoymentAsync(string owner,Guid reading,int revision,EnjoymentAnswer answer,Guid expected,CancellationToken token);
    Task WithdrawEnjoymentAsync(string owner,Guid reading,Guid version,CancellationToken token);
    Task<EnjoymentSummary> EnjoymentSummaryAsync(CancellationToken token);
}

public sealed partial class ReaderLibrary
{
    public const int EnjoymentLimit=32;
    public bool CanReviewReading=>store is IReadingEnjoymentStore;
    public static bool FeedbackBreak(ReadingView view)=>
        (view.Ended || view.OpensChapter) && view.History.Count>1 && view.Personas.Count==0 &&
        view.SourceSegments.Count==0 && ReaderAnchor.Scope(view,view.History.Count-1)!=null;

    private static bool CurrentAnswer(ReadingView view,EnjoymentAnswer item)=>
        item.Turn>0 && item.Rating is >=1 and <=5 && item.Version!=Guid.Empty &&
        ReaderAnchor.Scope(view,item.Turn) is {} key && key==item.Scope && view.Snapshot!.Save.Moments[item.Turn].Chapter==item.Chapter;

    public async Task<IReadOnlyList<EnjoymentAnswer>> ReadingFeedbackAsync(ReadingView view,CancellationToken token=default)
    {
        if (store is not IReadingEnjoymentStore feedback) return [];
        var owner=await EngagedAccountAsync(view,token);
        var all=await feedback.EnjoymentAsync(owner,view.Id,token);
        return all.Where(item=>CurrentAnswer(view,item)).Take(EnjoymentLimit).ToArray();
    }

    public async Task RateReadingAsync(ReadingView view,Guid expected,int score,bool more,CancellationToken token=default)
    {
        if (store is not IReadingEnjoymentStore feedback || score is <1 or >5)
            throw new ArgumentException("Choose a rating between 1 and 5.");
        var owner=await EngagedAccountAsync(view,token);
        int turn=view.History.Count-1;
        if (expected==Guid.Empty)
        {
            if (!FeedbackBreak(view)) throw new InvalidOperationException("Reach a chapter break to leave feedback.");
        }
        else
        {
            var previous=(await feedback.EnjoymentAsync(owner,view.Id,token)).FirstOrDefault(item=>item.Version==expected);
            if (previous==null || !CurrentAnswer(view,previous))
                throw new InvalidOperationException("Reopen your feedback before editing.");
            turn=previous.Turn;
        }
        var scope=ReaderAnchor.Scope(view,turn) ?? throw new InvalidOperationException("This passage has changed.");
        var entry=new EnjoymentAnswer(Guid.NewGuid(),turn,view.Snapshot!.Save.Moments[turn].Chapter,scope,score,more);
        await feedback.SaveEnjoymentAsync(owner,view.Id,view.Revision,entry,expected,token);
    }

    public async Task WithdrawFeedbackAsync(ReadingView view,Guid version,CancellationToken token=default)
    {
        if (store is not IReadingEnjoymentStore feedback || version==Guid.Empty)
            throw new ArgumentException("Choose an existing response.");
        await feedback.WithdrawEnjoymentAsync(await EngagedAccountAsync(view,token),view.Id,version,token);
    }
}
