using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

internal sealed record DialoguePair(int Chapter, DialogueTurn Opening, DialogueTurn Reply)
{
    internal bool Explicit => Opening.Explicit && Reply.Explicit;
}

internal sealed partial class DialogueAttribution
{
    internal const int Lookback = 6;

    // Presence requires an uninterrupted series of explicit local turns ending in the
    // viewpoint's own speech or a visible response. An inferred speaker cannot bridge it.
    internal IEnumerable<DialogueTurn> Ongoing(AdaptedScene scene, IReadOnlyList<ParticipationPassage> parts)
    {
        if (parts.Count < 2 || parts[^1] is not { FocusStart: 0 } focus || Blocked(focus.Narrative) ||
            !scene.Passage.Contains(scene.Evidence[0].Quote, StringComparison.Ordinal)) yield break;
        var reaction = Reaction().Match(focus.Text.Trim());
        // A visible reaction can share a sentence with an action by one
        // of the two speakers. A mentioned stranger cannot extend the exchange.
        if (!reaction.Success && Simultaneous().Match(focus.Narrative.Trim()) is { Success:true } joined &&
            names.Identify(joined.Groups["name"].Value) is { } participant && participant != scene.Viewpoint &&
            parts.SkipLast(1).TakeLast(2).Any(p => ExplicitTurn(p)?.Actor == participant))
            reaction = Reaction().Match(joined.Groups["reaction"].Value+".");
        if (!(reaction.Success && names.Identify(reaction.Groups["name"].Value) == scene.Viewpoint) &&
            ExplicitTurn(focus)?.Actor != scene.Viewpoint)
        {
            // A third person can witness both participants. Only attribute
            // the two uninterrupted, explicitly tagged turns immediately
            // preceding an observation that names those same two people.
            if (parts.Count<3 || VisualObserver().Match(focus.Narrative.Trim()) is not { Success:true } observer ||
                names.Identify(observer.Groups["name"].Value)!=scene.Viewpoint ||
                ExplicitTurn(parts[^2]) is not { Actor:{} second } reply ||
                ExplicitTurn(parts[^3]) is not { Actor:{} first } opening ||
                first==second || first==scene.Viewpoint || second==scene.Viewpoint) yield break;
            var seen=Participants().Matches(focus.Narrative).Select(m=>names.Identify(m.Value))
                .OfType<string>().Where(id=>id!=scene.Viewpoint).ToHashSet(StringComparer.Ordinal);
            if (!seen.SetEquals([first,second])) yield break;
            yield return reply;
            yield return opening;
            yield break;
        }
        var others = new HashSet<string>();
        for (var i = parts.Count - 2; i >= 0; i--)
        {
            if (ExplicitTurn(parts[i]) is not { Actor: { } actor } turn) yield break;
            if (actor == scene.Viewpoint) continue;
            if (others.Add(actor) && others.Count > 2) yield break;
            yield return turn;
        }
    }

    [GeneratedRegex(@"^" + Person + @" (?:saw|sees|watched|watches|noticed|notices)\b[^.!?]{1,230}[.!]$",RegexOptions.CultureInvariant,100)]
    private static partial Regex VisualObserver();
    [GeneratedRegex(@"\b"+Person+@"\b",RegexOptions.CultureInvariant,100)]
    private static partial Regex Participants();

    private DialogueTurn? ExplicitTurn(ParticipationPassage part)
    {
        var text = part.Text.Trim();
        if (text.Length is < 3 or > 400 || Blocked(part.Narrative) ||
            Read(part.ParagraphId, text).ToArray() is not [{ Explicit: true } turn]) return null;
        if (turn.Cue == SpeakerCue.Label) return turn;
        var before = text[..turn.Start].Trim();
        var after = text[turn.End..].Trim();
        if (before.Length != 0 && after.Length != 0) return null;
        return ShortTag().IsMatch(before.Length == 0 ? after : before) ? turn : null;
    }

