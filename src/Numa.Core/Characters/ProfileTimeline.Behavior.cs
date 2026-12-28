namespace Numa.Core;

public enum AttributedDelivery { Unspecified, Dry, Playful, Ironic }

// Coordinates in one published passage or one authored outcome. A citation
// says where to look, never that a particular reading has reached the text.
public sealed record BehaviorPattern(string ActorId, string? TargetId, string SceneId, int Start, int Length,
    string Kind, bool Public, string? Trait = null, int? Value = null, int Minute = 0, string? ActionId = null)
{
    public AttributedDelivery Delivery { get; init; }
}

public sealed record BehaviorEvidence(int Chapter, string SceneId, string Kind, string Evidence)
{
    public int Minute { get; init; }
    public bool Public { get; init; }
    // Unknown company is common in narrative speech. A complete delivery
    // can distinguish the addressee from an additional verified listener.
    public bool? InCompany { get; init; }
    public int? Revision { get; init; }
    public string? Trait { get; init; }
    public int? Value { get; init; }
    public string? TargetId { get; init; }
    internal AttributedDelivery Delivery { get; init; }
}

public sealed class BehaviorBaseline
{
    internal static readonly BehaviorBaseline Empty = new([]);
    private readonly Dictionary<string, (int Count, int Typical)> levels = new(StringComparer.Ordinal);
    public int Samples { get; }
    public int SpeechSamples { get; }
    public IReadOnlyList<BehaviorEvidence> Evidence { get; }
    public int? TypicalWords { get; }
    public int? WordsInCompany { get; }
    public int? WordsInPrivate { get; }
    public int? QuestionPercent { get; }
    private readonly Lazy<CharacterVoiceProfile> voice;
    internal CharacterVoiceProfile Voice => voice.Value;
    public int? Typical(string trait) => levels.TryGetValue(trait, out var item) ? item.Typical : null;
    public int Count(string trait) => levels.GetValueOrDefault(trait).Count;
    public int? Deviation(string trait, int value) => value - Typical(trait);

    internal BehaviorBaseline(IReadOnlyList<BehaviorEvidence> events)
    {
        // A gesture or line can support several traits. Count the event once
        // and give each observed trait one vote per occurrence.
        var unique = events.DistinctBy(e => (e.Revision, e.SceneId, e.Evidence)).ToArray();
        voice = new(() => new CharacterVoiceProfile(this, unique));
        Samples = unique.Length;
        Evidence = Array.AsReadOnly(events.Take(32).ToArray());
        var speech = unique.Where(e => e.Kind is "speech" or "question" or "reply").ToArray();
        SpeechSamples = speech.Length;
        int? LengthFor(bool company)
        {
            var lengths = speech.Where(s => s.InCompany == company)
                .Select(s => ChoiceWindow.WordCount(s.Evidence)).ToArray();
            return lengths.Length >= 3 ? Median(lengths) : null;
        }
        WordsInCompany = LengthFor(true);
        WordsInPrivate = LengthFor(false);
        if (speech.Length != 0)
        {
            TypicalWords = Median(speech.Select(e => ChoiceWindow.WordCount(e.Evidence)));
            QuestionPercent = (int)Math.Round(100d * speech.Count(e => e.Kind == "question" ||
                e.Evidence.IndexOfAny(['?', '？', '؟']) >= 0) / speech.Length, MidpointRounding.AwayFromZero);
        }
        foreach (var group in events.Where(e => e.Trait != null && e.Value != null)
            .DistinctBy(e => (e.Revision, e.SceneId, e.Trait, e.Evidence)).GroupBy(e => e.Trait!))
            levels[group.Key] = (group.Count(), Median(group.Select(e => e.Value!.Value)));
    }

    internal static int Median(IEnumerable<int> observations)
    {
        var sorted = observations.Order().ToArray();
        return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2] + 1) / 2;
    }
}
