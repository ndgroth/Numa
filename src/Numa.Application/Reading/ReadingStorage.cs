namespace Numa.Web.Services;

// Stored payload sizes for this reading only. Row overhead, indexes,
// shared edition data and media are outside the measurement.
public sealed record ReadingStorage(long HeadBytes,long JournalBytes,int JournalRows,
    long PlanBytes,bool Pending,long NoteBytes)
{
    public long PrivateBytes { get; init; }
    public long FeedbackBytes { get; init; }
    public long TotalBytes => checked(HeadBytes + JournalBytes + PlanBytes + NoteBytes + PrivateBytes + FeedbackBytes);
}

public interface IReadingStorageMetrics
{
    Task<ReadingStorage?> MeasureAsync(string owner,Guid readingId,string digest,int revision,CancellationToken token);
}
