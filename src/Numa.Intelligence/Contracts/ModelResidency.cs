namespace Numa.Web.Services;

// Host-local metadata only. Null means the service did not provide a
// measurement. Start times exclude prompt processing and token generation.
public sealed record ModelResidency(string Route,string Model,bool? Loaded,long? VramBytes,long? RamBytes,
    int? Experts,int? ActiveExperts,DateTimeOffset ObservedAt,int? WarmStartMs,int? ColdStartMs);

public interface IModelResidencyProbe
{
    Task<ModelResidency?> ObserveAsync(CancellationToken token=default);
}
