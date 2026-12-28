namespace Numa.Core;

// Published grammar is an editorial prior, like a dated trait baseline.
// It never enters the journal, the speaker's knowledge or the model prompt.
[Flags]
internal enum SpeechHabit
{
    None = 0, First = 1, Second = 2, Inclusive = 4, Question = 8, Direct = 16,
    Qualified = 32, Reason = 64, Courteous = 128, Contracted = 256,
    Pause = 512, Beats = 1024, Linked = 2048, Connective = 4096,
    Conditional = 8192, Negative = 16384, Precise = 32768, Short = 65536,
    Extended = 131072, WhQuestion = 262144, Modal = 524288, Contrast = 1048576,
    FirstOpening = 2097152, SecondOpening = 4194304, Temporal = 8388608
}

internal readonly record struct SentenceSample(int Words, SpeechHabit Habits);

public sealed partial class CharacterVoiceProfile
{
    internal static SentenceSample Measure(string line)
    {
        var shape = Describe(line, null, AttributedDelivery.Unspecified);
        var terms = StoryEngine.NormalizeWords(line).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length == 0) return default;
        SpeechHabit habits = SpeechHabit.None;
        void Flag(bool present, SpeechHabit habit)
        {
            if (present) habits |= habit;
        }
        void Map(ProfileCadence flag, SpeechHabit habit) => Flag((shape.Features & flag) != 0, habit);
        Map(ProfileCadence.Questioning, SpeechHabit.Question);
        Map(ProfileCadence.Imperative, SpeechHabit.Direct);
        Map(ProfileCadence.Tentative, SpeechHabit.Qualified);
        Map(ProfileCadence.Explanatory, SpeechHabit.Reason);
        Map(ProfileCadence.FormalVoice, SpeechHabit.Courteous);
        Map(ProfileCadence.ContractedVoice, SpeechHabit.Contracted);
        Map(ProfileCadence.Pauses, SpeechHabit.Pause);
        Map(ProfileCadence.SeparateBeats, SpeechHabit.Beats);
        Map(ProfileCadence.LinkedClauses, SpeechHabit.Linked);
        Map(ProfileCadence.LeadIn, SpeechHabit.Connective);
        Map(ProfileCadence.Elaborate, SpeechHabit.Precise);
        Flag(shape.Words <= 4, SpeechHabit.Short);
        Flag(shape.Words >= 12, SpeechHabit.Extended);
        Flag(terms[0] is "i" or "my" or "je" or "j" or "moi", SpeechHabit.FirstOpening);
        Flag(terms[0] is "you" or "your" or "tu" or "vous" or "toi", SpeechHabit.SecondOpening);
        Flag(terms[0] is "so" or "and" or "well" or "then" or "et" or "alors" or "donc", SpeechHabit.Connective);
        foreach (var term in terms)
            habits |= term switch
            {
                "i" or "my" or "mine" or "me" or "je" or "moi" or "ma" or "mon" or "mes" or "j" => SpeechHabit.First,
                "you" or "your" or "yours" or "vous" or "toi" or "tu" or "votre" or "ton" => SpeechHabit.Second,
                "we" or "us" or "our" or "nous" or "nos" or "notre" => SpeechHabit.Inclusive,
                "if" or "unless" or "whenever" or "si" or "sinon" or "lorsque" => SpeechHabit.Conditional,
                "not" or "never" or "nothing" or "no" or "non" or "jamais" or "rien" or "pas" => SpeechHabit.Negative,
                "exactly" or "precisely" or "specifically" or "précisément" or "exactement" => SpeechHabit.Precise,
                "now" or "again" or "before" or "first" or "later" or "maintenant" or "avant" or "ensuite" or "puis" => SpeechHabit.Temporal,
                "could" or "would" or "should" or "might" or "may" or "pourriez" or "voudriez" or "devrait" => SpeechHabit.Modal,
                "but" or "yet" or "although" or "mais" or "pourtant" or "cependant" => SpeechHabit.Contrast,
                "what" or "how" or "why" or "where" or "which" or "comment" or "pourquoi" or "quel" or "quelle"
                    when (habits & SpeechHabit.Question) != 0 => SpeechHabit.WhQuestion,
                _ => SpeechHabit.None
            };
        return new(shape.Words, habits);
    }
}

// Read only attributed main narration. A role on an alternate path cannot
// teach another role a manner of speaking. No example text survives indexing.
internal sealed class DialogueRegister
{
    private readonly record struct Entry(int Chapter, SentenceSample Sample);
    private readonly Dictionary<string, Entry[]> usage = new(StringComparer.Ordinal);
    internal static DialogueRegister Empty { get; } = new();

