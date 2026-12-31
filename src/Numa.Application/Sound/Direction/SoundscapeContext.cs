using Numa.Core;

namespace Numa.Web.Services;

// Local selection hints only. These do not identify a place to a provider,
// introduce a new sound source, or grant access to a recording.
internal sealed record SoundscapeContext(string Setting, string Signature, int? Word, string Daypart,
    string? Neighbour, double Metres, bool Indoors, double Level)
{
    internal string? Profile { get; init; }
    internal string? Weather { get; init; }
    internal string Material { get; init; } = "neutral";
    internal string Opening { get; init; } = "none";
    internal bool Moving { get; init; }
    internal double NeighbourLevel { get; init; }
    internal int? NeighbourWord { get; init; }

    internal static SoundscapeContext? From(SoundFrame frame)
    {
        if (frame.Restrained || !SoundDirector.AllowsSetting(frame) || SoundDirector.IntentionalPause(frame))
            return null;

        var site = frame.Site;
        var move = frame.SettingChange ?? frame.Changes.LastOrDefault(c=>c.Room!=null);
        if (site?.Word is int cited && move?.Word < cited) move = null;
        string? profile;
        string setting, signature;
        int? word;
        if (move != null && (site == null || move.Profile == null || move.Profile != site.Profile))
        {
            // A reached change of room takes precedence over the chapter
            // setting. An adjacent exterior cannot follow us to another room.
            site = null;
            profile = move.Profile;
            setting = profile switch
            {
                "library" or "clinic" or "garden" or "ship" or "inn" => profile,
                "beach" or "pier" or "harbour" => "waterfront",
                _ => SoundDirector.Indoors(move.Room!) ? "interior" : "outdoor"
            };
            signature = AcousticSite.Fingerprint(frame.SoundBookId,"room/"+frame.SourceSceneId+"/"+(profile ?? setting));
            word = move.Word < 0 ? null : move.Word;
        }
        else if (site != null)
        {
            (setting,profile,signature,word) = (site.Kind,site.Profile,site.Signature,site.Word);
        }
        else
        {
            if (frame.WithholdLocation || AcousticSite.Classify(frame.Location) is not { } local) return null;
            (setting,profile) = local;
            signature = AcousticSite.Fingerprint(frame.SoundBookId,"location/"+frame.Location);
            word = null;
            if (frame.SourceWindow is { Parts.ArrivalStart: int at } window && at > window.From)
            {
                if (at >= window.Through) return null;
                word = ChoiceWindow.WordCount(window.Text.AsSpan(0,at));
            }
        }

        var indoors = setting is "interior" or "library" or "inn" or "clinic";
        var daypart = frame.Weather?.Today is "clear-night" or "starry-night" or "partly-cloudy-night" ?
            "night" : frame.Daypart switch { "night" or "morning" or "evening" => frame.Daypart, _ => "day" };
        var weather = ActiveWeather(frame);
        var (opening,openingWord) = indoors ? SoundDirector.ExteriorOpening(frame,move) : ("none",(int?)null);
        var material = Barrier(frame,profile,opening);
        var level = (daypart switch { "night"=>.68, "evening"=>.84, "morning"=>.93, _=>1d }) *
            (weather switch { "storm"=>.46, "rain" or "wind"=>.72, "snow"=>.8, _=>1d });
        var transmission = !indoors ? 1d : opening switch
        {
            "window" => .74, "door" => .60,
            "closed" => material switch { "stone"=>.05, "wood"=>.13, _=>.17 },
            _ => 0
        };
        // Distances are illustrative. Reduce a source behind glass or a wall
        // and fade it with separation. Never infer an open door from a room.
        var neighbour = transmission>0 && weather!="storm" ? site?.Neighbour : null;
        if (neighbour=="garden" && !SoundDirector.WeatherAllows(frame,"birds")) neighbour=null;
        var metres = neighbour==null ? 0 : site!.Metres;
        var neighbourLevel = neighbour==null ? 0 : level*transmission / (1 + metres/80);
        return new(setting,signature,word,daypart,neighbour,metres,indoors,level)
        {
            Profile=profile, Weather=weather, Material=material, Opening=opening,
            Moving=move is { Word:>=0, Traversed:true },
            NeighbourLevel=neighbourLevel,
            NeighbourWord=neighbour==null ? null : Later(site!.NeighbourWord,openingWord)
        };
    }

    private static int? Later(int? a,int? b) => a==null ? b : b==null ? a : Math.Max(a.Value,b.Value);

    private static string? ActiveWeather(SoundFrame frame)
    {
        var sky=frame.Weather;
        bool Grounded(string cue) => sky?.Stopped.Contains(cue)!=true &&
            (sky?.Backgrounds.Contains(cue)==true || frame.Continuing.Contains(cue) || frame.Baseline==cue);
        if (Grounded("thunderroll")) return "storm";
        if (Grounded("rain")) return "rain";
        if (Grounded("wind")) return "wind";
        return sky?.Today switch { "snow" or "sleet" or "hail"=>"snow","fog" or "mist"=>"fog",_=>null };
    }

    private static string Barrier(SoundFrame frame,string? profile,string opening)
    {
        if (opening is "window" or "door") return "neutral";
        var barrier = frame.Positions?.Where(pair=>SoundDirector.Exterior(pair.Key))
            .Select(pair=>pair.Value.From.Material).FirstOrDefault(m=>m is "wood" or "stone" or "glass");
        if (barrier!=null) return barrier;
        return profile switch
        {
            "vault" or "cave" or "castle" or "chapel" => "stone",
            "cabin" or "blockhouse" or "ship" => "wood",
            _ when opening=="closed" => "glass",
            "bedroom" or "library" or "study" => "carpet",
            "kitchen" or "clinic" => "tile",
            _ => "neutral"
        };
    }
}

public sealed partial class SoundDirector
{
    private static readonly System.Text.RegularExpressions.Regex Pause = Clue(
        @"\b(?:(?:nobody|no one|neither of (?:them|us)) (?:spoke|answered|made a sound|dared to speak)|" +
        @"(?:a|the) (?:long|painful|stunned|heavy|sudden|awkward) silence|" +
        @"(?:we|they|he|she|i) held (?:my|his|her|our|their) breath|without a sound|not a man stirred)\b");

    internal static bool IntentionalPause(SoundFrame frame)
    {
        var words = CurrentSoundText(frame);
        return Pause.Matches(words).Any(m=>AudibleOccurrence(words,m));
    }

    internal static (string Opening,int? Word) ExteriorOpening(SoundFrame frame,AcousticChange? move)
    {
        var initial = move is { Word:>=0 } ? null : AperturesAtStart(frame);
        bool? window = initial?.WindowOpen, door = initial?.ExteriorDoorOpen;
        int? word = null;
        foreach (var cue in frame.Changes)
        {
            if (cue.Word < 0 || cue.Word < move?.Word || cue.WindowOpen == null && cue.ExteriorDoorOpen == null) continue;
            window = cue.WindowOpen ?? window;
            door = cue.ExteriorDoorOpen ?? door;
            word = cue.Word;
        }
        return (window==true ? "window" : door==true ? "door" : window==false || door==false ? "closed" : "none",word);
    }
}
