namespace Numa.Core;

// One-based, inclusive word numbers in the authored passage. A screen uses
// the same zero-based half-open range as the sound mixer and reading notes.
public sealed record ChoiceWindow(int FirstWord, int? LastWord = null)
{
    public bool Overlaps(int start, int end) =>
        start >= 0 && end > start && end >= FirstWord && (LastWord is null || start < LastWord);

    public static void Validate(BookEdition book,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, ChoiceWindow>>? windows)
    {
        if (windows is null) return;
        foreach (var (id, choices) in windows)
        {
            if (book.FindScene(id) is not { Ending: false } scene || choices is not { Count: > 0 and <= 128 })
                throw new BookValidationException($"Invalid choice windows for {id}.");
            var words = WordCount(scene.Passage);
            foreach (var (actionId, window) in choices)
            {
                if (window is null || window.FirstWord < 1 || window.FirstWord > words ||
                    window.LastWord is int end && (end < window.FirstWord || end > words) ||
                    ReadingControls.AtIntervention(scene, actionId) ||
                    !scene.Actions.Any(a => a.Id == actionId && !ReadingControls.Navigation(a)) &&
                    !book.Rules.Any(r => r.Action.Id == actionId && r.AppliesTo(scene)))
                    throw new BookValidationException($"Invalid choice window for {actionId} in {id}.");
            }
        }
    }

    public static int WordCount(ReadOnlySpan<char> text)
    {
        var count = 0;
        for (var i = 0; i < text.Length; i++)
            if (!char.IsWhiteSpace(text[i]) && (i == 0 || char.IsWhiteSpace(text[i-1]))) count++;
        return count;
    }
}