    internal static DialogueRegister Compile(BookEdition book, IReadOnlyList<BehaviorPattern> patterns)
    {
        var register = new DialogueRegister();
        var byActor = new Dictionary<string, List<Entry>>(StringComparer.Ordinal);
        var distinct = new HashSet<(string Actor, string Words)>();
        int budget = 32_768;
        foreach (var group in patterns.Where(p => p.ActionId == null && p.Public &&
            p.Kind is "speech" or "question" or "reply" && p.Length is >= 4 and <= 420)
            .GroupBy(p => p.SceneId))
        {
            if (book.FindScene(group.Key) is not { ViewpointId: "source-narrator", HistoryScope: null,
                    Ending: false, ReplyReturn: null } scene) continue;
            var attributions = scene.Speech.Take(4096).ToLookup(s => (s.Start, s.Length));
            foreach (var point in group.OrderBy(p => p.Start))
            {
                if (budget <= 0) break;
                if (point.Start < 0 || point.Start > scene.Passage.Length - point.Length ||
                    attributions[(point.Start, point.Length)].Take(2).ToArray() is not [var span]) continue;
                var binding = book.ProfileIdentities.At(span.CharacterId, null, scene.Chapter);
                if (binding.Unassigned != null || (binding.Actor ?? span.CharacterId) != point.ActorId) continue;
                string quote = scene.Passage.Substring(point.Start, point.Length);
                if (!SpeechAttribution.IsQuotedLine(quote) || !distinct.Add((point.ActorId, StoryEngine.NormalizeWords(quote)))) continue;
                var sample = CharacterVoiceProfile.Measure(quote);
                if (sample.Words < 1) continue;
                if (!byActor.TryGetValue(point.ActorId, out var lines)) byActor[point.ActorId] = lines = [];
                lines.Add(new(scene.Chapter, sample));
                budget--;
            }
            if (budget <= 0) break;
        }
        foreach (var (actor, lines) in byActor)
            if (lines.Count >= 3) register.usage[actor] = lines.OrderBy(l => l.Chapter).ToArray();
        return register;
    }

    internal SpeechStyle? Prior(string actor, int chapter)
    {
        if (!usage.TryGetValue(actor, out var lines)) return null;
        int left = 0, right = lines.Length;
        while (left < right)
        {
            int middle = left + (right - left) / 2;
            if (lines[middle].Chapter < chapter) left = middle + 1;
            else right = middle;
        }
        if (left < 3) return null;
        // A broad sample preserves the speaker's register as the relationship
        // changes. Bound the calculation even for very long novels.
        const int cap = 160;
        int count = Math.Min(cap, left);
        var samples = new SentenceSample[count];
        for (int i = 0; i < count; i++)
            samples[i] = lines[i * (left - 1) / (count - 1)].Sample;
        return new(samples);
    }
}

internal sealed partial class SpeechStyle
{
    internal int Lines { get; }
    internal int Length { get; }
    private readonly int[] counts = new int[24];

    internal SpeechStyle(SentenceSample[] samples)
    {
        Lines = samples.Length;
        Length = BehaviorBaseline.Median(samples.Select(s => s.Words));
        foreach (var sample in samples)
        {
            uint flags = (uint)sample.Habits;
            while (flags != 0)
            {
                counts[System.Numerics.BitOperations.TrailingZeroCount(flags)]++;
                flags &= flags - 1;
            }
        }
    }

    internal int Rate(SpeechHabit feature) =>
        (int)Math.Round(100d * counts[System.Numerics.BitOperations.TrailingZeroCount((uint)feature)] / Lines);

    internal bool Repeated(SpeechHabit feature) =>
        counts[System.Numerics.BitOperations.TrailingZeroCount((uint)feature)] >= 2;
}

public sealed record PublishedVoice(int Samples, int TypicalWords, int Questions,
    int FirstPerson, int SecondPerson, int MultipleSentences, string Description);

public static partial class ProfileTimeline
{
    // Private author inspection. Summarise the earlier published language
    // separately from encounters recorded on this particular branch.
    public static PublishedVoice? VoiceBasis(BookEdition book, Reading state, string actor)
    {
        if (!Enabled(book, state) || !CanRecall(book, state, actor, null, out var scene) ||
            !RecallAllowed(scene, state, actor, null)) return null;
        var style = Basis(book, scene, actor);
        return style == null ? null : new(style.Lines, style.Length, style.Rate(SpeechHabit.Question),
            style.Rate(SpeechHabit.First), style.Rate(SpeechHabit.Second), style.Rate(SpeechHabit.Beats), style.Description);
    }

    internal static SpeechStyle? PublishedStyle(BookEdition book, Scene scene, Reading state, string actor)
    {
        if (!CanExpress(book, scene, state) || ReaderIntentions.Freedom(state) != NarrativeFreedom.Free ||
            !UsesBaseline(state, actor, null) || !UsesBaseline(state, actor, scene.ViewpointId) ||
            !CharacterDialogue.CanReply(scene, state, actor, out _) ||
            scene.People.Find(p => p.Id == actor) is not { Masked: false, LocalAddress: false } person ||
            !SocialInteractions.Recognized(scene, state, person) || DiscreetAddress.Restricted(scene, state, actor))
            return null;
        return Basis(book, scene, actor);
    }

    private static SpeechStyle? Basis(BookEdition book, Scene scene, string actor)
    {
        var binding = book.ProfileIdentities.At(actor, null, scene.Chapter);
        return binding.Unassigned == null ? book.Register.Prior(binding.Actor ?? actor, scene.Chapter) : null;
    }
}
