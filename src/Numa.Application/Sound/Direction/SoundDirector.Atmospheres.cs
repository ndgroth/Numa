using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace Numa.Web.Services;

// A fixed query and its retry carry no location names, clock values or prose.
// Require evidence of the original setting even on a broader retry.
internal sealed record Atmosphere(string Id,string Query,string Retry,string Required)
{
    internal static readonly FrozenDictionary<string,Atmosphere> Catalog = new Atmosphere[]
    {
        new("manor","large house interior room tone","mansion interior ambience","house|mansion room|interior"),
        new("bedroom","quiet bedroom room tone","bedroom ambience","bedroom"),
        new("library","quiet library room tone","library interior ambience","library room|interior|ambience|ambient|atmosphere"),
        new("marblehall","large hallway ambience","corridor room tone","hallway|corridor|hall"),
        new("kitchen","kitchen refrigerator hum","kitchen room tone","kitchen"),
        new("pane","light rain window","rain glass window","rain|drizzle window|glass"),
        new("roof","heavy rain roof","rain on roof","rain roof|rooftop"),
        new("squall","storm wind rain","heavy rain wind","rain wind|storm"),
        new("shoreline","coastal waves wind","seaside waves","coast|sea|seaside|ocean|beach wave|surf"),
        new("garden","garden leaves breeze","garden rustling leaves","garden leaf|leaves|breeze|rustle"),
        new("hotellobby","quiet hotel lobby ambience","hotel lobby","hotel lobby"),
        new("restaurant","restaurant crowd ambience","restaurant interior","restaurant"),
        new("examination","medical examination room tone","clinic room tone","clinic|medical|hospital room|interior"),
        new("hospitalhall","hospital corridor ambience","hospital hallway","hospital|clinic corridor|hallway"),
        new("boutique","clothing store ambience","shop interior ambience","store|shop|boutique"),
        new("carinterior","car interior driving","driving inside car","car interior|inside drive|driving|road"),
        new("residential","residential distant traffic","quiet street traffic","traffic street|residential"),
        new("liftcar","elevator mechanical hum","lift motor ambience","elevator|lift motor|mechanical|hum"),
        new("nightcity","night city traffic","urban night ambience","night city|urban traffic|street"),
        new("underground","basement ventilation hum","underground room tone","basement|underground|vault"),
        new("indoorair","quiet indoor room tone","room tone","room tone"),
        new("ductair","ventilation air conditioner hum","ventilation ambience","ventilation|conditioner|hvac")
    }.ToFrozenDictionary(item=>item.Id,StringComparer.Ordinal);

    internal static readonly FrozenDictionary<string,Atmosphere> Queries =
        Catalog.Values.ToFrozenDictionary(item=>item.Query,StringComparer.Ordinal);

    internal bool Accepts(IReadOnlySet<string> metadata)
    {
        bool Has(string word) => metadata.Contains(LibraryCue.Root(word));
        return Required.Split(' ').All(group=>group.Split('|').Any(Has)) &&
            !new[]{"announcement","conversation","alarm","horn","beep","footsteps","thunder","lightning",
                "interview","broadcast","shouting","radio","construction","knocking","chime","bang"}.Any(Has) &&
            (Id!="pane" || !Has("heavy")) &&
            (Id is "pane" or "roof" or "squall" || !Has("rain"));
    }
}

public sealed partial class SoundDirector
{
    // Match places, never arbitrary mentions elsewhere in the paragraph.
    private static readonly (string Key,Regex Pattern)[] Settings =
    [
        ("hospitalhall",Clue(@"\b(?:clinic(?:al)?|hospital|medical) (?:corridor|hallway|hall)\b")),
        ("examination",Clue(@"\b(?:clinic|hospital|ward|exam(?:ination)? room|consult(?:ing|ation) room|medical office)\b")),
        ("hotellobby",Clue(@"\bhotel (?:lobby|foyer|reception)\b")),
        ("restaurant",Clue(@"\b(?:restaurant|bistro|cafe|café|brasserie)\b")),
        ("boutique",Clue(@"\b(?:boutique|clothing store|dress shop|fashion store)\b")),
        ("liftcar",Clue(@"\b(?:lift|elevator)\b")),
        ("underground",Clue(@"\b(?:vault|basement|cellar|underground|technical room|plant room|windowless chamber)\b")),
        ("carinterior",Clue(@"\b(?:(?:car|sedan|taxi|limousine) interior|(?:moving|driving|inside (?:a|the)) (?:car|sedan|taxi|limousine))\b")),
        ("marblehall",Clue(@"\b(?:hall|hallway|corridor|stairwell|foyer|gallery|couloir|upstairs passage|stair landing)\b")),
        ("kitchen",Clue(@"\b(?:kitchen|cuisine)\b")),
        ("bedroom",Clue(@"\b(?:bedroom|chambre)\b")),
        ("library",Clue(@"\b(?:library|study|reading room|bibliothèque)\b")),
        ("manor",Clue(@"\b(?:manor|mansion|country house|large house|great house|stately home)\b")),
        ("garden",Clue(@"\b(?:garden|orchard|jardin)\b")),
        ("shoreline",Clue(@"\b(?:beach|seashore|seafront|coast|shoreline|seaside)\b")),
        ("nightcity",Clue(@"\b(?:city|downtown|urban|city centre)\b")),
        ("residential",Clue(@"\b(?:street|residential road|suburb|neighbourhood|neighborhood)\b"))
    ];

