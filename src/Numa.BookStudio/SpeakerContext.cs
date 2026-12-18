using System.Text.RegularExpressions;

namespace Numa.BookStudio;

internal sealed partial class DialogueAttribution
{
    internal IEnumerable<string> ActivePeople(string narration)
    {
        foreach (Match m in ActiveSubject().Matches(narration))
            if (names.Identify(m.Groups["name"].Value) is { } actor) yield return actor;
    }

    [GeneratedRegex(@"(?:^|[.!?]\s+)" + Person + @"\s+(?:looked|nodded|smiled|shrugged|paused|turned|frowned|grinned|raised|glanced|sighed|leaned|sat|stood|stepped|held|shook|lifted|opened|closed|took|put|waited|folded|pulled|pushed|picked|reached|faced|watched|handed|touched|set|slid|laid|walked|blinked|hesitated|lowered)\b",
        RegexOptions.CultureInvariant, 100)]
    private static partial Regex ActiveSubject();
}

internal sealed partial class SpeakerAdvisor
{
    private sealed record Witness(string Actor, int Index, string Paragraph, bool Speaking);
    private sealed record Habit(string? Actor, int Count, string Paragraph);
    private readonly Queue<Witness> nearby = [];
    private readonly Queue<Witness> sequence = [];
    private readonly Dictionary<(string, string), (int Count, string Paragraph)> partners = [];
    private readonly Dictionary<string, Habit> phrases = [];
    private readonly Dictionary<int, DialoguePair> anchors = [];
    private readonly Dictionary<(string, LineForm), (int Count, string Paragraph)> forms = [];
    private readonly Queue<(int Index, string Location, string Actor, string Paragraph)> places = [];
    private int next;

    private static bool CrossesBoundary(DialoguePair pair)
    {
        var left = pair.Opening;
        var right = pair.Reply;
        var a = left.Evidence.Quote;
        // A blinded evaluation may supply only one quotation from this paragraph.
        if (left.Evidence == right.Evidence && left.End <= right.Start)
            return DialoguePatterns.Reset(a[left.End..right.Start]);
        return DialoguePatterns.Reset(a[left.End..]) || DialoguePatterns.Reset(right.Evidence.Quote[..right.Start]);
    }

    // Visit each preceding paragraph once, in source order. Neither a proposed
    // name nor an unselected answer ever becomes a training observation.
    internal SpeakerSignals Context(DialoguePair pair, ILookup<string, AdaptedScene> scenes, CancellationToken token)
    {
        var index = indices[pair.Opening.Evidence.ParagraphId];
        if (index < next) throw new InvalidOperationException("Speaker review must follow manuscript order.");
        while (next < index)
        {
            token.ThrowIfCancellationRequested();
            Observe(next++, scenes);
        }
        var signals = Local(pair);
        while (nearby.TryPeek(out var old) && old.Index < index - DialogueAttribution.Lookback) nearby.Dequeue();
        while (places.TryPeek(out var place) && place.Index < index - 3) places.Dequeue();
        var recent = nearby.Reverse().DistinctBy(w => w.Actor).Take(7).ToList();
        if (recent.Count <= 6)
            foreach (var witness in recent)
                Both(witness.Actor, witness.Speaking ? SpeakerSignal.EarlierSpeech : SpeakerSignal.Nearby, witness.Paragraph, witness.Speaking
                    ? "This person spoke nearby." : "This person was active nearby.");
        if (places.Count > 0 && places.Select(p => p.Location).Distinct().Take(2).Count() == 1)
            foreach (var scene in places.Reverse().DistinctBy(p => p.Actor).Take(6))
                Both(scene.Actor, SpeakerSignal.Scene, scene.Paragraph, $"The cited scene places this person at {scene.Location}.");
        var consecutive = indices[pair.Reply.Evidence.ParagraphId] == index + 1 &&
            pair.Reply.Start == 0 && pair.Reply.End == pair.Reply.Evidence.Quote.Length;
        if (consecutive && verified.TryGetValue(Position(pair.Opening), out var confirmed) &&
            sequence.LastOrDefault() is { } prior && prior.Index == index - 1 && prior.Actor != confirmed &&
            recent.All(w => w.Actor == prior.Actor || w.Actor == confirmed))
        {
            signals.Reply.Add(prior.Actor, SpeakerSignal.Order, prior.Paragraph,
                "This person spoke just before the confirmed opening line.");
        }
        else if (consecutive && recent.Count == 2 && sequence.ToArray() is [var first, var last] &&
            first.Actor != last.Actor && last.Index == index - 1)
        {
            signals.Opening.Add(first.Actor, SpeakerSignal.Order, first.Paragraph, "This person spoke first in the preceding exchange.");
            signals.Reply.Add(last.Actor, SpeakerSignal.Order, last.Paragraph, "This person spoke second in the preceding exchange.");
        }
        if (consecutive) FollowTurns(pair, signals, index);
        Reinforce(signals.Opening, signals.Reply);
        Reinforce(signals.Reply, signals.Opening);
        return signals;

        void Both(string actor, SpeakerSignal kind, string paragraph, string reason)
        {
            signals.Opening.Add(actor, kind, paragraph, reason);
            signals.Reply.Add(actor, kind, paragraph, reason);
        }
    }

