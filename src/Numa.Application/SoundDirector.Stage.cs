using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class SoundDirector
{
    // A movement or a scene-setting clause is evidence. A mentioned room,
    // a line of dialogue or a possible destination isn't a listener move.
    private static readonly Regex RoomEntry = Clue(
        @"(?:\b(?:he|she|we|i|you|they) (?:was |were |stood |sat |lay |waited |walked |went |stepped |moved |came |crossed |returned |followed |hurried |arrived |got |ran |slipped |turned )(?:back |out |up |down )?(?:into|in|to|on|across|through|at|inside|under)|\b(?:he|she|we|i|you|they) entered|(?:^|[.!?\n]\s*)(?:inside|in|at|on|under|back in)) " +
        @"(?:the |a |his |her |their |my |our )?(?<room>kitchen|bathroom|shower room|laundry room|bedroom|sitting room|living room|lounge|study|library|entrance hall|hallway|hall|corridor|foyer|gallery|stairs|stairwell|office|clinic|hospital|waiting room|examination room|ward|garden|terrace|balcony|yard|road|street|beach|path|antechamber|anteroom|vault|closet|vestibule|windowless (?:room|chamber)|covered (?:porch|entrance|walkway)|porch|veranda|awning|canopy|cantilever(?:ed)? (?:slab|roof))\b");
    private static readonly Regex Outside = Clue(@"\b(?:he|she|we|i|you|they) (?:went|stepped|walked|was|were|stood|waited) (?:back )?(?:outside|outdoors)\b");
    private static readonly Regex ReleasePressure = Clue(@"\b(?:the alarm stopped|the danger (?:had )?passed|the chase (?:was over|ended)|the all clear sounded)\b");
    private static readonly Regex PartialQuote = Clue(@"[“«「『""][^“”«»「」『』""\r\n]*\z");

    internal static (string[] Beds,AcousticChange[] Changes,IReadOnlyDictionary<string,SoundPath>? Positions)
        Stage(string text,int start,int from,int through,
        List<(int End,PassageSound Sound)> prepared)
    {
        if (start>=through) return ([],[],null);
        var words = PartialQuote.Replace(Literal(text[start..through]),m=>new string(' ',m.Length));
        var prior = from-start;
        var changes = new List<(int End,AcousticChange Cue)>();
        void Mark(Regex pattern, Func<Match,AcousticChange> make)
        {
            foreach (Match m in pattern.Matches(words))
            {
                if (!AudibleOccurrence(words,m.Index)) continue;
                changes.Add((m.Index+m.Length,make(m)));
            }
        }
        Mark(RoomEntry,m=>new(0,Room:RoomFor(m.Groups["room"].Value)));
        Mark(Outside,_=>new(0,Room:"open"));
        Mark(Aperture,ApertureChange);
        Mark(Hush,_=>new(0,Hush:true));
        Mark(MusicCue.Urgency(),_=>new(0,Urgent:true));
        Mark(ReleasePressure,_=>new(0,Urgent:false));
        changes.Sort((a,b)=>a.End.CompareTo(b.End));
        // Preserve only public acoustic state across screens. Earlier prose,
        // speaker identities and hidden locations are never part of the plan.
        var priorRoom = (string?)null;
        bool? door = null, window = null, exteriorDoor = null, hush = null, urgent = null;
        int move = 0, silence = 0;
        foreach (var (end,change) in changes)
        {
            if (end>prior) break;
            if (change.Room is not null)
            {
                move = end;
                priorRoom = change.Room;
                door = window = exteriorDoor = null;
                hush = false;
            }
            if (change.Hush==true) { silence = end; hush = true; urgent = false; }
            if (change.Urgent is bool pressure)
            {
                // A momentary scare can bridge a page break, never an entire chapter.
                urgent = pressure && prior-end<550;
                if (pressure) hush = false;
            }
            door = change.DoorOpen ?? door;
            window = change.WindowOpen ?? window;
            exteriorDoor = change.ExteriorDoorOpen ?? exteriorDoor;
        }
        var beds = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string,SoundPath>? positions = null;
        if (prior>0)
        {
            var earlier = words[..prior];
            var observed = SourceSoundCues(earlier).Where(c=>StorySound.Ambiences.Contains(c.Cue))
                .Select(c=>(End:c.Start+c.Length,Sound:c));
            foreach (var (end,sound) in prepared.Concat(observed).OrderByDescending(c=>c.End))
            {
                if (end<=silence || beds.Count==3) break;
                if (end<move && !Exterior(sound.Cue) || sound.Cue is "thunderroll" or "silence" ||
                    Stops.Any(s=>s.Key==sound.Cue && s.Pattern.Matches(earlier,end).Any(m=>AudibleOccurrence(earlier,m)))) continue;
                beds.Add(sound.Cue);
            }
            if (beds.Count>0)
            {
                hush = false;
                SpatialEvidence(earlier[silence..],beds.Contains,(key,path)=>
                    (positions ??= new(StringComparer.Ordinal))[key] = path with { From=path.To ?? path.From,To=null });
            }
        }
        var result = new List<AcousticChange>();
        if (priorRoom is not null || door.HasValue || window.HasValue || exteriorDoor.HasValue || hush==true || urgent==true)
            result.Add(new(-1,priorRoom,door,window,hush,urgent,exteriorDoor));
        var tokens = Regex.EnumerateMatches(text.AsSpan(0,through),@"\S+");
        int word = -1;
        var more = tokens.MoveNext();
        foreach (var (end,change) in changes)
        {
            if (end<=prior) continue;
            while (more && tokens.Current.Index<start+end) { word++; more=tokens.MoveNext(); }
            result.Add(change with { Word=Math.Max(word,0) });
            if (result.Count>=128) break;
        }
        return ([..beds],[..result],positions);
    }
}
