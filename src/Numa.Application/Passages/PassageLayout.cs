using Numa.Core;
using System.Text.RegularExpressions;

namespace Numa.Web.Services;

public sealed record ReadingInset(string File, string Alt, string Side, int End, int Word);

public sealed record PassageBlock(string Text, int WordStart, string? Speaker = null, string? Portrait = null)
{
    public bool FullLengthPortrait => Portrait?.EndsWith("-full-length.png", StringComparison.Ordinal) == true;
    public int TextStart { get; init; }
    public bool BeginsArrival { get; init; }
    public bool IsCorrespondence { get; init; }
    public int VoicedLength { get; init; }
    public string Narrator { get; init; } = "{}";
    public string Voice { get; init; } = "{}";
    // Keep value equality across a saved turn and its reconstructed replay.
    // An ordinary dictionary field compares by reference on a record.
    public IReadOnlyDictionary<string,string>? Pronunciation
    {
        get => PronunciationJson is null ? null :
            System.Text.Json.JsonSerializer.Deserialize<Dictionary<string,string>>(PronunciationJson);
        init => PronunciationJson = value is null ? null : System.Text.Json.JsonSerializer.Serialize(value);
    }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? PronunciationJson { get; private init; }
}

// Keep the stored text (including quotes and paragraph breaks) authoritative for
// sound, replay and export. Speaker names belong only to the reading surface.
public static partial class PassageLayout
{
    private sealed record Line(int Start, int Length, SceneSpeaker Speaker,string? Delivery,int Chapter,int? Take);

    private static bool CanSee(Scene scene) => WorldRules.CanSense(scene,scene.ViewpointId,"sight");

    // A plate illustrates the unmodified opening. Even if the words stayed the
    // same, the weather or a visible object's condition can have changed.
    private static bool UnchangedSetting(Scene scene, Reading state) =>
        state.Environment is not { Kind: not "quiet" } && SceneContinuity.Arrival(scene,state) is null &&
        SceneContinuity.ChangedClaims(scene,state) is null && !WorldRules.HasVisibleItemCondition(scene,state);

    public static string? Illustration(Scene scene, Reading state)
    {
        if (!CanSee(scene) || CharacterReality.CastChanged(scene,state)) return null;
        var original = scene.Image;
        if (original is not null && !UnchangedSetting(scene,state)) original = null;
        return scene.Media is null ? original : scene.Media.Image(scene,state,null,original);
    }

    // A dedicated plate, even a conditional one with no current match, owns the slot.
    internal static bool HasPlate(Scene scene) =>
        scene.Image != null || scene.Media?.Images.Any(i => i.PortraitFor is null) == true;

    // A linked excerpt ending at a decision cannot disclose a later picture.
    // Only the reviewed source span can authorize an earlier appearance.
    internal static string? ChapterIllustration(Scene role, Scene chapter, int start, int end, Reading state)
    {
        if (end != chapter.Passage.Length && (chapter.PlateEvidence is not { } evidence ||
                evidence.Start < start || evidence.End > end) ||
            state.Branch != null || state.Environment != null || HasPlate(role) ||
            !CanSee(role) || CharacterReality.CastChanged(role,state) || !UnchangedSetting(role,state) ||
            !UnchangedSetting(chapter,state) || !WorldRules.CanSense(chapter,role.ViewpointId,"sight") ||
            chapter.People.Any(p => CharacterReality.Masked(role,state,p.Id))) return null;
        if (role.Media is { } media && media.Image(role,state,role.ViewpointId,role.ViewpointPortrait) != role.ViewpointPortrait)
            return null;
        return Illustration(chapter.At(state),state);
    }

