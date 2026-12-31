using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Numa.Foley;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed partial class StudioWorkspace
{
    // Keep unpublished audio direction beside the build in the private
    // workspace. No prompts, provider keys or MP3s enter the book package.
    private string FoleyPath(Guid id,string build) => FileIn(id,$"foley-{Guid.Parse(build):N}.json");

    private string SaveFoleyReview(StudioProject project,FoleyGapReport report)
    {
        var file=$"sound-review-{Guid.Parse(project.Build!):N}.json";
        try { Save(FileIn(project.Id,file),report); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $" {report.Summary} Could not save the private report.";
        }
        return $" {report.Summary} Private report saved as {file}.";
    }

    private async Task<string> ReviewFoleyAsync(StudioProject project,PublishedBook edition,FoleyImporter importer,
        SoundPerformanceSheet? sheet,CancellationToken token)
    {
        try { return SaveFoleyReview(project,await importer.AuditAsync(edition,token,sheet)); }
        catch (Exception ex) when (FoleyImporter.Unavailable(ex) || ex is UnauthorizedAccessException)
        {
            // A reporting failure must never trigger automatic replacement of a reviewed sheet.
            return " Sound coverage review unavailable. Retry the library audit.";
        }
    }

    private async Task<string> PrepareFoleyAsync(StudioProject project,PublishedBook edition,FoleyImporter importer,
        bool generate,CancellationToken token)
    {
        // A book with a reviewed register does not need a second, speculative
        // generation pass. Validate the private reference before saving a build.
        if (ProjectImport(project.Id) is { SoundPlacements: not null } receipt)
        {
            var authored = await ProjectSoundDirection.BindAsync(Folder(project.Id), receipt, edition, token);
            if (authored.Length == 0) return "No sound placements for the selected chapters." +
                await ReviewFoleyAsync(project,edition,importer,null,token);
            var catalogue = services.GetRequiredService<ISoundCatalogueStore>();
            foreach (var group in authored.SelectMany(e => e.Parts).GroupBy(p => p.RecordingId))
            {
                var hits = await catalogue.ListClipsAsync(group.Key, true, 0, 1, token);
                if (hits is not [{ Approved: true, CastSpecific: false } clip] || clip.Id != group.Key ||
                    group.Any(p => clip.Loop != (p.Mode is "loop" or "stop")))
                    throw new InvalidDataException($"Check the shared recording and loop setting for {group.Key}.");
            }
            var sheet=new SoundPerformanceSheet(1,project.BookId,edition.Book.Edition,edition.Digest,authored);
            Save(FoleyPath(project.Id,project.Build!),sheet);
            return $"Prepared {authored.Length} authored sound placements from the shared library."+
                await ReviewFoleyAsync(project,edition,importer,sheet,token);
        }
        try
        {
            var plan=await importer.PlanAsync(edition,generate,token);
            var events=plan.Preserved.Concat(plan.Additions).ToArray();
            if (events.Length>0)
            {
                var sheet=new SoundPerformanceSheet(1,project.BookId,edition.Book.Edition,edition.Digest,events);
                sheet.Validate(edition);
                Save(FoleyPath(project.Id,project.Build!),sheet);
            }
            return $"Prepared {events.Length} Foley placements with {plan.Rendered} new takes." +
                (plan.SemanticQueries > 0 ? $" Semantic search matched {plan.SemanticMatches} placements." : "") +
                (plan.GapReport is { } review ? SaveFoleyReview(project,review) : "");
        }
        catch (Exception ex) when (FoleyImporter.Unavailable(ex))
        {
            return "The Foley library was unavailable. The preview can still play local audio.";
        }
    }

    private async Task<string?> CarryRecordingBuildFoleyAsync(StudioProject previous, StudioProject updated,
        PublishedBook edition, CancellationToken token)
    {
        if (personal || !Guid.TryParse(previous.Build, out _)) return null;
        var source = FoleyPath(previous.Id, previous.Build);
        if (!File.Exists(source)) return null;
        SoundPerformanceSheet sheet;
        try
        {
            sheet = await SoundPerformanceSheet.ReadAsync(source, token);
            sheet.Validate(LoadBuild(BuildPath(previous), previous).Edition);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException)
        {
            // An unreadable or stale private sheet must not acquire a new digest.
            return null;
        }
        // Only the recordings and version changed. Keep even the placements
        // masked by an upload so removing that upload can reveal them again.
        var rebound = sheet with { Edition = edition.Book.Edition, Digest = edition.Digest };
        rebound.Validate(edition);
        token.ThrowIfCancellationRequested();
        var target = FoleyPath(updated.Id, updated.Build!);
        Save(target, rebound);
        return target;
    }

    private async Task PublishFoleyAsync(StudioProject project,PublishedBook edition,FoleyImporter importer,CancellationToken token)
    {
        var path=Guid.TryParse(project.Build,out _) ? FoleyPath(project.Id,project.Build) : null;
        if (File.Exists(path))
        {
            try
            {
                var sheet=await SoundPerformanceSheet.ReadAsync(path,token);
                sheet.Validate(edition);
                // Carried editorial placements have already won their slots.
                // Append only gaps, preserving the takes heard in the preview.
                await importer.SaveAsync(edition,new([],sheet.Events,0,0,0,[],false),token);
                await ReviewFoleyAsync(project,edition,importer,null,token);
                return;
            }
            catch (Exception ex) when (FoleyImporter.Unavailable(ex) || ex is JsonException or InvalidDataException)
            {
                // Fall through to the same recovery as a missing sheet.
            }
        }
        // Only preparation can buy takes. Publishing a local, empty or lost
        // draft sheet must not start another generation batch.
        await importer.LibraryOnlyAsync(edition,token);
        if (path!=null) await ReviewFoleyAsync(project,edition,importer,null,token);
    }

    internal async Task<ISoundPerformanceStore?> PreviewFoleyAsync(Guid id,string build,PublishedBook edition,
        IMemoryCache cache,CancellationToken token)
    {
        if (!Guid.TryParse(build,out _)) return null;
        var path=FoleyPath(id,build);
        if (!File.Exists(path)) return null;
        try
        {
            return await cache.GetOrCreateAsync(path,async item=>
            {
                item.SlidingExpiration=TimeSpan.FromMinutes(10);
                var sheet=await SoundPerformanceSheet.ReadAsync(path,token);
                sheet.Validate(edition);
                return new PreviewFoley(sheet.Digest,sheet.Events.ToLookup(e=>e.SceneId,StringComparer.Ordinal));
            });
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException) { return null; }
    }

    private sealed class PreviewFoley(string digest,ILookup<string,SoundPerformance> entries) : ISoundPerformanceStore
    {
        public Task<IReadOnlyList<SoundPerformance>> PerformancesAsync(string edition,string sceneId,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyList<SoundPerformance>>(edition==digest ? entries[sceneId].ToArray() : []);
        }
    }
}
