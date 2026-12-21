using System.Data.Common;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Numa.Foley;

namespace Numa.Web.Services;

// Only editorial builds and catalogue maintenance run this pass. A reader
// opening a book never starts a whole-book scan or a batch of paid requests.
public sealed class FoleyImporter(FoleyPreparation preparation,IFoleyPreparationStore store,
    IConfiguration config,ILogger<FoleyImporter> logger,FoleyCasting? casting=null)
{
    public async Task<FoleyPreparationResult> PlanAsync(PublishedBook edition,bool generate,CancellationToken token)
    {
        if (edition.UploadStatus is not null) throw new InvalidOperationException("Select an editorial edition.");
        var maximum=generate ? config.GetValue("Numa:Ai:Tasks:SoundEffects:MaximumNewPerImport",8) : 0;
        var needs=SoundDirector.ImportNeeds(edition.Book,token);
        var plan=await preparation.PlanAsync(edition,needs,maximum,token);
        return casting is null ? plan : await casting.CastAsync(edition,plan,needs,generate,token);
    }

    public async Task<int> SaveAsync(PublishedBook edition,FoleyPreparationResult plan,CancellationToken token)
    {
        var added=await store.AppendAsync(edition,plan.Additions,token);
        logger.LogInformation("Foley for {Book} {Edition} retained {Existing} placements, added {Added} and used {Takes} new takes.",
            edition.Book.Id,edition.Book.Edition,plan.Preserved.Count,added,plan.Rendered);
        return added;
    }

    public Task PublishedAsync(PublishedBook edition,CancellationToken token) => FillAsync(edition,true,token);
    public Task LibraryOnlyAsync(PublishedBook edition,CancellationToken token) => FillAsync(edition,false,token);

    private async Task FillAsync(PublishedBook edition,bool generate,CancellationToken token)
    {
        try
        {
            var plan=await PlanAsync(edition,generate,token);
            await SaveAsync(edition,plan,token);
        }
        catch (Exception ex) when (Unavailable(ex))
        {
            // Publication and carryover have already committed. Keep them intact
            // when the supplemental library or rendering service is unavailable.
            logger.LogWarning("Foley preparation for {Book} was incomplete ({Failure}). Retry with --prepare-foley.",
                edition.Book.Id,ex.GetType().Name);
        }
    }

    public static bool Unavailable(Exception ex) =>
        ex is DbException or IOException or InvalidDataException or InvalidOperationException or TimeoutException or HttpRequestException;
}
