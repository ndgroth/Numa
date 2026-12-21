using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class SourceDialogueChecks
{
    internal static void Report(StudioDraft draft, ImportedBook source)
    {
        var matches = new ManuscriptDialogue(draft, source).Scan();
        var known = new List<DialoguePair>();
        int total = 0, named = 0, places = 0, replies = 0;
        foreach (var entry in matches)
        {
            total++;
            if (entry.Reply.Opportunity != null) replies++;
            if (entry.Pair.Explicit)
            {
                named++;
                if (entry.Reply.Opportunity != null) known.Add(entry.Pair);
            }
            if (entry.Placements.Count != 0) places++;
        }
        Console.WriteLine($"Manuscript dialogue · {total} adjacent exchanges, {named} explicitly named, {places} with scene suggestions, {replies} potential reply scenes.");
        var review = new SpeakerReview(draft, source);
        var chapters = new HashSet<int>();
        int candidates = 0, neither = 0, beats = 0, separate = 0, priorEnd = 0, questions = 0;
        int supported = 0, possible = 0, conflict = 0, eligible = 0;
        foreach (var row in review.Advise().Where(r => r.Saved == null))
        {
            if (chapters.Add(row.Pair.Chapter)) priorEnd = 0;
            candidates++;
            if (row.Advice.Strength == SpeakerStrength.Supported) supported++;
            if (row.Advice.Strength == SpeakerStrength.Possible) possible++;
            if (row.Advice.Strength == SpeakerStrength.Conflict) conflict++;
            if (row.Advice.Review != null) eligible++;
            if (!row.Pair.Opening.Explicit && !row.Pair.Reply.Explicit) neither++;
            if (row.HasBeat) beats++;
            if (row.IsQuestion) questions++;
            if (row.Position.OpeningStart < priorEnd) continue;
            priorEnd = row.Position.End;
            separate++;
        }
        Console.WriteLine($"Speaker review · {candidates} candidates across {chapters.Count} chapters, {questions} questions, {neither} with neither speaker named, {beats} with a beat, {separate} without sharing lines within the queue.");
        Console.WriteLine($"Speaker advice · {supported} supported, {possible} possible, {conflict} conflicting, {candidates - supported - possible - conflict} manual.");
        Console.WriteLine($"Second opinion · {eligible} eligible, no provider calls.");
        Masked(draft, source, known);
    }

    // Hide one speech tag at a time. The scorer sees only the spoken words,
    // the other speaker and earlier paragraphs. No stored confirmations.
    internal static (int Attempted, int Correct) Masked(StudioDraft draft, ImportedBook source, List<DialoguePair> known)
    {
        var participants = new ParticipationImport(draft, source);
        var chapters = source.Chapters.ToDictionary(c => c.Number);
        var scenes = draft.Scenes.Where(s => s.Evidence.Count > 0).ToLookup(s => s.Evidence[0].ParagraphId);
        int attempted = 0, correct = 0, supported = 0, right = 0;
        var counts = new Dictionary<string, (int Right, int Total)>();
        foreach (var group in known.GroupBy(p => p.Chapter))
        {
            var advisor = new SpeakerAdvisor(chapters[group.Key], participants, []);
            var ordinal = chapters[group.Key].Paragraphs.Index().ToDictionary(p => p.Item.Id, p => p.Index);
            foreach (var truth in group)
            {
                foreach (var trial in new[] { truth with { Opening = Hide(truth.Opening) }, truth with { Reply = Hide(truth.Reply) } })
                {
                    var result = advisor.Evaluate(trial, scenes, default);
                    if (result.Strength is not (SpeakerStrength.Supported or SpeakerStrength.Possible)) continue;
                    var matches = result.First == truth.Opening.Actor && result.Second == truth.Reply.Actor;
                    var inferred = trial.Opening.Actor == null ? result.First : result.Second;
                    var clues = result.Evidence.Where(e => e.Actor == inferred).ToArray();
                    var kind = string.Join("+", clues.Select(e => e.Signal));
                    if (kind is "Nearby" or "EarlierSpeech")
                    {
                        var gap = ordinal[trial.Opening.Evidence.ParagraphId] - ordinal[clues[0].Paragraph];
                        kind += $" gap {gap}";
                    }
                    var prior = counts.GetValueOrDefault(kind);
                    counts[kind] = (prior.Right + (matches ? 1 : 0), prior.Total + 1);
                    attempted++;
                    if (matches) correct++;
                    if (result.Strength != SpeakerStrength.Supported) continue;
                    supported++;
                    if (matches) right++;
                }
            }
        }
        Console.WriteLine($"Hidden tags · {2 * known.Count} trials, {correct}/{attempted} matching suggestions, " +
            $"{right}/{supported} matching supported, {2 * known.Count - attempted} withheld.");
        if (counts.Count > 0) Console.WriteLine("Evidence · " + string.Join(", ", counts.OrderByDescending(c => c.Value.Total)
            .Select(c => $"{c.Key} {c.Value.Right}/{c.Value.Total}")));
        return (attempted, correct);

        static DialogueTurn Hide(DialogueTurn source)
        {
            var words = source.Evidence.Quote[source.Start..source.End];
            return new(null, source.Words, SpeakerCue.Unknown, new(source.Evidence.ParagraphId, words), 0, words.Length);
        }
    }

    private static readonly SpeakerCandidate[] People =
        [new("a", "Morgan Trent", ["Mo"]), new("b", "Kit Trent", []), new("c", "Sam Rivers", [])];

    internal static void Run()
    {
        var parser = new DialogueAttribution(new(People));
        DialogueTurn[] Read(string sentence) => parser.Read("cue", sentence).ToArray();
        Check.That(Read("“There,” whispered Mo. “Where?” Kit asked.") is
            [{ Actor: "a", Explicit: true }, { Actor: "b", Explicit: true }] &&
            Read("“There,” said Trent.").Single().Actor == null, "match explicit turns, never shared surnames");
        Check.That(Read("Morgan nodded. “Go,” she said.") is [{ Actor: "a", Cue: SpeakerCue.Pronoun, Explicit: false }] &&
            Read("Kit paused. They asked, “Why?”") is [{ Actor: "b", Cue: SpeakerCue.Pronoun }] &&
            Read("Morgan turned to Kit. “Go,” she said.").Single().Actor == null &&
            Read("“Go,” he said.").Single().Actor == null, "resolve only a local single subject without guessing gender");
        Check.That(Read("Kit sighed. “Go.”") is [{ Actor: "b", Cue: SpeakerCue.Action, Explicit: false }] &&
            Read("Kit sighed. “Go,” said Trent.").Single().Actor == null, "a beat cannot override an unresolved speech tag");
        Check.That(Read("“If you go,” Mo said, “take this.”") is
            [{ Actor: "a" }, { Actor: "a", Cue: SpeakerCue.Continuation, Words: "take this." }],
            "link interrupted speech without changing the manuscript");
        Check.That(Read("Kit: “Mo said go.”") is [{ Actor: "b", Cue: SpeakerCue.Label, Words: "Mo said go." }] &&
            Read("Mo: Tell Kit to wait.") is [{ Actor: "a", Explicit: true }], "keep script labels separate from spoken names");
        Console.WriteLine("Passed named dialogue, subject pronouns, action cues, interrupted lines and script labels.");
        Continuity(parser);
        Review(parser);
    }

    private static void Review(DialogueAttribution parser)
    {
        DialoguePair[] Find(params string[] paragraphs) => parser.ReviewPairs(new(1, "Pier",
            paragraphs.Select((text, index) => new SourceParagraph($"p{index}", 1, 1, text)).ToList())).ToArray();
        const string question = "“Are we early?”";
        const string named = "“Are we early?” Morgan asked.";
        const string answer = "“By an hour,” Kit said.";
        Check.That(Find(question, answer) is [{ Opening.Actor: null, Reply.Actor: "b" }] &&
            Find(named, "“Yes.”") is [{ Opening.Actor: "a", Reply.Actor: null }] &&
            Find(question, "  “Yes.”  ") is [{ Opening.Actor: null, Reply.Actor: null }] &&
            Find(named, answer).Length == 0, "discover only exchanges outside the normal named reply queue");
        Check.That(Find(named, "Kit glanced at the clock.", answer) is [{ Opening.Actor: "a", Reply.Actor: "b" }] &&
            Find("“Why?” “Why indeed?” The clock struck.") is [{ Reply.Start: 7 }] &&
            Find(question, "She hesitated.", "“Yes.”").Length == 1, "short beats and exact positions in one paragraph");
        foreach (var gap in new[] { "Morgan walked away.", "Hours later, Kit nodded.", "Meanwhile, at the fort.",
            "***", "A bell rang.", "Kit looked up. A bell rang.", "Kit stood out of earshot." })
            Check.That(Find(question, gap, "“Yes.”").Length == 0, "block review across " + gap);
        Check.That(Find(question, "Kit paused.", "He nodded.", "“Yes.”").Length == 0 &&
            Find(question, "“Well,” Mo said, “we have time.”", "“Yes.”").Length == 0 &&
            Find(question, "“Well,” she said, “we have time.”", "“Yes.”").Length == 0 &&
            Find(question, "Unidentified: Wait.", "“Yes.”").Length == 0, "no skipped voices, fragments or extended gaps");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Check.Throws<OperationCanceledException>(() => parser.ReviewPairs(new(1, "Pier", [new("p", 1, 1, named)]),
            cancel.Token).ToArray(), "cancel discovery at paragraph boundaries");
        Console.WriteLine("Passed unnamed openings, answers, short beats, continuous quotations and scene boundaries.");
    }

    private static void Continuity(DialogueAttribution parser)
    {
        DialoguePair[] Scan(params string[] paragraphs) => parser.Pairs(new(1, "Pier",
            paragraphs.Select((text, index) => new SourceParagraph($"p{index}", 1, 1, text)).ToList())).ToArray();
        const string first = "“Is the ferry coming?” Morgan asked.";
        const string second = "“At noon,” Kit replied.";
        Check.That(Scan("“If you go,” Mo said, “take this.”", second) is
            [{ Opening: { Cue: SpeakerCue.Continuation, Words: "If you go, take this." } }],
            "review a complete interrupted sentence with its reply");
        var exchange = Scan(first, second, "“Are we late?”", "“No.”", "“Please check.”");
        Check.That(exchange.Length == 3 && exchange[0].Explicit && exchange[1].Reply is
            { Actor: "a", Cue: SpeakerCue.Alternation } && exchange[2].Reply is { Actor: "b", Cue: SpeakerCue.Alternation },
            "two tentative replies at most after a named exchange");
        Check.That(Scan(first, second, "“Wait,” Sam said.", "“When?”").Length == 2 &&
            Scan(first, second, "“Why?” Trent asked.").Length == 1, "a third voice or ambiguous attribution stops turn taking");
        Check.That(Scan("“Kit, can you check?” Morgan asked.", "“Yes.”") is
            [{ Explicit: false, Reply: { Cue: SpeakerCue.Address, Actor: "b" } }] &&
            Scan("“Can you check, Trent?” Morgan asked.", "“Yes.”").Length == 0,
            "a unique addressee can suggest a reply without granting speech");
        foreach (var gap in new[] { "Morgan walked away.", "Hours later, “Why?” Kit asked.",
            "Sam called on the phone.", "“Wait,” Trent said.", "“Never.”", "A bell rang.", "***" })
            Check.That(Scan(first, gap, second).Length == 0, "avoid crossing a break at " + gap);
        Check.That(Scan(first, second, first, second, first, second, first).Length == 6 &&
            Scan("Mo: And now?", "Kit: We wait.", "Sam: I agree.").Length == 2,
            "track a long named exchange and labelled changes of speaker across paragraphs");
        Console.WriteLine("Passed continuous turns, direct questions, limits on alternation, scene breaks and ambiguity.");
    }
}