    public static string? CurrentIllustration(PublishedBook edition, SavedRun reading)
    {
        var state = reading.State;
        var moment = reading.Moments[^1];
        if (moment.SceneId==state.SceneId && moment.Detour?.Visiting==true &&
            ReadingWorld.Position(state) is var position && position>=0 &&
            state.Additions[position].Detail.Route?.MapWalk is { } walk &&
            edition.Book.WalkStops.TryGetValue(walk.Destination,out var stop) &&
            edition.Geography?.Place(walk.Destination)?.Name==moment.Location &&
            CanSee(edition.Scene(state.SceneId).At(state)) && state.Environment is null or {Kind:"quiet"})
            return stop.Image;
        if (moment.SceneId != state.SceneId || moment.Detour != null || moment.ReadThrough != null) return null;
        var scene = edition.Scene(state.SceneId).At(state);
        if (scene.ReviewedOpeningPlate is { } reviewed && moment is
            { Narration: null, ArrivalIndex: null, SourceOffset: null, Request: null, Image: null } &&
            moment.ChangedClaims is not { Count: > 0 } && CharacterReading.CanLinkChapter(moment) &&
            state.Branch is null && state.Environment is null && CanSee(scene) &&
            !CharacterReality.CastChanged(scene,state) && UnchangedSetting(scene,state) &&
            (moment.Text.EndsWith(scene.Passage,StringComparison.Ordinal) ||
                PassageRepairs.Project(edition.Book,scene,moment,state.Revision) != null ||
                moment.Source == "authored" && moment.Text.StartsWith(scene.Passage,StringComparison.Ordinal) &&
                moment.Text.AsSpan(scene.Passage.Length).StartsWith("\n\n",StringComparison.Ordinal)))
            return reviewed;
        if (moment.Narration == null || HasPlate(scene))
            return moment.Image is { } own && own == Illustration(scene,state) ? own : null;

        // Earlier saves recorded the link and words but no chapter image.
        // Re-establish the exact authorized excerpt before using it as a source.
        if (PassageRepairs.LinkedOpening(edition.Book,scene,moment,state.Revision) is not { } entry) return null;
        var plate = ChapterIllustration(scene,entry.Chapter,entry.Start,entry.End,state);
        return moment.Image is null || moment.Image == plate ? plate : null;
    }

    public static IEnumerable<(string Name,string File)> Portraits(BookEdition book,Scene scene,SavedRun reading)
    {
        var moment = reading.Moments[^1];
        if (moment.Detour is null)
            return CanSee(scene) ? book.PortraitsFor(scene.At(reading.State),reading.State) : [];
        // A world visit keeps the traveller's identity. The cast of the
        // starting location must not follow the traveller to the new place.
        return VisibleActor(book,scene,reading.State,moment) is { Portrait: { } file } actor
            ? [(actor.Name,file)] : [];
    }

    // Insets belong to the unchanged authored arrival, never to a similar phrase
    // in the outcome, a detour, or a different character's account.
    internal static IReadOnlyList<ReadingInset> Insets(PublishedBook edition, SavedRun reading)
    {
        var moment = reading.Moments[^1];
        var scene = edition.Scene(moment.Narration?.SceneId ?? reading.State.SceneId);
        if (scene.Insets is not { Count: > 0 } photos || moment.Detour is not null ||
            !CanSee(scene) || CharacterReality.CastChanged(scene, reading.State) ||
            WorldRules.HasVisibleItemCondition(scene, reading.State) ||
            reading.State.Environment is { Kind: not "quiet" }) return [];
        var parts = Parts(edition.Book, reading, reading.Moments.Count - 1);
        if (parts.ArrivalStart is not int arrival || !parts.Repaired && parts.Opening.Passage != scene.Passage) return [];
        var result = new List<ReadingInset>();
        var scanned = 0;
        var words = 0;
        foreach (var (photo, start) in photos.Select(p => (p, scene.Passage.IndexOf(p.AfterText, StringComparison.Ordinal)))
                     .Where(pair => pair.Item2 >= parts.OpeningOffset).OrderBy(pair => pair.Item2 + pair.p.AfterText.Length))
        {
            var end = arrival + parts.Opening.Position(start + photo.AfterText.Length) - parts.OpeningOffset;
            if (end > moment.Text.Length) break;
            if (end < arrival + photo.AfterText.Length ||
                !moment.Text.AsSpan(end - photo.AfterText.Length, photo.AfterText.Length).SequenceEqual(photo.AfterText)) continue;
            while (scanned < end)
            {
                if (!char.IsWhiteSpace(moment.Text[scanned]) && (scanned == 0 || char.IsWhiteSpace(moment.Text[scanned - 1]))) words++;
                scanned++;
            }
            result.Add(new(photo.File, photo.Alt, photo.Side, end, words - 1));
        }
        return result;
    }

