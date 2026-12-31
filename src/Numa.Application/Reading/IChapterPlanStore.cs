namespace Numa.Web.Services;

public sealed record StoredChapterPlan(Guid Version,int Revision,byte[] Data)
{
    public const int MaximumBytes = 512 * 1024;
}

// The working version has its own compare-and-swap token. It must not move
// the reading head, reorder the shelf, or replace a committed journal entry.
public interface IChapterPlanStore
{
    Task<StoredChapterPlan?> LoadChapterPlanAsync(string owner,Guid readingId,string editionDigest,
        CancellationToken token);
    Task<bool> SaveChapterPlanAsync(string owner,Guid readingId,string editionDigest,
        int expectedReadingRevision,Guid? previousVersion,StoredChapterPlan updated,CancellationToken token);
}

// Only deterministic chapter work can be recovered after a restart. No
// credentials, prompts, model requests or spending authority are durable.
public sealed record PendingChapterWork(string Owner,Guid ReadingId,int Revision);

public interface IChapterWorkStore
{
    Task<IReadOnlyList<PendingChapterWork>> ClaimChapterWorkAsync(int limit,CancellationToken token);
    Task CompleteChapterWorkAsync(Guid readingId,int revision,CancellationToken token);
}
