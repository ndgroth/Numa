namespace Numa.Core;

// This rule concerns incidental observers. The named addressee still requires
// the ordinary contact, language and sensory checks for a successful exchange.
public sealed record AttentionRule(string ObserverId, string Evidence)
{
    public string? SpeakerId { get; init; }
    public string Distance { get; init; } = "near";
    public string? Barrier { get; init; }
    public bool Distracted { get; init; }
    public IReadOnlyList<string> Noise { get; init; } = [];
    public IReadOnlyList<SpeechFragment> Fragments { get; init; } = [];
}

public sealed record SpeechFragment(string Line, string Words);

public static class Attention
{
    internal static void Validate(BookEdition book, Scene scene)
    {
        if (scene.World?.Social is not { } social || social.Attention == null && social.PayPeriod == null) return;
        if (book.FormatVersion < 17 || Problem(social, scene.Passage,
            actor => actor == scene.ViewpointId || scene.People.Any(p => p.Id == actor)) != null)
            throw new BookValidationException($"'{scene.Id}' needs cited attention or pay period rules in format 17.");
    }

    public static string? Problem(SocialRules social, string passage, Func<string,bool> present)
    {
        bool Cited(string? text) => !string.IsNullOrWhiteSpace(text) && text.Length is >= 3 and <= 500 &&
            passage.Contains(text, StringComparison.Ordinal);
        if (social.PayPeriod is { } period &&
            (period.PaidDaysPerWeek is < 1 or > 7 || !Cited(period.Evidence)))
            return "A pay period needs a local citation and one to seven paid days per week.";
        if (social.Attention is not { } rules) return null;
        if (rules.Count is 0 or > 24 || rules.Any(rule => rule == null || !present(rule.ObserverId) ||
            rule.SpeakerId != null && (!present(rule.SpeakerId) || rule.SpeakerId == rule.ObserverId) ||
            !Cited(rule.Evidence) || rule.Distance is not ("close" or "near" or "far") ||
            rule.Barrier is not (null or "door" or "glass" or "wall") ||
            rule.Noise is not { Count: <= 8 } || rule.Noise.Any(n => !EnvironmentCondition.KnownKind(n)) ||
            rule.Fragments is not { Count: <= 12 } || rule.Fragments.Any(f => !ValidFragment(f)) ||
            rule.Fragments.DistinctBy(f => f.Line).Count() != rule.Fragments.Count) ||
            rules.DistinctBy(r => (r.ObserverId,r.SpeakerId)).Count() != rules.Count)
            return "Each attention rule needs a local observer, supported barrier and quoted fragments.";
        return null;
    }

    private static bool ValidFragment(SpeechFragment? fragment)
    {
        if (fragment?.Line is not { Length: > 0 and <= 600 } line ||
            fragment.Words is not { Length: > 0 and <= 240 } words || words.Trim() != words ||
            !CommunicationProfile.ValidSignal(words) || line.Any(char.IsControl)) return false;
        int offset = line.IndexOf(words, StringComparison.Ordinal);
        int end = offset + words.Length;
        return offset >= 0 && (offset == 0 || !char.IsLetterOrDigit(line[offset - 1])) &&
            (end == line.Length || !char.IsLetterOrDigit(line[end])) &&
            line.Count(char.IsLetterOrDigit) > words.Count(char.IsLetterOrDigit);
    }

    internal static bool Partial(CharacterMemory memory) =>
        memory.Kind is "unfamiliar-speech" or "speech-fragment" or "visible-exchange";

    private static AttentionRule? Rule(Scene scene, string actor, string observer)
    {
        var rules = scene.World?.Social?.Attention;
        return rules?.FirstOrDefault(r => r.ObserverId == observer && r.SpeakerId == actor)
            ?? rules?.FirstOrDefault(r => r.ObserverId == observer && r.SpeakerId == null);
    }

    internal static bool Sees(Scene scene, string actor, string observer, bool watchingThisAction = false)
    {
        bool watches = observer == scene.ViewpointId ? WorldRules.CanSense(scene, observer, "sight") :
            scene.People.Any(p => p.Id == observer && (p.ObservesActions || watchingThisAction) &&
                WorldRules.CanSense(scene, observer, "sight"));
        return watches && Sightline(scene,actor,observer);
    }

    internal static bool Sightline(Scene scene, string actor, string observer) =>
        Rule(scene,actor,observer) is not ({ Barrier: "door" or "wall" } or { Distracted:true });

    internal static bool SoundChannel(Scene scene, string actor, string observer) =>
        InEarshot(scene, observer, Rule(scene, actor, observer));

    internal static bool SoundReaches(Scene scene, Reading state, string actor, string observer, string? delivery = null)
    {
        var rule = Rule(scene, actor, observer);
        return InEarshot(scene, observer, rule) && (rule == null || SoundLoss(rule, state, delivery) <= 0);
    }

    internal static bool OrdinarySoundChannel(Scene scene, string actor, string observer)
    {
        var rule = Rule(scene, actor, observer);
        return InEarshot(scene, observer, rule) && BaseSoundLoss(rule) == 0;
    }

    private static bool InEarshot(Scene scene, string observer, AttentionRule? rule) =>
        WorldRules.CanSense(scene, observer, "hearing") && rule?.Barrier is not ("wall" or "glass");

