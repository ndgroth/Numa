using System.Text.Json.Serialization;

namespace Numa.Core;

// Language names belong to the book and may be fictional. Null preserves the
// ordinary language of an unannotated scene. An empty list means no languages.
public sealed record CommunicationProfile
{
    public IReadOnlyList<string>? Speaks { get; init; }
    public IReadOnlyList<string>? Understands { get; init; }
    public IReadOnlyList<string>? DoesNotUnderstand { get; init; }
    public string? Signal { get; init; }

    [JsonIgnore]
    public bool IsValid => (Speaks != null || Understands != null || DoesNotUnderstand != null || Signal != null) &&
        ValidLanguages(Speaks) && ValidLanguages(Understands) && ValidLanguages(DoesNotUnderstand) &&
        (DoesNotUnderstand is null || DoesNotUnderstand.Count > 0 &&
            !(Understands ?? []).Intersect(DoesNotUnderstand,StringComparer.OrdinalIgnoreCase).Any()) &&
        (Signal == null || Signal.Length <= 160 && Signal == Signal.Trim() && ValidSignal(Signal));

    private static bool ValidLanguages(IReadOnlyList<string>? names) => names == null ||
        names.Count <= 12 && names.All(s => s is { Length: > 0 and <= 60 } && s == s.Trim() && s.Any(char.IsLetterOrDigit) &&
            !s.Any(char.IsControl) && s.IndexOfAny(['"', '“', '”', '«', '»']) < 0) &&
        names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == names.Count;

    internal static bool ValidSignal(string text) => text.Any(char.IsLetterOrDigit) && !text.Any(char.IsControl) &&
        text.IndexOfAny(['"', '“', '”', '«', '»', '「', '」', '『', '』', '„']) < 0 &&
        !SpeechAttribution.QuotationRanges(text).Any();
}

public sealed record DialogueMode(string Id, string? Language, bool Signal)
{
    [JsonIgnore]
    public bool AudibleOnly { get; init; }
    [JsonIgnore]
    public bool SpokenReply { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Delivery { get; init; }
}

public static partial class CharacterDialogue
{
    private static CommunicationProfile? Profile(Scene scene, string id) =>
        scene.Communication?.GetValueOrDefault(id) ?? scene.CastProfiles?.GetValueOrDefault(id)?.Communication;

    private static IReadOnlyList<string>? SpokenLanguages(CommunicationProfile? profile) =>
        profile?.Speaks ?? (profile?.Signal is not null ? Array.Empty<string>() : null);

    internal static string? DefaultLanguage(Scene scene, string speaker) =>
        AvailableLanguages(scene,speaker,null).FirstOrDefault();