    private static readonly Regex NoActivity = Clue(@"\b(?:deserted|abandoned|empty|unoccupied|nobody|no one|closed for the night|engine off|engine stopped|parked)\b");
    private static readonly Regex HeavyRain = Clue(@"\b(?:downpour|torrential|heavy rain|rain (?:pounded|hammered|drummed|battered)|roof|rooftop)\b");
    private static readonly Regex GlassRain = Clue(@"\b(?:window|glass|pane|drizzle|light rain|raindrops)\b");

    internal static string? SettingFor(string location)
    {
        if (location.StartsWith("Outside ",StringComparison.OrdinalIgnoreCase) ||
            location.Contains("remembered",StringComparison.OrdinalIgnoreCase)) return null;
        foreach (var (key,pattern) in Settings)
            if (pattern.IsMatch(location)) return key;
        return null;
    }

    private static bool Night(SoundFrame frame) =>
        frame.Weather?.Today is "clear-night" or "starry-night" or "partly-cloudy-night" ||
        frame.EnvironmentKind=="dark" || frame.Daypart=="night";

    private static string? Place(SoundFrame frame,AcousticChange? move)
    {
        var key=move is null ? SettingFor(frame.Location) : move.Setting;
        var empty=NoActivity.IsMatch(frame.Location) || NoActivity.IsMatch(Literal(frame.Passage));
        if (empty && key is "restaurant" or "hotellobby" or "boutique" or "carinterior") return null;
        if (key=="garden" && !Night(frame) && !WeatherAllows(frame,"birds")) return null;
        if (key is "residential" or "nightcity") return Night(frame) ? "nightcity" : "residential";
        return key;
    }

    private static bool OutsideSetting(string? id) => id is "shoreline" or "garden" or "residential" or "nightcity";

    private static bool AllowsAtmosphere(SoundFrame frame, IReadOnlyList<SoundLayer> layers) =>
        !layers.Any(l=>l.Kind=="background") && SoundPlayback.CanEnrich(frame) && AllowsSetting(frame);

    // A verified, previously active loop can resume even under dialogue.
    // A quotation alone still cannot select or start a new ambient sound.
    internal static bool AllowsSetting(SoundFrame frame)
    {
        if (frame.AtRest || frame.KeepExpositionQuiet || frame.EnvironmentChange ||
            frame.Baseline=="silence" || frame.EnvironmentKind is not null ||
            frame.Changes.Any(c=>c.Hush==true) || frame.Earlier?.Hushed==true) return false;
        var words=CurrentSoundText(frame);
        return !QuietSetting().IsMatch(words) && !Hush.IsMatch(words) && !Stops.Any(s=>s.Pattern.IsMatch(words));
    }

    // A listener can request a continuous background between isolated effects.
    // Use only neutral air here. A missing cue never implies traffic, voices or weather.
    internal static SoundPlaylist WithRoomTone(SoundFrame frame, SoundPlaylist plan)
    {
        if (plan.Ambient.Length != 0 || plan.StoppedCues.Length != 0 ||
            plan.Layers.Count >= SoundPlayback.MaximumLayers || !AllowsAtmosphere(frame, plan.Layers))
            return plan;

        var files = SoundPlayback.BundledClips("atmoindoorair");
        if (files.Length == 0) return plan;
        var tone = new SoundLayer("room:continuous", files, "background", "loop", 1, true)
        {
            Atmosphere = true, FallbackFiles = SoundPlayback.BundledClips("room")
        };
        return plan with { Ambient = files, Layers = [.. plan.Layers, tone] };
    }

