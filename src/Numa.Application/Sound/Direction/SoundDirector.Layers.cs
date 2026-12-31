using System.Text.Json;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

internal sealed record SoundCue(string Key, string Kind, string Repeat, double Gain, bool Immediate = false, string? Clip = null)
{
    internal SoundVariation? Variation { get; init; }
    internal bool Steady { get; init; }
    internal bool Crisp { get; init; }
    internal int? Word { get; init; }
    internal bool IndoorBed { get; init; }
}

public sealed partial class SoundDirector
{
    private static readonly (string Key, Regex Pattern)[] Stops =
    [
        ("birds",Clue(@"\b(?:no birdsong|birds(?:ong)? (?:fell silent|stopped|went quiet|ceased|flew away))\b")),
        ("rain",Clue(@"\b(?:rain (?:had |has )?(?:stopped|ceased|ended|let up)|stopped raining|pluie (?:avait |a )?cessé)\b")),
        ("wind",Clue(@"\b(?:wind (?:had |has )?(?:stopped|fell|dropped|died|subsided)|vent (?:était |est )?tombé)\b")),
        ("stream",Clue(@"\b(?:water stopped|stream (?:ran dry|fell silent))\b")),
        ("hearth",Clue(@"\b(?:fire (?:went out|died)|extinguished the fire)\b")),
        ("machine",Clue(@"\b(?:(?:engine|motor|machine|vacuum|vacuum cleaner|fan) (?:stopped|died|fell silent|shut off|cut out)|(?:switched|turned|shut) off the (?:engine|motor|machine|vacuum|fan)|(?:switched|turned|shut) the (?:engine|motor|machine|vacuum|fan) off|(?:wound|coiled) (?:up )?the cord)\b")),
        ("road",Clue(@"\b(?:traffic (?:stopped|died away|fell silent)|(?:car|van|truck) (?:drove away|was gone|disappeared|passed out of sight))\b")),
        ("hoofbeats",Clue(@"\b(?:no hoofbeats|hooves fell still|horses stopped|carriage stopped)\b")),
        ("murmur",Clue(@"\b(?:no murmur|voices (?:ceased|died|fell silent|faded away)|crowd (?:fell silent|dispersed)|(?:gathering|meeting) (?:ended|broke up))\b")),
        ("washer",Clue(@"\b(?:(?:(?:washing|laundry) machine|washer|spin cycle) (?:stopped|finished|ended|fell silent)|(?:turned|switched) off (?:the |a )?(?:washing machine|washer))\b")),
        ("faucet",Clue(@"\b(?:(?:turn(?:ed|s)?|switch(?:ed|es)?|shut) off (?:the |a )?(?:tap|faucet)|(?:turned|shut) the (?:tap|faucet) off|(?:tap|faucet) (?:went quiet|stopped running)|water stopped running|finished (?:rinsing|washing up))\b")),
        ("clock",Clue(@"\b(?:clock (?:stopped|fell silent)|ticking (?:stopped|ceased|ended))\b")),
        ("thunderroll",Clue(@"\b(?:thunder (?:had |has )?(?:faded|died away|went quiet|ceased|stopped)|storm (?:had |has )?(?:moved away|passed|cleared|ended|gone inland)|tonnerre (?:a |avait )?cessé)\b"))
    ];
    private static readonly Regex Hush = Clue(@"\b(?:silence (?:fell|settled|returned)|all was (?:quiet|still)|(?:house|room|hall) (?:was|fell|went) (?:quiet|silent)|there was no sound|could hear no sound|everything fell silent)\b");

    private static IEnumerable<(int At, string Key, bool Start)> BackgroundChanges(string text,
        IEnumerable<PassageSound> cues, bool includeHush)
    {
        foreach (var cue in cues)
            if (StorySound.Ambiences.Contains(cue.Cue)) yield return (cue.Start, cue.Cue, true);
        foreach (var (id, pattern) in Stops)
            foreach (Match match in pattern.Matches(text))
                if (AudibleOccurrence(text, match)) yield return (match.Index + match.Length, id, false);
        if (includeHush)
            foreach (Match match in Hush.Matches(text))
                if (AudibleOccurrence(text, match)) yield return (match.Index + match.Length, "", false);
    }

