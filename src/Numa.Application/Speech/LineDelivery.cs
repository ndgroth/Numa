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

    internal static string? FromReading(BookEdition book, Scene scene, Reading state, string speaker)
    {
        if (state.SceneId!=scene.Id || state.Branch!=null || scene.ViewpointId=="source-narrator" ||
            ReadingWorld.Position(state)>=0 || !CharacterReality.ActorPresent(scene,state,speaker) ||
            ReadingCast.For(book).Profile(speaker,scene.PresentationChapter).Delivery!="neutral") return null;

        // A witness can affect the next reply only after the viewpoint has
        // perceived the entrance. Never infer company from a scheduled arrival.
        if (scene.World?.Reality?.Encounters.Count>0)
        {
            foreach (var seen in state.ExperienceHistory.AsEnumerable().Reverse().Take(64))
            {
                if (seen.Revision>=state.Revision || seen.SceneId!=scene.Id || seen.ActorId!=scene.ViewpointId) continue;
                if (seen.Kind=="arrival" || state.Minute-seen.Minute>10) break;
                if (seen is { Kind:"encounter", State:"enter", Detail:{Length:>0}, SubjectId:{} witness } &&
                    witness!=speaker && seen.Minute<=state.Minute && !CharacterReality.Masked(scene,state,witness) &&
                    CharacterReality.ActorPresent(scene,state,witness) && Attention.Sightline(scene,witness,speaker))
                    return "indirect";
            }
        }
        if (speaker!=scene.ViewpointId) return MediaContinuity.AfterPressure(scene,state,speaker) ? "measured" : null;
        if (scene.World?.Body is {} body && Embodiment.Current(body,scene,state).Fatigue>=body.Endurance)
            return "exhausted";
        if (EmotionalContinuity.FeelingsFor(scene,state).Any()) return "measured";
        // Never let a later reading-specific profile edit reinterpret an old line.
        if (state.Revision!=state.Turns.Count || !ProfileTimeline.Enabled(book,state)) return null;
        var cadence = ProfileTimeline.NarrativeCadence(book,scene,state);
        if (cadence.HasFlag(ProfileCadence.Guarded)) return "indirect";
        return (cadence & ProfileCadence.Pace) switch
        {
            ProfileCadence.Measured => "measured",
            ProfileCadence.Brisk => "brisk",
            _ => null
        };
    }
}
