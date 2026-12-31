using Numa.Core;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Numa.Web.Services;

public sealed record SoundAnchor(string Key, string Cue, int Word, string Evidence, DescribedSound? Design = null)
{
    internal bool ContactContinues { get; init; }
}

public sealed record AcousticChange(int Word, string? Room = null, bool? DoorOpen = null,
    bool? WindowOpen = null, bool? Hush = null, bool? Urgent = null, bool? ExteriorDoorOpen = null)
{
    // Closed vocabulary only. Never send the text that identified this room.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Setting { get; init; }
    internal string? Profile { get; init; }
    internal bool Traversed { get; init; }
}

internal sealed record PriorSound(string[] Started, string[] Stopped, bool Hushed, AcousticChange Openings);

public sealed record SoundFrame(string Location, string Scene, string Passage, string? Outcome, string[] Recent,
    string[] VisibleFacts, string[] Inventory, string? Baseline, bool AtRest)
{
    public bool Arrival { get; init; }
    public string? Daypart { get; init; }
    public int Chapter { get; init; }
    public bool KeepExpositionQuiet { get; init; }
    // Restraint suppresses optional embellishments only. Authored cues,
    // impacts, weather and room continuity remain part of the baseline.
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool Restrained { get; init; }
    public bool AnchoredFoley { get; init; }
    internal bool ArticleContact { get; init; }
    public PassageSound[] PassageSounds { get; init; } = [];
    public IReadOnlyList<SoundAnchor> Anchors { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    internal SoundWindow? SourceWindow { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal string? SoundBookId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool Editorial { get; init; }
    internal string? SourceSceneId => SourceWindow?.Parts.Scene.Id;
    [System.Text.Json.Serialization.JsonIgnore]
    internal Scene? FocusScene { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal IReadOnlyDictionary<string,SoundPerformance>? Prepared { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal IReadOnlyDictionary<string,string> ContinuingKeys { get; init; } = new Dictionary<string,string>();
    [System.Text.Json.Serialization.JsonIgnore]
    public MusicCue? Music { get; init; }
    public IReadOnlyDictionary<string,SoundPath>? Positions { get; init; }
    public IReadOnlyList<string> Continuing { get; init; } = [];
    public IReadOnlyDictionary<string,SoundPath>? ContinuingPositions { get; init; }
    public IReadOnlyList<AcousticChange> Changes { get; init; } = [];
    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    internal PriorSound? Earlier { get; init; }
    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    internal SceneWeatherSound? Weather { get; init; }
    // Include only the closed setting, precision and disclosure word in the plan cache key.
    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    internal AcousticSite? Site { get; init; }
    internal bool WithholdLocation { get; init; }
    internal AcousticChange? SettingChange { get; init; }
    // The local director uses the committed sound identifiers. No reader
    // prompt or original environmental proposal is sent to a sound provider.
    public string? EnvironmentAmbient { get; init; }
    public string? EnvironmentEffect { get; init; }
    public string? EnvironmentKind { get; init; }
    public string? EnvironmentSummary { get; init; }
    public bool EnvironmentChange { get; init; }
    private static SoundFrame Quiet() => new("","","",null,[],[],[],null,true);

    private const int RecentMomentLimit = 48;
    public const int ContextMomentLimit = EmergentThreads.RecentTurnLimit;

    public static SoundFrame FromReading(PublishedBook edition, SavedRun reading, int? start = null, int? end = null,int part = 0)
    {
        var state = reading.State;
        var parts = PassageLayout.Parts(edition.Book,reading,reading.Moments.Count-1);
        var scene = parts.Scene;
        var moment = reading.Moments[^1];
        if (moment.Detour?.Ending == true || SourceReading.Window(edition,reading,part) is not { } window ||
            (start.HasValue || end.HasValue) && !(start >= 0 && end > start)) return Quiet();
        var prior = reading.Moments.Count > 1 ? reading.Moments[^2] : null;
        var samePlace = prior is not null && prior.SceneId == moment.SceneId && prior.Location == moment.Location &&
            prior.Detour?.Title == moment.Detour?.Title && moment.ViewpointId == scene.ViewpointId;
        // Clip the saved words before making sound decisions. A page may end
        // entirely inside the previous character's part of a transition.
        var text = moment.Text;
        var (from,through) = start.HasValue && end.HasValue
            ? Page(text,start.Value,end.Value) : (window.Start,window.End);
        through = Math.Min(through,window.End);
        from = Math.Max(from,window.Start);
        var clipped = from > 0 || through < text.Length;
        from = Math.Max(from,parts.VisibleStart);
        if (from >= through) return Quiet();

        var moved = prior is not null && !samePlace;
        // A page entirely before the arrival still belongs to the old room.
        // Do not pass the new location, its audience or its inventory to a provider.
        var departing = moved && parts.ArrivalStart is int boundary && through <= boundary;
        if (departing) scene = parts.Origin;
        if (!WorldRules.CanSense(scene,scene.ViewpointId,"hearing")) return Quiet();
        var listener = !departing && moment.Narration != null && moment.SceneId != scene.Id
            ? edition.Scene(moment.SceneId) : null;
        if (listener != null && (!WorldRules.CanSense(listener.At(state),listener.ViewpointId,"hearing") ||
            !WorldRules.CanSense(scene,listener.ViewpointId,"hearing"))) return Quiet();
        var outcomeEnd = Math.Min(parts.OutcomeEnd,through);
        var outcome = from < outcomeEnd && WorldRules.CanSense(parts.Origin,parts.Origin.ViewpointId,"hearing") &&
            (samePlace || moved && prior!.Detour is null && moment.Detour is null)
            ? text[from..outcomeEnd].TrimEnd() : null;
        string passage;
        if (parts.ArrivalStart is int arrival)
            passage = arrival < through ? text[Math.Max(arrival,from)..through].TrimStart() : "";
        else if (samePlace && !clipped && scene.Interventions.Count == 0)
            passage = moment.Detour?.Passage ?? parts.Opening.Passage;
        else passage = text[from..through];

        // Keep the prepared room tone on pages within the same opening. Use
        // the page's own acoustic evidence when it establishes a different setting.
        var insideOpening = !clipped || parts.ArrivalStart is int onset && from >= onset;
        var baseline = moment.Detour is null && insideOpening && moment.ArrivalIndex == null &&
            moment.ChangedClaims is not { Count:>0 } && moment.SourceOffset is null
            ? (clipped ? SoundDirector.ChangedAmbience(passage) : null) ?? scene.Ambience : null;
        var changed = state.Turns.LastOrDefault()?.ActionId == StoryEnvironment.ActionId;
        var condition = state.Environment;
        PriorSound? earlier = null;
        var recent = samePlace && scene.Interventions.Count == 0
            ? RecentOutcomes(edition.Book,reading,scene,moment,changed,clipped,out earlier) : [];
        var (sounds, anchors, score) = SoundsOnPage(edition.Book,state,parts,moment,text,from,through,passage,outcome,changed,out var contact);
        if (baseline!=null && parts.Scene.OmittedSounds?.Contains((baseline,0))==true)
            baseline=null;
        var stageStart = Math.Max(window.Start,Math.Max(parts.VisibleStart,departing ? 0 : parts.ArrivalStart ?? 0));
        if (from-stageStart>8192)
        {
            // Start at a paragraph boundary, never in the middle of a quote.
            var split = text.IndexOf('\n',from-8192,8192);
            stageStart = split>=0 ? split+1 : from;
        }
        var continuing = new List<(int End,PassageSound Sound)>();
        if (from>stageStart && !departing && moment.Detour is null && moment.ArrivalIndex is null &&
            parts.ArrivalStart is int entered)
        {
            foreach (var cue in score?.Sounds ?? [])
            {
                if (!StorySound.Ambiences.Contains(cue.Cue)) continue;
                var at = entered + parts.Opening.Position(cue.Start) - parts.OpeningOffset;
                if (at<stageStart || at+cue.Length>from ||
                    !text.AsSpan(at,cue.Length).SequenceEqual(scene.Passage.AsSpan(cue.Start,cue.Length))) continue;
                continuing.Add((at+cue.Length-stageStart,cue));
            }
        }
        var stage = SoundDirector.Stage(text,stageStart,Math.Max(stageStart,from),through,continuing);
        if (!departing && moment.Detour==null && moment.Narration==null && scene.Id==state.SceneId)
            stage.Changes=SoundDirector.RestoreRoom(edition.Book,reading,stage.Changes);
        // A whole-scene suggestion is not evidence that a local activity
        // continued through a room change, silence, or an explicit stop.
        if (from>stageStart && baseline is not null && SoundDirector.LocalActivity(baseline) &&
            !stage.Beds.Contains(baseline) && !anchors.Any(a=>a.Cue==baseline))
            baseline = null;
        var weather = departing || condition?.Kind == "quiet" || WeatherOutlook.DisplayName(condition?.Kind) != null
            ? null : SoundDirector.SceneWeather(edition,reading,score,parts,from,through);
        // A short acoustic lookback can still contain the previous day's
        // rain. Do not let it bypass a new, word-timed onset on this page.
        if (weather is not null && score is not null)
            stage.Beds = stage.Beds.Where(key => !SoundDirector.IsWeatherCue(key) ||
                weather.Backgrounds.Contains(key)).ToArray();
        if (baseline is not null && weather?.Stopped.Contains(baseline) == true) baseline = null;
        if (baseline==StorySound.Silence && stage.Changes.Any(c=>c is { Hush:true,Word:>=0 }))
            baseline = scene.Ambience;
        var positions = PositionsFor(scene,state,sounds,
            continuing.Where(c=>stage.Beds.Contains(c.Sound.Cue)).Select(c=>c.Sound).ToArray(),
            samePlace && !clipped && moment.Detour is null && moment.ArrivalIndex is null && scene.Interventions.Count == 0 ? passage : null);
        var frame = Create(edition.Book,state,scene,moment.Detour?.Title ?? scene.Title,departing ? prior!.Location : moment.Location,
            passage,outcome,recent,baseline,!clipped && moment.Detour is null)
            with { Arrival = moved && !departing, EnvironmentChange = changed, Chapter = scene.Chapter, AnchoredFoley=true,
                Editorial=edition.UploadStatus==null,
                Daypart = (state.Minute % 1440) switch { <360 or >=1320 => "night", <720 => "morning",
                    <1080 => "afternoon", _ => "evening" },
                PassageSounds = sounds, Anchors = anchors, Positions = positions, ArticleContact=contact,
                SourceWindow = score is null ? null : new(parts,text,from,through),
                FocusScene = listener,
                WithholdLocation = departing || moment.Detour!=null || moment.Repair!=null || state.Branch!=null ||
                    edition.Geography?.At(moment.SceneId) is { AfterOffset: >0 },
                Site = departing || changed || condition != null || score == null ? null :
                    AcousticSite.Disclosed(edition,reading,listener ?? scene,from,through),
                ContinuingKeys = continuing.Where(c=>stage.Beds.Contains(c.Sound.Cue))
                    .GroupBy(c=>c.Sound.Cue).ToDictionary(g=>g.Key,g=>$"{g.Key}:{g.Max(c=>c.Sound.Start)}"),
                Continuing=stage.Beds, ContinuingPositions=stage.Positions, Changes=stage.Changes, Earlier=earlier,
                SettingChange=stage.SettingChange,
                Weather = weather,
                EnvironmentKind = condition?.Kind,
                EnvironmentSummary = condition?.Summary,
                EnvironmentAmbient = condition?.Ambient,
                EnvironmentEffect = from == 0 && condition?.Revision == state.Revision ? condition?.Effect : null,
                KeepExpositionQuiet = condition is null && moment.Detour is null && scene.Ambience == StorySound.Silence &&
                SoundDirector.IsExposition(scene.Location,passage) };
        var direction = moment.Detour is null && scene.Interventions.Count == 0 ? scene.Media?.Music : null;
        var arc = direction is null && !clipped && !departing && moment.Detour is null &&
            scene.Interventions.Count == 0 && edition.Book.Arcs.Count>0 && scene.Id==state.SceneId
            ? StoryEngine.BeatsAt(edition.Book,scene.At(state),state).FirstOrDefault(b=>b.ReaderVisible)?.ArcId : null;
        var restrained=!departing && moment.Detour==null && moment.ViewpointId==scene.ViewpointId &&
            moment.Direction is {Version:1,Focus:"restraint",Pace:not "urgent"} restraint &&
            restraint.Actor==scene.ViewpointId && restraint.Scene==scene.Id && restraint.Revision==state.Revision &&
            scene.Interventions.Count==0 && reading.EditionDigest==edition.Digest &&
            LiteraryDirector.Paces.Contains(restraint.Pace);
        return frame with { Music=MusicCue.For(frame,edition.Book.Id,direction,arc),Restrained=restrained };
    }

    private static IReadOnlyDictionary<string,SoundPath>? PositionsFor(Scene scene,Reading state,
        PassageSound[] sounds,PassageSound[] previous,string? continuing)
    {
        if (scene.Media is not { Sounds.Count:>0 } media) return null;
        var paths = new Dictionary<string,SoundPath>();
        foreach (var prior in previous.OrderBy(c=>c.Start))
            if (media.Position(scene,state,prior) is { } placed)
                paths[prior.Cue] = new(placed.To ?? placed.From);
        foreach (var sound in scene.PassageSounds ?? [])
        {
            // An ongoing background can move between decisions, but an effect
            // has a position only on the page that actually introduced it.
            if (!sounds.Contains(sound) && !(continuing != null && StorySound.Ambiences.Contains(sound.Cue) &&
                continuing.Contains(scene.Passage.Substring(sound.Start,sound.Length),StringComparison.Ordinal))) continue;
            if (media.Position(scene,state,sound) is { } location)
                paths[sound.Cue] = new(location.From,location.To);
        }
        return paths.Count == 0 ? null : paths;
    }

    private static readonly ConditionalWeakTable<Scene, SourceAudio> SourceSounds = new();
    private static readonly ConditionalWeakTable<BookEdition, IReadOnlySet<string>> FeminineNames = new();

    internal sealed record SoundWindow(PassageLayout.PassageParts Parts,string Text,int From,int Through)
    {
        // The last word must be on this page even if the phrase began on the previous one.
        internal (int Start,int End)? Range(PassageSound sound)
        {
            if (Parts.ArrivalStart is not int origin || sound.Start<0 ||
                sound.Length<1 || sound.Start>Parts.Scene.Passage.Length-sound.Length) return null;
            var start=Parts.Opening.Position(sound.Start)-Parts.OpeningOffset+origin;
            var end=Parts.Opening.Position(sound.Start+sound.Length)-Parts.OpeningOffset+origin;
            if (start<origin || start<Parts.VisibleStart || end<=From || end>Through || end-start!=sound.Length ||
                !Text.AsSpan(start,sound.Length).SequenceEqual(Parts.Scene.Passage.AsSpan(sound.Start,sound.Length))) return null;
            return (start,end);
        }
    }

    private static (PassageSound[] Sounds, IReadOnlyList<SoundAnchor> Anchors, SourceAudio? Score) SoundsOnPage(BookEdition book,
        Reading state,PassageLayout.PassageParts parts,Moment moment,string text,int from,int through,string passage,string? outcome,
        bool environmentChange,out bool contactOnPage)
    {
        contactOnPage=false;
        var sounds = new List<PassageSound>();
        var resolved = new List<(string Key, string Cue, int End, string Evidence, DescribedSound? Design)>();
        var names = FeminineNames.GetValue(book,SoundDirector.FeminineSoundNames);
        void Add(string key, string cue, int start, int end, DescribedSound? design = null)
        {
            if (start < parts.VisibleStart || end <= from || end > through || end <= start) return;
            resolved.Add((key,cue,end,SoundDirector.ContactEvidence(cue,design?.Description,text,start,end,from,through),design));
        }
        void ScanVisible(string? visible, int origin, string prefix)
        {
            if (origin < 0 || string.IsNullOrWhiteSpace(visible)) return;
            foreach (var cue in SoundDirector.MergeSourceSounds(visible,feminineNames:names,describeUnmatched:true))
                Add($"{cue.Cue}:{prefix}{origin+cue.Start}",cue.Cue,origin+cue.Start,origin+cue.Start+cue.Length,cue.Design);
        }

        // A weather reset can describe the old sound fading out. Its committed
        // environment and effect override already direct the transition.
        SourceAudio? score = null;
        if (!environmentChange) ScanVisible(outcome,from,"action-");
        if (moment.Detour is null && moment.ArrivalIndex is null && parts.ArrivalStart is int arrival && arrival < through)
        {
            score = SourceSounds.GetValue(parts.Scene, scene => new SourceAudio(
                SoundDirector.SourceScore(scene,names),
                SoundDirector.WeatherStops(scene.Passage), SoundDirector.MentionsWeather(scene.Passage)));
            var window = new SoundWindow(parts,text,from,through);
            foreach (var sound in score.Sounds)
            {
                if (window.Range(sound) is not { } range) continue;
                if (parts.Scene.PassageSounds?.Contains(sound) == true) sounds.Add(sound);
                Add($"{sound.Cue}:{sound.Start}",sound.Cue,range.Start,range.End,sound.Design);
            }
        }
        else if (passage.Length > 0 && !environmentChange)
        {
            var origin = parts.ArrivalStart is int start ? Math.Max(from,start) : from;
            var index = origin < through ? text.IndexOf(passage,origin,through-origin,StringComparison.Ordinal) : -1;
            // A same-place receipt may carry an older setting as context.
            // Only sounds with evidence in this turn can fire again.
            if (outcome is null || index >= parts.OutcomeEnd) ScanVisible(passage,index,"visible-");
        }
        // Event observations can follow the edition's opening. They have no
        // offset in its sound score. Use only a heard, delivered paragraph,
        // never the event's intention, due time, actor or future outcome.
        if (!environmentChange && moment.Detour==null && moment.Narration==null &&
            parts.Scene.Id==state.SceneId && state.Revision>0 && book.EventRules.Count>0)
        {
            foreach (var memory in state.CharacterMemories.AsEnumerable().Reverse().Take(64))
            {
                if (memory.Revision!=state.Revision || memory.SceneId!=parts.Scene.Id ||
                    memory.CharacterId!=parts.Scene.ViewpointId || memory.EventId is not {} id ||
                    !book.EventsById.TryGetValue(id,out var rule)) continue;
                bool heard = memory.Kind switch
                {
                    "anticipation" => rule.Hint is { Sense:"hearing" } hint && hint.Text==memory.Item,
                    "event-observation" => rule.Discoveries.Any(d=>d.SceneId==memory.SceneId &&
                        d.Sense=="hearing" && d.Text==memory.Item),
                    _ => false
                };
                if (!heard) continue;
                var at=text.LastIndexOf(memory.Item,StringComparison.Ordinal);
                if (at<Math.Max(parts.VisibleStart,2) || !text.AsSpan(at-2,2).SequenceEqual("\n\n") ||
                    at+memory.Item.Length>through || at+memory.Item.Length<=from) continue;
                foreach (var cue in SoundDirector.SourceSoundCues(memory.Item))
                {
                    var end = at+cue.Start+cue.Length;
                    if (!resolved.Any(a=>a.Cue==cue.Cue && a.End==end))
                        Add($"{cue.Cue}:heard-{at+cue.Start}",cue.Cue,at+cue.Start,end);
                }
            }
        }
        // Use the current page's own words. An inventory label, a prior
        // chapter or another speaker's private recognition cannot start a cue.
        if (!environmentChange && moment.Detour==null && parts.Scene.World?.Body?.Wardrobe is not null)
        {
            var minimum=Math.Max(parts.VisibleStart,Math.Max(0,from-StorySound.MaximumSoundEvidenceLength));
            if (parts.ArrivalStart is { } arrived) minimum=Math.Max(arrived,minimum);
            if (minimum<through)
            foreach (var contact in Wardrobe.Contacts(book,parts.Scene,state))
            {
                var start=text.IndexOf(contact.Text,minimum,through-minimum,StringComparison.Ordinal);
                var end=start+contact.Text.Length;
                if (start<0 || end<=from) continue;
                contactOnPage=true;
                resolved.RemoveAll(a=>a.End>start && a.End<=end && !StorySound.Ambiences.Contains(a.Cue));
                if (parts.ArrivalStart is { } onset)
                    sounds.RemoveAll(c=>onset+parts.Opening.Position(c.Start)-parts.OpeningOffset>=start &&
                        onset+parts.Opening.Position(c.Start+c.Length)-parts.OpeningOffset<=end &&
                        !StorySound.Ambiences.Contains(c.Cue));
                if (contact.Effect is { } effect)
                    Add($"{effect}:contact-{start}",effect,start,end);
            }
        }
        if (resolved.Count == 0) return ([..sounds],[],score);
        var anchors = new List<SoundAnchor>(resolved.Count);
        var word = -1;
        var starts = Regex.EnumerateMatches(text.AsSpan(0,through),@"\S+");
        var more = starts.MoveNext();
        foreach (var item in resolved.OrderBy(item=>item.End))
        {
            while (more && starts.Current.Index < item.End) { word++; more=starts.MoveNext(); }
            anchors.Add(new(item.Key,item.Cue,Math.Max(word,0),item.Evidence,item.Design)
            {
                ContactContinues = SoundDirector.ContactContinues(item.Cue,item.Design?.Description,text,item.End,through)
            });
        }
        return ([..sounds],anchors,score);
    }

    private static (int Start,int End) Page(string text, int start, int end)
    {
        int index = 0, from = text.Length;
        foreach (var word in System.Text.RegularExpressions.Regex.EnumerateMatches(text,@"\S+"))
        {
            if (index == start) from = word.Index;
            if (++index == end) return (from,word.Index + word.Length);
        }
        return (from,text.Length);
    }

    private static string[] RecentOutcomes(BookEdition book, SavedRun reading, Scene scene, Moment moment,
        bool changed, bool clipped, out PriorSound? earlier)
    {
        var recent = new List<string>();
        // Only the three immediate outcomes can supply provider context. Older
        // activity and clipped pages retain acoustic state without its prose.
        // Never carry sound back across a departure, detour or change of listener.
        for (var index = reading.Moments.Count - 2; index > 0 && reading.Moments.Count - index <= RecentMomentLimit; index--)
        {
            var revision = reading.State.Revision - (reading.Moments.Count - 1 - index);
            var priorMoment = reading.Moments[index];
            var before = reading.Moments[index - 1];
            if (priorMoment.SceneId != scene.Id || before.SceneId != scene.Id || priorMoment.ViewpointId != scene.ViewpointId ||
                priorMoment.Location != moment.Location || before.Location != moment.Location ||
                priorMoment.Detour?.Title != moment.Detour?.Title || before.Detour?.Title != moment.Detour?.Title) break;
            var receipt = PassageLayout.IncomingTurn(reading.State, revision, reading.State.Revision);
            if (receipt?.ActionId==StoryEnvironment.ActionId)
            {
                changed=true;
                continue;
            }
            var text=priorMoment.JournalText;
            if (changed)
            {
                // An older weather observation can silence a restored source.
                // Preserve independent actions, such as stopping a motor, only
                // when their exact authored outcome appeared on this branch.
                if (receipt==null || receipt.Passage.Length==0 ||
                    !text.StartsWith(receipt.Passage,StringComparison.Ordinal) ||
                    RecordedTurn.AuthoredAction(book,scene,receipt.ActionId)?.Passage != receipt.Passage) continue;
                text=receipt.Passage;
            }
            recent.Add(Bound(text,440));
        }
        recent.Reverse();
        var count = clipped ? 0 : Math.Min(3, recent.Count);
        earlier = recent.Count > count ? SoundDirector.PriorContext(recent.Take(recent.Count - count)) : null;
        return recent.TakeLast(count).ToArray();
    }

    private static SoundFrame Create(BookEdition book, Reading state, Scene scene, string title, string location, string passage,
        string? outcome, string[] recent, string? baseline,bool includeContext)
    {
        return new(Bound(location, 180), Bound(title, 180), Bound(passage, 2400), outcome is null ? null : Bound(outcome, 1500),
            recent, includeContext ? FactVisibility.ForPrompt(book, scene, state).TakeLast(12).Select(f => Bound(f.Label, 180)).ToArray() : [],
            includeContext ? state.PersonalItems.Where(i => i.HolderId == scene.ViewpointId).Take(12).Select(i => Bound(i.Name, 90)).ToArray() : [],
            baseline, scene.Ending || scene.Id == "choose-viewpoint") { SoundBookId=book.Id };
    }

    private static string Bound(string s, int maximum) => s.Length <= maximum ? s : s[..(maximum/2)] + " … " + s[^(maximum/2)..];
}
