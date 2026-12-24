using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class CharacterDialogue
{
    private static bool SeesSignal(Scene scene, string speaker, string listener) =>
        WorldRules.CanSense(scene, listener, "sight") && Attention.Sightline(scene, speaker, listener);

    internal static bool IsAudibleSignal(string expression) => AudibleSignal().IsMatch(expression);

    internal static bool SignalReaches(Scene scene, Reading state, string speaker, string listener, string expression) =>
        IsAudibleSignal(expression) ? Attention.SoundReaches(scene, state, speaker, listener) : SeesSignal(scene, speaker, listener);

    private static string? VisibleResponse(Scene scene, Reading state, string target, string? expression) =>
        expression != null && SignalReaches(scene, state, target, scene.ViewpointId, expression) ? expression : null;

    internal static void CheckDelivery(Scene scene, Reading state, string target, string words, DialogueMode mode)
    {
        if (mode.Signal)
        {
            if (!SignalReaches(scene, state, scene.ViewpointId, target, words))
                throw new InvalidOperationException(mode.AudibleOnly ? "This person can receive a sound here. Describe an audible signal." :
                    "That signal cannot reach this person here.");
            return;
        }
        if (!Attention.SoundReaches(scene, state, scene.ViewpointId, target, mode.Delivery))
            throw new InvalidOperationException("This person cannot hear those words at that volume.");
    }

    private static InvalidOperationException NoSpokenMode(IReadOnlyList<DialogueMode> modes) => new(modes.Count > 0
        ? modes[0].AudibleOnly ? "Speech is unavailable here. You can try an audible signal."
            : "No shared speech is available here. You can choose a gesture or signal."
        : "That character is unavailable for conversation here.");

    [GeneratedRegex(@"^(?:bark(?:s|ed)?|growl(?:s|ed)?|chirp(?:s|ed)?|whistle(?:s|d)?|knock(?:s|ed)?|clap(?:s|ped)?|whimper(?:s|ed)?|bleep(?:s|ed)?|hiss(?:es|ed)?|siffle|siffla|aboya|aboie|miaula|miaule)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AudibleSignal();
}
