using Numa.BookStudio;

namespace Numa.Checks;

internal static class SpeakerAdviceChecks
{
    private static (StudioDraft Draft, ImportedBook Source) Station(params string[] paragraphs)
    {
        var (draft, source) = SpeakerReviewChecks.Clock();
        var chapter = new ImportedChapter(1, "Platform", paragraphs.Append("The train arrived.")
            .Select((s, i) => new SourceParagraph($"s{i}", 1, 1, s)).ToList());
        var cast = draft.Cast.Select(c => c.Name switch
        {
            "Morgan" => c with { Aliases = ["Mo", "Rivers"] },
            "Kit" => c with { Aliases = ["Rivers"] },
            _ => c
        }).ToList();
        return (draft with { Cast = cast, Scenes = [] }, source with { Chapters = [chapter] });
    }

    internal static void Run()
    {
        DialogueGrammarChecks.Run();
        Check.That(DialoguePatterns.Response(DialoguePatterns.Form("Can you come?"), DialoguePatterns.Form("I can’t.")) &&
            DialoguePatterns.Response(DialoguePatterns.Form("Why?"), DialoguePatterns.Form("Because I must.")) &&
            DialoguePatterns.Form("No?") == LineForm.YesNoQuestion && DialoguePatterns.Form("Yes—") == LineForm.Interruption &&
            DialoguePatterns.Form("Please wait.") == LineForm.Request, "classify English questions, replies and interruptions");
        Check.That(DialoguePatterns.Reset("The line went dead.") && DialoguePatterns.Reset("A new voice joined them.") &&
            !DialoguePatterns.Reset("The room was quiet."), "new participants and disconnected conversations reset the local context");
        var (draft, source) = Station("“Kit, stay here.”", "“Of course, Mo!”", "“Where now?” Jay shrugged.");
        var people = new ParticipationImport(draft, source);
        string Id(string name) => draft.Cast.Single(p => p.Name == name).Id;
        var (morgan, kit, jay) = (Id("Morgan"), Id("Kit"), Id("Jay"));
        var review = new SpeakerReview(draft, source, people);
        var rows = review.Scan().ToArray();
        var advisor = new SpeakerAdvisor(source.Chapters[0], people, []);
        var local = advisor.Local(rows[0].Pair);
        Check.That(local.Opening.Evidence.Single().Actor == morgan && local.Reply.Evidence.Single().Actor == kit &&
            rows[0].Pair.Opening.Actor == null && rows[0].Pair.Reply.Actor == null, "a name addresses the other participant");
        var next = advisor.Local(rows[1].Pair);
        Check.That(next.Reply.Evidence.Any(e => e.Signal == SpeakerSignal.After && e.Actor == jay),
            "recognize a same-paragraph action following speech");
        var updated = review.Edit(rows[0], morgan, kit);
        var known = new SpeakerReview(updated, source).Resolve();
        var shared = new SpeakerAdvisor(source.Chapters[0], people, known).Local(rows[1].Pair);
        Check.That(shared.Opening.Evidence.Single().Signal == SpeakerSignal.Confirmed &&
            shared.Opening.Evidence.Single().Actor == kit, "reuse the exact overlapping line");
        var (clock, pier) = SpeakerReviewChecks.Clock();
        var first = new SpeakerReview(clock, pier).Scan().First();
        var beat = new SpeakerAdvisor(pier.Chapters[0], new(clock, pier), []).Local(first.Pair);
        Check.That(beat.Reply.Evidence.Single() is { Signal: SpeakerSignal.PriorAction, Paragraph: "p2" } clue &&
            clue.Actor == kit, "cite an intervening action");
        var (ambiguous, unknown) = Station("“Rivers, wait!”", "“For what?”");
        var unclear = new SpeakerAdvisor(unknown.Chapters[0], new(ambiguous, unknown), [])
            .Local(new SpeakerReview(ambiguous, unknown).Scan().Single().Pair);
        Check.That(unclear.Reply.Evidence.Count == 0, "a shared alias identifies no one");
        Console.WriteLine("Passed direct and reverse address, action citations, shared lines and alias ambiguity.");
        Context(morgan, kit, jay);
        Decisions(morgan, kit);
        ContextReview(morgan, kit);
    }