    public static IEnumerable<ReadingInset> InsetsForPart(PublishedBook edition, SavedRun reading, int part) =>
        SourceReading.Window(edition, reading, part) is { } window
            ? Insets(edition, reading).Where(photo => photo.End > window.Start && photo.End <= window.End)
            : [];

    public static bool AllowsArt(PublishedBook edition,SavedRun reading,string file,int? turn,int part,bool plate=false)
    {
        var index = reading.Moments.Count-1;
        if (turn is int requested && requested != index)
            return requested >= 0 && requested < index &&
                AllowsHistoricalArt(edition, reading, file, requested, reading.State.Revision, plate);
        var scene = edition.Scene(reading.State.SceneId);
        if (!plate && turn == index &&
            (reading.Moments[index].Narration is { } source ? edition.Scene(source.SceneId) : scene)
                .Insets?.Any(i => i.File == file) == true)
            return InsetsForPart(edition, reading, part).Any(i => i.File == file);
        var window = SourceReading.Window(edition,reading,part);
        if (window is null) return false;
        if (plate) return (window.Value.Complete || SourceReading.ReviewedPlate(edition,reading,window.Value.End)) &&
            CurrentIllustration(edition,reading) == file;
        if (turn is null && window.Value.Complete)
            return CurrentIllustration(edition,reading) == file ||
                Portraits(edition.Book,scene,reading).Any(p => p.File == file);
        return turn is not null && Current(edition.Book,reading).Any(b => b.TextStart < window.Value.End && b.Portrait == file);
    }

    public static bool AllowsHistoricalArt(PublishedBook edition, JournalWindow window, string file, int turn, bool plate) =>
        turn >= window.FirstTurn && turn <= window.LastTurn && turn < window.CurrentTurn &&
        AllowsHistoricalArt(edition, window.Save, file, turn - window.FirstTurn, window.LastTurn, plate);

    private static bool AllowsHistoricalArt(PublishedBook edition, SavedRun reading, string file, int index, int lastTurn, bool plate) =>
        plate ? reading.Moments[index] is { Detour: null, ReadThrough: null, Image: { } image } && image == file
              : HistoricalActor(edition, reading, index, lastTurn)?.Portrait == file ||
                At(edition.Book, reading, index, lastTurn).Any(block => block.Portrait == file);

    // A previous viewpoint portrait was shown alongside the illustration,
    // even if the actor never spoke. Retain the identity and look at that
    // moment. Interrupted chapters never displayed the viewpoint card.
    internal static SceneSpeaker? HistoricalActor(PublishedBook edition, SavedRun reading, int turn) =>
        HistoricalActor(edition, reading, turn, reading.State.Revision);

    private static SceneSpeaker? HistoricalActor(PublishedBook edition, SavedRun reading, int turn, int lastTurn)
    {
        var moment = reading.Moments[turn];
        var scene = edition.Scene(moment.SceneId);
        return VisibleActor(edition.Book,scene,MediaState(scene,reading,turn,lastTurn),moment);
    }

    private static SceneSpeaker? VisibleActor(BookEdition book, Scene scene, Reading state, Moment moment)
    {
        if (moment.ReadThrough != null || moment.Detour is { Visiting:false } ||
            moment.Detour != null && (moment.SceneId != scene.Id || moment.ViewpointId != scene.ViewpointId ||
                moment.Chapter != scene.Chapter)) return null;
        scene = scene.At(state);
        if (!CanSee(scene) || PovChoices.IsPicker(book,scene) ||
            DialogueCast.Viewpoint(book,scene) is not { } actor) return null;
        var file = DialogueCast.Portrait(scene, state, actor.Id, actor.Portrait);
        return file == null ? null : actor with { Portrait = file };
    }

