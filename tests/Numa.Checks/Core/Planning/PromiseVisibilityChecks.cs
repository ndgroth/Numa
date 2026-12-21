using Numa.Core;

namespace Numa.Checks;

internal static class PromiseVisibilityChecks
{
    private static SocialChange Entry(int origin, string debtor, string creditor, string terms, int due,
        string status = "accepted", bool mailed = false) =>
        new(0, "chamber", $"agreement-{origin}", debtor, creditor, "agreement")
        {
            Promise = new(origin, debtor, creditor, terms, due, status)
            {
                Audience = [debtor, creditor], MessageId = mailed ? "letter" : null
            }
        };

    internal static void Run()
    {
        var book = SocialDynamicsChecks.Edition(23);
        var start = StoryEngine.Start(book) with { Minute = 12 };
        var scene = book.FindScene(start.SceneId)!;
        var reaction = new SocialChange(0, scene.Id, "agreement-1", "ori", "vela", "reaction")
            { Minute = 11, Response = "overdue" };
        foreach (bool mailed in new[] { false, true })
        {
            var accepted = Entry(1, "vela", "ori", "Open the gate", 10, mailed: mailed);
            var missed = Entry(1, "vela", "ori", "Open the gate", 10, "overdue", mailed);
            var privateResult = accepted with
                { Promise = accepted.Promise! with { Status = "fulfilled", Audience = ["vela"] } };
            var hidden = start with { SocialHistory = [accepted, privateResult] };
            var absent = start with { SocialHistory = [accepted, missed, reaction with { Minute = 13 },
                reaction with { Revision = start.Revision + 1 }, reaction with { Minute = 10 }] };
            var note = ReadingReview.Commitments(book,scene,absent).Single();
            var history = ReadingReview.History(book,scene,absent).Single();
            Check.That(history.Status == "unverified" && history.Matches("gate","overdue") &&
                history.Steps.SequenceEqual(ReadingReview.History(book,scene,hidden).Single().Steps) &&
                history.Steps[^1].Minute == 11, "a private outcome cannot leak through dates or history filters");
            var answer = ObservableChanges.Query(book,absent,"What has Vela promised to do?")?.Action.Passage;
            Check.That(note.Kind == CommitmentKind.Unconfirmed && note.PastDue &&
                answer?.Contains("unverified") == true &&
                answer == ObservableChanges.Query(book,hidden,"What has Vela promised to do?")?.Action.Passage &&
                note == ReadingReview.Commitments(book,scene,hidden).Single() &&
                Negotiations.Visible(book,scene,hidden).SequenceEqual(Negotiations.Visible(book,scene,absent)),
                "private completion and an unwitnessed missed deadline look alike even with future evidence");
            var observed = start with { SocialHistory = [accepted, missed, reaction] };
            Check.That(ReadingReview.Commitments(book,scene,observed).Single().Kind == CommitmentKind.Overdue &&
                Negotiations.Visible(book,scene,observed).Single().Contains("overdue"),
                "a first-hand reaction after the cutoff verifies an overdue commitment");
        }

        var contact = new CharacterMemory("ori","away","heard-from","Hello",scene.Id,0,"Jo");
        var memories = start with { CharacterMemories = [contact,
            contact with { SubjectName = "Later", ReceivedAt = 13 },
            contact with { SubjectName = "Tomorrow", ObservedAt = 13 }] };
        Check.That(ReadingReview.Person(book,scene,memories,"away") == "Jo",
            "future observations and deliveries cannot replace an absent contact's remembered name");

        var outsider = Entry(2,"rex","tam","Private exchange",13,"offered");
        var masked = Entry(3,"vela","ori","Masked offer",14,"offered");
        var unsafeOffer = Entry(4,"ori","tam","Vela privately wants the council seat.",15,"offered");
        var pending = Entry(5,"tam","ori","Check the lock",16,"countered");
        var forecast = start with
        {
            ExperienceHistory = [new(0,12,scene.Id,"ori","stranger","identity","unknown","A stranger") { SubjectId = "vela" }],
            SocialHistory = [outsider with { Promise = outsider.Promise! with { Audience = ["ori","rex","tam"] } },
                masked, unsafeOffer, pending, Entry(6,"ori","rex","Light the lamps",17,"offered")]
        };
        Check.That(StoryTime.WaitDuration(book,scene,forecast,8) == 4 &&
            StoryTime.DecisionMinute(book,scene,forecast) == 16 &&
            Negotiations.NextDeadline(scene,forecast with { SocialHistory = [..forecast.SocialHistory.Where(s => s != unsafeOffer)] }) == 16,
            "masked, third-party and unsafe terms do not create an earlier decision");
        string Ask(int minutes) => ReasoningQuestions.Ask(book,forecast,$"What if I wait {minutes} minutes?")?.Action.Passage ?? "";
        Check.That(ReadingReview.History(book,scene,forecast).Select(h => h.Origin).Order().SequenceEqual([5,6]),
            "exclude hidden terms, strangers and other people's agreements from the notebook");
        var cutoff = Ask(4);
        var later = Ask(6);
        Check.That(cutoff.Contains("Check the lock") && cutoff.Contains("still be open") &&
            cutoff.Contains("Light the lamps") && cutoff.Contains("1 min left") &&
            later.Contains("would have expired") && later.Contains("in 4 min") &&
            !later.Contains("Masked offer") && !later.Contains("Private exchange") && !later.Contains("council seat"),
            "waiting forecasts preserve the inclusive deadline for personally known offers and counteroffers");

        var linked = start with { SocialHistory = [Entry(7,"ori","tam","Keep watch",16),
            new(0,scene.Id,"rota","ori","tam","team")
            { Team = new("rota","watch","ori","tam","Ring the bell","accepted")
                { Deadline = 16, AgreementId = 7, AvailableFrom = 13 } }] };
        Check.That(ReadingReview.Duties(book,scene,linked).Single() == (16,"Ring the bell",13),
            "one linked contribution keeps its own opening time and concrete task");
        Console.WriteLine("Passed promise visibility, linked duties and inclusive waiting forecasts.");
    }
}