    private static bool Whole(DialogueTurn turn) => turn.Start == 0 && turn.End == turn.Evidence.Quote.Length &&
        Numa.Core.SpeechAttribution.IsQuotedLine(turn.Evidence.Quote);

    // At most four bare turns after a human-confirmed exchange. Read from
    // the original anchor each time. A proposed turn never extends the range.
    private void FollowTurns(DialoguePair pair, SpeakerSignals signals, int index)
    {
        if (!Whole(pair.Opening) || !Whole(pair.Reply) ||
            !DialoguePatterns.Response(DialoguePatterns.Form(pair.Opening.Words), DialoguePatterns.Form(pair.Reply.Words)))
            return;
        for (var gap = 1; gap <= 3; gap++)
        {
            if (!anchors.TryGetValue(index - gap, out var anchor)) continue;
            for (var j = index - gap + 1; j <= index + 1; j++)
            {
                var paragraph = chapter.Paragraphs[j];
                var text = paragraph.Text.Trim();
                if (text.Length is < 3 or > 302 || !Numa.Core.SpeechAttribution.IsQuotedLine(text) ||
                    verified.ContainsKey((paragraph.Id, 0)) || dialogue.Listeners(text[1..^1]).Any() ||
                    DialoguePatterns.Form(text[1..^1]) == LineForm.Interruption) return;
            }
            var opening = gap % 2 == 1 ? anchor.Opening : anchor.Reply;
            var reply = gap % 2 == 1 ? anchor.Reply : anchor.Opening;
            signals.Opening.Add(opening.Actor!, SpeakerSignal.Turn, opening.Evidence.ParagraphId,
                "The voices could still be alternating from this confirmed exchange.");
            signals.Reply.Add(reply.Actor!, SpeakerSignal.Turn, reply.Evidence.ParagraphId,
                "The response fits the order of the last confirmed exchange.");
            return;
        }
    }

    private void Reinforce(SpeakerLine own, SpeakerLine other)
    {
        // A familiar partner or phrase can distinguish locally plausible
        // candidates. Neither can bring an absent character into the room.
        var present = own.Evidence.Select(e => e.Actor).Distinct().ToArray();
        if (present.Length == 0) return;
        var counterpart = other.Evidence.Where(Direct).Select(e => e.Actor).Distinct().ToArray();
        if (counterpart is [var known])
            foreach (var actor in present)
                if (partners.GetValueOrDefault(PairKey(actor, known)) is { Count: >= 2 } pair)
                    own.Add(actor, SpeakerSignal.Partner, pair.Paragraph, "These people exchanged several earlier lines.");
        foreach (var phrase in Phrases(own.Turn.Words))
            if (phrases.GetValueOrDefault(phrase) is { Actor: { } actor, Count: >= 2 } habit && present.Contains(actor))
                own.Add(actor, SpeakerSignal.Phrase, habit.Paragraph, $"Only this speaker used “{phrase}” repeatedly earlier in this chapter.");
        var form = DialoguePatterns.Form(own.Turn.Words);
        if (form is LineForm.Statement or LineForm.Interruption || present.Length < 2) return;
        var prior = present.Select(id => (Id: id, Uses: forms.GetValueOrDefault((id, form))))
            .OrderByDescending(entry => entry.Uses.Count).Take(2).ToArray();
        if (prior[0].Uses.Count >= 3 && prior[1].Uses.Count == 0)
            own.Add(prior[0].Id, SpeakerSignal.Style, prior[0].Uses.Paragraph,
                "This person used this kind of line at least three times earlier in the chapter.");
    }

