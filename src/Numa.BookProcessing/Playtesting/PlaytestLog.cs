using System.Text;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal static class PlaytestLog
{
    // Export only the fields the tester needs to retrace a route. A typed
    // action's generated title can repeat the request, so omit that too.
    internal static byte[] Write(PublishedBook edition, string clock, int revision, IReadOnlyList<PlaytestTurn> turns)
    {
        var log = new StringBuilder()
            .AppendLine($"Numa playtest · {Line(edition.Book.Title)} · {Line(edition.Book.Edition)}")
            .AppendLine($"Edition digest · {Line(edition.Digest)}")
            .AppendLine($"Story time · {Line(clock)}")
            .AppendLine($"Completed turns · {revision}")
            .AppendLine($"Recent turns with saved context · {turns.Count}")
            .AppendLine("Typed action titles are omitted. Only saved suggestions are included.");
        foreach (var turn in turns)
        {
            log.AppendLine()
                .AppendLine($"Turn {turn.Number} · {Line(turn.Chapter)} · {turn.Duration}")
                .AppendLine(turn.Typed ? "Typed action" : Line(turn.Title))
                .AppendLine("  From · " + Position(turn.Origin));
            if (turn.Origin != turn.Destination)
                log.AppendLine("  To · " + Position(turn.Destination));
            foreach (var option in turn.OtherSuggestions)
                log.AppendLine($"  Also offered · {Line(option)}");
        }
        return Encoding.UTF8.GetBytes(log.ToString());
    }

    private static string Position(PlaytestPosition value) => Line(value.Scene) + " · " + Line(value.Chapter) +
        (value.Viewpoint is { Length: > 0 } name ? " · " + Line(name) : "");

    private static string Line(string value)
    {
        var text = new StringBuilder();
        foreach (var symbol in value.EnumerateRunes())
        {
            if (text.Length >= 240) return text.Append('…').ToString();
            if (Rune.IsWhiteSpace(symbol) || Rune.IsControl(symbol))
            {
                if (text.Length > 0 && text[^1] != ' ') text.Append(' ');
            }
            else text.Append(symbol.ToString());
        }
        return text.ToString().TrimEnd();
    }
}
