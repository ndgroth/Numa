using System.Text.RegularExpressions;

namespace Numa.BookStudio;

internal enum SpeakerSignal
{
    Named, Confirmed, Address, Action, After, PriorAction, Alternation, Nearby, Order, Scene, Partner, Phrase,
    Introduction, Tag, Subject, Turn, Style, EarlierSpeech
}

internal sealed record SpeakerEvidence(string Actor, SpeakerSignal Signal, string Paragraph, string Reason);

internal sealed class SpeakerLine(DialogueTurn turn)
{
    internal DialogueTurn Turn { get; } = turn;
    internal List<SpeakerEvidence> Evidence { get; } = [];
    internal void Add(string actor, SpeakerSignal signal, string paragraph, string reason)
    {
        if (!Evidence.Any(e => e.Actor == actor && e.Signal == signal))
            Evidence.Add(new(actor, signal, paragraph, reason));
    }
}

internal sealed record SpeakerSignals(SpeakerLine Opening, SpeakerLine Reply);

internal sealed partial class DialogueAttribution
{
    // Both ends can contain a form of address. A name in a quotation is
    // evidence about the person addressed, never the person speaking it.
    internal IEnumerable<string> Listeners(string words)
    {
        foreach (Match m in AddressAtEdge().Matches(words))
            if (names.Identify(m.Groups["name"].Value) is { } id) yield return id;
    }

    internal string? BeatActor(string text)
    {
        if (text.Length is < 3 or > 120 || Blocked(text)) return null;
        var m = ActionBeat().Match(text);
        if (!m.Success || !m.Groups["name"].Success || OtherSubject().IsMatch(text[m.Groups["name"].Length..]))
            return null;
        return names.Identify(m.Groups["name"].Value);
    }

    [GeneratedRegex(@"^(?:" + Person + @")(?=,\s+)|,\s+" + Person + @"[?!.…]*$", RegexOptions.CultureInvariant, 100)]
    private static partial Regex AddressAtEdge();
}

// Hints are deliberately separate from DialoguePair. They may change as an
// editor works through the book, while a saved source fingerprint must not.
internal sealed partial class SpeakerAdvisor
{
    private readonly ImportedChapter chapter;
    private readonly ParticipationImport people;
    private readonly DialogueAttribution dialogue;
    private readonly Dictionary<string, int> indices;
    private readonly Dictionary<(string Paragraph, int Offset), string> verified = [];

    internal SpeakerAdvisor(ImportedChapter chapter, ParticipationImport people, IEnumerable<DialoguePair> confirmed)
    {
        this.chapter = chapter;
        this.people = people;
        dialogue = new(people.Speakers.At(chapter.Number));
        indices = chapter.Paragraphs.Index().ToDictionary(p => p.Item.Id, p => p.Index);
        foreach (var pair in confirmed.Where(c => c.Chapter == chapter.Number))
        {
            verified[Position(pair.Opening)] = pair.Opening.Actor!;
            verified[Position(pair.Reply)] = pair.Reply.Actor!;
            var last = indices[pair.Reply.Evidence.ParagraphId];
            if (indices[pair.Opening.Evidence.ParagraphId] == last - 1 &&
                Whole(pair.Opening) && Whole(pair.Reply))
                anchors[last] = pair;
        }
    }

    private static (string, int) Position(DialogueTurn turn) => (turn.Evidence.ParagraphId, turn.Start);

    private IReadOnlyList<SourceParagraph> Before(DialogueTurn turn)
    {
        var end = indices[turn.Evidence.ParagraphId];
        if (end == 0) return [];
        var paragraph = chapter.Paragraphs[end - 1];
        if (paragraph.Text.Length is < 2 or > 1200) return [];
        var narrative = SceneEvidenceIndex.Narration(paragraph.Text, 0, paragraph.Text.Length);
        return dialogue.Blocked(narrative) || DialoguePatterns.Reset(narrative) ? [] : [paragraph];
    }

    internal SpeakerSignals Local(DialoguePair pair)
    {
        var signals = new SpeakerSignals(new(pair.Opening), new(pair.Reply));
        Collect(signals.Opening, signals.Reply);
        Collect(signals.Reply, signals.Opening);
        return signals;

        void Collect(SpeakerLine own, SpeakerLine other)
        {
            var turn = own.Turn;
            var paragraph = turn.Evidence.ParagraphId;
            if (turn.Explicit) own.Add(turn.Actor!, SpeakerSignal.Named, paragraph, turn.Explanation);
            else if (verified.TryGetValue(Position(turn), out var known))
                own.Add(known, SpeakerSignal.Confirmed, paragraph, "An editor confirmed this exact line in a neighboring exchange.");
            else
            {
                foreach (var clue in dialogue.Grammar(turn, Before(turn)))
                {
                    if (!people.Resolved(chapter.Number, clue.Actor)) continue;
                    var kind = clue.Kind switch
                    {
                        "intro" => SpeakerSignal.Introduction,
                        "tag" => SpeakerSignal.Tag,
                        _ => SpeakerSignal.Subject
                    };
                    own.Add(clue.Actor, kind, clue.Paragraph, clue.Reason);
                }
                if (turn.Actor is { } id && people.Resolved(chapter.Number, id))
                {
                    if (turn.Cue is SpeakerCue.Pronoun or SpeakerCue.Action)
                        own.Add(id, SpeakerSignal.Action, paragraph, turn.Explanation);
                    if (turn.Cue == SpeakerCue.Alternation)
                        own.Add(id, SpeakerSignal.Alternation, paragraph, turn.Explanation);
                }
                var index = indices[paragraph];
                if (turn.Start == 0 && index > 0)
                {
                    var previous = chapter.Paragraphs[index - 1];
                    if (dialogue.BeatActor(previous.Text.Trim()) is { } before && people.Resolved(chapter.Number, before))
                        own.Add(before, SpeakerSignal.PriorAction, previous.Id, "This person acts just before the line.");
                }
                var tail = turn.Evidence.Quote[turn.End..].Trim();
                if (dialogue.BeatActor(tail) is { } after && people.Resolved(chapter.Number, after))
                    own.Add(after, SpeakerSignal.After, paragraph, "This person acts immediately after the quotation in the same paragraph.");
            }
            foreach (var listener in dialogue.Listeners(turn.Words))
                if (people.Resolved(chapter.Number, listener))
                    other.Add(listener, SpeakerSignal.Address, paragraph, "The other line addresses this person by name.");
        }
    }
}
