using Numa.Core;

namespace Numa.BookStudio;

internal static class StudioSpeech
{
    internal const string Instructions = """
        If the scene has direct speech, add one optional scene-level array
        "speech":[{"characterId":"supplied speaker ID","quote":"“Exact words as printed.”"}].
        Include the surrounding quotation marks, verbatim from passage or from a choice's immediate outcome.
        Use only the viewpoint ID or an identifiable present person's ID. Omit uncertain speakers, thoughts,
        quoted objects, writing, repetitions and any voice whose identification would disclose a secret.
        """;

    internal static List<SpokenQuote> Read(System.Text.Json.JsonElement? labels) => SpokenQuote.Read(labels);

    // Re-anchor after edits. Never assign a repeated line to an arbitrary occurrence
    // or to a different character than the one identified by the edited narration.
    internal static List<SpokenSpan> Bind(AdaptedScene scene, string text, IReadOnlyDictionary<string, CastProfile> cast)
    {
        if (scene.Speech is not { Count: > 0 and <= 32 } || scene.Viewpoint == FullBookCompiler.BaselineId) return [];
        var speakers = scene.Present.Append(scene.Viewpoint).Distinct().Where(cast.ContainsKey)
            .Select(id => new SpeakerCandidate(id, cast[id].Name, cast[id].Aliases)).ToArray();
        return SpokenQuote.Bind(text,speakers,scene.Speech.Where(hint => hint is not null &&
            !string.IsNullOrEmpty(hint.Quote) && scene.Choices.Select(c => c.Outcome).Append(scene.Passage)
                .Count(p => p.Contains(hint.Quote, StringComparison.Ordinal)) == 1));
    }
}