    internal static PriorSound? PriorContext(IEnumerable<string> outcomes)
    {
        var activity = new Dictionary<string, bool>(StringComparer.Ordinal);
        var hushed = false;
        var openings = new AcousticChange(-1);
        foreach (var outcome in outcomes)
        {
            var text = Literal(outcome);
            openings = ApplyOpenings(openings, text);
            foreach (var change in BackgroundChanges(text, MatchCues(text, AmbientClues), true).OrderBy(c => c.At))
            {
                if (change.Key.Length == 0)
                {
                    hushed = true;
                    activity.Clear();
                }
                else activity[change.Key] = change.Start;
            }
        }
        if (activity.Count == 0 && !hushed && openings == new AcousticChange(-1)) return null;
        return new(activity.Where(p => p.Value).Select(p => p.Key).ToArray(),
            activity.Where(p => !p.Value).Select(p => p.Key).ToArray(), hushed, openings);
    }

    // Rebuild a small set of simultaneous sources from the current viewpoint.
    // The browser keeps compatible keys alive, independently of their ranking.
    private static ReadingSound Arrange(SoundFrame frame, ReadingSound primary, JsonElement? model = null)
    {
        if (frame.EnvironmentKind == "quiet") return Quiet;
        var beds = new HashSet<string>(StringComparer.Ordinal);
        var effects = new HashSet<string>(StringComparer.Ordinal);
        var hushed = false;
        var passageEffects = new Dictionary<string,int>(StringComparer.Ordinal);
        void Observe(string? words,bool allowEffects)
        {
            var text = Literal(words);
            if (string.IsNullOrWhiteSpace(text)) return;
            var cues = SourceSoundCues(text).ToArray();
            var updates = BackgroundChanges(text,cues,!frame.Changes.Any(c=>c is { Hush:true,Word:>=0 }));
            foreach (var change in updates.OrderBy(x => x.At))
            {
                if (change.Key.Length == 0) { beds.Clear(); hushed=true; }
                else if (change.Start) { beds.Add(change.Key); hushed=false; }
                else beds.Remove(change.Key);
            }
            if (allowEffects)
                foreach (var cue in cues)
                    if (StorySound.Effects.Contains(cue.Cue)) effects.Add(cue.Cue);
        }

        if (primary.Ambient != StorySound.Silence) beds.Add(primary.Ambient);
        if (primary.Effect != StorySound.Silence) effects.Add(primary.Effect);
        if (frame.Weather is { } sky) beds.UnionWith(sky.Backgrounds);
        foreach (var cue in frame.Continuing) beds.Add(cue);
        foreach (var sound in frame.PassageSounds)
        {
            if (!StorySound.IsAudibleCue(sound.Cue)) continue;
            if (StorySound.Ambiences.Contains(sound.Cue)) beds.Add(sound.Cue);
            else if (!frame.EnvironmentChange)
            {
                effects.Add(sound.Cue);
                passageEffects.TryAdd(sound.Cue,sound.Start);
            }
        }
        foreach (var anchor in frame.Anchors)
        {
            if (!StorySound.IsAudibleCue(anchor.Cue)) continue;
            // A live mix may leave a locally inferred sound quiet. Scene cues
            // already bound by the edition are handled independently above.
            if (model is not null && anchor.Cue!=primary.Ambient && anchor.Cue!=primary.Effect) continue;
            if (StorySound.Ambiences.Contains(anchor.Cue)) beds.Add(anchor.Cue);
            else if (!frame.EnvironmentChange) effects.Add(anchor.Cue);
        }
        if (model is null)
        {
            if (frame.Baseline is { } baseline && StorySound.Ambiences.Contains(baseline) && baseline != StorySound.Silence)
                beds.Add(baseline);
            // The source score already includes effects ending on this page.
            // Rechecking a fragment can lose a request or negation on the previous page.
            Observe(frame.Passage,frame.SourceWindow is not { From: > 0 } &&
                !frame.EnvironmentChange && (frame.Arrival || frame.Outcome is null));
            if (frame.Earlier is { } past)
            {
                if (past.Hushed) beds.Clear();
                beds.ExceptWith(past.Stopped);
                beds.UnionWith(past.Started);
                if (past.Hushed || past.Started.Length > 0) hushed = beds.Count == 0;
            }
            foreach (var prior in frame.Recent) Observe(prior,false);
            if (!frame.EnvironmentChange && !frame.Arrival) Observe(frame.Outcome,true);
        }
        else if (model.Value.TryGetProperty("layers",out var layers) && layers.ValueKind == JsonValueKind.Array)
        {
            foreach (var layer in layers.EnumerateArray().Take(8))
            {
                if (layer.ValueKind != JsonValueKind.Object || !layer.TryGetProperty("sound",out var sound) ||
                    sound.ValueKind != JsonValueKind.String || sound.GetString() is not { } key || key == StorySound.Silence ||
                    !layer.TryGetProperty("evidence",out var evidence) || evidence.ValueKind != JsonValueKind.String ||
                    evidence.GetString() is not { Length: >= 5 and <= 180 } quote) continue;
                if (StorySound.Ambiences.Contains(key) && CueEvidence(frame,"ambient",quote)) beds.Add(key);
                if (StorySound.Effects.Contains(key) && CueEvidence(frame,"effect",quote)) effects.Add(key);
            }
        }

        if (frame.EnvironmentKind == "other")
        {
            Observe(frame.EnvironmentSummary,false);
            if (frame.EnvironmentChange) Observe(frame.Outcome,true);
        }
        var storm = frame.EnvironmentKind == "storm";
        if (frame.EnvironmentAmbient is { } ambient && StorySound.Ambiences.Contains(ambient) && ambient != StorySound.Silence)
            beds.Add(ambient);
        if (storm) effects.Add("thunder");
        beds.RemoveWhere(cue => !WeatherAllows(frame, cue));
        effects.RemoveWhere(cue => !WeatherAllows(frame, cue));
        if (beds.Contains("rain") || beds.Contains("thunderroll") || effects.Contains("thunder"))
            beds.Remove("birds");
        var authoredFootwork = frame.PassageSounds.Any(s=>Footwork(s.Cue));
        if (authoredFootwork)
        {
            foreach (var cue in effects.Where(Footwork).ToArray())
                if (!frame.PassageSounds.Any(s=>s.Cue==cue) && !frame.Anchors.Any(a=>a.Cue==cue)) effects.Remove(cue);
        }
        else if ((effects.Contains("heels") || effects.Contains("heeltap")) &&
                 !frame.Anchors.Any(a=>a.Cue=="footsteps")) effects.Remove("footsteps");
        // A reflowed page may begin inside remembered or quoted speech.
        // Require an event identified against the source, not a clipped fragment.
        if (frame.AnchoredFoley)
            effects.RemoveWhere(id=>(IsFoley(id) || id=="shuffle" || !authoredFootwork && Footwork(id)) && !frame.Anchors.Any(a=>a.Cue==id));
        if (effects.Contains("femalelaugh") && !frame.Anchors.Any(a=>a.Cue=="laughter")) effects.Remove("laughter");
        var exteriorBeds = beds.Any(Exterior);
        var acoustics = Acoustics(frame);
        var sheltered = Indoors(acoustics);
        var insideTransition = frame.Changes.Any(c=>c.Room is { } room && Indoors(room));
        var distinctInterior = beds.Any(key=>key is not ("room" or "clock" or "washer" or "faucet") && !Exterior(key));
        if (distinctInterior || !sheltered && !insideTransition && exteriorBeds) beds.Remove("room");
        else if (exteriorBeds && insideTransition && !hushed) beds.Add("room");
        if (hushed && frame.EnvironmentKind == null && !frame.EnvironmentChange) effects.Clear();

        var main = frame.EnvironmentAmbient is { } active && beds.Contains(active) ? active :
            beds.Contains(primary.Ambient) ? primary.Ambient : beds.FirstOrDefault() ?? StorySound.Silence;
        var effect = effects.Contains(primary.Effect) ? primary.Effect :
            effects.FirstOrDefault(id => id != "thunder" || !storm) ?? StorySound.Silence;
        var selection = primary with { Ambient=main, Effect=effect, Positions=Locate(frame,beds,effects) };
        if (beds.Count == 0 && effects.Count == 0) return selection;
        if (frame.EnvironmentKind is null && frame.Weather is null && beds.Count <= 1 && effects.Count <= 1 && frame.Anchors.Count==0 &&
            !effects.Any(passageEffects.ContainsKey) && !effects.Any(IsFoley))
            return selection;
        var cues = new List<SoundCue>();
        SoundCue Bed(string key,bool primaryBed)
        {
            var cue = Background(key,primaryBed);
            if (key == "rain" && frame.Weather?.Today=="light-rain") cue = cue with { Gain=cue.Gain*.45 };
            if (key=="room" && exteriorBeds) cue = cue with { Gain=.35,IndoorBed=true };
            if (key == frame.EnvironmentAmbient || frame.Continuing.Contains(key)) return cue;
            var anchor = frame.Anchors.FirstOrDefault(a=>a.Cue==key);
            return anchor is null ? cue : cue with { Word=anchor.Word, Immediate=true };
        }
        if (main != StorySound.Silence) cues.Add(Bed(main,true));
        if (storm) cues.Add(new SoundCue("thunder","effect","random",.82,frame.EnvironmentEffect=="thunder")
            { Variation=ThunderVariation });
        var anchoredEffects = frame.Anchors.Where(a=>effects.Contains(a.Cue) && (!storm || a.Cue!="thunder"))
            .OrderBy(a=>a.Word).DistinctBy(a=>a.Key).ToArray();
        // A single movement may carry both a broad footstep and a heel label.
        // Match import order unless an editor placed a take on another label.
        // Keep both keys staged below so no unanchored fallback plays on top.
        var contacts = anchoredEffects.Where(a=>Footwork(a.Cue))
            .GroupBy(a=>(a.Word,a.Evidence))
            .Select(g=>g.FirstOrDefault(a=>frame.Prepared?.ContainsKey(a.Key)==true) ?? g.First())
            .ToHashSet();
        foreach (var anchor in anchoredEffects)
        {
            if (Footwork(anchor.Cue) && !contacts.Contains(anchor)) continue;
            cues.Add(Effect(anchor.Key,EffectGain(anchor.Cue,anchor.Cue==effect),anchor.Cue) with { Word=anchor.Word });
        }
        var staged = anchoredEffects.Select(a=>a.Cue).ToHashSet(StringComparer.Ordinal);
        foreach (var key in effects.Where(k => (!storm || k != "thunder") && !staged.Contains(k)).OrderByDescending(k=>k==effect))
        {
            var cueKey = passageEffects.TryGetValue(key,out var offset) ? key+":"+offset : key;
            cues.Add(Effect(cueKey,EffectGain(key,key==effect),key));
        }
        foreach (var id in beds.Where(id => id != main))
            cues.Add(Bed(id,false));
        // Keep room for the authored action and background on a dense page.
        if (cues.Count>SoundPlayback.MaximumLayers)
            for (var i=cues.Count-1;i>=0 && cues.Count>SoundPlayback.MaximumLayers;i--)
                if (IsFoley(cues[i].Clip ?? cues[i].Key)) cues.RemoveAt(i);
        return selection with { Cues = cues.Take(SoundPlayback.MaximumLayers).ToArray() };
    }

