namespace Numa.Core;

// Only an outward writing choice crosses the boundary. Several unrelated
// motivations can produce the same rhythm, and none supplies a story fact.
[Flags]
internal enum ProfileCadence
{
    Original = 0, Brisk = 1, Measured = 2, Pace = Brisk | Measured,
    Precise = 4, Conversational = 8, Understated = 16, Indirect = 32, Polished = 64,
    Light = 128, Purposeful = 256, Guarded = 512, Contrasting = 1024, Descriptive = 2048,
    FormalVoice = 4096, ContractedVoice = 8192, LeadIn = 16384, Imperative = 32768,
    Pauses = 65536, LinkedClauses = 131072, SeparateBeats = 262144, Questioning = 524288,
    FirmNo = 1048576, PoliteNo = 2097152, FamiliarMovement = 4194304,
    ConnectiveOpening = 8388608, ImmediateOpening = 16777216,
    Dry = 33554432, Playful = 67108864, Ironic = 134217728, Tone = Dry | Playful | Ironic,
    Explanatory = 1 << 28, Tentative = 1 << 29, Elaborate = 1 << 30,
    Learned = Explanatory | Tentative | Elaborate | FormalVoice | ContractedVoice | LeadIn | Imperative | Pauses | LinkedClauses |
        SeparateBeats | Questioning | FirmNo | PoliteNo | FamiliarMovement | ConnectiveOpening | ImmediateOpening | Tone
}

public static partial class ProfileTimeline
{
    private static bool CanExpress(BookEdition book, Scene scene, Reading state) =>
        Enabled(book, state) && ReferenceEquals(book.FindScene(state.SceneId), scene.Canonical) &&
        ReaderIntentions.Freedom(state) != NarrativeFreedom.Faithful &&
        ReaderIntentions.Available(scene, state) && !CharacterReality.Interrupted(state) &&
        scene.Direction?.Techniques.GetValueOrDefault("detail") != "authored only";

    internal static ProfileCadence NarrativeCadence(BookEdition book, Scene scene, Reading state,
        string? approvedOutcome = null, StoryAction? action = null)
    {
        if (!CanExpress(book, scene, state)) return ProfileCadence.Original;
        var here = scene.At(state);
        // Use the acting character's outlook only. A third party mentioned
        // in a label and an unrecognized contact supply no relationship cue.
        string? toward = null;
        if (action != null && ProfileIntent.Read(book, here, state, action)?.Partner is { } partner &&
            here.People.Find(p => p.Id == partner) is { } person &&
            SocialInteractions.Identified(here, state, person) &&
            !DiscreetAddress.Restricted(here, state, partner) &&
            !KnowledgeHistory.InCompany(here, state, here.ViewpointId, partner))
            toward = partner;
        var profile = Active(book, state, scene.ViewpointId, toward);
        var cadence = LearnedCadence(book, state, scene.ViewpointId, toward, profile);
        if (approvedOutcome is { Length: > 0 and <= 2000 } &&
            ExplicitDescription(book, here, state, profile, approvedOutcome))
            return (cadence & ProfileCadence.Pace) | ProfileCadence.Descriptive;
        if (profile.Enabled && approvedOutcome is { Length: > 0 and <= 2000 } &&
            Voice(book, state, scene.ViewpointId, toward).RecognizesGesture(scene.ViewpointName, approvedOutcome))
            cadence |= ProfileCadence.FamiliarMovement;
        return cadence;
    }

