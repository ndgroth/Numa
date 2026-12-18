using System.Text.RegularExpressions;

namespace Numa.BookStudio;

internal enum LineForm { Statement, YesNoQuestion, DetailQuestion, Request, Refusal, Agreement, Reason, Interruption }

internal static partial class DialoguePatterns
{
    internal static LineForm Form(string words)
    {
        var text = words.Trim();
        if (text.EndsWith('—') || text.EndsWith("--", StringComparison.Ordinal)) return LineForm.Interruption;
        if (text.TrimEnd('!', '…').EndsWith('?'))
            return Detail().IsMatch(text) ? LineForm.DetailQuestion : LineForm.YesNoQuestion;
        if (Refusal().IsMatch(text)) return LineForm.Refusal;
        if (Agreement().IsMatch(text)) return LineForm.Agreement;
        if (Reason().IsMatch(text)) return LineForm.Reason;
        if (Request().IsMatch(text)) return LineForm.Request;
        return LineForm.Statement;
    }

    internal static bool Response(LineForm opening, LineForm answer) => (opening, answer) switch
    {
        (LineForm.Request or LineForm.YesNoQuestion, LineForm.Agreement or LineForm.Refusal) => true,
        (LineForm.DetailQuestion, LineForm.Reason) => true,
        _ => false
    };

    // Test only the unquoted narration. A character can say "Later that day"
    // without transporting the scene or resetting the conversation.
    internal static bool Reset(string narrative) => ResetCue().IsMatch(narrative);

    private const RegexOptions English = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
    [GeneratedRegex(@"^(?:who|whom|whose|what|when|where|why|which|how)\b", English, 100)]
    private static partial Regex Detail();
    [GeneratedRegex(@"^(?:no|never|not now|absolutely not|i (?:refuse|can['’]t|cannot|won['’]t|don['’]t))\b", English, 100)]
    private static partial Regex Refusal();
    [GeneratedRegex(@"^(?:yes|yeah|certainly|absolutely|okay|all right|of course|agreed|i agree|i will|i can)\b", English, 100)]
    private static partial Regex Agreement();
    [GeneratedRegex(@"^(?:because|since|that['’]s why|the reason)\b", English, 100)]
    private static partial Regex Reason();
    [GeneratedRegex(@"^(?:please|tell me|let me|let us|show me|give me|help me|wait|stop|listen)\b", English, 100)]
    private static partial Regex Request();
    [GeneratedRegex(@"(?:^|[.!?]\s+)\s*(?:after (?:a|an|several|two|three|\d+) (?:hours?|days?|weeks?|months?)\b|by (?:dawn|dusk|morning|nightfall)\b|the following (?:afternoon|evening)\b|the next afternoon\b|later (?:on|in the (?:day|afternoon|evening))\b|(?:a|the|another|a different|an unfamiliar|a new) (?:new |different |unfamiliar )?voice (?:joined|interrupted|answered|spoke|broke in)\b|(?:[-*_=]\s*){3,}$)|\b(?:the call (?:ended|dropped)|the line went dead|left them alone|changed rooms|crossed into (?:another|the next) room)\b", English, 100)]
    private static partial Regex ResetCue();
}
