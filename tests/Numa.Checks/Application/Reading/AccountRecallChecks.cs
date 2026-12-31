using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class AccountRecallChecks
{
    private const string Open = "The gate is open.";
    private const string Shut = "The gate is shut.";

    internal static async Task RunAsync()
    {
        var book = SocialDynamicsChecks.Edition(23);
        var state = StoryEngine.Start(book);
        for (var i = 0; i < 4; i++) state = StoryEngine.Apply(book,state,"time");
        var edition = new PublishedBook(book,new WorldGuide(),"checks",new Dictionary<string,string>());
        var scene = book.Scenes[0];
        async Task<string> Ask(Reading reading,string question)
        {
            var reloaded = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(reading))!;
            var start = PreviewNavigation.Open(edition,reloaded);
            var result = await PreviewNavigation.AdvanceAsync(edition,start,null,question,() => null);
            Check.That(result.State.Minute == reading.Minute && result.State.Turns[^1].ActionId == CharacterRecall.ActionId,
                $"Account recall uses a normal zero-minute review for {question}");
            return result.Moments[^1].Text;
        }

        static CharacterMemory Report(string id,string name,string text,int minute) =>
            new("ori",id,"account-heard",text,"chamber",minute,name)
            {
                ReportedBy = id, Topic = "the gate", ObservedAt = minute, ReceivedAt = minute,
                EvidenceSource = "hidden-" + id, EvidenceVersion = 0
            };
        static CharacterMemory Observe(string text,int minute) =>
            new("ori","ori","account-observed",text,"chamber",minute)
                { Topic = "the gate", ObservedAt = minute };

        var exchange = StoryEngine.Start(book);
        foreach (var action in new[] { "study","report","time","time" })
            exchange = StoryEngine.Apply(book,exchange,action);
        var remembered = await Ask(exchange,"Who told me about the election?");
        Check.That(remembered.Contains("Vela") && remembered.Contains("Ori expects a vote this evening.") &&
            !remembered.Contains("council seat"),"An actual delayed exchange retains the name and interpretation the listener knew.");

        var first = Report("vela","Vela",Shut,1);
        var second = Report("tam","Tam",Open,2);
        var third = Report("rex","Rex",Open,3);
        var conflicting = state with { CharacterMemories = [first,second,third] };
        var differences = await Ask(conflicting,"Which accounts conflict?");
        var compare = await Ask(conflicting,"Do the accounts agree?");
        Check.That(differences.Contains(Shut) && differences.Contains(Open) && differences.Contains("Vela") &&
            !differences.Contains("hidden-") && compare.Contains(Shut) && compare.Contains(Open) &&
            AccountReview.For(book,scene,conflicting).Count(row => row.Conflict) == 3,
            "The third independent report can contradict both recent reports, even with no tie in support.");

        var mixed = state with { CharacterMemories = [
            first with { ReceivedAt = 3, Revision = 3 }, Observe(Open,4),
            second with { CharacterId = "tam", Item = "Someone else's report." },
            third with { ReceivedAt = 6, Item = "An undelivered report." },
            second with { Confidential = true, Item = "A confidential report." },
            second with { Revision = 7, Item = "A future report." },
            second with { Item = "Vela privately wants the council seat." }
        ] };
        // The older letter and a later inspection can both be true. They
        // become a contrast only when they describe the same moment.
        var simultaneous=mixed with {CharacterMemories=[first with {ObservedAt=4,ReceivedAt=4},Observe(Open,4)]};
        var contrast=Numa.Intelligence.DramaticIrony.Contrasts(book,scene,simultaneous);
        Check.That(contrast is [var pair] && pair.Contains(Open) && pair.Contains(Shut) &&
            !pair.Contains("hidden-") && !pair.Contains("council") &&
            Numa.Intelligence.DramaticIrony.Contrasts(book,scene,conflicting).Count==0 &&
            Numa.Intelligence.DramaticIrony.Contrasts(book,scene,mixed).Count==0 &&
            Numa.Intelligence.DramaticIrony.Contrasts(book,scene,simultaneous with {
                CharacterMemories=[..simultaneous.CharacterMemories,..mixed.CharacterMemories.Skip(2)] }).SequenceEqual(contrast) &&
            Numa.Intelligence.DramaticIrony.Contrasts(book,scene,mixed with {
                CharacterMemories=[first with { Confidential=true,ObservedAt=4,ReceivedAt=4 },Observe(Open,4)] }).Count==0,
            "Dramatic irony needs a witnessed discrepancy and stays independent of other characters' private accounts.");
        var observed = await Ask(mixed,"What did I see for myself about the gate?");
        var reports = await Ask(mixed,"Who told me about the gate?");
        Check.That(observed.Contains(Open) && !observed.Contains(Shut) && reports.Contains(Shut) &&
            !reports.Contains(Open) && reports.Contains("Vela") && reports.Contains("minute 1, received at minute 3") &&
            AccountReview.For(book,scene,mixed).Count == 2 && AccountReview.For(book,book.Scenes[2],mixed).Count == 0,
            "Observers see only their own receipts, with separate dates for a delayed report.");

        var revised = state with { CharacterMemories = [
            first, second with { ValidUntil = 4 },
            first with { Kind = "account-correction", Item = "The gate is locked.", EvidenceVersion = 1,
                Revision = 3, ObservedAt = 3, ReceivedAt = 3 }
        ] };
        var expired = await Ask(revised,"Which reports are out of date?");
        var current = await Ask(revised,"Who told me about the gate?");
        Check.That(expired.Contains(Open) && expired.Contains("Out of date") && !expired.Contains("locked") &&
            current.Contains("locked") && !current.Contains(Shut) && AccountReview.For(book,scene,revised).All(r => !r.Conflict),
            "Expiry at the current minute and corrected testimony do not become active disputes.");
        var unversioned = revised with { CharacterMemories = revised.CharacterMemories
            .Select(m => m with { EvidenceVersion = null }).ToList() };
        Check.That(AccountReview.For(book,scene,unversioned).All(r => !r.Text.Contains(Shut)),
            "An unversioned correction still retires that speaker's earlier account.");

        var checkedReports = state with { CharacterMemories = [
            first, Observe(Open,2), Report("vela","Vela",Open,3) with { InCompany = true }, Observe(Open,4)
        ] };
        var reliability = await Ask(checkedReports,"Has Vela been reliable about the gate?");
        var ambiguous = await Ask(checkedReports with { CharacterMemories = [
            ..checkedReports.CharacterMemories, Report("tam","Vela Green",Shut,4) with { Topic = "harbour" }
        ] },"Has Vela been reliable about the gate?");
        Check.That(reliability.Contains("With others present, the report about the gate matched") &&
            reliability.Contains("Without visible company, the report about the gate disagreed") &&
            ambiguous.Contains("More than one person") && (await Ask(conflicting,"Has Vela been reliable about the gate?")).Contains("haven't checked"),
            "Only the viewpoint's independent checks count and a second matching name requires clarification.");

        var longRun = state with { CharacterMemories = [
            ..Enumerable.Range(0,90).Select(i => second with { Topic = $"ferry {i}" }),
            ..Enumerable.Repeat(first with { CharacterId = "tam" },500)
        ] };
        var rows = AccountReview.For(book,scene,longRun);
        Check.That(rows.Count == 64 && rows[0].Topic == "ferry 89" && rows[^1].Topic == "ferry 26",
            "The review window counts visible receipts, never other people's activity.");
        Console.WriteLine("Passed viewpoint account review, dated testimony, conflicts, expiry and reliability.");
    }
}
