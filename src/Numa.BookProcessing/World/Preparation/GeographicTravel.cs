using Numa.Core;

namespace Numa.BookStudio;

internal static class GeographicTravel
{
    // A cited offset from a reviewed anchor is useful for fictional sites.
    // No geocoding of people's addresses. Co-located rooms use a zero offset.
    internal static MapPoint Offset(MapPoint origin,int metres,double bearing)
    {
        if (metres is <0 or >2_000_000 || !double.IsFinite(bearing) || bearing is <0 or >=360)
            throw new InvalidDataException("Invalid relative location. Use metres and a clockwise bearing from north.");
        if (metres==0) return origin;
        const double radians=Math.PI/180;
        var latitude=origin.Latitude*radians;
        var theta=bearing*radians;
        var distance=metres/6_371_000d;
        var lat=Math.Asin(Math.Sin(latitude)*Math.Cos(distance)+Math.Cos(latitude)*Math.Sin(distance)*Math.Cos(theta));
        var delta=Math.Atan2(Math.Sin(theta)*Math.Sin(distance)*Math.Cos(latitude),
            Math.Cos(distance)-Math.Sin(latitude)*Math.Sin(lat));
        return new(Math.Round(lat/radians,5),Math.Round((origin.Longitude+delta/radians+540)%360-180,5));
    }

    // Metres per minute. Straight-line estimates describe scale only. They
    // neither imply a traversable road nor change authored clock costs.
    private static double Speed(string mode) => mode switch
    {
        "walk"=>80, "horse"=>160, "carriage"=>130, "car"=>700, "bus"=>400,
        "rail"=>950, "ship"=>300, "boat"=>90,
        _=>throw new InvalidDataException($"Unsupported travel mode '{mode}'.")
    };

    internal static MapConnection Estimate(MapPlace from,MapPlace to,string mode,int? metres,int? minutes,
        IReadOnlyList<MapPoint> path)
    {
        if (path.Count is 1 or >512 || path.Any(p=>p==null)) throw new InvalidDataException("Invalid route geometry.");
        var speed=Speed(mode);
        var length=metres ?? checked((int)Math.Round(path.Count<2 ? from.Point.DistanceTo(to.Point) :
            path.Zip(path.Skip(1),(a,b)=>a.DistanceTo(b)).Sum()));
        return new(from.Id,to.Id,mode,length,minutes??checked((int)Math.Ceiling(length/speed))) {Path=path};
    }

    // Only a timed, same-viewpoint action that already describes the trip
    // can become an additional clickable route. Menu and story checks still run.
    internal static IReadOnlyList<MapJourney> Bind(BookEdition book,StoryGeography? legacy,
        IReadOnlyDictionary<string,MapPlace> places,IReadOnlyDictionary<string,MapScene> sites,
        Dictionary<(string,string,string),MapConnection> connections,CancellationToken token)
    {
        var journeys=(legacy?.Journeys??[]).ToList();
        var bound=journeys.Select(j=>(j.SceneId,j.ActionId)).ToHashSet();
        foreach (var from in sites.Values)
        {
            token.ThrowIfCancellationRequested();
            var origin=book.FindScene(from.SceneId)!;
            foreach (var a in origin.Actions)
            {
                if (a.To==null || !sites.TryGetValue(a.To,out var to) || to.PlaceId==from.PlaceId ||
                    bound.Contains((origin.Id,a.Id)) || ReadingControls.Utility(a) || a.IsIncidental ||
                    book.FindScene(a.To) is not { } target || target.ViewpointId!=origin.ViewpointId ||
                    origin.HistoryScope!=target.HistoryScope || !from.KnownPlaces.Contains(to.PlaceId)) continue;
                var minutes=WorldRules.Duration(origin,a);
                if (minutes<=0) continue;
                var mode=a.Label.Split(' ',2)[0].ToLowerInvariant() switch
                {
                    "walk" or "marcher"=>"walk", "drive" or "conduire"=>"car",
                    "ride" when a.Label.Contains("horse",StringComparison.OrdinalIgnoreCase)=>"horse",
                    "sail"=>"ship","row"=>"boat",
                    "take" when a.Label.Contains("train",StringComparison.OrdinalIgnoreCase)=>"rail",
                    "take" when a.Label.Contains("bus",StringComparison.OrdinalIgnoreCase)=>"bus",
                    "take" when a.Label.Contains("carriage",StringComparison.OrdinalIgnoreCase)=>"carriage",
                    _=>null
                };
                if (mode==null || !a.Label.Contains(places[to.PlaceId].Name,StringComparison.OrdinalIgnoreCase)) continue;
                var key=(from.PlaceId,to.PlaceId,mode);
                if (!connections.TryGetValue(key,out var link))
                {
                    link=Estimate(places[from.PlaceId],places[to.PlaceId],mode,null,minutes,[]);
                    if (link.Metres is <=0 or >2_000_000) continue;
                    connections.Add(key,link);
                }
                if (link.Metres<=2_000_000)
                    journeys.Add(new(origin.Id,a.Id,mode,link.Metres) {Path=link.Path});
            }
        }
        return journeys;
    }
}