    public static string VisibleText(PublishedBook book, SavedRun reading)
    {
        var moment = reading.Moments[^1];
        // The reader can see the published narration. The character and the
        // story provider can act only on the encounter authored for that role.
        // A private comparison with a prior choice is never evidence of a new
        // object, person or condition in the current scene.
        if (moment.Narration is not null && moment.Repair?.Revision == reading.State.Revision &&
            PassageRepairs.RolePassage(book.Scene(moment.SceneId),moment) is { } role) return role;
        if (moment.Narration is not null || moment.Source is Moment.ReflectionSource or Moment.ComparisonSource)
            return SceneContinuity.Passage(book.Scene(moment.SceneId), reading.State);
        var parts = Parts(book.Book,reading,reading.Moments.Count-1);
        var end = SourceReading.VisibleThrough(book,reading) ?? moment.Text.Length;
        return parts.VisibleStart < end ? moment.Text[parts.VisibleStart..end] : "";
    }

    internal sealed record PassageParts(Scene Origin, Scene Scene, Turn? Turn, ResolvedOpening Opening,
        int OutcomeStart, int OutcomeEnd, int? ArrivalStart, int OpeningOffset, int VisibleStart)
    {
        internal SpokenSpan? ArrivalSpeech { get; init; }
        internal bool Repaired { get; init; }
    }

    internal static (string Prefix, string Separator) Transition(Scene origin, Scene destination) =>
        origin.ViewpointId == destination.ViewpointId
            ? ("","\n\n")
            : ($"{origin.ViewpointName ?? "Protagonist"}: ",$"\n\n{destination.ViewpointName ?? "Protagonist"}: ");

    // Find the actual transition in the saved words. The engine's receipt can
    // differ from the approved wording and can belong to a different viewpoint.
    internal static Turn? IncomingTurn(Reading state, int revision, int lastTurn)
    {
        int index = state.Turns.Count - 1 - (lastTurn - revision);
        return index >= 0 && index < state.Turns.Count ? state.Turns[index] : null;
    }

    internal static PassageParts Parts(BookEdition book, SavedRun reading, int index) =>
        Parts(book, reading, index, reading.State.Revision);

