using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

// This wider scan is exclusively for editors. It never gives a person presence,
// a voice or a memory on the strength of adjacency.
internal sealed partial class DialogueAttribution
{
    internal IEnumerable<DialoguePair> ReviewPairs(ImportedChapter chapter, CancellationToken token = default)
    {
        DialogueTurn? previous = null;
        var beat = false;
        foreach (var paragraph in chapter.Paragraphs)
        {
            token.ThrowIfCancellationRequested();
            var text = paragraph.Text.Trim();
            if (text.Length is < 3 or > 1200 || Blocked(SceneEvidenceIndex.Narration(text, 0, text.Length)))
            {
                previous = null;
                continue;
            }
            if (!HasSpeech(text))
            {
                if (previous != null && !beat && text.Length <= 120 && ActionBeat().IsMatch(text))
                    beat = true;
                else previous = null;
                continue;
            }
            var turns = Read(paragraph.Id, text).ToArray();
            if (turns.Length == 0) previous = null;
            foreach (var (index, current) in turns.Index())
            {
                if (current.Cue == SpeakerCue.Continuation || current.Words.Length is < 1 or > 300 ||
                    index > 0 && SplitLine(turns[index - 1], current) ||
                    !SpeechAttribution.IsQuotedLine(text[current.Start..current.End]) ||
                    index + 1 < turns.Length && (turns[index + 1].Cue == SpeakerCue.Continuation ||
                        SplitLine(current, turns[index + 1])))
                {
                    previous = null;
                    continue;
                }
                if (previous != null && Distance(previous, current) <= 160 &&
                    (beat || !previous.Explicit || !current.Explicit) &&
                    !(previous.Explicit && current.Explicit && previous.Actor == current.Actor))
                    yield return new(chapter.Number, previous, current);
                previous = current;
                beat = false;
            }
        }

        static bool SplitLine(DialogueTurn left, DialogueTurn right) =>
            (left.Words.EndsWith(',') || left.Words.EndsWith('—')) &&
            SplitTag().IsMatch(left.Evidence.Quote[left.End..right.Start]);
    }

    [GeneratedRegex(@"^(?:" + Person + @"|He|She|They|I) (?:nodded|smiled|paused|turned|frowned|shrugged|sighed|glanced|blinked|waited|looked|laughed|hesitated|shook|raised|lowered|folded|lifted|sat|stood|leaned|stepped)\b[^.!?:;\r\n]{0,88}\.$",
        RegexOptions.CultureInvariant, 100)]
    private static partial Regex ActionBeat();

    [GeneratedRegex(@"^\s*[^.!?]{0,70}\b" + SpeechAttribution.SpeechVerb + @"\b[^.!?]{0,70}[,—-]\s*$",
        RegexOptions.CultureInvariant, 100)]
    private static partial Regex SplitTag();
}