    // Optional place-only background. Never infer weather, start a suppressed
    // appliance or fill an explicitly quiet scene. An existing layer wins.
    internal static SoundLayer? PlaceLayer(SoundFrame frame,IReadOnlyList<SoundLayer> layers)
    {
        if (!AllowsAtmosphere(frame, layers)) return null;
        var setting=Place(frame,frame.Changes.LastOrDefault(c=>c.Room is not null && c.Word<0));
        if (setting == null && frame.Site is { } site && !frame.Changes.Any(c=>c.Room != null) &&
            !frame.Location.StartsWith("Outside ",StringComparison.OrdinalIgnoreCase) &&
            !frame.Location.Contains("remembered",StringComparison.OrdinalIgnoreCase))
        {
            // Only a generic local background. A charted ship does not imply
            // motion or open water, and an address does not imply traffic.
            var profile = site.Kind switch
            {
                "waterfront" => "shoreline",
                "garden" when WeatherAllows(frame,"birds") || frame.Weather?.Today is
                    "clear-night" or "starry-night" or "partly-cloudy-night" => "garden",
                "library" => "library",
                "inn" or "interior" or "clinic" => "indoorair",
                _ => null
            };
            if (profile == null) return null;
            var files = SoundPlayback.BundledClips("atmo"+profile);
            if (files.Length == 0) return null;
            if (profile=="garden") files=[files[Night(frame) && files.Length>1 ? 1 : 0]];
            var cue = profile switch { "garden" => "garden", "shoreline" => "coast", _ => "room" };
            return new(cue,files,"background","loop",site.Precision=="verified" ? .48 : .36,true)
                { Atmosphere=true,Word=site.Word,Outdoors=OutsideSetting(profile) };
        }
        // A room label alone cannot override the director's decision to
        // leave an interior silent. A moving car or open setting has its own bed.
        if (setting is null || !OutsideSetting(setting) && setting!="carinterior") return null;
        var outside=OutsideSetting(setting);
        var key=setting switch { "shoreline"=>"coast", "garden"=>"garden", _=>"road" };
        return new(key,SoundPlayback.BundledClips("atmo"+setting),"background","loop",.62,false)
            { Outdoors=outside };
    }

    internal static SoundLayer DressBackground(SoundFrame frame,SoundLayer layer,out Atmosphere? search)
    {
        search=null;
        if (layer.Kind!="background" || layer.Repeat!="loop" || layer.Texture ||
            layer.Atmosphere && frame.Site!=null && layer.Key is "room" or "garden" or "coast" ||
            layer.Files.Length==0 || layer.Files.Any(f=>!f.StartsWith("/sound-library/"+layer.Key+"-",StringComparison.Ordinal)
                && !f.StartsWith("/sound-library/atmo",StringComparison.Ordinal))) return layer;
        var place=Place(frame,frame.Changes.LastOrDefault(c=>c.Room is not null && c.Word<0));
        if (place == null && frame.Site is { Word:null, Kind:"library" } && !frame.Changes.Any(c=>c.Room!=null))
            place="library";
        var night=Night(frame);
        string Indoor(string? setting) => (setting is null || OutsideSetting(setting))
            ? layer.Key=="ventilation" ? "ductair" : "indoorair" : setting;
        var rain=frame.Anchors.FirstOrDefault(a=>a.Cue=="rain")?.Evidence ?? "";
        var id=layer.Key switch
        {
            "room" or "ventilation" => Indoor(place),
            "rain" when frame.EnvironmentKind=="storm" || frame.Weather?.Today=="storm" => "squall",
            "rain" when layer.Space?.From.Material=="roof" || HeavyRain.IsMatch(rain) => "roof",
            "rain" when frame.Weather?.Today=="light-rain" || GlassRain.IsMatch(rain) ||
                layer.Space?.From.Material=="glass" => "pane",
            "coast" => "shoreline",
            "garden" => "garden",
            "road" when place=="carinterior" => "carinterior",
            "road" => night ? "nightcity" : "residential",
            _ => null
        };
        if (id is null) return layer;
        string[] Files(string profile) => SoundPlayback.BundledClips("atmo"+profile);
        var files=Files(id);
        if (files.Length==0) return layer;
        var changes=new List<AtmosphereChange>();
        if (layer.Key is "room" or "ventilation")
        {
            var active=id;
            foreach (var move in frame.Changes.Where(c=>c.Room is not null && c.Word>=0))
            {
                var next=Indoor(Place(frame,move));
                if (next==active) continue;
                changes.Add(new(move.Word,Files(next)));
                active=next;
            }
        }
        // Never delay an in-page room change for a network lookup. Generic
        // rooms also stay local: there is no more specific evidence to search.
        if (changes.Count==0 && id is not ("indoorair" or "ductair" or "garden"))
            search=Atmosphere.Catalog[id];
        var level=frame.Daypart switch { "morning"=>.93,"evening"=>.84,"night"=>.67,_=>1 };
        if (id=="garden") files=[files[night ? 1 : 0]];
        return layer with { Files=files, FallbackFiles=layer.Files, Atmosphere=true,
            RoomProfile=changes.Count>0 ? null : layer.RoomProfile,
            IndoorBed=layer.IndoorBed || changes.Count>0 && frame.Changes.Any(c=>c.Room is "open" or "shelter"),
            Gain=layer.Gain*(layer.Key=="rain" ? 1 : level), Switches=changes.Count>0 ? changes.ToArray() : null };
    }
}