    private static void ContextReview(string morgan, string kit)
    {
        var (draft, source) = Station("“When?”", "“At noon.”", "“Why?”", "“I need time.”",
            "“Can you wait?”", "“Yes.”", "“Will you stay?”", "“No.”");
        var queue = new SpeakerReview(draft, source);
        var seed = queue.Edit(queue.Scan().First(), morgan, kit);
        var proposals = new SpeakerReview(seed, source).Advise().ToArray();
        var lastEligible = proposals.Single(p => p.Pair.Opening.Words == "Can you wait?").Advice;
        var beyond = proposals.Single(p => p.Pair.Opening.Words == "Will you stay?").Advice;
        Check.That(lastEligible.First == morgan && lastEligible.Second == kit &&
            lastEligible.Evidence.Any(e => e.Signal == SpeakerSignal.Turn) &&
            lastEligible.Strength == SpeakerStrength.Possible &&
            beyond.Evidence.All(e => e.Signal != SpeakerSignal.Turn),
            "use an earlier human decision for up to four bare turns, then stop");
        var (near, example) = Station("Morgan glanced at the clock.", "“Can I leave?”", "“Yes,” Kit said.");
        var candidate = new SpeakerReview(near, example).Advise().Single();
        Check.That(candidate.Advice.Review is { Input.FixedReply: > 0 } profile &&
            profile.Input.Opening == "YesNoQuestion" && profile.Input.Reply == "Agreement" &&
            profile.Input.Clues.Length == profile.Sources.Length &&
            profile.Sources.Any(e => e.Paragraph == "s0" && e.Actor == morgan), "retain local citations and fix named slots");
        var (quiet, room) = Station("Morgan opened the window.", "Kit touched the latch.", "“When?”", "“Soon.”");
        Check.That(new SpeakerReview(quiet, room).Advise().Single().Advice.Review == null,
            "two bystanders without speaking evidence do not justify a model request");
        var (prior, talk) = Station("“When?” Morgan asked.", "“What time?” Morgan asked.",
            "“Where?” Morgan asked.", "“Now,” Kit said.", "“How long?”", "“Soon.”");
        var advisor = new SpeakerAdvisor(talk.Chapters[0], new(prior, talk), []);
        var cues = advisor.Context(new SpeakerReview(prior, talk).Scan().Last().Pair,
            prior.Scenes.ToLookup(s => s.Evidence[0].ParagraphId), default);
        Check.That(cues.Opening.Evidence.Any(c => c.Actor == morgan && c.Signal == SpeakerSignal.Style),
            "count earlier named speaking patterns without admitting new participants");
        Console.WriteLine("Passed confirmed turn limits, earlier speaking patterns, bystanders and local model eligibility.");
    }

    private static void Decisions(string morgan, string kit)
    {
        static SpeakerAdvice Advice(params string[] text)
        {
            var (draft, source) = Station(text);
            return new SpeakerReview(draft, source).Advise().Last().Advice;
        }
        var direct = Advice("“Kit, stay here.”", "“Of course, Mo!”");
        Check.That(Advice("“I am Kit.”", "“Hello,” Morgan said.") is { Strength: SpeakerStrength.Manual, First: null } claim &&
            claim.Evidence.Any(e => e.Signal == SpeakerSignal.Introduction),
            "a self-reported name needs independent support before assigning an identity");
        var reverse = Advice("“Of course, Mo!”", "“Kit, stay here.”");
        Check.That(direct.Strength == SpeakerStrength.Supported && direct.First == morgan && direct.Second == kit &&
            reverse.First == kit && reverse.Second == morgan && direct.Evidence.All(e => e.Paragraph is "s0" or "s1"),
            "compare speaker order with direct attribution evidence");
        Check.That(Advice("“Kit, wait!”", "“Why?” Jay asked.") is { Strength: SpeakerStrength.Conflict, First: null } &&
            Advice("“Kit, wait!”", "“Kit, let me finish.”") is { Strength: SpeakerStrength.Conflict, Second: null } &&
            Advice("Morgan opened the window.", "Kit touched the latch.", "“When?”", "“Soon.”") is
                { Strength: SpeakerStrength.Conflict, First: null }, "abstain on contradictory and tied local evidence");
        Check.That(Advice("Morgan thought, “Kit, stay here.”", "“Of course, Mo!”").Strength == SpeakerStrength.Manual &&
            Advice("The sign read “Kit, stay here.”", "“Of course, Mo!”").Strength == SpeakerStrength.Manual &&
            Advice("“Kit, read that sign.”", "“Of course, Mo!”").Strength == SpeakerStrength.Supported,
            "withhold thoughts and written content using narration outside the quotes");
        var (draft, source) = Station("“Kit, stay here.”", "“Of course, Mo!”", "“Right.”");
        var review = new SpeakerReview(draft, source);
        Check.That(review.Scan().Select(s => s.Key).SequenceEqual(review.Advise().Select(s => s.Key)) &&
            review.Advise().Select(s => s.Advice.Strength).SequenceEqual(review.Advise().Select(s => s.Advice.Strength)) &&
            draft.SpeakerReviews == null, "advice preserves fingerprints and never confirms a speaker by itself");
        var (plain, text) = Station("“When?”", "“At noon.”", "“Why?”", "“The train leaves then.”", "“What train?”");
        var raw = new SpeakerReview(plain, text);
        var seeded = raw.Edit(raw.Scan().First(), morgan, kit);
        var following = new SpeakerReview(seeded, text).Advise().Skip(1).ToArray();
        Check.That(following[0].Advice.First == kit && following[0].Advice.Second == morgan &&
            following[1].Advice.First == morgan && following[1].Advice.Second == kit &&
            following[2].Advice.Strength != SpeakerStrength.Supported &&
            following.Take(2).All(r => r.Advice.Strength == SpeakerStrength.Possible),
            "one confirmed pair can suggest the next two turns without training on guesses");
        Console.WriteLine("Passed ordered alternatives, competing clues, cited advice, thought and writing checks.");
        var (labelled, sample) = Station("“Kit, stay here,” Morgan said.", "“Of course, Mo!” Kit replied.");
        var expected = new ManuscriptDialogue(labelled, sample).Scan().Single().Pair;
        Check.That(SourceDialogueChecks.Masked(labelled, sample, [expected]) == (2, 2),
            "recover both hidden tags using the other line and known aliases");
    }