    // Appearance and intimate history can affect the emphasis of an
    // already attributed description. They never imply a disposition,
    // physical ability, interest in a bystander or permission to act.
    private static bool ExplicitDescription(BookEdition book, Scene scene, Reading state, ActiveProfile profile,
        string outcome)
    {
        var actor = StoryEngine.NormalizeWords(scene.ViewpointName);
        if (actor.Length == 0 || outcome.Contains('“') || outcome.Contains('"')) return false;
        var text = " " + StoryEngine.NormalizeWords(outcome) + " ";
        bool Attributed(string noun, string french) =>
            text.Contains($" {actor} s {noun} ", StringComparison.Ordinal) ||
            text.Contains($" {french} de {actor} ", StringComparison.Ordinal);
        if (Attributed("beauty", "beauté") && profile.Personal("beauty") >= 75 ||
            Attributed("femininity", "féminité") && profile.Personal("femininity") >= 75 ||
            Attributed("seductiveness", "pouvoir de séduction") && profile.Personal("seductiveness") >= 75 ||
            Attributed("body fat", "masse grasse") && profile.Personal("bodyFat") >= 75 ||
            Attributed("promiscuity", "multiplicité des partenaires") && profile.Personal("promiscuity") >= 75)
            return true;
        if (!text.Contains(" dominance ", StringComparison.Ordinal) &&
            !text.Contains(" domination ", StringComparison.Ordinal) &&
            !text.Contains(" dominate ", StringComparison.Ordinal) &&
            !text.Contains(" dominer ", StringComparison.Ordinal)) return false;
        foreach (var other in scene.People)
        {
            if (!SocialInteractions.Identified(scene, state, other)) continue;
            var name = StoryEngine.NormalizeWords(other.Name);
            if ((text.Contains($" {actor} s desire to dominate {name} ", StringComparison.Ordinal) ||
                text.Contains($" {actor} s domination of {name} ", StringComparison.Ordinal) ||
                text.Contains($" {actor} s dominance over {name} ", StringComparison.Ordinal) ||
                text.Contains($" désir de {actor} de dominer {name} ", StringComparison.Ordinal) ||
                text.Contains($" domination de {actor} sur {name} ", StringComparison.Ordinal)) &&
                Active(book, state, scene.ViewpointId, other.Id).Directed("domination") >= 75) return true;
            if ((text.Contains($" {actor} s interest in female dominance with {name} ", StringComparison.Ordinal) ||
                text.Contains($" intérêt de {actor} pour la domination féminine avec {name} ", StringComparison.Ordinal)) &&
                Active(book, state, scene.ViewpointId, other.Id).Directed(ProfileCharacteristic.LegacyDomination) >= 75) return true;
        }
        return false;
    }

    internal static ProfileCadence ReplyCadence(BookEdition book, Scene scene, Reading state, string listener)
    {
        if (!CanExpress(book, scene, state) || ReaderIntentions.Freedom(state) != NarrativeFreedom.Free)
            return ProfileCadence.Original;
        var here = scene.At(state);
        if (here.People.Find(p => p.Id == listener && p.CanConverse) is not { } partner ||
            !SocialInteractions.Recognized(here, state, partner) || DiscreetAddress.Restricted(here, state, listener))
            return ProfileCadence.Original;
        // A rephrasing request comes after the local answer, when CanReply
        // deliberately prevents a second delivery. Require the exact speaker
        // and a current unscripted line in that case.
        if (!CharacterDialogue.CanReply(here, state, listener, out _) &&
            !(SocialDynamics.Transcript(state) is { Exchange.Rule: 0, Speech: [_] } receipt &&
              receipt.ActorId == listener && receipt.SubjectId == here.ViewpointId && receipt.SceneId == here.Id))
            return ProfileCadence.Original;

        // A public reply can retain the speaker's personal rhythm without
        // exposing an attitude toward one particular listener.
        bool company = KnowledgeHistory.InCompany(here, state, listener, here.ViewpointId);
        var target = company ? null : here.ViewpointId;
        return LearnedCadence(book, state, listener, target, Active(book, state, listener, target), company);
    }