    internal static bool Speaks(Scene scene, string speaker, string? language) =>
        AvailableLanguages(scene,speaker,null).Contains(language,StringComparer.OrdinalIgnoreCase) ||
        SpokenLanguages(Profile(scene,speaker)) is null && Understands(scene,speaker,language) &&
            string.Equals(scene.ManuscriptLanguage,language,StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<DialogueMode> Modes(Scene scene, string? target = null)
    {
        if (target is not null && !scene.People.Any(p => p.Id == target && ContactCandidate(scene, p))) return [];
        var modes = new List<DialogueMode>();
        var hears = target == null || Attention.SoundChannel(scene, scene.ViewpointId, target);
        if (hears)
        {
            var spokenReply = target != null && Attention.SoundChannel(scene, target, scene.ViewpointId) &&
                CanConvey(scene, target, scene.ViewpointId);
            foreach (var language in AvailableLanguages(scene,scene.ViewpointId,target))
                modes.Add(new(language is null ? "speech" : "speech:" + language, language, false) { SpokenReply = spokenReply });
        }
        bool sees = target == null || SeesSignal(scene, scene.ViewpointId, target);
        if (sees || target != null && Attention.OrdinarySoundChannel(scene, scene.ViewpointId, target))
            modes.Add(new("signal", null, true) { AudibleOnly = !sees });
        return modes;
    }

    public static DialogueMode ResolveMode(Scene scene, string target, string? mode)
    {
        var options = Modes(scene,target);
        if (options.Count == 0) throw new InvalidOperationException("That character is unavailable for conversation here.");
        if (mode != null && mode.Split('|', 2) is [var delivery, var choice] &&
            delivery is "whisper" or "shout")
        {
            var spoken = options.FirstOrDefault(m => !m.Signal && (choice.Length == 0 || choice == m.Id))
                ?? throw new InvalidOperationException("The listener must understand the spoken words.");
            return spoken with { Id = mode, Delivery = delivery };
        }
        if (!string.IsNullOrEmpty(mode))
            return options.FirstOrDefault(m => m.Id == mode)
                ?? throw new InvalidOperationException("That way of communicating is unavailable with this character.");
        // Never reinterpret intended speech as a gesture when a listener
        // cannot understand it. A signal-only viewpoint has no speech input.
        if (!options[0].Signal || SpokenLanguages(Profile(scene,scene.ViewpointId)) is { Count: 0 }) return options[0];
        throw NoSpokenMode(options);
    }

    internal static string? KnownSignal(Scene scene, string actor) => Profile(scene,actor)?.Signal;

    public static string SignalExample(Scene scene) => KnownSignal(scene,scene.ViewpointId) ?? "signals";

    public static bool EstablishedSignal(Scene scene, string text)
    {
        if (scene.Capabilities is null) return true;
        var proposed = StoryEngine.MatchText(text);
        return proposed.Length > 0 && (StoryEngine.MatchText(SignalExample(scene)) == proposed ||
            scene.Capabilities.Abilities.Any(a => StoryEngine.MatchText(a) == proposed));
    }

    // Direction matters. A listener can understand a language without being
    // able to answer in it. A cast member's appearance never enters this test.
    internal static bool Understands(Scene scene, string listener, string? language)
    {
        var profile = Profile(scene, listener);
        var known = profile?.Understands ?? SpokenLanguages(profile);
        var spoken = language ?? scene.ManuscriptLanguage;
        if (spoken is not null && profile?.DoesNotUnderstand?.Contains(spoken,StringComparer.OrdinalIgnoreCase) == true)
            return false;
        if (known is null) return language == null ||
            string.Equals(scene.ManuscriptLanguage, language, StringComparison.OrdinalIgnoreCase);
        return spoken != null && known.Contains(spoken, StringComparer.OrdinalIgnoreCase);
    }

    // The menu, custom commands, provider replies and reports all use this
    // intersection. A null element represents the edition's ordinary speech.
    private static IEnumerable<string?> AvailableLanguages(Scene scene, string speaker, string? listener)
    {
        if (listener != null && !WorldRules.CanSense(scene,listener,"hearing")) yield break;
        bool Shared(string? language) => Understands(scene,speaker,language) &&
            (listener is null || Understands(scene,listener,language));
        if (SpokenLanguages(Profile(scene,speaker)) is { } languages)
        {
            foreach (var language in languages)
                if (Shared(language)) yield return language;
        }
        else if (Shared(null)) yield return null;
    }

    internal static bool TryLanguage(Scene scene, string speaker, string listener, out string? language, string? preferred = null)
    {
        language = null;
        var found = false;
        foreach (var choice in AvailableLanguages(scene,speaker,listener))
        {
            if (!found) language = choice;
            found = true;
            if (preferred is null) break;
            if (!string.Equals(choice,preferred,StringComparison.OrdinalIgnoreCase)) continue;
            language = choice;
            break;
        }
        return found;
    }

    public static bool CanConvey(Scene scene, string speaker, string listener) =>
        TryLanguage(scene,speaker,listener,out _);

    internal static IEnumerable<string?> CouncilLanguages(Scene scene, string actor) =>
        WorldRules.CanSense(scene,actor,"hearing")
            ? AvailableLanguages(scene,actor,null).Select(language => language ?? scene.ManuscriptLanguage)
            : [];

    internal static bool TryGroupLanguage(Scene scene,string speaker,string listener,ref string? language)
    {
        foreach (var choice in AvailableLanguages(scene,speaker,listener))
        {
            if (language != null && !string.Equals(choice,language,StringComparison.OrdinalIgnoreCase) ||
                !Understands(scene,scene.ViewpointId,choice)) continue;
            language = choice;
            return true;
        }
        return false;
    }

    public static bool CanQuote(Scene scene, string id) => id == scene.ViewpointId
        ? AvailableLanguages(scene,id,null).Any()
        : CanConvey(scene,id,scene.ViewpointId) && CanConvey(scene,scene.ViewpointId,id);

    public static bool CanReply(Scene scene, Reading state, string partner, out string? replyLanguage)
    {
        replyLanguage = null;
        if (SocialDynamics.Transcript(state) != null) return false;
        scene = scene.At(state);
        if (CharacterReality.Interrupted(state) || !CharacterReality.ActorPresent(scene,state,partner)) return false;
        var sent = state.CharacterMemories.LastOrDefault(m => m.CharacterId == scene.ViewpointId &&
            m.SubjectId == partner && m.Revision == state.Revision && m.Kind == "said-to");
        return sent is not null && Attention.SoundReaches(scene, state, partner, scene.ViewpointId) &&
            AvailableLanguages(scene,scene.ViewpointId,partner).Contains(sent.Language,StringComparer.OrdinalIgnoreCase) &&
            TryLanguage(scene,partner,scene.ViewpointId,out replyLanguage,sent.Language);
    }
}