    internal static SoundCue Background(string id,bool primary)
    {
        var gain = primary ? 1 : .6;
        gain *= id switch { "clock" => .38, "washer" or "faucet" => .67, "thunderroll" => .72, _ => 1 };
        return new SoundCue(id,"background",id is "birds" or "hoofbeats" or "murmur" or "thunderroll" ? "random" : "loop",gain)
            { Steady=id=="wind", Variation=id=="thunderroll" ? ThunderVariation : null };
    }

    private static readonly SoundVariation ThunderVariation = new(8,38,.44,1.22,.84,1.05);
    private static readonly Dictionary<string,SoundVariation> Variations = new(StringComparer.Ordinal)
    {
        ["thunder"] = ThunderVariation,
        ["shuffle"] = new(8,26,.55,1.06,.92,1.09),
        ["whip"] = new(4,17,.78,1.06,.96,1.08),
        ["crop"] = new(4,17,.78,1.06,.96,1.1),
        ["heels"] = new(4,17,.9,1.06,.95,1.06),
        ["heeltap"] = new(4,17,.84,1.06,.96,1.08)
    };
    private static readonly HashSet<string> CrispEffects = ["shuffle","whip","crop","door","gate","bell","snap","heeltap","heels","glass","icebin"];
    private static readonly HashSet<string> IntermittentEffects = ["shuffle"];

    internal static SoundCue Effect(string key, double gain, string? clip = null)
    {
        var cue = clip ?? key;
        var recurring = IntermittentEffects.Contains(cue);
        return new(key,"effect",recurring ? "random" : "once",gain,Immediate:recurring,Clip:clip)
        {
            Variation = Variations.GetValueOrDefault(cue),
            Crisp = CrispEffects.Contains(cue)
        };
    }

    private static double EffectGain(string cue,bool primary) => cue switch
    {
        "inhale" or "sigh" or "swallow" => .37,
        "fabric" or "chair" or "stepstop" => .43,
        "refrigerator" => .37,
        "pipes" => .44,
        "icebin" => .54,
        "whip" or "crop" => .66,
        "heeltap" or "snap" => .57,
        "laughter" or "femalelaugh" => .56,
        _ => primary ? .85 : .55
    };
}
