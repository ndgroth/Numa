using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class StoryWriter
{
    // Keep attribution separate from the words a person has permission to say.
    // The full ConversationVoice also contains private reminders and future
    // responses. Only the public address for this pair can cross this boundary.
    private sealed record VoiceCue(string Name, string? CallsViewpoint, string? SpeechCue,
        IReadOnlyList<string> Idiom, IReadOnlyList<string> Observed);

    private sealed record SceneFocus(string[] TimeAndTasks, string[] Body,
        IReadOnlyList<string> ViewpointIdiom, VoiceCue[] OtherVoices);

    private static string? PublicCue(BookEdition book, Scene scene, Reading state, string? text) =>
        text is { Length: > 0 and <= 240 } && PassageSafety.AllowsSupplement(book,scene,state,text) ? text : null;

    private static string[] AudibleIdiom(BookEdition book, Scene scene, Reading state, string actor) =>
        CharacterReality.Speech(book,scene,state,actor)
            .Where(s => PublicCue(book,scene,state,s) != null).Take(3).ToArray();

    private static bool WholeEncounter(Scene scene, Reading state) =>
        scene.Id == state.SceneId && ReaderIntentions.Available(scene,state) &&
        scene.SourceEntryOffset == null && scene.ReplyReturn == null;

    // The listener's copy is deliberately narrower than narration. A calendar
    // entry for the protagonist, for example, is not a shared deadline.
    private sealed record ExchangeFocus(bool CanSeeSpeaker, string[] SharedFacts);

    private static ExchangeFocus FocusForReply(BookEdition book, Scene scene, Reading state,
        ScenePerson partner, bool local)
    {
        if (!local || !WholeEncounter(scene,state)) return new(false,[]);
        bool watches = WorldRules.Watches(scene,partner);
        if (!SocialInteractions.Identified(scene,state,partner) ||
            !ConfrontationAccess.IsPrivate(scene,state,partner.Id)) return new(watches,[]);
        var known = state.Facts.TakeLast(64).Select(id => book.FactsById.GetValueOrDefault(id)).OfType<FactDefinition>()
            .Where(f => f.Kind is "knowledge" or "memory" && f.Relationship == null &&
                FactVisibility.ForViewpoint(f,scene) && FactVisibility.ForObserver(f,partner.Id))
            .TakeLast(4).Select(f => f.Label).Where(s => PublicCue(book,scene,state,s) != null)
            .Distinct(StringComparer.Ordinal).ToArray();
        return new(watches,known);
    }

    // Use this only for the current viewpoint's narration. A listener never
    // receives this projection, even if a conversation occurs in the same room.
    private static SceneFocus? FocusForNarration(BookEdition book, Scene scene, Reading state,
        IReadOnlyList<SpeakerCandidate> cast)
    {
        if (!WholeEncounter(scene,state)) return null;

        string[] Visible(IEnumerable<string> lines) => lines.Take(8)
            .Where(s => PublicCue(book,scene,state,s) != null).Distinct(StringComparer.Ordinal).Take(4).ToArray();
        var time = Visible(StoryTime.Visible(book,scene,state));
        var body = Visible(Embodiment.Visible(book,scene,state));
        var viewpointIdiom = AudibleIdiom(book,scene,state,scene.ViewpointId);
        var voices = new List<VoiceCue>(4);
        foreach (var candidate in cast.Take(12))
        {
            if (candidate.Id == scene.ViewpointId ||
                scene.People.Find(p => p.Id == candidate.Id) is not { } person ||
                !SocialInteractions.Identified(scene,state,person)) continue;
            var address = PublicCue(book,scene,state,scene.VoiceFor(person.Id)?.PublicName ??
                scene.Exchanges?.FirstOrDefault(r => r.TargetId == person.Id && r.Address != null)?.Address?.PublicName);
            var cue = PublicCue(book,scene,state,person.SpeechCue);
            var idiom = AudibleIdiom(book,scene,state,person.Id);
            var habits = person.CanConverse ? SocialHabits.Observed(book,scene,state,person.Id) : [];
            if (address == null && cue == null && idiom.Length == 0 && habits.Count == 0) continue;
            voices.Add(new(person.Name,address,cue,idiom,habits));
            if (voices.Count == 4) break;
        }
        return time.Length + body.Length + viewpointIdiom.Length + voices.Count == 0
            ? null : new(time,body,viewpointIdiom,[..voices]);
    }

    private static string[] Background(IEnumerable<string> observed, SceneFocus? focus, int count, int limit) =>
        observed.Take(count).Where(line => focus == null ||
            !focus.TimeAndTasks.Contains(line) && !focus.Body.Contains(line)).Select(s => Clip(s,limit)).ToArray();

    private const string FocusDirections = """

        sceneFocus belongs to the current viewpoint. Keep its tasks, deadlines, physical limits and
        ownership of each action intact. Use each voice only for that person. callsViewpoint is the
        public address that person uses for the viewpoint. Never infer identity, permission or private
        knowledge from it. Earlier words and observed conduct are context, never a new event or evidence
        of an unspoken motive. Do not narrate another person's thoughts.
        """;
}
