using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class ParticipationImportChecks
{
    private const string Focus = "Dana checked the clock.";
    private static (StudioDraft Draft, ImportedBook Source) Station(string text, string focus = Focus,
        string[]? earlier = null, string[]? present = null)
    {
        var cue = new StudioEvidence("station", focus);
        var source = new ImportedBook("signal.md", "hash", 1, [new(1, "The platform",
            [.. (earlier ?? []).Select((p,i) => new SourceParagraph($"before{i}",1,1,p)), new("station",1,1,text)])], []);
        var draft = new StudioDraft(new("1930", "Station", ["The railway runs on steam."], [], [cue]),
            [new("dana", "Dana", [], "A guard.", "", "", [cue]),
             new("lead", "Robin Stone", ["Rob"], "An engineer.", "", "", [cue]),
             new("mate", "Uma Stone", [], "A conductor.", "", "", [cue])],
            [new(1, 1, "dana", "Last train", "Platform", focus, [.. present ?? ["lead","mate"]], [], [cue], [],
                [new("Show the ticket", "Dana presented her ticket.", "", null, null, "", ""),
                 new("Leave the platform", "Dana went outside.", "", null, null, "", "")])]);
        return (draft, source);
    }

    internal static void Run()
    {
        foreach (var (line,seen) in new[]{
            ("Dana entered the station, where Rob watched Dana.",true),
            ("Dana remembered the station, where Rob watched Dana.",false),
            ("Dana wondered where Rob watched Dana.",false),
            ("Uma entered the station, where Rob watched Dana.",false),
            ("Dana entered the station, where Rob watched Uma.",false),
            ("Dana entered the station, where Rob watched Dana. Rob departed.",false) })
        {
            var (local,book)=Station(line,line);
            var roles=ParticipationImport.Prepare(local,book,default).Scenes.Single().Participants;
            Check.That(roles.Any(p=>p.PersonId=="lead" && p.ObservesActions && !p.CanConverse)==seen,
                "a witness in a relative clause needs an actual local arrival by the viewpoint");
        }
        var (draft, source) = Station($"“Uma replied to Dana.” Rob said. {Focus} Uma spoke again.",
            earlier: ["Too far back.", "The next day, the doors opened.", "The train arrived."]);
        var scene = draft.Scenes[0];
        var index = new SceneEvidenceIndex(source);
        var parts = index.Through(scene);
        Check.That(parts.Count == 3 && parts[0].Text.StartsWith("The next day") &&
            parts[^1].Text.EndsWith(Focus) && !parts[^1].Narrative.Contains("Uma") && parts[^1].Narrative.Contains("Rob said"),
            "use adjacent paragraphs through the focal sentence and mask reported speech");
        var (_, later) = Station($"Rob said yes. Two hours later, {Focus}");
        Check.That(!new SceneEvidenceIndex(later).Through(scene).Single().Text.Contains("Rob"),
            "a time jump ends the previous encounter");
        var (_, repeated) = Station(Focus + " " + Focus);
        Check.That(new SceneEvidenceIndex(repeated).Through(scene).Count == 0 &&
            index.Through(scene with { Chapter = 2 }).Count == 0 &&
            index.Through(scene with { Evidence = [new("station", "Unknown.")] }).Count == 0 &&
            index.Through(scene with { Viewpoint = FullBookCompiler.BaselineId }).Count == 0,
            "skip uncertain, misplaced and baseline cues");
        var names = new SpeechAttribution.SpeakerIndex(draft.Cast.Select(p => new SpeakerCandidate(p.Id, p.Name, p.Aliases)).ToArray());
        Check.That(names.Identify("Stone") == null && names.Identify("Rob") == "lead" && names.Identify("Uma") == "mate" &&
            names.Attributed("\"Hello,\" Stone said. \"Welcome,\" Rob replied.") is [{ CharacterId: "lead" }],
            "recognize unique spellings and keep a shared surname unassigned");
        Console.WriteLine("Passed participation evidence timing, boundary, quotation and alias checks.");
        Roles();
        Integration();
        ActiveExchange();
    }

    private static void ActiveExchange()
    {
        const string reaction = "Dana nodded.";
        string[] turns = ["“Is it time?” Rob asked.", "“Yes,” Uma answered.", "“When?” Dana asked.", "“Now,” Uma said."];
        var (baseDraft, source) = Station(reaction, reaction, turns, []);
        var draft = ParticipationImport.Prepare(baseDraft, source, default);
        var scene = draft.Scenes.Single();
        Check.That(scene.Present.Count == 2 && scene.Participants.All(p =>
            p is { CanConverse: true, HearsSpeech: false, ObservesActions: false, ImportedRole.FromExchange: true }) &&
            scene.Participants.Single(p => p.PersonId == "lead").Evidence.Contains(new("before0", turns[0])) &&
            EditionCompiler.Check(draft, source, ["dana"]).Count == 0,
            "carry explicit speakers through a named reaction with exact citations and separate senses");
        var (delayed, later) = Station(reaction, reaction, [.. turns, "Rob walked away."], []);
        Check.That(ParticipationImport.Prepare(delayed, later, default).Scenes.Single().Present.Count == 0 &&
            EditionCompiler.Check(draft, later, ["dana"]).Any(s => s.Contains("fresh local evidence")),
            "an intervening departure invalidates the previously valid exchange even with identical line IDs");
        var (tentative, unclear) = Station(reaction, reaction, [turns[0], "Uma paused. “Yes,” she said."], []);
        Check.That(ParticipationImport.Prepare(tentative, unclear, default).Scenes.Single().Participants.Count == 0,
            "an inferred pronoun cannot grant a speaking role or bridge another turn");
        foreach (var (sentence,count) in new[] {
            ("Dana nodded as Rob checked the signal.",2),
            ("Dana smiled while Uma unfolded the chart.",2),
            ("Dana nodded as Max checked the signal.",0),
            ("Dana smiled while Uma walked away.",0) })
        {
            var (simultaneous,context) = Station(sentence,sentence,turns[..2],[]);
            Check.That(ParticipationImport.Prepare(simultaneous,context,default).Scenes.Single().Participants.Count == count,
                "a simultaneous action must belong to a confirmed local speaker and preserve presence");
        }
        var fixedRole = new SceneParticipant("lead", true, null, scene.Evidence);
        var reviewed = baseDraft with { Scenes = [baseDraft.Scenes.Single() with { Present = ["lead"], Participants = [fixedRole] }] };
        var result = ParticipationImport.Prepare(reviewed, source, default);
        Check.That(result.Scenes.Single().Participants.First() == fixedRole && result.Scenes.Single().Participants.Count == 2,
            "a reviewed silent witness stays silent in the middle of ongoing dialogue");
        var request = new StudioRequest("Last train", "Writer", "1930", ["Dana", "Rob", "Uma"]);
        var (_, answer) = Station(reaction, reaction, [turns[0], turns[1]], []);
        var full = FullBookCompiler.CreateDraft(answer, request);
        Check.That(new ConversationReview(answer).Scan(full).Sites.Any(s =>
            s.Scene.Viewpoint == full.Cast.Single(c => c.Name == "Dana").Id && s.Lines is { Opening: "Is it time?", Reply: "Yes," }),
            "a full import finds an exchange immediately before the viewpoint responds");
        Console.WriteLine("Passed active speaker continuity, reaction, citations, revision and protected roles.");
    }

    private static void Roles()
    {
        static StudioDraft Prepared(string text, string? focus = null, string[]? earlier = null, string[]? present = null)
        {
            var (draft, source) = Station(text, focus ?? text, earlier, present);
            var analysis = new ParticipationImport(draft, source);
            return analysis.Apply(analysis.Find());
        }
        static List<SceneParticipant> People(string text) => Prepared(text).Scenes[0].Participants;
        var cast = People("“All aboard,” said Rob. “Wait,” Uma answered.");
        Check.That(cast.Count == 2 && cast.All(p => p.CanConverse && !p.ObservesActions && !p.HearsSpeech),
            "two attributed speakers can talk without gaining other senses");
        var addressed = People("Rob asked Uma about the signal. Dana asked Uma about the timetable.");
        Check.That(addressed.Single(p => p.PersonId == "lead") is { CanConverse: true, HearsSpeech: false } &&
            addressed.Single(p => p.PersonId == "mate") is { CanConverse: false, HearsSpeech: true },
            "a directed question establishes its listener independently of a reply");
        Check.That(People("Rob asked Uma about the signal.") is [{ PersonId: "lead", HearsSpeech: false }],
            "third-party address does not grant hearing of the viewpoint's actions");
        Check.That(People("Dana asked Uma if it was time.") is [{ PersonId: "mate", HearsSpeech: true, CanConverse: false }],
            "a direct question with an embedded condition is still a question");
        const string signal = "Dana waved to Uma, and Uma nodded to Dana.";
        var gesture = Prepared(signal, present: []).Scenes[0];
        Check.That(gesture.Present.SequenceEqual(["mate"]) &&
            gesture.Participants is [{ PersonId: "mate", HearsSpeech: false, ObservesActions: true,
                CanConverse: true, ImportedRole.FromSignal: true }] &&
            People("Dana waved to Uma.") is [{ CanConverse: false, ObservesActions: false, HearsSpeech: false }],
            "a reciprocal gesture shows an observable response, while an outgoing wave alone establishes presence");
        const string bark = "Dana called to Uma; Uma barked in reply.";
        Check.That(People("Uma could not speak. " + bark) is [{ ImportedRole.FromSignal: true, CanConverse: true }],
            "inability to speak preserves a direct signaling contact");
        Check.That(People("Dana called to Uma. Uma could not hear. Uma nodded to Dana.") is
            [{ CanConverse: true, HearsSpeech: false, ObservesActions: true, ImportedRole.FromSignal: true }],
            "an explicit hearing barrier leaves a cited visual response available");
        var thirdParty = People("Dana called to Uma. Rob called to Uma. Uma barked in reply.");
        Check.That(thirdParty.Single(p => p.PersonId == "mate") is { CanConverse: false, ImportedRole.FromSignal: false },
            "a different speaker breaks response attribution");
        Check.That(Prepared("Dana waved to Uma. Uma nodded to Dana.", "Dana waved to Uma.").Scenes[0]
            .Participants is [{ CanConverse: false }] &&
            People("“Uma nodded to Dana.”").Count == 0,
            "quoted and later gestures cannot grant an earlier response");
        var (waveDraft, waveSource) = Station(signal, signal);
        var proved = ParticipationImport.Prepare(waveDraft, waveSource, default);
        var role = proved.Scenes[0].Participants.Single();
        var invalid = proved with { Scenes = [proved.Scenes[0] with
        {
            Participants = [role with { Evidence = [new("station", "Dana waved to Uma")] }]
        }] };
        Check.That(EditionCompiler.Check(proved, waveSource, ["dana"]).Count == 0 &&
            EditionCompiler.Check(invalid, waveSource, ["dana"]).Any(s => s.Contains("fresh local evidence")),
            "nonverbal provenance needs the actual response citation at build time");
        var witness = Prepared("Dana watched Uma. Rob looked at Dana.", present: []).Scenes[0];
        Check.That(witness.Present.Count == 2 && witness.Participants.Single(p => p.PersonId == "lead")
            is { ObservesActions: true, HearsSpeech: false, CanConverse: false } &&
            !witness.Participants.Single(p => p.PersonId == "mate").ObservesActions,
            "a visible encounter can add the other person without inferring reciprocal attention");
        Check.That(Prepared("Rob said yes. " + Focus, Focus, present: []).Scenes[0].Present.Count == 0 &&
            Prepared("Rob said yes.", present: []).Scenes[0].Present.SequenceEqual(["lead"]),
            "only a visible encounter can add someone missing from the cast of the scene");
        Check.That(Prepared(Focus, earlier: ["Rob: Uma said no.", "Uma: All clear."]).Scenes[0].Participants
            .All(p => p.CanConverse && !p.HearsSpeech) &&
            People("Rob: Uma said no.") is [{ PersonId: "lead" }], "script lines cannot assign roles inside the words");
        foreach (var text in new[] { "Dana remembered how Uma asked Rob.", "“Uma asked Rob,” Dana said.",
            "Uma replied on the phone.", "Stone asked about the platform.", "Rob answered. Rob left the room.",
            "Rob was asleep.", "The letter said Uma asked Rob.", "If Uma asked, Dana would tell her.",
            "Rob answered. Rob had driven away.", "Rob answered. Rob was due back next week.",
            "Rob answered. Before Rob left, Dana stood up.", "The photograph Rob asked for was gone.",
            "Rob said yes. Two hours later, " + Focus })
            Check.That(People(text).Count == 0, "avoid false participation in " + text);
        var (original, source) = Station("Rob spoke to Dana. " + Focus);
        var previous = new SceneParticipant("lead", true, null, original.Scenes[0].Evidence);
        var edited = original with { Scenes = [original.Scenes[0] with { Participants = [previous] }] };
        var analysis = new ParticipationImport(edited, source);
        Check.That(analysis.Find().Count == 0 && analysis.Apply([]) == edited, "preserve a reviewed non-speaking role");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Check.Throws<OperationCanceledException>(() => analysis.Find(cancel.Token), "cancel an import between scenes");
        Console.WriteLine("Passed speaking, listening, witnessing, presence, availability and preserved roles.");
    }

    private static void Integration()
    {
        const string text = "“Is it time?” Rob asked. “All clear,” Uma replied. Dana opened the gate.";
        var (draft, source) = Station(text, "Dana opened the gate.");
        var request = new StudioRequest("Last train", "Writer", "1930", ["Dana", "Rob", "Uma"]);
        var full = FullBookCompiler.CreateDraft(source, request);
        const string answer = "“Wait for the flag,” Dana replied.";
        var (_, exchange) = Station(answer, answer, ["“Is it time?” Rob asked.", "“All clear,” Uma replied."]);
        var splitDraft = FullBookCompiler.CreateDraft(exchange, request);
        var splitRole = splitDraft.Cast.Single(c => c.Name == "Dana").Id;
        Check.That(new ConversationReview(exchange).Scan(splitDraft).Sites.Any(s => s.Scene.Viewpoint == splitRole &&
            s.Lines is { Opening: "Is it time?", Reply: "All clear," }), "adjacent attributed paragraphs support one active exchange");
        var (_, interrupted) = Station(answer, answer, ["“Is it time?” Rob asked.", "“All clear.”"]);
        var interruptedDraft = FullBookCompiler.CreateDraft(interrupted, request with { Viewpoints = ["Dana", "Rob"] });
        Check.That(interruptedDraft.Scenes.Single(s => s.Viewpoint == interruptedDraft.Cast.Single(p => p.Name == "Dana").Id)
            .Present.Count == 0, "an unattributed intervening turn breaks automatic continuity");
        var (_, arrivals) = Station("Dana opened the gate. Rob arrived. Uma asked Rob about the train.", "Dana opened the gate.");
        var prior = FullBookCompiler.CreateDraft(arrivals, request);
        var opening = prior.Scenes.Single(s => s.Viewpoint == prior.Cast.Single(p => p.Name == "Dana").Id);
        Check.That(opening.Present.Count == 0 && opening.Participants.Count == 0 &&
            opening.Choices.All(c => !c.Label.Contains("time to respond")), "later arrivals cannot earn a response choice at entry");
        var (_, nearby) = Station("Dana opened the gate. Rob stood beside the post. Uma arrived.", "Dana opened the gate.");
        var shared = FullBookCompiler.CreateDraft(nearby, request);
        var gate = shared.Scenes.Single(s => s.Viewpoint == shared.Cast.Single(p => p.Name == "Dana").Id);
        Check.That(gate.Present.SequenceEqual([shared.Cast.Single(p => p.Name == "Rob").Id]) &&
            gate.Participants.Count == 0, "an adjoining position establishes presence alone");
        var route = full.Cast.Single(c => c.Name == "Dana").Id;
        var scene = full.Scenes.Single(s => s.Viewpoint == route);
        Check.That(scene.Participants.Count(p => p.CanConverse && p.ImportedRole != null) == 2 &&
            full.Scenes.Single(s => s.Viewpoint == FullBookCompiler.BaselineId).Participants.Count == 0,
            "full manuscript import prepares two independent speakers without modifying narration");
        var review = new ConversationReview(source);
        ImportedBook Moved(string body) => source with
        {
            Chapters = [new(1, "New layout", [new("relocated", 1, 1, body)])]
        };
        var moved = Moved(text);
        var reimport = FullBookCompiler.CreateDraft(moved, request, full);
        Check.That(reimport.Scenes.Single(s => s.Viewpoint == route).Participants.Count(p =>
                p.ImportedRole?.Anchor.ParagraphId == "relocated" && p.Evidence.All(e => e.ParagraphId == "relocated")) == 2 &&
            EditionCompiler.Check(reimport, moved, [route]).Count == 0, "relocate role evidence with a moved scene");
        var separated = FullBookCompiler.CreateDraft(Moved(text.Replace("Dana opened", "Two hours later, Dana opened")), request, full);
        Check.That(separated.Scenes.Single(s => s.Viewpoint == route).Participants.Count == 0,
            "a revised manuscript cannot move the same speakers across a time jump");
        Check.That(review.Scan(full).Sites.Any(s => s.Scene.Viewpoint == route &&
            s.Lines is { Opening: "Is it time?", Reply: "All clear," }), "imported lines are ready to review in Studio");
        var prepared = ParticipationImport.Prepare(draft, source, default);
        var (script, scriptSource) = Station(Focus, earlier: ["Rob: \"Is the gate open?\"", "Uma: It is."]);
        var staged = ParticipationImport.Prepare(script, scriptSource, default);
        Check.That(new ConversationReview(scriptSource).Scan(staged).Sites.Single().Lines is
            { Opening: "Is the gate open?", Reply: "It is." }, "prepare adjacent labelled script turns for review");
        var (offer, offerSource) = Station("Rob accepted the offer. Rob replied to Dana. " + Focus);
        var conversation = ParticipantAnalysis.Enrich(ParticipationImport.Prepare(offer, offerSource, default), offerSource);
        Check.That(conversation.Scenes[0].Participants.Single(p => p.PersonId == "lead") is { CanConverse: true, Agency: not null },
            "speaker inference retains existing character agency");
        Check.That(ReferenceEquals(prepared, ParticipationImport.Prepare(prepared, source, default)) &&
            EditionCompiler.Check(prepared, source, ["dana"]).Count == 0 &&
            prepared.ApprovedConversations == null && prepared.EventRules.Count == 0,
            "resuming is idempotent and discovery never schedules dialogue automatically");
        var revised = prepared with { Scenes = [prepared.Scenes[0] with { Evidence = [new("station", "Rob asked.")] }] };
        Check.That(EditionCompiler.Check(revised, source, ["dana"]).Any(s => s.Contains("fresh local evidence")),
            "do not carry the later speaker into an earlier scene after an edit");
        var alias = Station("Dr. Stone asked for a file.", present: []);
        var split = alias.Draft with { Cast = [
            alias.Draft.Cast[0] with { Name = "Dr. Alexis Stone" }, alias.Draft.Cast[1] with { Name = "Dr. Stone" }] };
        Check.That(new ParticipationImport(split, alias.Source).Find().Count == 0,
            "a short title cannot make the viewpoint their own conversation partner");
        var temp = Directory.CreateTempSubdirectory("participation-");
        try
        {
            EditionCompiler.Write(temp.FullName, "signal", "1.0", "Last train", "Writer", full, source, [route]);
            var book = StoryPackage.Load(temp.FullName);
            Check.That(book.Book.Scenes.Single(s => s.Id == EditionCompiler.RouteSceneId(route, 0)).People
                .Count(p => p.CanConverse) == 2 && !File.ReadAllText(Path.Combine(temp.FullName, "book.json")).Contains("importedRole"),
                "publish only the role capabilities and retain evidence in the editorial draft");
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed full import, review preparation, replay, identity overlap, stale evidence and compiled roles.");
    }
}