    private static void Context(string morgan, string kit, string jay)
    {
        var (draft, source) = Station("“Mind the brass lever,” Morgan said.", "“Where?” Kit asked.",
            "“Mind the brass lever,” Morgan repeated.", "“Why?” Kit asked.",
            "“Mind the brass lever again.”", "“Kit, stay here!”", "Hours later, the sun set.",
            "“Mind the brass lever now.”", "“Why?”");
        var advisor = new SpeakerAdvisor(source.Chapters[0], new(draft, source), []);
        var none = draft.Scenes.ToLookup(s => s.Evidence[0].ParagraphId);
        var pairs = new SpeakerReview(draft, source).Scan().ToList();
        var current = pairs.Single(r => r.Pair.Opening.Evidence.ParagraphId == "s4");
        var signals = advisor.Context(current.Pair, none, default);
        Check.That(signals.Opening.Evidence.Any(e => e.Signal == SpeakerSignal.Phrase && e.Actor == morgan) &&
            signals.Opening.Evidence.Any(e => e.Signal == SpeakerSignal.Order && e.Actor == morgan) &&
            signals.Reply.Evidence.Any(e => e.Signal == SpeakerSignal.Order && e.Actor == kit),
            "observe distinctive earlier phrases and the preceding two speakers");
        var linked = new SpeakerAdvisor(source.Chapters[0], new(draft, source), []).Context(
            current.Pair with { Reply = current.Pair.Reply with { Actor = kit, Cue = SpeakerCue.Named } }, none, default);
        Check.That(linked.Opening.Evidence.Any(e => e.Signal == SpeakerSignal.Partner && e.Actor == morgan),
            "prior conversation history reinforces people already in the scene");
        var reset = advisor.Context(pairs.Last().Pair, none, default);
        Check.That(reset.Opening.Evidence.Count == 0 && reset.Reply.Evidence.Count == 0,
            "a chapter's phrase history cannot restore absent speakers after a time jump");
        var (local, station) = Station("Morgan opened the window.", "“When?”", "“Soon.”", "Jay shrugged.");
        var cue = new StudioEvidence("s0", "Morgan opened the window.");
        var scene = new AdaptedScene(1, 1, morgan, "Express", "Platform", cue.Quote, [kit, jay], [], [cue], [], [])
        {
            Participants = [new(kit, true, null, [cue]) { CanConverse = true },
                new(jay, true, null, [new("s3", "Jay shrugged.")]) { CanConverse = true }]
        };
        var evidence = new SpeakerAdvisor(station.Chapters[0], new(local, station), []).Context(
            new SpeakerReview(local, station).Scan().Single().Pair, new[] { scene }.ToLookup(s => s.Evidence[0].ParagraphId), default);
        Check.That(evidence.Opening.Evidence.Any(e => e.Actor == morgan && e.Signal == SpeakerSignal.Nearby) &&
            evidence.Reply.Evidence.Any(e => e.Actor == kit && e.Signal == SpeakerSignal.Scene && e.Reason.Contains("Platform")) &&
            evidence.Reply.Evidence.All(e => e.Actor != jay), "respect scene evidence, location and future participant citations");
        var exchange = new SpeakerReview(local, station).Scan().Single().Pair;
        var fixedOpening = exchange with { Opening = exchange.Opening with { Cue = SpeakerCue.Named, Actor = morgan } };
        var advice = new SpeakerAdvisor(station.Chapters[0], new(local, station), []).Evaluate(
            fixedOpening, new[] { scene }.ToLookup(s => s.Evidence[0].ParagraphId), default);
        Check.That(advice.Strength == SpeakerStrength.Manual && advice.Second == null &&
            advice.Evidence.Any(e => e.Signal == SpeakerSignal.Scene), "location cannot identify a speaker by itself");
        Console.WriteLine("Passed earlier speakers, location evidence, turn order, partner and phrase history, and scene resets.");
    }
}
