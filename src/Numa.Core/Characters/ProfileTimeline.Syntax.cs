namespace Numa.Core;

// Use syntax and counts from complete, previously delivered sentences.
// No nouns, phrases, role identifiers or fragments of dialogue are returned.
internal enum ReplySyntax { Neutral, Personal, Address, Reasoned, Concise, Sequential, Courteous, Direct, Inquiring, Tentative, Precise, Practical }
internal readonly record struct SentenceForm(ReplySyntax Form, bool Short, bool Question, bool Separate);

public static partial class ProfileTimeline
{
    internal static SentenceForm SentenceStyle(BookEdition book, Scene scene, Reading state, string actor)
    {
        if (!CanExpress(book, scene, state) || ReaderIntentions.Freedom(state) != NarrativeFreedom.Free ||
            !UsesBaseline(state, actor, null) || !CharacterDialogue.CanReply(scene, state, actor, out _) ||
            scene.People.Find(p => p.Id == actor) is not { Masked: false, LocalAddress: false } person ||
            !SocialInteractions.Recognized(scene, state, person) || DiscreetAddress.Restricted(scene, state, actor))
            return default;
        var company = KnowledgeHistory.InCompany(scene, state, actor, scene.ViewpointId);
        string? target = company ? null : scene.ViewpointId;
        if (!UsesBaseline(state, actor, target)) return default;
        var baseline = BehaviorBaseline(book, state, actor, target, beforeRevision: state.Revision);
        var voice = baseline.Voice;
        var cadence = voice.Style(company);
        var examples = baseline.Evidence.Where(e => e.Kind is "speech" or "question" or "reply" &&
            (e.InCompany == null || e.InCompany == company) && e.Public)
            .Select(e => StoryEngine.NormalizeWords(e.Evidence)).Distinct().Take(24).ToArray();
        bool Often(params string[] starts) => examples.Length >= 3 &&
            examples.Count(e => starts.Any(s => e.StartsWith(s, StringComparison.Ordinal))) >= Math.Max(2, (examples.Length + 3) / 4);

        bool brief = voice.Length(company) <= 6;
        bool asks = cadence.HasFlag(ProfileCadence.Questioning);
        bool separate = cadence.HasFlag(ProfileCadence.SeparateBeats);
        SentenceForm Mode(ReplySyntax form) => new(form, brief, asks, separate);
        if (cadence.HasFlag(ProfileCadence.Tentative)) return Mode(ReplySyntax.Tentative);
        if (cadence.HasFlag(ProfileCadence.FormalVoice)) return Mode(ReplySyntax.Courteous);
        if (cadence.HasFlag(ProfileCadence.Imperative)) return Mode(ReplySyntax.Direct);
        if (cadence.HasFlag(ProfileCadence.Explanatory)) return Mode(ReplySyntax.Reasoned);
        if (Often("i ", "my ", "je ", "j ", "moi ")) return Mode(ReplySyntax.Personal);
        if (Often("you ", "your ", "vous ", "tu ", "toi ")) return Mode(ReplySyntax.Address);
        if (Often("and ", "but ", "then ", "et ", "mais ", "puis ")) return Mode(ReplySyntax.Sequential);
        if (cadence.HasFlag(ProfileCadence.Elaborate)) return Mode(ReplySyntax.Precise);
        if (asks) return Mode(ReplySyntax.Inquiring);
        if (brief) return Mode(ReplySyntax.Concise);
        if (voice.Length(company) >= 15) return Mode(ReplySyntax.Reasoned);

        // A sparse voice can still draw on established dispositions. A
        // repeated menu choice or a new guessed trait supplies no dialect.
        var traits = Direct(book, state, actor, target);
        var best = Strongest(traits, "authority", "determination", "patience", "selfControl", "compassion",
            "haughtiness", "duty", "ambition", "kindness", "skepticism", "attention", "deduction",
            "curiosity", "anxiety", "carelessness", "resourcefulness", "loyalty", "pride");
        return best?.First.Trait switch
        {
            "authority" or "determination" => Mode(ReplySyntax.Direct),
            "selfControl" or "patience" => Mode(ReplySyntax.Reasoned),
            "haughtiness" or "pride" => Mode(ReplySyntax.Courteous),
            "carelessness" => Mode(ReplySyntax.Concise),
            "duty" or "ambition" or "resourcefulness" => Mode(ReplySyntax.Practical),
            "compassion" or "kindness" or "loyalty" => Mode(ReplySyntax.Personal),
            "skepticism" or "attention" or "deduction" => Mode(ReplySyntax.Precise),
            "curiosity" => Mode(ReplySyntax.Inquiring),
            "anxiety" => Mode(ReplySyntax.Tentative),
            _ => default
        };
    }
}
