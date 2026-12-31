using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.BookStudio;

// The source atlas and the verbatim citations are private project inputs.
// Only the checked projection can be placed in the public catalogue.
public static class GeographyAgent
{
    internal const string Register = "WorldDetails/reading-map.json";
    internal const string Atlas = "WorldDetails/locations-map.json";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties=false, MaxDepth=32, RespectNullableAnnotations=true,
        NumberHandling=JsonNumberHandling.Strict
    };

    private sealed record Place(string Id, string? Name, string? Kind, MapPoint? Point,
        string? Precision, string[]? Hierarchy, string? Source, string? Placement, bool ShowWhenUnknown=false,
        string? RelativeTo=null,int? OffsetMetres=null,double? BearingDegrees=null);
    private sealed record Evidence(string SceneId,int Chapter,string Quote,string PlaceId,string[]? KnownPlaces,
        string[]? WalkDestinations);
    private sealed record Link(string From,string To,string Mode,int? Metres,int? Minutes,string Source,MapPoint[]? Path);
    private sealed record Source(int Version,string? Credit,string? Atlas,Place[] Places,Evidence[]? Anchors,Link[]? Connections);
    private sealed record MapRequest : IAgentQuestion<Result>;
    public sealed record Result(StoryGeography? Map,GeographyCoverage Coverage,IReadOnlyList<Suggestion> Suggestions);
    public sealed record Suggestion(string SceneId,int Chapter,string PlaceId,double Similarity);
    private static async Task<Source> ReadAsync(string root,string relative,CancellationToken token)
    {
        var file=new FileInfo(Path.Combine(root,relative));
        if (!file.Exists || file.Length is <=0 or > BookProjectImporter.MaximumReferenceBytes ||
            file.LinkTarget!=null || file.Directory?.LinkTarget!=null)
            throw new InvalidDataException($"Missing or unsafe map register {relative}.");
        await using var stream=file.OpenRead();
        var data=await JsonSerializer.DeserializeAsync<Source>(stream,Json,token);
        if (data is not {Version:1,Places.Length:<=1024} || data.Anchors?.Length>16384 ||
            data.Connections?.Length>4096 || data.Places.Any(p=>p==null || string.IsNullOrWhiteSpace(p.Id)) ||
            data.Places.DistinctBy(p=>p.Id).Count()!=data.Places.Length)
            throw new InvalidDataException($"Invalid map register in {relative}.");
        return data;
    }

    public static async Task<Result> PrepareAsync(StoryPackage edition,string project,CancellationToken token)
    {
        using var bus=AgentBus.Offline(token);
        bus.Handle<MapRequest,Result>(AgentDirectory.MapEdition,async (_,_,ct)=>
        {
            var register=File.Exists(Path.Combine(project,Register)) ? await ReadAsync(project,Register,ct) : null;
            Source? atlas=null;
            if (register?.Atlas is { } path)
            {
                if (path!="locations-map.json") throw new InvalidDataException("Unsupported atlas reference.");
                atlas=await ReadAsync(project,Atlas,ct);
            }
            return Compile(edition,register,atlas,ct);
        });
        return await bus.AskAsync(AgentRole.Orchestrator,new MapRequest(),token);
    }

    // Merge only the map property, retaining unrecognised publisher metadata.
    public static byte[] Attach(byte[] bytes,StoryPackage package,StoryGeography map)
    {
        var catalog=JsonNode.Parse(bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) ? bytes.AsSpan(3) : bytes)
            ?.AsObject() ?? throw new InvalidDataException("Missing catalogue.");
        var previous=CatalogMetadata.Parse(bytes);
        GeographyCoverage.RequireRetention(previous.ReadingMap,map);
        catalog["readingMap"]=JsonSerializer.SerializeToNode(map,Json);
        var result=JsonSerializer.SerializeToUtf8Bytes(catalog,Json);
        CatalogMetadata.Parse(result).ValidateSharedStories(package.Book,package.Guide.Geography);
        return result;
    }

    internal static async Task PrepareBuildAsync(string directory,string inputs,CancellationToken token)
    {
        var package=StoryPackage.Load(directory);
        var result=await PrepareAsync(package,inputs,token);
        if (result.Map==null) return;
        var path=Path.Combine(directory,"catalog.json");
        var bytes=Attach(await File.ReadAllBytesAsync(path,token),package,result.Map);
        await File.WriteAllBytesAsync(path,bytes,token);
        if (result.Suggestions.Count>0)
            await File.WriteAllBytesAsync(Path.Combine(directory,"authoring","geography-review.json"),
                JsonSerializer.SerializeToUtf8Bytes(result.Suggestions,Json),token);
    }

    private static Result Compile(StoryPackage package,Source? register,Source? atlas,CancellationToken token)
    {
        var book=package.Book;
        var legacy=package.Guide.Geography;
        var places=(legacy?.Places??[]).ToDictionary(p=>p.Id);
        var anchors=(legacy?.Scenes??[]).ToDictionary(s=>s.SceneId,
            s=>s with {PassageSha256=StoryGeography.PassageHash(book.FindScene(s.SceneId)!)});
        var links=(legacy?.Connections??[]).ToDictionary(c=>(c.From,c.To,c.Mode));
        var existing=(atlas?.Places??[]).ToDictionary(p=>p.Id);
        var reviewed=new Dictionary<string,string>();
        if (register!=null)
        {
            if (register.Anchors is not {Length:>0} || string.IsNullOrWhiteSpace(register.Credit))
                throw new InvalidDataException("A reviewed map needs attribution and scene evidence.");
            foreach (var p in register.Places)
            {
                existing.Remove(p.Id,out var original);
                var name=p.Name??original?.Name;
                var kind=p.Kind??original?.Kind;
                var point=p.Point??original?.Point;
                if (p.RelativeTo!=null || p.OffsetMetres!=null || p.BearingDegrees!=null)
                {
                    if (point!=null || p.Precision=="verified" || p.RelativeTo==null || p.RelativeTo==p.Id ||
                        !places.TryGetValue(p.RelativeTo,out var origin) || p.OffsetMetres==null ||
                        p.OffsetMetres>0 && p.BearingDegrees==null)
                        throw new InvalidDataException($"Missing or conflicting reference point for {p.Id}.");
                    point=GeographicTravel.Offset(origin.Point,p.OffsetMetres.Value,p.BearingDegrees??0);
                }
                if (name==null || kind==null || point==null || p.Precision is not ("approximate" or "verified" or "fictional") ||
                    (p.Source??original?.Placement) is not {Length:>0 and <=1000} || p.Hierarchy is not {Length:>0 and <=8})
                    throw new InvalidDataException($"Missing location provenance or hierarchy for '{p.Id}'.");
                places[p.Id]=new(p.Id,name,kind,point)
                    {Precision=p.Precision,Hierarchy=p.Hierarchy,ShowWhenUnknown=p.ShowWhenUnknown};
            }
            if (existing.Count>0) throw new InvalidDataException($"Unreviewed source place '{existing.Keys.First()}'.");
            foreach (var item in register.Anchors)
            {
                token.ThrowIfCancellationRequested();
                if (item==null || string.IsNullOrWhiteSpace(item.SceneId) || string.IsNullOrWhiteSpace(item.Quote) ||
                    item.Quote.Length>380 || book.FindScene(item.SceneId) is not {Ending:false} scene ||
                    scene.Chapter!=item.Chapter || !places.ContainsKey(item.PlaceId) ||
                    !reviewed.TryAdd(item.SceneId,item.PlaceId))
                    throw new InvalidDataException($"Invalid scene or duplicate map anchor '{item?.SceneId}'.");
                if (item.Quote.Length<8 && item.Quote!=scene.Passage)
                    throw new InvalidDataException($"Map evidence is too short in scene '{item.SceneId}'.");
                anchors[scene.Id]=MapScene.Cited(scene,item.PlaceId,item.Quote) with {
                    KnownPlaces=item.KnownPlaces??[], WalkDestinations=item.WalkDestinations??[]
                };
            }
            foreach (var leg in (atlas?.Connections??[]).Concat(register.Connections??[]))
            {
                if (leg==null || leg.Source is not {Length:>0 and <=1000} ||
                    !places.TryGetValue(leg.From,out var from) || !places.TryGetValue(leg.To,out var to))
                    throw new InvalidDataException("Missing endpoints or evidence for a connection.");
                var connection=GeographicTravel.Estimate(from,to,leg.Mode,leg.Metres,leg.Minutes,leg.Path??[]);
                if (!links.TryAdd((leg.From,leg.To,leg.Mode),connection))
                    throw new InvalidDataException($"Duplicate {leg.Mode} connection from {leg.From} to {leg.To}.");
            }
        }
        // Direct, unambiguous scene location labels can reuse a reviewed
        // point. A chapter number or character affiliation is never enough.
        if (places.Count==0)
            return new(null,GeographyCoverage.Measure(book,null),[]);
        var unique=places.Values.GroupBy(p=>p.Name,StringComparer.OrdinalIgnoreCase)
            .Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>g.Single(),StringComparer.OrdinalIgnoreCase);
        foreach (var scene in book.Scenes)
        {
            token.ThrowIfCancellationRequested();
            if (scene.Ending || PovChoices.IsPicker(book,scene) || anchors.ContainsKey(scene.Id) ||
                !unique.TryGetValue(scene.Location,out var place)) continue;
            var at=scene.Passage.IndexOf(place.Name,StringComparison.OrdinalIgnoreCase);
            if (at<0 || at!=scene.Passage.LastIndexOf(place.Name,StringComparison.OrdinalIgnoreCase)) continue;
            anchors.Add(scene.Id,MapScene.Cited(scene,place.Id,scene.Passage.Substring(at,place.Name.Length)));
        }
        if (anchors.Count==0) throw new InvalidDataException("The prepared map has no bound scenes.");
        var journeys=GeographicTravel.Bind(book,legacy,places,anchors,links,token);
        var map=new StoryGeography {Version=3,Credit=register?.Credit??legacy!.Credit,
            Places=places.Values.ToArray(),Scenes=anchors.Values.ToArray(),Connections=links.Values.ToArray(),Journeys=journeys};
        new CatalogMetadata { ReadingMap=map }.ValidateSharedStories(book,legacy);
        var coverage=GeographyCoverage.Measure(book,map);
        if (register!=null && coverage.TotalChapters>0 && coverage.Chapters!=coverage.TotalChapters)
            throw new InvalidDataException($"Reviewed map covers {coverage.Chapters} of {coverage.TotalChapters} complete chapters.");
        var suggestions=GeographyLearner.Suggest(book,reviewed,anchors,token);
        return new(map,coverage,suggestions);
    }
}
