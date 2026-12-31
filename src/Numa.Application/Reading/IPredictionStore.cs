namespace Numa.Web.Services;

// The global training window never receives owner, character, book or reading keys.
public sealed record StoredPredictions(Guid? Id,Guid? Previous,byte[]? Package,long TrainedThrough,long Latest)
{
    public byte[]? Validation { get; init; }
}
public sealed record RecordedPrediction(long Position,byte[] Payload);

public interface IPredictionStore
{
    const int MaxBatches=PredictionSchema.MaxBatches, MaxBatchBytes=PredictionSchema.MaxBatchBytes,
        MaxWriteBatches=64, MaxPackageBytes=PredictionSchema.MaxPackageBytes, MaxValidationBytes=262144,
        ReservedPerTask=192;
    Task<StoredPredictions> PredictionsAsync(CancellationToken token);
    Task AppendPredictionsAsync(IReadOnlyList<byte[]> batches,CancellationToken token);
    Task<bool> ClaimPredictionsAsync(Guid lease,long through,CancellationToken token);
    Task<IReadOnlyList<RecordedPrediction>> PredictionWindowAsync(long through,CancellationToken token);
    Task<bool> FinishPredictionsAsync(Guid lease,long through,Guid? expected,Guid? id,byte[]? package,CancellationToken token,
        byte[]? validation=null,bool rollback=false);
    Task<bool> RollbackPredictionsAsync(Guid expected,CancellationToken token);
}

public delegate Task<byte[]?> TrainPredictions(IReadOnlyList<byte[]> batches,byte[]? active,
    Action<string> report,CancellationToken token);

// OtherReadings contains only this owner's other contributions. A missing
// reading returns null. A new reading has no model and starts at revision -1.
public sealed record StoredPersonalPredictions(int Revision,byte[]? Model,IReadOnlyList<byte[]> OtherReadings);

public interface IPersonalPredictionStore
{
    const int MaxModelBytes=PersonalModel.MaxBytes, MaxOtherReadings=16;
    Task<StoredPersonalPredictions?> PersonalPredictionsAsync(string owner,Guid readingId,CancellationToken token);
    Task<bool> SavePersonalPredictionsAsync(string owner,Guid readingId,int revision,int expectedRevision,
        byte[] model,CancellationToken token);
}
