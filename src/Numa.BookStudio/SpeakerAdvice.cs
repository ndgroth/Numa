using System.Text.RegularExpressions;

namespace Numa.BookStudio;

internal enum SpeakerStrength { Manual, Conflict, Possible, Supported }

internal sealed record SpeakerAdvice(SpeakerStrength Strength, string Summary, string? First, string? Second,
    IReadOnlyList<SpeakerEvidence> Evidence)
{
    internal static readonly SpeakerAdvice None = new(SpeakerStrength.Manual, "Check both speakers.", null, null, []);
    internal SpeakerCase? Review { get; init; }
    internal string Label => Strength switch
    {
        SpeakerStrength.Supported => "Well supported",
        SpeakerStrength.Possible => "Possible pair",
        SpeakerStrength.Conflict => "Conflicting clues",
        _ => "Manual review"
    };
}

internal sealed partial class SpeakerAdvisor
{
    private sealed record Candidate(string Id, int Score, bool Supported, SpeakerEvidence[] Reasons);
    private sealed record Matchup(Candidate First, Candidate Second)
    {
        internal int Score => First.Score + Second.Score;
    }

    // Weight independent signals rather than occurrences. A recent speaker,
    // their position in turn order and a parser's alternation hint are related.
    private static Candidate Rank(IGrouping<string, SpeakerEvidence> group)
    {
        var reasons = group.OrderBy(e => e.Signal is SpeakerSignal.Nearby or SpeakerSignal.EarlierSpeech or SpeakerSignal.Scene)
            .ThenBy(e => e.Signal).ToArray();
        bool Has(SpeakerSignal signal) => reasons.Any(e => e.Signal == signal);
        bool fixedName = Has(SpeakerSignal.Named) || Has(SpeakerSignal.Confirmed) || Has(SpeakerSignal.Tag);
        bool addressed = Has(SpeakerSignal.Address);
        bool action = Has(SpeakerSignal.Action) || Has(SpeakerSignal.Subject);
        bool beat = Has(SpeakerSignal.PriorAction) || Has(SpeakerSignal.After);
        bool sequence = Has(SpeakerSignal.Order) || Has(SpeakerSignal.Alternation) || Has(SpeakerSignal.Turn);
        bool nearby = (Has(SpeakerSignal.Nearby) || Has(SpeakerSignal.EarlierSpeech)) && !beat && !sequence;
        bool distinctive = Has(SpeakerSignal.Phrase);
        // A gesture at the line is more specific than merely being nearby
        // and having a role in the current scene, even when both hold.
        var score = (fixedName ? 100 : 0) + (addressed ? 9 : 0) + (action ? 7 : beat ? 5 : 0) +
            (Has(SpeakerSignal.Introduction) ? 6 : 0) +
            (sequence ? 4 : nearby ? 1 : 0) + (distinctive ? 4 : 0) + (Has(SpeakerSignal.Partner) ? 1 : 0) +
            (Has(SpeakerSignal.Scene) ? 2 : 0) + (Has(SpeakerSignal.Style) ? 1 : 0);
        var supported = fixedName || addressed || action || (beat || sequence) && distinctive;
        return new(group.Key, score, supported, reasons);
    }

    private static bool Direct(SpeakerEvidence item) => item.Signal is SpeakerSignal.Named or SpeakerSignal.Confirmed
        or SpeakerSignal.Address or SpeakerSignal.Action or SpeakerSignal.Tag or SpeakerSignal.Introduction or SpeakerSignal.Subject;