    private void Observe(int index, ILookup<string, AdaptedScene> scenes)
    {
        var p = chapter.Paragraphs[index];
        var text = p.Text.Trim();
        if (text.Length is < 2 or > 1200) { Reset(); return; }
        var narration = SceneEvidenceIndex.Narration(text, 0, text.Length);
        if (dialogue.Blocked(narration) || DialoguePatterns.Reset(narration)) { Reset(); return; }
        foreach (var scene in scenes[p.Id])
        {
            if (scene.Chapter != chapter.Number || scene.Viewpoint == FullBookCompiler.BaselineId ||
                scene.ReviewFindings.Count != 0 || string.IsNullOrWhiteSpace(scene.Location) ||
                !Exact(scene.Evidence[0]) || !scene.Passage.Contains(scene.Evidence[0].Quote, StringComparison.Ordinal)) continue;
            if (people.Resolved(chapter.Number, scene.Viewpoint))
                places.Enqueue((index, scene.Location, scene.Viewpoint, p.Id));
            foreach (var participant in scene.Participants.Where(c => c.CanConverse && scene.Present.Contains(c.PersonId)))
                if (people.Resolved(chapter.Number, participant.PersonId) && participant.Evidence.Any(Exact))
                    places.Enqueue((index, scene.Location, participant.PersonId, p.Id));
        }
        foreach (var actor in dialogue.ActivePeople(narration.TrimStart()).Distinct().Take(7))
            if (people.Resolved(chapter.Number, actor)) nearby.Enqueue(new(actor, index, p.Id, false));
        if (dialogue.Read(p.Id, text).ToArray() is not [var line] || NotDialogue(line) ||
            (line.Explicit ? line.Actor : verified.GetValueOrDefault(Position(line))) is not { } speaker ||
            !people.Resolved(chapter.Number, speaker))
        {
            sequence.Clear();
            return;
        }
        var witness = new Witness(speaker, index, p.Id, true);
        nearby.Enqueue(witness);
        var form = (speaker, DialoguePatterns.Form(line.Words));
        forms[form] = (forms.GetValueOrDefault(form).Count + 1, p.Id);
        if (sequence.LastOrDefault() is { } prior && prior.Actor != speaker)
        {
            var key = PairKey(prior.Actor, speaker);
            partners[key] = (partners.GetValueOrDefault(key).Count + 1, p.Id);
        }
        sequence.Enqueue(witness);
        if (sequence.Count > 2) sequence.Dequeue();
        foreach (var phrase in Phrases(line.Words))
        {
            if (phrases.TryGetValue(phrase, out var previous))
                phrases[phrase] = new(previous.Actor == speaker ? speaker : null, previous.Count + 1, p.Id);
            else if (phrases.Count < 4096) phrases[phrase] = new(speaker, 1, p.Id);
        }

        bool Exact(StudioEvidence cue)
        {
            if (cue.ParagraphId != p.Id || cue.Quote.Length < 3) return false;
            var at = text.IndexOf(cue.Quote, StringComparison.Ordinal);
            return at >= 0 && text.IndexOf(cue.Quote, at + 1, StringComparison.Ordinal) < 0;
        }
        void Reset() { nearby.Clear(); sequence.Clear(); places.Clear(); }
    }

    private static (string, string) PairKey(string a, string b) => string.CompareOrdinal(a, b) < 0 ? (a, b) : (b, a);

    private static IEnumerable<string> Phrases(string words)
    {
        var parts = StudioSource.Key(words).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var seen = new HashSet<string>();
        for (var i = 0; i + 2 < Math.Min(parts.Length, 36); i++)
        {
            var key = string.Join(' ', parts, i, 3);
            if (key.Length is >= 14 and <= 60 && seen.Add(key)) yield return key;
        }
    }
}
