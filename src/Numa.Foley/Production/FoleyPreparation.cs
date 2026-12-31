using Numa.Core;

namespace Numa.Foley;

public sealed record FoleyNeed(string SceneId,string Key,string Source,string Description,int Seconds,bool Loop,
    string? Voice=null,string? Style=null,string? Material=null,bool CanGenerate=false,double Gain=.65,int Contacts=1,
    string? Performer=null)
{
    public double? Distance { get; init; }
    private const int DefaultIntervalMs = 640;
    public int ContactIntervalMs { get; init; } = DefaultIntervalMs;

    // Timing and listener position belong to the placement, not the take.
    internal FoleyNeed RecordingRequest() => this with
    {
        SceneId = "", Key = "", Gain = 1, Distance = null, ContactIntervalMs = DefaultIntervalMs
    };
}

public sealed record FoleyInventory(IReadOnlyList<SoundClip> Clips,IReadOnlyList<SoundPerformance> Existing,
    IReadOnlySet<(string SceneId,string Key)> Pending,bool Truncated);

public sealed record FoleyMatch(string RecordingId, double Similarity);

public interface IFoleySemanticSearch
{
    Task<IReadOnlyDictionary<string,IReadOnlyList<FoleyMatch>>> SearchAsync(
        IReadOnlyList<string> descriptions, CancellationToken token);
}

public interface IFoleyPreparationStore
{
    Task<FoleyInventory> InventoryAsync(ISoundEdition edition,CancellationToken token);
    Task<int> AppendAsync(ISoundEdition edition,IReadOnlyList<SoundPerformance> additions,CancellationToken token);
}

public sealed record FoleyPreparationResult(IReadOnlyList<SoundPerformance> Preserved,
    IReadOnlyList<SoundPerformance> Additions,int Reused,int Rendered,int Fallbacks,
    IReadOnlyList<string> Missing,bool PartialLibrary)
{
    public int SemanticQueries { get; init; }
    public int SemanticMatches { get; init; }
    public FoleyGapReport? GapReport { get; init; }
}