    private static int BaseSoundLoss(AttentionRule? rule)
    {
        int loss = rule?.Distance == "far" ? 1 : 0;
        if (rule?.Distracted == true) loss++;
        if (rule?.Barrier == "door") loss++;
        return loss;
    }

    private static int SoundLoss(AttentionRule? rule, Reading state, string? delivery)
    {
        var loss = BaseSoundLoss(rule);
        if (rule?.Noise.Any(kind => WorldRules.Active(state,kind)) == true) loss++;
        if (delivery == "shout") loss--;
        if (delivery == "whisper" && rule?.Distance != "close") loss++;
        return loss;
    }

    internal static bool ObservesSpeech(Scene scene, string speaker, ScenePerson observer) =>
        WorldRules.Listens(scene,observer) ||
        Rule(scene,speaker,observer.Id) != null && Sees(scene,speaker,observer.Id);

    // General listening rules describe bystanders. A rule for this exact
    // pair also constrains a scheduled conversation addressed to the listener.
    internal static bool Reaches(Scene scene, Reading state, string speaker, string listener, string? language,
        string words, string? form, List<CharacterMemory> fragments)
    {
        if (!WorldRules.CanSense(scene,listener,"hearing")) return false;
        if (Rule(scene,speaker,listener)?.SpeakerId == null) return true;
        var name = CharacterReality.Identity(state,listener,speaker)?.Detail ??
            scene.Canonical.People.Find(p => p.Id == speaker)?.Name;
        return Full(scene,state,speaker,listener,language,words,form,name,state.Revision,fragments,namedListener:true);
    }

    // Only the Full outcome permits downstream understanding, agreement, trust
    // or an attributed quotation. Fragments are tied to the exact emitted line.
    internal static bool Full(Scene scene, Reading state, string speaker, string observer, string? language,
        string words, string? delivery, string? name, int revision, List<CharacterMemory> memories, bool namedListener = false)
    {
        var rule = Rule(scene,speaker,observer);
        bool listens = namedListener || observer == scene.ViewpointId ? WorldRules.CanSense(scene,observer,"hearing") :
            scene.People.Any(p => p.Id == observer && WorldRules.Listens(scene,p));
        var loss = SoundLoss(rule, state, delivery);
        bool audible = listens && InEarshot(scene, observer, rule);
        if (audible && loss <= 0) return true;
        if (memories.AsEnumerable().Reverse().TakeWhile(m => m.Revision == revision)
            .Any(m => m.CharacterId == observer && m.SubjectId == speaker && m.Kind == "speech-fragment" &&
                words.Contains(m.Item,StringComparison.Ordinal))) return false;
        if (audible && loss == 1 && CharacterDialogue.Understands(scene,observer,language) &&
            rule?.Fragments.FirstOrDefault(f => f.Line == words) is { } excerpt)
            memories.Add(new(observer,speaker,"speech-fragment",excerpt.Words,scene.Id,revision,name) { Language=language });
        else if (Sees(scene,speaker,observer) && !memories.AsEnumerable().Reverse().TakeWhile(m => m.Revision == revision)
            .Any(m => m.CharacterId == observer && m.SubjectId == speaker && m.Kind == "visible-exchange"))
            memories.Add(new(observer,speaker,"visible-exchange","",scene.Id,revision,name));
        return false;
    }

    internal static void WitnessAction(Scene scene, Reading state, StoryAction action, int revision,
        List<CharacterMemory> memories)
    {
        var spoken = action.Audible && (action.SocialResponse != null || action.Account != null || action.Speech.Count > 0);
        var speaker = action.Account?.SpeakerId ?? scene.ViewpointId;
        var language = action.Account?.Language ?? CharacterDialogue.DefaultLanguage(scene,speaker);
        if (spoken && action.SocialResponse is { } verbal)
            CharacterDialogue.TryLanguage(scene,speaker,verbal.Person.Id,out language);
        foreach (var witness in scene.People)
        {
            if (witness.Id == scene.ViewpointId || witness.Id == action.Transfer?.RecipientId ||
                witness.Id == action.SocialResponse?.Person.Id || witness.Id == speaker) continue;
            bool seen = Sees(scene,speaker,witness.Id);
            bool listens = action.Audible && WorldRules.Listens(scene,witness);
            if (!seen && !listens) continue;
            if (spoken || !seen)
            {
                var span = action.Speech.Find(s => s.CharacterId == speaker && s.Delivery == "whisper") ??
                    action.Speech.Find(s => s.CharacterId == speaker);
                var words = action.Account?.Text ?? (span == null ? "" :
                    action.Passage.Substring(span.Start,span.Length).Trim('“','”','«','»','"'));
                if (!Full(scene,state,speaker,witness.Id,language,words,span?.Delivery,
                    witness.SubjectName,revision,memories)) continue;
                if (spoken && (!CharacterDialogue.Speaks(scene,speaker,language) ||
                    !CharacterDialogue.Understands(scene,witness.Id,language))) continue;
            }
            memories.Add(new(witness.Id,scene.ViewpointId,seen ? "witnessed-action" : "heard-action",
                action.WitnessSummary!,scene.Id,revision,witness.SubjectName));
        }
    }
}