    internal SpeakerAdvice Evaluate(DialoguePair pair, ILookup<string, AdaptedScene> scenes, CancellationToken token)
    {
        var evidence = Context(pair, scenes, token);
        var index = indices[pair.Opening.Evidence.ParagraphId];
        if (CrossesBoundary(pair))
            return new(SpeakerStrength.Manual, "The scene or participants may have changed. Check both voices.", null, null, []);
        if (NotDialogue(pair.Opening) || NotDialogue(pair.Reply) || index > 0 &&
            chapter.Paragraphs[index - 1].Text.TrimEnd() is { Length: <= 1200 } lead && lead.EndsWith(':') &&
            SilentCue().IsMatch(SceneEvidenceIndex.Narration(lead, 0, lead.Length)))
            return new(SpeakerStrength.Manual, "The surrounding text suggests a thought or written words. Check that both lines were spoken.",
                null, null, []);
        var first = evidence.Opening.Evidence;
        var second = evidence.Reply.Evidence;
        var a = first.Where(Direct).Select(e => e.Actor).Distinct().ToArray();
        var b = second.Where(Direct).Select(e => e.Actor).Distinct().ToArray();
        if (a.Length > 1 || b.Length > 1 || a.Length == 1 && b.Length == 1 && !people.DistinctPeople(chapter.Number, a[0], b[0]))
            return new(SpeakerStrength.Conflict, "The clues disagree or point to the same person for both lines.",
                null, null, first.Concat(second).Where(Direct).Distinct().Take(6).ToArray());

        static Candidate[] Options(List<SpeakerEvidence> items, string[] anchor) =>
            items.Where(e => anchor.Length == 0 || anchor[0] == e.Actor).GroupBy(e => e.Actor)
                .Select(Rank).OrderByDescending(c => c.Score).ThenBy(c => c.Id, StringComparer.Ordinal).Take(8).ToArray();
        var openings = Options(first, a);
        var answers = Options(second, b);
        var pairs = (from opening in openings
                     from answer in answers
                     where people.DistinctPeople(chapter.Number, opening.Id, answer.Id)
                     let match = new Matchup(opening, answer)
                     orderby match.Score descending
                     select match).Take(2).ToArray();
        if (pairs.Length == 0)
            return new(SpeakerStrength.Manual, "There is too little evidence for two distinct speakers.",
                a.SingleOrDefault(), b.SingleOrDefault(), first.Concat(second).Where(Direct).Distinct().Take(4).ToArray());
        var best = pairs[0];
        var tied = pairs.Length == 2 && best.Score - pairs[1].Score < 2;
        // A location or a distant mention alone cannot distinguish the speaker
        // from a bystander. Keep the references for an editor, without selecting
        // a pair or silently promoting the runner-up.
        bool LocalSupport(Candidate candidate) => candidate.Reasons.Any(e => e.Signal switch
        {
            SpeakerSignal.Scene or SpeakerSignal.Partner or SpeakerSignal.Style or SpeakerSignal.Introduction => false,
            SpeakerSignal.Nearby or SpeakerSignal.EarlierSpeech => index - indices[e.Paragraph] <= 2,
            _ => true
        });
        var reasons = best.First.Reasons.Take(3).Concat(best.Second.Reasons.Take(3)).ToArray();
        if (new[] { best.First, best.Second }.Any(c => !LocalSupport(c) &&
            c.Reasons.Any(e => e.Signal == SpeakerSignal.Introduction)))
            return new(SpeakerStrength.Manual, "A self-introduction gives a name. Check the speaker’s identity against another source clue.",
                null, null, reasons);
        var review = PrepareCase(pair, evidence, a.SingleOrDefault(), b.SingleOrDefault());
        if (tied)
            return new(SpeakerStrength.Conflict, "Two speaker assignments have similar support. Check the order of the voices.",
                null, null, pairs.SelectMany(m => new[] { m.First.Reasons[0], m.Second.Reasons[0] }).Distinct().ToArray())
                { Review = review };
        if (!LocalSupport(best.First) || !LocalSupport(best.Second))
            return new(SpeakerStrength.Manual, "The scene suggests who was nearby. Check who actually spoke.",
                a.SingleOrDefault(), b.SingleOrDefault(), reasons) { Review = review };
        var supported = best.First.Supported && best.Second.Supported;
        return new(supported ? SpeakerStrength.Supported : SpeakerStrength.Possible,
            supported ? "Both lines have supporting evidence. Verify who spoke before confirming." :
                "The order is plausible. At least one voice depends on context alone.",
            best.First.Id, best.Second.Id, reasons) { Review = supported ? null : review };
    }

    internal static bool NotDialogue(DialogueTurn line)
    {
        var text = line.Evidence.Quote;
        return SilentCue().IsMatch(SceneEvidenceIndex.Narration(text, 0, text.Length));
    }

    [GeneratedRegex(@"\b(?:thought|thinking|wondered|silently|to (?:himself|herself|themselves)|in (?:his|her|their|my) (?:head|mind)|read|reads|reading|wrote|printed|typed|spelled|inscribed|engraved|labelled|labeled|caption|sign|signboard|notice|headline|note|page|display|screen|placard|quotation|inscription|title)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex SilentCue();
}