// The same pass serves an unpublished Studio build and a published edition.
// Only the host chooses whether to save the additions or allow paid renders.
public sealed class FoleyPreparation(IFoleyPreparationStore store,SoundCatalogue catalogue,
    IFoleySemanticSearch? semantic = null)
{
    // The source is not published yet. Never look up or migrate the book's
    // previous edition just to assess an incoming project.
    public static async Task<FoleyGapReport> AuditSourceAsync(ISoundEdition source,IReadOnlyList<FoleyNeed> needs,
        IReadOnlyList<SoundPerformance> placements,ISoundCatalogueStore catalogue,CancellationToken token)
    {
        const int limit=4096;
        token.ThrowIfCancellationRequested();
        var records=await catalogue.ListClipsAsync("",true,0,limit+1,token);
        var inventory=new FoleyInventory(records.Take(limit).ToArray(),placements,
            new HashSet<(string,string)>(),records.Count>limit);
        return FoleyGapReview.Assess(source,needs,inventory,new FoleyLibraryIndex(inventory.Clips),[],[],token);
    }

    // Auditing never calls semantic search, casting, generation or the writer.
    // A verified project sheet describes the preview even before publication.
    public async Task<FoleyGapReport> AuditAsync(ISoundEdition edition,IReadOnlyList<FoleyNeed> needs,
        IReadOnlyList<FoleySetting> settings,CancellationToken token,SoundPerformanceSheet? sheet=null)
    {
        token.ThrowIfCancellationRequested();
        sheet?.Validate(edition);
        var inventory=await store.InventoryAsync(edition,token);
        if (sheet!=null) inventory=inventory with { Existing=sheet.Events, Pending=new HashSet<(string,string)>() };
        return FoleyGapReview.Assess(edition,needs,inventory,new FoleyLibraryIndex(inventory.Clips),settings,[],token);
    }

    public async Task<FoleyPreparationResult> PlanAsync(ISoundEdition edition,IReadOnlyList<FoleyNeed> needs,
        int maximumNewSounds,CancellationToken token,IReadOnlyList<FoleySetting>? settings=null)
    {
        token.ThrowIfCancellationRequested();
        var inventory=await store.InventoryAsync(edition,token);
        var library=new FoleyLibraryIndex(inventory.Clips);
        var occupied=inventory.Pending.ToHashSet();
        var counts=inventory.Existing.GroupBy(e=>e.SceneId).ToDictionary(g=>g.Key,g=>g.Count(),StringComparer.Ordinal);
        foreach (var e in inventory.Existing) occupied.Add((e.SceneId,e.Key));
        var additions=new List<SoundPerformance>();
        var missing=new List<FoleyNeed>();
        var eligible = new List<FoleyNeed>();
        foreach (var need in needs)
        {
            token.ThrowIfCancellationRequested();
            if (inventory.Existing.Count+eligible.Count>=SoundPerformanceSheet.MaximumEvents) break;
            if (counts.GetValueOrDefault(need.SceneId)>=StorySound.MaximumPassageSounds ||
                !occupied.Add((need.SceneId,need.Key))) continue;
            var scene=edition.Book.FindScene(need.SceneId) ?? throw new InvalidDataException("Unknown sound scene.");
            if (edition.Book.SoundFile(need.Key.Split(':',2)[0],scene.Chapter)!=null) continue;
            counts[need.SceneId]=counts.GetValueOrDefault(need.SceneId)+1;
            eligible.Add(need);
        }

        // Resolve against the live library on every build, even when the passage
        // analysis was cached. Never send prose, speaker identities or audio.
        var descriptions = eligible.Where(n => n.Voice is null && n.Performer is null)
            .Select(n => n.Description).Distinct(StringComparer.Ordinal).Take(256).ToArray();
        var rankings = semantic is not null && descriptions.Length > 0 && inventory.Clips.Count > 0
            ? await semantic.SearchAsync(descriptions, token) : null;
        var semanticMatches = 0;
        var matches=new Dictionary<FoleyNeed,(int Count,SoundClip? Clip,bool Semantic)>();
        foreach (var need in eligible)
        {
            token.ThrowIfCancellationRequested();
            var signature=need.RecordingRequest();
            matches.TryGetValue(signature,out var prior);
            var vary=FoleyLibraryIndex.Rotate(need.Source);
            var (take, ranked) = (prior.Clip, prior.Semantic);
            if (prior.Count == 0 || (vary || ranked) && take != null)
            {
                var hits = need.Voice is null && need.Performer is null
                    ? rankings?.GetValueOrDefault(need.Description) : null;
                take = library.Choose(need, prior.Count, hits, out ranked);
            }
            if (ranked) semanticMatches++;
            matches[signature]=(prior.Count+1,take,ranked);
            if (take is null) missing.Add(need);
            else additions.Add(Place(need,take));
        }

        var reused=additions.Count;
        // A partial inventory is not evidence that a sound is missing.
        var limit=inventory.Truncated || !catalogue.Configured ? 0 : Math.Clamp(maximumNewSounds,0,32);
        var requests=missing.Where(n=>n.CanGenerate)
            .GroupBy(n=>(n.Description,n.Seconds,n.Loop))
            .OrderByDescending(g=>g.Count()).ThenBy(g=>g.Key.Description,StringComparer.Ordinal).ToList();
        var rendered=0;
        var unresolved=new List<string>();
        foreach (var group in requests)
        {
            token.ThrowIfCancellationRequested();
            if (rendered<limit)
            {
                try
                {
                    var take=await catalogue.PrepareImportAsync(group.First(),token);
                    rendered++;
                    foreach (var need in group) additions.Add(Place(need,take));
                    continue;
                }
                catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException or TimeoutException)
                {
                    // Stop dispatch on quota exhaustion, rejection or provider outage.
                    // The completed recordings and eligible local layers still play.
                    limit=0;
                }
            }
            unresolved.Add(group.Key.Description);
        }
        if (additions.Count>0)
            new SoundPerformanceSheet(1,edition.Book.Id,edition.Book.Edition,edition.Digest,[..additions]).Validate(edition);
        return new(inventory.Existing,additions,reused,rendered,missing.Count-(additions.Count-reused),
            unresolved,inventory.Truncated)
        {
            SemanticQueries = rankings?.Count ?? 0, SemanticMatches = semanticMatches,
            GapReport = FoleyGapReview.Assess(edition,needs,inventory,library,settings ?? [],additions,token)
        };
    }

    public static SoundPerformance Place(FoleyNeed need,SoundClip clip)
    {
        var floor=need.Material is "wood" or "carpet" or "marble" or "stone" or "concrete" or "tile" or "gravel"
            ? need.Material : "neutral";
        var distance=need.Distance ?? (need.Style=="distant" ? 6 : 1.3);
        var pan=need.Source is "footsteps" or "heels" && need.Seconds > 1 ? .16 : 0;
        var first=new SoundPart(0,0,clip.Id,need.Gain,1,-pan,pan,distance,distance,floor);
        return new(need.SceneId,need.Key,Enumerable.Range(0,Math.Clamp(need.Contacts,1,4))
            .Select(i=>first with { AtMs=i*need.ContactIntervalMs,Rate=i%2==0 ? 1 : .96 }).ToArray());
    }
}
