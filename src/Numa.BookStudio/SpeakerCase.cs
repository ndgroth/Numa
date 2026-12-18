namespace Numa.BookStudio;

// Keep the names, passages and even the manuscript paragraph identifiers on
// the server. Only the closed vocabulary in Input is sent for a second opinion.
internal sealed record SpeakerCase(SpeakerInput Input, SpeakerEvidence[] Sources)
{
    internal string Fingerprint(SpeakerQuestion row, string revision) =>
        ManuscriptCast.Hash(new { revision, row.Key, Input, Sources });

    internal SpeakerAdvice? Explain(SpeakerDecision result)
    {
        if (result is (0, 0, 0, 0)) return null;
        var first = Sources[result.FirstClue - 1];
        var second = Sources[result.SecondClue - 1];
        return new(SpeakerStrength.Possible, "AI second opinion. Check both citations before confirming.",
            first.Actor, second.Actor, [first, second]);
    }
}

internal sealed partial class SpeakerAdvisor
{
    private SpeakerCase? PrepareCase(DialoguePair pair, SpeakerSignals signals, string? first, string? second)
    {
        if (first != null && second != null) return null;
        var opening = DialoguePatterns.Form(pair.Opening.Words);
        var reply = DialoguePatterns.Form(pair.Reply.Words);
        if (opening == LineForm.Interruption || reply == LineForm.Interruption) return null;
        var at = indices[pair.Opening.Evidence.ParagraphId];
        var both = signals.Opening.Evidence.Intersect(signals.Reply.Evidence).ToHashSet();
        var actors = new List<string>();
        var sources = new List<SpeakerEvidence>();
        var features = new List<SpeakerFeature>();
        foreach (var line in new[] { signals.Opening, signals.Reply })
        {
            var isFirst = line == signals.Opening;
            foreach (var clue in line.Evidence)
            {
                var distance = Math.Max(0, at - indices[clue.Paragraph]);
                // Room membership, historical partners and aggregate style
                // alone do not give an actor a speaking turn.
                if (clue.Signal is SpeakerSignal.Scene or SpeakerSignal.Partner or SpeakerSignal.Style ||
                    distance > DialogueAttribution.Lookback ||
                    clue.Signal == SpeakerSignal.Nearby && distance > 2 ||
                    clue.Signal == SpeakerSignal.EarlierSpeech && distance > 4) continue;
                var shared = both.Contains(clue);
                if (shared && !isFirst) continue;
                if (!actors.Contains(clue.Actor))
                {
                    if (actors.Count == 6 || actors.Any(id => !people.DistinctPeople(chapter.Number, id, clue.Actor)))
                        return null;
                    actors.Add(clue.Actor);
                }
                if (features.Count == 24) return null;
                sources.Add(clue);
                features.Add(new(features.Count + 1, actors.IndexOf(clue.Actor) + 1,
                    shared ? "either" : isFirst ? "opening" : "reply", clue.Signal.ToString(), distance));
            }
        }
        if (actors.Count < 2 || features.All(c => c.Side == "either") &&
            !features.Any(c => c.Kind == nameof(SpeakerSignal.EarlierSpeech))) return null;
        int? Slot(string? id) => id == null ? null : actors.IndexOf(id) + 1;
        var left = Slot(first);
        var right = Slot(second);
        if (left == 0 || right == 0 ||
            !features.Any(x => x.Side != "reply" && (left == null || x.Person == left) &&
                features.Any(y => x.Person != y.Person && y.Side != "opening" && (right == null || y.Person == right))))
            return null;
        return new(new(opening.ToString(), reply.ToString(), left, right, [.. features]), [.. sources]);
    }
}
