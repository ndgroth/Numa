using System.Net;
using System.Text.Json;

namespace Numa.Web.Services;

public sealed partial class OpenRouterImages
{
    private sealed class DeclinedImageException(HttpStatusCode status)
        : HttpRequestException("The selected model declined this illustration.",null,status);

    // Only the interactive reader calls this entry point. Production art,
    // cover generation and Studio imports keep their original provider.
    public async Task<CandidateImage> GenerateReaderAsync(ModelTaskSettings settings,string key,ReaderImagePlan plan,
        IReadOnlyList<byte[]> references,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            return await GenerateAsync(settings.Model,key,plan.Brief,settings.ImageQuality,"2:3",references,token);
        }
        catch(DeclinedImageException)
        {
            token.ThrowIfCancellationRequested();
            var model=settings.AdultModel;
            if(plan.IllustratedBrief is not {Length:>0} brief || model is not {Length:>0 and <=200} ||
                model.Equals(settings.Model,StringComparison.OrdinalIgnoreCase) || model.Any(char.IsWhiteSpace))throw;
            return (await GenerateCoreAsync(model,key,brief,settings.AdultImageQuality,"2:3",references,null,token,
                fallback: true)).Image;
        }
    }
}
