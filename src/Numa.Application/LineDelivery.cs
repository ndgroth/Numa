using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

// Use only an adjacent attribution. Dialogue mentioning a whisper, a future
// paragraph, and the listener's private impressions cannot direct this line.
internal static partial class LineDelivery
{
    private const string Manner = @"(?i:(?<soft>whisper(?:s|ed)|murmur(?:s|ed|a)|souffla|chuchota|said softly|said in a whisper)|" +
        @"(?<loud>shout(?:s|ed)|yell(?:s|ed)|scream(?:s|ed)|bellow(?:s|ed)|cria|hurla)|" +
        @"(?<hesitant>stammer(?:s|ed)|stutter(?:s|ed)|falter(?:s|ed)|said hesitantly|bégaya|balbutia)|" +
        @"(?<strained>gasp(?:s|ed)|rasp(?:s|ed)|wheez(?:es|ed)|chok(?:es|ed) out|said breathlessly|haleta)|" +
        @"(?<interrupt>interrupted|interrompit))";
    private const string Who = @"(?:(?i:he|she|they|we|you|il|elle|iel|on|je|tu)|[\p{Lu}][\p{L}’'-]*(?:[ \t]+[\p{Lu}][\p{L}’'-]*){0,2})";

    [GeneratedRegex(@"^[ \t,—-]*(?:" + Who + @"[ \t]+" + Manner + "|" + Manner + @"[ \t]+" + Who + @")\b",RegexOptions.CultureInvariant)]
    private static partial Regex Following();
    [GeneratedRegex(@"\b" + Who + @"[ \t]+" + Manner + @"[ \t,:—-]*$",RegexOptions.CultureInvariant)]
    private static partial Regex Preceding();

    internal static string? FromTag(string text,SpokenSpan span,int[]? cuts)
    {
        var end = span.Start+span.Length;
        var left = Math.Max(0,span.Start-100);
        var right = Math.Min(text.Length,end+100);
        if (cuts != null)
            foreach (var cut in cuts)
            {
                if (cut <= span.Start) left = Math.Max(left,cut);
                else { right = Math.Min(right,cut); break; }
            }
        var tag = right > end ? Following().Match(text[end..right]) : Match.Empty;
        if (!tag.Success) tag = Preceding().Match(text[left..span.Start]);
        if (!tag.Success) return null;
        if (tag.Groups["soft"].Success) return "whisper";
        if (tag.Groups["loud"].Success) return "shout";
        if (tag.Groups["hesitant"].Success) return "hesitate";
        return tag.Groups["strained"].Success ? "strain" : "interrupt";
    }
}