    private static ProfileCadence LearnedCadence(BookEdition book, Reading state, string actor, string? target,
        ActiveProfile profile, bool? company = null)
    {
        var style = Cadence(profile);
        if (!profile.Enabled || state.Revision == 0 || !UsesBaseline(state, actor, target)) return style;
        // A rephrasing pass may already have the proposed line in memory.
        // Never learn the answer from the very turn being rephrased.
        var baseline = BehaviorBaseline(book, state, actor, target,
            beforeRevision: company.HasValue ? state.Revision : null);
        var voice = baseline.Voice;
        style |= voice.Style(company);
        // A reminder may color delivery in a private exchange. Never tell
        // the writer what was recalled or introduce a new recollection.
        if (target != null && !company.GetValueOrDefault() &&
            (style & ProfileCadence.Pace) == 0 &&
            Associations(book, state, actor, target).Any(a => !a.Resolved && a.Strength >= 55 &&
                a.Episode is "pressure" or "breach" or "concern" or "anxiety" or "fear"))
            style |= ProfileCadence.Measured;
        // A departure from this person's usual emotional register can
        // alter tempo. Do not send chapter references or attributed words
        // to the writer, or override an established constraint on pace.
        if ((style & ProfileCadence.Pace) == 0)
        {
            bool Rise(string trait) => profile.Value(trait) is int value && baseline.Count(trait) >= 2 &&
                baseline.Deviation(trait, value) >= 30;
            if (Rise("fear") || Rise("anxiety") || Rise("grief")) return style | ProfileCadence.Measured;
            if (Rise("anger") || Rise("determination")) return style | ProfileCadence.Brisk;
            if (baseline.SpeechSamples >= 3)
            {
                var words = voice.Length(company);
                if (words <= 5) style |= ProfileCadence.Brisk;
                if (words >= 18) style |= ProfileCadence.Measured;
            }
        }
        return style;
    }

    private static ProfileCadence Cadence(ActiveProfile profile)
    {
        if (!profile.Enabled) return ProfileCadence.Original;
        bool Strong(string key) => profile.Value(key) >= 75;
        // Pace and emphasis can coexist. Physical strain changes tempo only.
        // Appearance and intimate history supply neither an attitude nor a voice.
        bool strain = profile.Personal("pain") >= 75 || profile.Personal("energy") <= 25;
        bool abrupt = Strong("dismissiveness") || Strong("contempt") || Strong("anger");
        bool pause = strain || Strong("fear") || Strong("anxiety") || Strong("selfControl") ||
            Strong("grief") || Strong("patience") || profile.Personal("confidence") <= 25;
        bool quick = abrupt || Strong("recklessness") || Strong("determination") || Strong("authority") ||
            profile.Personal("patience") <= 25;
        var pace = pause ? ProfileCadence.Measured : quick ? ProfileCadence.Brisk : ProfileCadence.Original;

        var emphasis = ProfileCadence.Original;
        int best = 0;
        // One strong cue or a pair of reinforcing ones. Ties favour restraint
        // over ornament. A long list of weak impressions has no cumulative vote.
        int Weight(params ReadOnlySpan<string> traits) => Strongest(profile, traits)?.First.Value ?? 0;

        void Prefer(ProfileCadence choice, int weight)
        {
            if (weight > best) (emphasis, best) = (choice, weight);
        }

        int warmth = Weight("kindness", "respect", "affection", "gratitude", "loyalty", "compassion", "protectiveness");
        int guarded = Weight("suspicion", "jealousy", "envy", "resentment", "rivalry");
        if (warmth > 0 && (guarded > 0 || abrupt) || Strong("grief") && Strong("hope"))
            return ProfileCadence.Measured | ProfileCadence.Contrasting;
        Prefer(ProfileCadence.Understated, Weight("grief", "remorse"));
        Prefer(ProfileCadence.Indirect, Weight("secrecy", "deception", "manipulation"));
        Prefer(ProfileCadence.Guarded, guarded);
        Prefer(ProfileCadence.Precise, Weight("attention", "deduction", "skepticism", "intelligence", "resourcefulness"));
        Prefer(ProfileCadence.Purposeful, Weight("greed", "ambition", "hope", "duty"));
        Prefer(ProfileCadence.Conversational, Math.Max(warmth, Weight("curiosity", "charisma")));
        Prefer(ProfileCadence.Polished, Weight("vanity", "pride", "haughtiness"));
        if (!strain && !abrupt && !Strong("grief")) Prefer(ProfileCadence.Light, Weight("mischief", "imagination"));
        return pace | emphasis;
    }
}