    [GeneratedRegex(@"^" + Person + @" (?:nodded|shook (?:his|her|their) head|looked up|listened|said nothing|fell silent|held up (?:his|her|their) hand|waited for (?:the|an) answer|laughed|smiled|frowned|shrugged)(?: in (?:reply|response))?[.!]$", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Reaction();
    [GeneratedRegex(@"^(?<reaction>[^.!?]{2,130}) (?:as|while) " + Person + @" [^.!?]+[.!]$",RegexOptions.CultureInvariant,100)]
    private static partial Regex Simultaneous();
    [GeneratedRegex(@"^(?:" + Person + @"\s+" + Verb + "|" + Verb + @"\s+" + Person + @")[.,:!?]?$", RegexOptions.CultureInvariant, 100)]
    private static partial Regex ShortTag();

    // Keep a rolling pair, never a global last speaker. A change of chapter, an unresolved
    // speech tag or a paragraph of prose ends the exchange. Inference is for review only.
    internal IEnumerable<DialoguePair> Pairs(ImportedChapter chapter, CancellationToken token = default)
    {
        DialogueTurn? previous = null;
        var active = new HashSet<string>();
        var inferred = 0;
        foreach (var paragraph in chapter.Paragraphs)
        {
            token.ThrowIfCancellationRequested();
            var text = paragraph.Text.Trim();
            if (text.Length is < 3 or > 1200 || !HasSpeech(text) ||
                Blocked(SceneEvidenceIndex.Narration(text, 0, text.Length)))
            {
                Reset();
                continue;
            }
            var turns = Read(paragraph.Id, text).ToArray();
            if (turns.Length == 0) Reset();
            for (var i = 0; i < turns.Length; i++)
            {
                var next = turns[i];
                // Preserve both sides of an interrupted sentence in the review. The tag and
                // punctuation stay in the source citation, outside the two spoken fragments.
                if (i + 1 < turns.Length && turns[i + 1] is { Cue: SpeakerCue.Continuation } rest)
                {
                    next = next with { Words = next.Words + " " + rest.Words, End = rest.End,
                        Cue = SpeakerCue.Continuation };
                    i++;
                }
                if (previous != null && Distance(previous, next) > 160) Reset();
                var current = next;
                if (current.Actor == null && previous is { Explicit: true } && Bare(current))
                {
                    if (Addressed(previous.Words, out var listener))
                    {
                        if (listener != null && listener != previous.Actor)
                            current = current with { Actor = listener, Cue = SpeakerCue.Address };
                    }
                    else if (active.Count == 2 && inferred == 0 && active.Contains(previous.Actor!))
                        current = current with { Actor = active.Single(p => p != previous.Actor), Cue = SpeakerCue.Alternation };
                }
                else if (current.Actor == null && previous?.Cue == SpeakerCue.Alternation &&
                    inferred < 2 && active.Count == 2 && Bare(current))
                    current = current with { Actor = active.Single(p => p != previous.Actor), Cue = SpeakerCue.Alternation };
                if (current.Actor == null || current.Words.Length is < 1 or > 300)
                {
                    Reset();
                    continue;
                }
                if (current.Explicit) active.Add(current.Actor);
                else if (current.Cue != SpeakerCue.Alternation) active.Clear();
                inferred = current.Explicit ? 0 : inferred + 1;
                if (previous != null && previous.Actor != current.Actor)
                    yield return new(chapter.Number, previous, current);
                previous = current;
            }
        }

        void Reset()
        {
            previous = null;
            active.Clear();
            inferred = 0;
        }
    }

    private bool Addressed(string words, out string? listener)
    {
        listener = null;
        if (!words.EndsWith('?')) return false;
        var match = Vocative().Match(words);
        if (!match.Success) return false;
        listener = names.Identify(match.Groups["name"].Value);
        return true;
    }

    private static bool Bare(DialogueTurn turn) => turn.Start == 0 && turn.End == turn.Evidence.Quote.Length &&
        SpeechAttribution.IsQuotedLine(turn.Evidence.Quote);
    private static int Distance(DialogueTurn left, DialogueTurn right) =>
        left.Evidence.ParagraphId == right.Evidence.ParagraphId ? right.Start - left.End :
        left.Evidence.Quote.Length - left.End + right.Start;
    private static bool HasSpeech(string text) => text.AsSpan().IndexOfAny("“‘\"'«:„「『") >= 0;
    internal bool Blocked(string narrative) => SceneEvidenceIndex.BreaksScene(narrative) ||
        ParticipationImport.Nonlocal(narrative) || ParticipationImport.Absent(narrative, names).Any() ||
        ParticipationImport.SpeechBarrier().IsMatch(narrative) ||
        Departure().IsMatch(narrative);

    [GeneratedRegex(@"^(?:" + Person + @"),\s+|,\s+" + Person + @"\?$", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Vocative();
    [GeneratedRegex(@"\b(?:left the (?:room|building|table|house)|walked away|stepped outside|went home|hung up|ended the call|fell asleep|went upstairs|went downstairs|disappeared|out of earshot)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 100)]
    private static partial Regex Departure();
}
