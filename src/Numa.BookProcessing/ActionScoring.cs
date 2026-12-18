using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal sealed class ActionScoring(Func<float[], float> score, float minimum, float lead) : ILocalActionInterpreter
{
    internal const string ModelTask = "action-match";
    internal const int Dimensions = 6;

    private static readonly HashSet<string> StopWords = new(
        "i id the a an to of at in into on with my please would like can could just want s d l j je le la les un une des du de au aux à en mon ma mes moi".Split(' '));
    private static readonly HashSet<string> Uncertain = new(
        "not no never without don dont cannot cant except before after then and or ne pas jamais sans ni sauf avant apres après puis ensuite et ou".Split(' '));

    public bool Enabled => true;

    public Task<int?> SuggestAsync(string request, string passage, IReadOnlyList<string> choices) =>
        Task.FromResult(Select(request, choices));

    internal int? Select(string request, IReadOnlyList<string> choices)
    {
        if (request.Length is 0 or > 240 || choices.Count is 0 or > 24 ||
            request.IndexOfAny([';', '"', '“', '«', ':']) >= 0 ||
            StoryEngine.MatchText(request).Split(' ').Any(Uncertain.Contains)) return null;

        var best = float.NegativeInfinity;
        var next = float.NegativeInfinity;
        int? index = null;
        for (var i = 0; i < choices.Count; i++)
        {
            var value = score(Features(request, choices[i]));
            if (value > best)
            {
                next = best;
                best = value;
                index = i;
            }
            else if (value > next) next = value;
        }
        return float.IsFinite(best) && best >= minimum && best - next > lead ? index : null;
    }

    internal static float[] Features(string request, string label)
    {
        var asked = Terms(request);
        var offered = Terms(label);
        var shared = asked.Intersect(offered).Count();
        var askedGrams = Bigrams(asked);
        var offeredGrams = Bigrams(offered);
        var length = askedGrams.Count + offeredGrams.Count;
        return
        [
            (float)shared / Math.Max(1, asked.Count),
            (float)shared / Math.Max(1, offered.Count),
            (float)(2 * askedGrams.Intersect(offeredGrams).Count()) / Math.Max(1, length),
            Math.Min(shared, 4) / 4f,
            asked.Count > 1 && offered.Count > 1 ? 1 : 0,
            ReaderIntentions.CompatibleActionGoal(request, label) ? 1 : 0
        ];
    }

    private static HashSet<string> Terms(string value) => StoryEngine.MatchText(value)
        .Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(word => !StopWords.Contains(word)).ToHashSet();

    private static HashSet<string> Bigrams(IEnumerable<string> words)
    {
        var grams = new HashSet<string>(StringComparer.Ordinal);
        foreach (var word in words)
            for (var i = 0; i + 1 < word.Length; i++) grams.Add(word.Substring(i, 2));
        return grams;
    }
}

internal sealed class RankedActionInterpreter(ActionScoring ranking, ILocalActionInterpreter fallback) : ILocalActionInterpreter
{
    public bool Enabled => true;

    public async Task<int?> SuggestAsync(string request, string passage, IReadOnlyList<string> choices) =>
        await ranking.SuggestAsync(request, passage, choices) ??
        (fallback.Enabled ? await fallback.SuggestAsync(request, passage, choices) : null);
}
