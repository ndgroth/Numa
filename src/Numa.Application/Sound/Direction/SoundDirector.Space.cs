using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class SoundDirector
{
    private static readonly Regex CoveredEntry = Clue(@"\b(?:covered (?:porch|entrance|walkway)|porch|veranda|awning|canopy|cantilever(?:ed)? (?:slab|roof))\b");
    private static readonly Regex SmallRoom = Clue(@"\b(?:antechamber|anteroom|vault|closet|vestibule|windowless (?:room|chamber))\b");
    private static readonly Regex LongRoom = Clue(@"\b(?:hall|hallway|corridor|stairs|stairwell|foyer|gallery|church|cathedral|couloir|escalier)\b");
    private static readonly Regex ReflectiveRoom = Clue(@"\b(?:kitchen|bathroom|shower|laundry|cuisine|buanderie)\b");
    private static readonly Regex FurnishedRoom = Clue(@"\b(?:bedroom|library|lounge|sitting room|living room|study|chambre|salon)\b");
    private static readonly Regex ClinicalRoom = Clue(@"\b(?:hospital|clinic|ward|consultation|waiting room|examination room|clinique|hôpital)\b");

    internal static bool Exterior(string cue) =>
        cue is "wind" or "rain" or "birds" or "coast" or "road" or "thunder" or "thunderroll";

    private static string RoomFor(string location,string? baseline=null)
    {
        if (CoveredEntry.IsMatch(location)) return "shelter";
        var setting=SettingFor(location);
        if (setting is "liftcar" or "underground" or "carinterior") return "tight";
        if (SmallRoom.IsMatch(location)) return "tight";
        if (LongRoom.IsMatch(location)) return "hall";
        if (ReflectiveRoom.IsMatch(location)) return "tile";
        if (FurnishedRoom.IsMatch(location)) return "soft";
        if (ClinicalRoom.IsMatch(location) || setting=="examination" || baseline=="ventilation") return "clinic";
        if (setting is "manor" or "hotellobby" or "restaurant" or "boutique") return "room";
        return baseline=="room" || StoryEnvironment.Sheltered(location) ? "room" : "open";
    }

    internal static bool Indoors(string room) => room is not ("open" or "shelter");

    // Send an acoustic treatment rather than the location. A prepared bed can
    // establish the interior when a chapter has no specific place label.
    internal static string Acoustics(SoundFrame frame)
    {
        if (frame.AtRest || frame.KeepExpositionQuiet || frame.EnvironmentKind=="quiet") return "open";
        return frame.Changes.FirstOrDefault(c=>c.Word<0)?.Room ?? RoomFor(frame.Location,frame.Baseline);
    }

    private const string Opening = @"(?:(?<external>front|back|outer|outside|exterior|patio|service) )?(?<opening>window|door)";
    private const string Article = @"(?:the |a |her |his |my |their |our )?";
    private static readonly Regex Aperture = Clue(
        @"\b(?:(?<action>open(?:s|ed)?|close[sd]?|shuts?|latched) " + Article + Opening +
        @"|(?:pulled|pushed) " + Article + Opening + @" (?<action>open|shut|closed)" +
        @"|" + Opening + @" (?:swung|clicked|slammed|came) (?<action>open|shut|closed))\b");

    private static AcousticChange ApertureChange(Match match)
    {
        var open = match.Groups["action"].Value.StartsWith("open",StringComparison.OrdinalIgnoreCase);
        if (match.Groups["opening"].Value.Equals("window",StringComparison.OrdinalIgnoreCase))
            return new(0,WindowOpen:open);
        return new(0,DoorOpen:open,ExteriorDoorOpen:match.Groups["external"].Success ? open : null);
    }

    private static AcousticChange ApplyOpenings(AcousticChange state, string words,
        bool timedDoor = false, bool timedWindow = false)
    {
        foreach (Match change in Aperture.Matches(words))
        {
            if (!AudibleOccurrence(words,change)) continue;
            var opening = ApertureChange(change);
            if (opening.DoorOpen.HasValue && timedDoor || opening.WindowOpen.HasValue && timedWindow) continue;
            state = state with
            {
                DoorOpen = opening.DoorOpen ?? state.DoorOpen,
                WindowOpen = opening.WindowOpen ?? state.WindowOpen,
                ExteriorDoorOpen = opening.ExteriorDoorOpen ?? state.ExteriorDoorOpen
            };
        }
        return state;
    }

    private static AcousticChange AperturesAtStart(SoundFrame frame)
    {
        var past = frame.Changes.FirstOrDefault(c=>c.Word<0);
        if (frame.Arrival) return past ?? new(-1);
        var openings = frame.Earlier?.Openings ?? new(-1);
        foreach (var excerpt in frame.Recent) openings = ApplyOpenings(openings, Literal(excerpt));
        var timedDoor = frame.Changes.Any(c=>c.Word>=0 && c.DoorOpen.HasValue);
        var timedWindow = frame.Changes.Any(c=>c.Word>=0 && c.WindowOpen.HasValue);
        openings = ApplyOpenings(openings, Literal(frame.Outcome), timedDoor, timedWindow);
        return new(-1,DoorOpen:past?.DoorOpen ?? openings.DoorOpen,WindowOpen:past?.WindowOpen ?? openings.WindowOpen,
            ExteriorDoorOpen:past?.ExteriorDoorOpen ?? openings.ExteriorDoorOpen);
    }

    // Conservative fallback for existing editions and newly written outcomes.
    // Never use a location hint to add a source. The mixer has already decided
    // which sounds are actually audible, including masking and silence.
    private static readonly Regex SpatialPhrase = Clue(
        @"\b(?:(?:to|from|on|at) (?:the |her |his |my |their |your |our )?(?:left|right)|distant|far away|in the distance|nearby|close by|approach(?:ing|ed)|drew closer|coming closer|mov(?:ing|ed) away|reced(?:ing|ed)|behind (?:the |a )?(?:glass|window|door|wooden door|closed door|stone wall|curtain|(?:removable )?panel)|underwater)\b");

    private static readonly Regex RoofRain = Clue(@"\b(?:on|against|down on) (?:the |a )?(?:flat |low |library |metal |slate )*roof\b");

    private static void SpatialEvidence(string? words, Func<string,bool> eligible, Action<string,SoundPath> set)
    {
        if (string.IsNullOrEmpty(words) || !SpatialPhrase.IsMatch(words) && !RoofRain.IsMatch(words)) return;
        var text = Literal(words);
        foreach (var clause in text.Split(['.','!','?',';','\n'],StringSplitOptions.RemoveEmptyEntries))
        {
            if (clause.Length > 240) continue;
            var roof = RoofRain.IsMatch(clause);
            if (!roof && !SpatialPhrase.IsMatch(clause)) continue;
            var cues = SourceSoundCues(clause).Select(c=>c.Cue).Distinct().Take(2).ToArray();
            if (cues.Length != 1) continue;
            var key = cues[0];
            if (!eligible(key)) continue;
            var marks = SpatialPhrase.Matches(clause).Select(m=>m.Value.ToLowerInvariant()).ToArray();
            var pan = marks.Where(m=>m.EndsWith("left",StringComparison.Ordinal) || m.EndsWith("right",StringComparison.Ordinal))
                .Select(m=>m.EndsWith("left",StringComparison.Ordinal) ? -.72 : .72).ToArray();
            var approaching = marks.Any(m=>m is "approaching" or "approached" or "drew closer" or "coming closer");
            var leaving = marks.Any(m=>m is "moving away" or "moved away" or "receding" or "receded");
            var distance = approaching || marks.Any(m=>m is "distant" or "far away" or "in the distance") ? 16 : 1;
            var material = marks.FirstOrDefault(m=>m.StartsWith("behind ",StringComparison.Ordinal) || m=="underwater") switch
            {
                "underwater" => "water",
                string s when s.EndsWith("wall",StringComparison.Ordinal) => "stone",
                string s when s.EndsWith("door",StringComparison.Ordinal) => "wood",
                string s when s.EndsWith("panel",StringComparison.Ordinal) => "panel",
                string s when s.EndsWith("curtain",StringComparison.Ordinal) => "cloth",
                string => "glass",
                _ => roof && key=="rain" ? "roof" : "open"
            };
            var from = new SoundPosition(pan.FirstOrDefault(),distance,material);
            var to = new SoundPosition(pan.LastOrDefault(),approaching ? 1 : leaving ? 16 : distance,material);
            set(key,new(from,from == to ? null : to) { Doorway=material=="wood" });
        }
    }

    private static IReadOnlyDictionary<string,SoundPath>? Locate(SoundFrame frame,HashSet<string> beds,HashSet<string> effects)
    {
        Dictionary<string,SoundPath>? paths = null;
        void Set(string key,SoundPath path) => (paths ??= new(StringComparer.Ordinal))[key] = path;
        if (frame.ContinuingPositions is not null)
            foreach (var (key,path) in frame.ContinuingPositions)
                if (beds.Contains(key)) Set(key,path);
        // A cue-wide inference would put every contact at the last one's
        // distance. Repeated contacts have their own bounded evidence.
        bool SharedEffect(string key) => effects.Contains(key) &&
            (!IsContact(key, null) || !frame.Anchors.Where(a => a.Cue == key).Skip(1).Any());
        SpatialEvidence(frame.Passage,key=>beds.Contains(key) || PassageEffectsVisible(frame) && SharedEffect(key),Set);
        SpatialEvidence(frame.Outcome,key=>!frame.Arrival && beds.Contains(key) || SharedEffect(key),Set);
        // The source must already be audible. Reposition a continuing layer
        // across a committed action without starting another copy of the clip.
        var room = Acoustics(frame);
        if (room!="open" || paths?.Values.Any(path=>path.Doorway)==true)
        {
            var apertures = AperturesAtStart(frame);
            foreach (var cue in beds.Concat(effects))
            {
                var existing = paths?.GetValueOrDefault(cue);
                var position = existing?.To ?? existing?.From;
                if (Exterior(cue))
                {
                    if (room=="open" || position?.Material is not (null or "open" or "glass")) continue;
                    var material = room=="shelter" ? "shelter" : apertures.WindowOpen==true || apertures.ExteriorDoorOpen==true ? "open" :
                        room=="tight" ? "stone" : apertures.ExteriorDoorOpen==false ? "wood" : "glass";
                    SoundPosition Place(SoundPosition? point) =>
                        new(point?.Pan ?? 0,point?.Metres ?? (room=="shelter" ? 1 : 3),material);
                    Set(cue,new(Place(existing?.From),existing?.To is { } end ? Place(end) : null) { RoomBoundary=true });
                }
                else if (existing is { Doorway:true } && apertures.DoorOpen==true)
                    Set(cue,existing with { From=existing.From with { Material="open" },
                        To=existing.To is { } end ? end with { Material="open" } : null });
            }
        }
        if (frame.Positions != null)
            foreach (var (key,path) in frame.Positions)
                if (beds.Contains(key) || effects.Contains(key)) Set(key,path);
        return paths;
    }
}