    private static PassageParts Parts(BookEdition book, SavedRun reading, int index, int lastTurn)
    {
        var moment = reading.Moments[index];
        var text = moment.Text;
        var scene = book.Scenes.First(s => s.Id == moment.SceneId);
        var revision = lastTurn - (reading.Moments.Count - 1 - index);
        var turn = IncomingTurn(reading.State, revision, lastTurn);
        var origin = turn is null || turn.FromSceneId == scene.Id ? scene : book.Scenes.First(s => s.Id == turn.FromSceneId);
        if (moment.Repair is { } repair && turn?.Revision == revision && turn.SceneId == scene.Id &&
            origin.Id != scene.Id && origin.ViewpointId == scene.ViewpointId &&
            PassageRepairs.Project(book,scene,moment,revision) is { } repaired)
        {
            var link = moment.Narration;
            var at = link?.PrefixLength ?? repair.RoleStart;
            return new(origin, link == null ? scene : book.FindScene(link.SceneId)!, turn, repaired,
                0, link == null ? Math.Max(0,at - 2) : at, at, moment.SourceOffset ?? 0, 0) { Repaired = true };
        }
        if (moment.Narration is { } excerpt && moment.SourceOffset is int start &&
            book.FindScene(excerpt.SceneId) is { ViewpointId: "source-narrator" } chapter &&
            chapter.Chapter == scene.Chapter && excerpt.PrefixLength >= 0 && excerpt.PrefixLength < text.Length &&
            start >= 0 && start < chapter.Passage.Length &&
            chapter.Passage.AsSpan(start).StartsWith(text.AsSpan(excerpt.PrefixLength), StringComparison.Ordinal))
            return new(origin,chapter,turn,SceneContinuity.SavedOpening(chapter,null),
                0,excerpt.PrefixLength,excerpt.PrefixLength,start,0);
        var environment = StoryEnvironment.At(reading.State,revision);
        var opening = StoryEnvironment.Adapt(scene,SceneContinuity.SavedOpening(scene,
            moment.SourceOffset is null ? moment.ArrivalIndex : null,moment.ChangedClaims),environment);
        // Earlier saves used the alternative opening verbatim even if a separate
        // item claim changed. Keep attribution anchored to the saved journal.
        if (moment.ArrivalIndex is not null && opening.Changes.Count > 0 && !text.Contains(opening.Passage,StringComparison.Ordinal))
            opening = StoryEnvironment.Adapt(scene,SceneContinuity.SavedOpening(scene,moment.ArrivalIndex),environment);
        if (moment.SourceOffset is int offset && offset >= 0 && offset < scene.Passage.Length)
        {
            var from = opening.Position(offset);
            if (text.AsSpan().EndsWith(opening.Passage.AsSpan(from),StringComparison.Ordinal))
            {
                var split = text.Length - (opening.Passage.Length - from);
                return new(origin,scene,turn,opening,0,split,split,from,0);
            }
        }
        // A standalone continuation may have no outcome prefix after
        // navigation is removed. Both the original words and the new line
        // still belong to the destination and use its cast and portraits.
        if (environment == null && opening.Passage == scene.Passage &&
            CharacterReading.ArrivalSpeech(book, origin, scene, turn, moment, out int entry) is { } dialogue)
            return new(origin, scene, turn, opening, 0, Math.Max(0, entry - 2), entry, 0, 0)
                { ArrivalSpeech = dialogue };
        if (moment.Detour is null && (turn is null || origin.Id == "choose-viewpoint" || turn.ActionId == "reader-detour" ||
            text == opening.Passage) && text.StartsWith(opening.Passage,StringComparison.Ordinal))
            return new(origin,scene,turn,opening,0,0,0,0,0);

        var (prefix,separator) = Transition(origin,scene);
        var boundary = origin.Id == scene.Id ? -1 : text.LastIndexOf(separator + opening.Passage,StringComparison.Ordinal);
        var begin = text.StartsWith(prefix,StringComparison.Ordinal) ? prefix.Length : 0;
        int? arrivalStart = boundary >= begin ? boundary + separator.Length : null;
        var switching = origin.ViewpointId != scene.ViewpointId || moment.ViewpointId != scene.ViewpointId;
        return new(origin,scene,turn,opening,begin,arrivalStart.HasValue ? boundary : text.Length,arrivalStart,0,
            switching ? arrivalStart ?? text.Length : 0);
    }

    public static IReadOnlyList<PassageBlock> Current(BookEdition book, SavedRun reading) =>
        At(book, reading, reading.Moments.Count - 1);

    public static IReadOnlyList<PassageBlock> At(BookEdition book, SavedRun reading, int index) =>
        At(book, reading, index, reading.State.Revision);

    internal static IReadOnlyList<PassageBlock> At(BookEdition book, JournalWindow window, int turn) =>
        At(book, window.Save, turn - window.FirstTurn, window.LastTurn);

