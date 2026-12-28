using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Microsoft.AspNetCore.Http;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static partial class ParticipationChecks
{
    private const string Desire = "Ina felt more attracted to Roy at each rehearsal.";
    private const string Authority = "Ina had gained more authority over Bea at rehearsal.";
    private const string Dependence = "Ina relied more on Roy for each rehearsal.";
    private const string Opening = "In the closed booth, Ina asked Roy about recording the velin duet. " +
        "Roy replied to Ina. Bea waited on the open stage. " + Desire + " " + Authority + " " + Dependence;
    private const string Later = "Ina opened the studio log the following day.";
    private const string Accept = "Agree to record one velin with Roy";
    private const string Perform = "Record the velin with Roy";
    private const string Withdraw = "Cancel the take with Roy";
    private const string Leave = "Leave for the day";
    private static readonly ParticipationScope Booth = new("roy", "velin", "closed booth");
    private static readonly StudioEvidence Anchor = new("p1", Opening);
    private static readonly StudioEvidence Log = new("p2", Later);

    private static (ImportedBook Source, StudioDraft Draft) Fixture()
    {
        var source = new ImportedBook("studio.md", new string('b', 64), 2,
            [new(1, "Recording", [new("p1", 1, 1, Opening)]), new(2, "Log", [new("p2", 2, 2, Later)])], []);
        static SceneChoice Local(string label, string outcome, string kind, ParticipationScope scope) =>
            new(label, outcome, "", null, null, "", "")
            { Local = true, ChoiceEvidence = Anchor, Participation = new(scope, kind, outcome) };
        var scene = new AdaptedScene(1, 1, "ina", "Rehearsal", "Studio", Opening, ["roy", "bea"], [],
            [Anchor], [], [])
        {
            Participants = [new("roy", true, null, [Anchor]) { HearsSpeech = true, CanConverse = true },
                new("bea", true, null, [Anchor]) { HearsSpeech = true, CanConverse = true }]
        };
        void Pair(ParticipationScope scope, string name, string label, string record, string stop)
        {
            var first = $"“I agree to one {scope.Activity} with {name} in the {scope.Circumstances}.”";
            var second = $"“I agree to that {scope.Activity} in the {scope.Circumstances} for the {name} session.”";
            scene.Speech.Add(new("ina", first));
            scene.Speech.Add(new(scope.PartnerId, second));
            scene.Choices.Add(Local(label, $"Ina said, {first} {name} replied, {second}", "agreed", scope) with
            {
                Participation = new(scope, "agreed", first) { PartnerEvidence = second, ValidForMinutes = 3 }
            });
            scene.Choices.Add(Local(record, $"Ina and {name} recorded one {scope.Activity}.", "voluntary", scope)
                with { Minutes = 3 });
            scene.Choices.Add(Local(stop, "Ina called off the recording.", "withdrawn", scope));
        }
        Pair(Booth, "Roy", Accept, Perform, Withdraw);
        Pair(Booth with { Activity = "talar" }, "Roy", "Allow one talar with Roy", "Record the talar", "Cancel the talar");
        Pair(Booth with { Circumstances = "open stage" }, "Roy", "Allow one stage take with Roy",
            "Record on stage", "Cancel the stage take");
        Pair(Booth with { PartnerId = "bea" }, "Bea", "Allow a velin with Bea", "Record with Bea", "Cancel Bea's take");
        const string stop = "“Stop the take.”";
        scene.Speech.Add(new("roy", stop));
        scene.Choices.AddRange([
            Local("Decline the duet", "Ina turned down the duet.", "refused", Booth),
            Local("Check again with Roy", $"Roy said, {stop}", "withdrawn", Booth)
                with { Participation = new(Booth, "withdrawn", stop) { ByPartner = true } },
            Local("Keep silent", "Ina left the question unanswered.", "paused", Booth),
            Local("Yield under pressure", "Fearing dismissal, Ina sang under protest.", "pressured", Booth),
            Local("Try to interrupt Roy", "Roy recorded Ina despite her refusal.", "imposed", Booth)
                with { ParticipationRequires = new(Booth, "refused") },
            Local("Allow a longer take", "They spent five minutes recording.", "voluntary", Booth) with { Minutes = 5 },
            new(Leave, "Ina went home.", "", null, null, "", "")
        ]);
        var next = new AdaptedScene(2, 2, "ina", "Next day", "Office", Later, [], [], [Log], [],
            [new("Close the log", "Ina closed it.", "", null, null, "", "")]);
        foreach (var kind in new[] { "withdrawn", "voluntary", "pressured", "imposed", "refused" })
            next.Choices.Add(new($"Review the {kind} entry", "Ina read her entry.", "", null, null, "", "")
                { ChoiceEvidence = Log, ParticipationRequires = new(Booth, kind) });
        var draft = new StudioDraft(new("Today", "Studio", ["Studio recordings only."], [], [Anchor]),
            [new("ina", "Ina", [], "Singer.", "", "", [Anchor]), new("roy", "Roy", [], "Producer.", "", "", [Anchor]),
             new("bea", "Bea", [], "Singer.", "", "", [Anchor])], [scene, next]);
        return (source, draft);
    }

    private static void Validation(ImportedBook source, StudioDraft draft)
    {
        var first = draft.Scenes[0];
        var agreement = first.Choices.First();
        StudioDraft Replace(SceneChoice choice) => draft with
        {
            Scenes = [first with { Choices = [choice, ..first.Choices.Skip(1)] }, draft.Scenes[1]]
        };
        Check.That(EditionCompiler.Check(Replace(agreement with { ChoiceEvidence = null }), source, ["ina"]).Count > 0,
            "a choice needs a source anchor before publication");
        var missing = Replace(agreement with { Participation = agreement.Participation! with { PartnerEvidence = null } });
        Check.Throws<BookValidationException>(() => EditionCompiler.Rehearse(missing, source, ["ina"]),
            "an unanswered request cannot create permission");
        var wrongSpeaker = Replace(agreement with
            { Participation = agreement.Participation! with { PartnerEvidence = agreement.Participation.Evidence } });
        Check.Throws<BookValidationException>(() => EditionCompiler.Rehearse(wrongSpeaker, source, ["ina"]),
            "the viewpoint cannot supply the other person's answer");
        var noStop = draft with
            { Scenes = [first with { Choices = first.Choices.Where(c => c.Label != Withdraw).ToList() }, draft.Scenes[1]] };
        Check.Throws<BookValidationException>(() => EditionCompiler.Rehearse(noStop, source, ["ina"]),
            "a partner's opportunity to withdraw cannot substitute for one's own");
    }

    internal static async Task RunAsync()
    {
        var (source, draft) = Fixture();
        var first=draft.Scenes[0];
        var offer=first.Choices[0];
        var proposal=offer.Participation!;
        var fields=new Dictionary<string,Microsoft.Extensions.Primitives.StringValues>
        {
            ["decision0.edit"]="yes", ["decision0.source"]="0", ["decision0.partner"]=Booth.PartnerId,
            ["decision0.activity"]=Booth.Activity, ["decision0.circumstances"]=Booth.Circumstances,
            ["decision0.evidence"]=proposal.Evidence, ["decision0.answer"]=proposal.PartnerEvidence,
            ["decision0.minutes"]="3", ["decision0.kind"]="agreed"
        };
        var without=offer with { Participation=null,ChoiceEvidence=null };
        Check.Throws<InvalidDataException>(()=>ParticipationEdit.Apply(first,without,0,new FormCollection(fields)),
            "a suggestion without explicit editorial review cannot establish agreement");
        fields["decision0.reviewed"]="yes";
        first.Choices[0]=ParticipationEdit.Apply(first,without,0,new FormCollection(fields));
        Check.That(first.Choices[0]==offer,"the scene form retains both speakers and the source citation");
        var advisory=new ContentNotice("Pressure during a recording session",Intensity:2,Language:1,Detail:0);
        draft.Scenes[0]=draft.Scenes[0] with {ContentNotice=advisory};
        var malformed=draft with { Scenes=[draft.Scenes[0] with {ContentNotice=advisory with {Detail=4}},draft.Scenes[1]] };
        Check.Throws<BookValidationException>(()=>EditionCompiler.Rehearse(malformed,source,["ina"]),
            "the edition cannot supply invalid notice thresholds");
        var problems = EditionCompiler.Check(draft, source, ["ina"]);
        Check.That(problems.Count == 0, string.Join(" ", problems));
        Validation(source, draft);
        var book = EditionCompiler.Rehearse(draft, source, ["ina"]).Book;
        var opening = book.FindScene(book.Scenarios.Single().Scene)!;
        Check.That(opening.ContentNotice==advisory && book.Scenes.Count(s=>s.ContentNotice!=null)==1,
            "the public notice stays on the marked encounter");
        await JournalAsync(book,advisory);
        opening.Perspectives.AddRange([new("rehearsal", "desire-rises", Desire, "roy"),
            new("rehearsal", "authority-rises", Authority, "bea"), new("rehearsal", "dependence-rises", Dependence, "roy")]);
        var published = new PublishedBook(book, new(), "studio", new Dictionary<string, string>());
        var start = PreviewNavigation.Open(published, StoryEngine.Start(book, book.Scenarios.Single().Id));
        Check.That(book.FormatVersion == BookEdition.EncounterFormat, "participation needs the versioned format");
        List<StoryAction> Pool(SavedRun run) => [.. StoryEngine.Available(book, run.State)];
        bool Can(SavedRun run, string label) => Pool(run).Any(a => a.Label == label);
        Task<SavedRun> Type(SavedRun run, string label) => PreviewNavigation.AdvanceAsync(published, run, null, label, () => null);
        Task<SavedRun> Choose(SavedRun run, string label) =>
            PreviewNavigation.AdvanceAsync(published, run, Pool(run).Single(c => c.Label == label).Id, null, () => null);
        static SavedRun Reload(SavedRun run) => JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;
        var outlook = OutlookHistory.For(book, opening, start.State, PerspectiveHistory.Observed(book, opening, start.State));
        Check.That(outlook.Single(t => t.Dimension == "desire").TowardId == "roy" &&
            outlook.Single(t => t.Dimension == "dependence").TowardId == "roy" &&
            outlook.Single(t => t.Dimension == "authority").TowardId == "bea" &&
            !Can(start, Perform) && !Can(start, Withdraw), "directed psychological evidence confers no permission");
        Check.That(StoryEngine.ResolveCustom(book, start.State, Accept + "?") == null,
            "a question is not an affirmative statement");
        await Check.ThrowsAsync<InvalidOperationException>(() => Type(start, Perform), "typed action needs the same prior agreement");
        var typed = Reload(await Type(start, Accept));
        var chosen = await Choose(start, Accept);
        Check.That(typed.State.Turns[^1].Participation == chosen.State.Turns[^1].Participation &&
            Pool(typed).Where(a => a.Participation?.Kind == "voluntary").Select(a => a.Label).SequenceEqual([Perform]),
            "agreement binds the exact partner, activity, terms and time through a reload");
        Check.That(typed.Moments[^1].Menu is { Count: <= 4 } menu && menu.Any(c => c.Label == Withdraw) &&
            menu.Any(c => c.Label == Perform) && menu.Any(c => c.Label == Leave), "keep withdrawal and a way forward visible");
        var performed = await Choose(typed, Perform);
        var stopped = Reload(await Type(typed, Withdraw));
        var partnerStopped = await Type(typed, "Check again with Roy");
        Check.That(!Can(performed, Perform) && !Can(stopped, Perform) &&
            !Can(partnerStopped, Perform) && partnerStopped.State.Turns[^1].Participation is { SetBy: "roy" } &&
            performed.State.Turns[^1].Participation is { Kind: "voluntary", AgreementRevision: 1 } &&
            stopped.State.Turns[^1].Participation is { Kind: "withdrawn", SetBy: "ina", AgreementRevision: 1 },
            "actual participation and a withdrawal are distinct and neither renews permission");
        await Check.ThrowsAsync<InvalidOperationException>(() => Type(stopped, Perform), "withdrawal blocks a repeated typed attempt");
        Check.That(Can(ReaderLibrary.ForkSnapshot(stopped, 1), Perform) && !Can(ReaderLibrary.ForkSnapshot(stopped, 0), Perform),
            "forks retain only the decisions actually taken by then");
        var refused = await Type(start, "Decline the duet");
        var forced = Reload(await Type(refused, "Try to interrupt Roy"));
        var pressured = Reload(await Type(await Type(refused, "Keep silent"), "Yield under pressure"));
        var paused = await Type(typed, "Keep silent");
        Check.That(!Can(pressured, Perform) && !Can(paused, Perform) && !Can(forced, Perform) &&
            pressured.State.Turns[^1].Participation is { Kind: "pressured", Boundary: "refused", SetBy: "ina" } &&
            forced.State.Turns[^1].Participation is { Kind: "imposed", Boundary: "refused" },
            "compliance and imposed conduct retain the prior refusal");
        Check.That(!StoryWriter.CanNarrate(book, opening, Pool(refused).Single(a => a.Label == "Try to interrupt Roy"),
            forced.State.Turns[^1], forced.State, fullyDynamic: true), "retain the authored outcome in dynamic mode");
        Check.That(Can(await Type(pressured, Leave), "Review the pressured entry") &&
            Can(await Type(stopped, Leave), "Review the withdrawn entry") &&
            Can(await Type(performed, Leave), "Review the voluntary entry") &&
            !Pool(await Type(start, Leave)).Any(a => a.ParticipationRequires != null),
            "consequences depend on the played history, including a skip");
        Console.WriteLine("Passed scoped participation, refusal, withdrawal, pressure, later decisions, journal and saved paths.");
        await SequencesAsync();
    }

    private static async Task JournalAsync(BookEdition book,ContentNotice advisory)
    {
        var temp=Directory.CreateTempSubdirectory("numa-participation-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("session"),writer,menus);
            var opening=await reader.StartAsync(book.Id,book.Scenarios.Single().Id);
            Check.That(opening.Notices.SequenceEqual([advisory with {Summary=null}]) && opening.Revision==0,
                "notice delivery does not spend a decision");
            if (advisory.Summary!=null)
                Check.That(opening.AudienceAge==18 && opening.BriefPassage==advisory.Summary &&
                    !opening.Paragraphs.Contains(advisory.Summary),"an optional short reading preserves the saved original");
            Task<ReadingView> Type(ReadingView v,string label) => reader.CustomAsync(v.Id,v.Revision,label,v.SubmissionId);
            var stopped=await Type(await Type(opening,Accept),Withdraw);
            Check.That(stopped.BriefPassage==null && stopped.Notices.All(n=>n.Summary==null),"a summary cannot replace a withdrawal");
            var later=await Type(await Type(stopped,Leave),"Review the withdrawn entry");
            var saved=await reader.GetAsync(later.Id);
            var trace=reader.ReviewDecisions(saved).Trace(2);
            Check.That(saved.Notices.Count==0 && trace.Steps.Select(s=>s.Turn).SequenceEqual([1,2,4]) &&
                trace.Steps.Any(s=>s.Reason.Contains("withdrew")),
                "the private journal joins the agreement, withdrawal and its later outcome across a reload");
        }
        finally { temp.Delete(true); }
    }
}
