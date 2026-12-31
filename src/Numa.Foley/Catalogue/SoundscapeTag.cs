namespace Numa.Foley;

// Only explicit editorial metadata can introduce sound without a manuscript
// action. A recording title, a generated suggestion or a place name cannot.
public sealed record SoundscapeTag(string Setting,string Layer,string Time,string? Weather=null,
    string? Trigger=null,string? Material=null,string? Continues=null)
{
    public const string Marker="soundscape:v1";

    public static bool Tagged(SoundClip clip) => clip.Keywords.Contains("soundscape:",StringComparison.OrdinalIgnoreCase);

    public static SoundscapeTag? Parse(SoundClip clip)
    {
        if (!clip.Approved || clip.CastSpecific || !Tagged(clip) || clip.Keywords.Length>240 ||
            !SoundSearch.IsRecordingId(clip.Id) || clip.Loop==null || clip.Seconds is not (>0 and <=180)) return null;
        var tags=clip.Keywords.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        if (!tags.Contains(Marker,StringComparer.Ordinal)) return null;
        var fields=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (var tag in tags)
        {
            if (!tag.Contains(':')) continue;
            var pair=tag.Split(':',2);
            if (pair[0] is not ("setting" or "layer" or "time" or "weather" or "trigger" or "material" or "soundscape" or "continues") ||
                !fields.TryAdd(pair[0],pair[1]) || !FoleyLibraryIndex.IsLabel(pair[1])) return null;
        }
        if (!fields.TryGetValue("setting",out var place) || !fields.TryGetValue("layer",out var layer) ||
            !fields.TryGetValue("time",out var time) || time is not ("any" or "morning" or "day" or "evening" or "night") ||
            layer is not ("bed" or "texture" or "detail") || (layer!="detail")!=clip.Loop ||
            layer=="detail" && clip.Seconds>30) return null;
        var trigger=fields.GetValueOrDefault("trigger");
        if (place=="action" && (layer!="detail" || trigger==null)) return null;
        var continues=fields.GetValueOrDefault("continues");
        if (continues!=null && (!SoundSearch.IsRecordingId(continues) || continues==clip.Id || layer=="detail")) return null;
        return new(place,layer,time,fields.GetValueOrDefault("weather"),trigger,fields.GetValueOrDefault("material"),continues);
    }
}