    private static IReadOnlyList<PassageBlock> At(BookEdition book, SavedRun reading, int index, int lastTurn)
    {
        var moment = reading.Moments[index];
        var text = lastTurn - (reading.Moments.Count - 1 - index) < reading.State.Revision ? moment.JournalText : moment.Text;
        var parts = Parts(book,reading,index,lastTurn);
        var turn = parts.Turn;
        var lines = new List<Line>();
        if (parts.VisibleStart == 0 && parts.OutcomeStart < Math.Min(parts.OutcomeEnd,text.Length))
        {
            var outcome = text[parts.OutcomeStart..Math.Min(parts.OutcomeEnd,text.Length)];
            IReadOnlyList<SpokenSpan>? cues = moment.GeneratedSpeech ??
                (turn is not null && outcome.StartsWith(turn.Passage,StringComparison.Ordinal) ? turn.Speech : null);
            if (turn?.ActionId == "speak-to-character" && cues is not { Count:>0 })
                cues = PreviousConversation(reading, moment, parts.Origin, turn.Revision);
            var from = index > 0 && parts.Origin.Id != parts.Scene.Id ? index-1 : index;
            AddLines(book,parts.Origin,MediaState(parts.Origin,reading,from,lastTurn),outcome,parts.OutcomeStart,cues,lines);
        }
        if (parts.ArrivalStart is int start && start < text.Length)
        {
            var offset = parts.OpeningOffset;
            var cues = offset == 0 ? parts.Opening.Speech :
                parts.Opening.Speech.Where(s => s.Start >= offset).Select(s => s with { Start=s.Start-offset }).ToArray();
            if (parts.ArrivalSpeech is { } line && line.Start + line.Length <= text.Length - start)
                cues = [..cues, line];
            var cuts = parts.Scene.Interventions.Count == 0 ? null : parts.Scene.Interventions
                .Select(i => parts.Opening.Position(i.Offset)-offset).Distinct().Order().ToArray();
            AddLines(book,parts.Scene,MediaState(parts.Scene,reading,index,lastTurn,parts.ArrivalSpeech != null),
                text[start..],start,cues,lines,cuts,
                moment.ArrivalIndex is null ? parts : null);
        }
        // Keep absolute word offsets for pagination and sound. No name, voice,
        // portrait or private outcome from the previous viewpoint enters the page.
        var blocks = Split(text,lines,ReadingCast.For(book),parts.VisibleStart);
        if (parts.ArrivalStart is int arrival && arrival > 0 && parts.Origin.Id != parts.Scene.Id)
        {
            var first = blocks.FindIndex(b => b.TextStart >= arrival);
            if (first > 0) blocks[first] = blocks[first] with { BeginsArrival=true };
        }
        return CorrespondenceLayout.Format(blocks, reading.State, parts.Turn?.Revision, parts.Scene);
    }

    // Old saves already have exact speech receipts. The explicit speaker is
    // preferable to interpreting e.g. a name the reader quoted in their line.
    private static List<SpokenSpan> PreviousConversation(SavedRun reading, Moment moment, Scene scene, int revision)
    {
        var speech = new List<SpokenSpan>();
        int start = 0;
        foreach (var m in (moment.CharacterMemories ?? reading.State.CharacterMemories).Where(m =>
            m.Revision == revision && m.CharacterId == scene.ViewpointId && m.Kind is "said-to" or "heard-from"))
        {
            var quoted = $"“{m.Item}”";
            if (start>moment.Text.Length || !moment.Text.AsSpan(start).StartsWith(quoted,StringComparison.Ordinal)) break;
            speech.Add(new(start, quoted.Length, m.Kind=="said-to" ? scene.ViewpointId : m.SubjectId));
            start += quoted.Length + 2;
        }
        return speech;
    }

    // A later wardrobe or physical change must not recast a journal entry.
    private static Reading MediaState(Scene scene,SavedRun reading,int index,int lastTurn,bool arrivalSpeech=false)
    {
        var state = reading.State;
        var revision = lastTurn - (reading.Moments.Count-1-index);
        if (revision == state.Revision) return state;
        var moment = reading.Moments[index];
        if (!arrivalSpeech && scene.Media is null && scene.World?.Social is null &&
            state.ExperienceHistory.Count==0 && state.BodyHistory.Count==0 && state.CharacterMemories.Count==0)
            return state with { Revision=revision, Minute=moment.Minute, SceneId=scene.Id };
        return state with
        {
            Revision=revision, Minute=moment.Minute, SceneId=scene.Id, Facts=moment.Facts, PersonalItems=moment.PersonalItems ?? [],
            BodyHistory=[..state.BodyHistory.TakeWhile(s=>s.Revision<=revision)],
            CharacterMemories=moment.CharacterMemories ?? [..state.CharacterMemories.Where(m=>m.Revision<=revision)],
            ItemConditions=WorldRules.ConditionsAt(state,revision), Environment=StoryEnvironment.At(state,revision),
            SituationHistory=[..state.SituationHistory.TakeWhile(s => s.Revision <= revision)],
            DevelopmentHistory=[..state.DevelopmentHistory.TakeWhile(s => s.Revision <= revision)],
            ExperienceHistory=[..state.ExperienceHistory.TakeWhile(s => s.Revision <= revision)],
            SocialHistory=[..state.SocialHistory.TakeWhile(s => s.Revision <= revision)]
        };
    }

