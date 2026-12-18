using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Numa.Core;

namespace Numa.BookStudio;

internal sealed record SpeechFinding(string Scene, string Title, int Chapter, int Offset, string Quote, string Excerpt,
    float[] Features);

internal sealed partial class SpeechReview(IConfiguration config, ILogger<SpeechReview> logger)
{
    internal const string ModelTask = "speech-review";
    internal const int Dimensions = 5;
    internal const int Limit = 1000;
    private readonly LinearModel? model = LinearModel.Load(config, logger, "Numa:Studio:SpeechReviewModelPath",
        ModelTask, Dimensions);

    internal bool UsesModel => model is not null;

    internal IReadOnlyList<SpeechFinding> Rank(IEnumerable<SpeechFinding> findings) =>
        findings.OrderByDescending(row => model?.Score(row.Features) ?? Baseline(row.Features)).Take(Limit).ToArray();

    internal static float Baseline(float[] features) => 2 * features[0] + features[1] + features[2];

    internal static IEnumerable<SpeechFinding> Scan(BookEdition book, int? chapter = null, CancellationToken token = default)
    {
        foreach (var scene in book.Scenes)
        {
            token.ThrowIfCancellationRequested();
            if (scene.Ending || chapter.HasValue && scene.Chapter != chapter) continue;
            var text = scene.Passage;
            if (text.Length > 100_000) continue;
            var quotes = SpeechAttribution.QuotationRanges(text).Take(256).ToArray();
            if (quotes.Length == 0) continue;

            var candidates = DialogueCast.Candidates(book, scene, DialogueCast.For(book, scene, scene.Speech));
            var attributed = scene.Speech.Concat(SpeechAttribution.Find(text, candidates))
                .OrderBy(span => span.Start).ToArray();
            var spanIndex = 0;
            var emitted = 0;
            for (var i = 0; i < quotes.Length && emitted < 24; i++)
            {
                var start = quotes[i].Start.Value;
                var end = quotes[i].End.Value;
                if (end - start > 240) continue;
                while (spanIndex < attributed.Length && attributed[spanIndex].Start + attributed[spanIndex].Length <= start)
                    spanIndex++;
                if (spanIndex < attributed.Length && attributed[spanIndex].Start < end) continue;

                var left = Math.Max(0, start - 100);
                var right = Math.Min(text.Length, end + 100);
                if (char.IsLowSurrogate(text[left])) left++;
                if (char.IsHighSurrogate(text[right - 1])) right--;
                var before = text[Math.Max(left, i > 0 ? quotes[i - 1].End.Value : left)..start];
                var after = text[end..Math.Min(right, i + 1 < quotes.Length ? quotes[i + 1].Start.Value : right)];
                var adjacent = (i > 0 && before.Length < 100 && string.IsNullOrWhiteSpace(before)) ||
                    (i + 1 < quotes.Length && after.Length < 100 && string.IsNullOrWhiteSpace(after));
                float[] features =
                [
                    SpeechCue().IsMatch(before) || SpeechCue().IsMatch(after) ? 1 : 0,
                    text[end - 2] is '?' or '!' ? 1 : 0,
                    adjacent ? 1 : 0,
                    (end - start) / 240f,
                    Math.Min(candidates.Length, 8) / 8f
                ];
                yield return new(scene.Id, scene.Title, scene.Chapter, start, text[start..end], text[left..right], features);
                emitted++;
            }
        }
    }

    [GeneratedRegex(@"\b" + SpeechAttribution.SpeechVerb + @"\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SpeechCue();
}