    private static void AddLines(BookEdition book, Scene scene,Reading state,string text, int offset,
        IReadOnlyList<SpokenSpan>? assigned, List<Line> lines,int[]? cuts = null,PassageParts? arrival = null)
    {
        scene = scene.At(state);
        var cast = DialogueCast.For(book,scene,assigned).ToDictionary(p => p.Id,
            p => p with { Portrait=DialogueCast.Portrait(scene,state,p.Id,p.Portrait) },StringComparer.Ordinal);
        if (cast.Count == 0) return;
        var candidates = DialogueCast.Candidates(book,scene,cast.Values);
        var inferred = InferLines(text,candidates,cuts);
        if (arrival != null && scene.NarratedQuotes is { Count:>0 } narrated)
        {
            var excluded = narrated.Select(start => arrival.Opening.Position(start)-arrival.OpeningOffset).ToHashSet();
            inferred = inferred.Where(line => !excluded.Contains(line.Start)).ToArray();
        }
        var spans = Merge(assigned,inferred);
        var hearing = WorldRules.CanSense(scene,scene.ViewpointId,"hearing");
        Dictionary<string,string?>? directions = null;
        foreach (var span in spans)
        {
            if (span.Start<0 || span.Length<=0 || span.Start>text.Length-span.Length ||
                !cast.TryGetValue(span.CharacterId,out var speaker)) continue;
            if (!hearing && speaker.Id != scene.ViewpointId) continue;
            int? lineStart = null;
            if (scene.Media?.Voices.Count > 0 && arrival != null)
                lineStart = scene.Speech.FirstOrDefault(s=>s.CharacterId == speaker.Id &&
                    arrival.Opening.Position(s.Start)-arrival.OpeningOffset == span.Start)?.Start;
            var delivery = ReadingVoice.ValidDelivery(span.Delivery) ? span.Delivery :
                scene.Media?.Delivery(scene,state,speaker.Id,lineStart) ?? LineDelivery.FromTag(text,span,cuts);
            if (delivery==null && cuts==null && !CharacterReality.Masked(scene,state,speaker.Id))
            {
                directions ??= new(StringComparer.Ordinal);
                if (!directions.TryGetValue(speaker.Id,out delivery))
                    directions[speaker.Id] = delivery = LineDelivery.FromReading(book,scene,state,speaker.Id);
            }
            if (CharacterReality.Masked(scene,state,speaker.Id))
                speaker = speaker with { Id=$"masked:{scene.ViewpointId}:{speaker.Name}",Portrait=null };
            lines.Add(new(offset+span.Start,span.Length,speaker,delivery,scene.PresentationChapter,span.Take));
        }
    }

    // An attribution on the far side of a decision may name an as-yet unknown
    // speaker. Keep explicit edition cues, but never infer across such a cut.
    private static IReadOnlyList<SpokenSpan> InferLines(string text,SpeakerCandidate[] candidates,int[]? cuts)
    {
        if (cuts is null) return SpeechAttribution.Find(text,candidates);
        var result = new List<SpokenSpan>();
        var start = 0;
        foreach (var end in cuts.Append(text.Length))
        {
            if (end <= start || end > text.Length) continue;
            foreach (var span in SpeechAttribution.Find(text[start..end],candidates))
                result.Add(span with { Start=span.Start+start });
            start = end;
        }
        return result;
    }

    // Explicit line assignments win. A partially labelled passage can still
    // contain ordinary, grammatically attributed dialogue between those lines.
    private static IEnumerable<SpokenSpan> Merge(IReadOnlyList<SpokenSpan>? assigned, IReadOnlyList<SpokenSpan> inferred)
    {
        if (assigned is not { Count:>0 }) return inferred;
        var index=0;
        var result=new List<SpokenSpan>(assigned);
        foreach (var span in inferred)
        {
            while (index<assigned.Count && assigned[index].Start+assigned[index].Length<=span.Start) index++;
            if (index==assigned.Count || assigned[index].Start>=span.Start+span.Length) result.Add(span);
        }
        return result.OrderBy(s=>s.Start);
    }

    private static List<PassageBlock> Split(string text, List<Line> lines, ReadingCast cast,int visibleStart)
    {
        var result = new List<PassageBlock>();
        var voices = new Dictionary<(string,string?,int,int?),string>();
        int position = visibleStart;
        int word = 0;
        int scanned = 0;
        void Write(int start, int end, Line? line)
        {
            while (start<end && char.IsWhiteSpace(text[start])) start++;
            while (end>start && char.IsWhiteSpace(text[end-1])) end--;
            if (start>=end) return;
            while (scanned<start)
            {
                if (scanned>0 && char.IsWhiteSpace(text[scanned]) && !char.IsWhiteSpace(text[scanned-1])) word++;
                scanned++;
            }
            var speaker = line?.Speaker;
            var voice = cast.Narrator;
            if (speaker is not null && !voices.TryGetValue((speaker.Id,line!.Delivery,line.Chapter,line.Take),out voice))
                voices[(speaker.Id,line.Delivery,line.Chapter,line.Take)] =
                    voice = cast.Dialogue(speaker.Id,line.Delivery,line.Chapter,line.Take);
            var visible = text[start..end];
            result.Add(new(visible,word,speaker?.Name,speaker?.Portrait)
            {
                TextStart = start, Narrator = cast.Narrator, Voice = voice,
                Pronunciation = cast.ForText(visible),
                VoicedLength = line is null ? 0 : Math.Clamp(line.Start + line.Length - start, 0, end - start)
            });
        }
        void ProseUntil(int end)
        {
            while (position<end)
            {
                var split = text.IndexOf("\n\n",position,end-position,StringComparison.Ordinal);
                Write(position,split<0 ? end : split,null);
                position = split<0 ? end : split+2;
            }
        }
        for (int i=0;i<lines.Count;i++)
        {
            var line=lines[i];
            if (line.Start<position) continue;
            ProseUntil(line.Start);
            var end=line.Start+line.Length;
            var limit=i+1<lines.Count ? lines[i+1].Start : text.Length;
            // Keep a short trailing "she said" with its quotation. Leaving just
            // that fragment as a separate paragraph makes a conversation jerky.
            var tag=SpeechTag().Match(text,end,Math.Min(120,limit-end));
            if (tag.Success && tag.Index==end) end+=tag.Length;
            Write(line.Start,end,line);
            position=end;
        }
        ProseUntil(text.Length);
        return result;
    }

    [GeneratedRegex(@"\G[ \t]+(?:(?:[\p{Lu}][\p{L}’'-]*|he|she|they|I|il|elle)(?:[ \t]+[\p{Lu}][\p{L}’'-]*){0,2}[ \t]+(?:said|asked|replied|whispered|muttered|added|cried|answered|dit|demanda|répondit)|(?:said|asked|replied|cried|answered|dit|demanda|répondit)[ \t]+[\p{Lu}][\p{L}’'-]*(?:[ \t]+[\p{Lu}][\p{L}’'-]*){0,2})[.,!?]", RegexOptions.CultureInvariant)]
    private static partial Regex SpeechTag();
}
