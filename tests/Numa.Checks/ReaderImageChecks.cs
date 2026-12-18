using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReaderImageChecks
{
    internal static async Task RunAsync(BookCatalog catalog)
    {
        using var http = new HttpClient(new ProviderStub());
        var (writer,menus) = ProviderStub.Services(http,false);
        const string owner = "reader-a";
        var store = new MemoryStore();
        var interpreter = new LocalInterpreter();
        var reader = new ReaderLibrary(catalog,store,new TestIdentity(owner,registered:true),writer,menus,localInterpreter:interpreter);
        var opening = await reader.StartAsync("gold-rush");
        var edition = catalog.Current("gold-rush");
        async Task<SavedRun> Saved(ReadingView view) => (await store.GetAsync(owner,view.Id)).Save;
        Check.That(ReaderImagePlan.For(edition,await Saved(opening),0) is null,"opening uses the authored plate");
        ReadingIllustrationChecks.Run(opening);
        var charts = opening;
        foreach (var choice in new[] { "open-gate", "take-room", "reach-thursday" })
            charts = charts.Choices.Any(item=>item.Id==choice) ? await reader.ChooseAsync(charts.Id,charts.Revision,choice)
                : await reader.CustomAsync(charts.Id,charts.Revision,choice);
        Check.That(interpreter.Calls==0,"prepared actions need no local interpretation");
        foreach (var prompt in new[] { "raed the note", "read the notice", "read Eleanor's stuff" })
        {
            try
            {
                await reader.CustomAsync(charts.Id,charts.Revision,prompt);
                throw new Exception("A local interpretation should require confirmation.");
            }
            catch (ClarificationNeeded suggestion)
            {
                Check.That(suggestion.Options.SequenceEqual(["Read the folded letter"]) &&
                    (await reader.GetAsync(charts.Id)).Revision==charts.Revision,
                    "local suggestions offer one eligible choice without committing a turn");
            }
        }
        Check.That(interpreter.Calls==3 && !interpreter.Passage.Contains("five tons of gold",StringComparison.Ordinal),
            "the local interpreter receives only evidence from the current passage");
        await Check.ThrowsAsync<InvalidOperationException>(
            ()=>reader.CustomAsync(charts.Id,charts.Revision,"don't read the note"),"negation cannot become a local suggestion");
        Check.That(interpreter.Calls==3,"a negated request does not go to the interpreter");
        var folded = await reader.ChooseAsync(charts.Id,charts.Revision,"read-letter");
        var receipt = await Saved(folded);
        var plan = ReaderImagePlan.For(edition,receipt,0);
        Check.That(plan is { Reference: not null } && plan.Reference == edition.Scene("letter").ViewpointPortrait &&
            plan.Brief.Contains("unfolded the page by the window",StringComparison.Ordinal) &&
            !plan.Brief.Contains("five tons of gold",StringComparison.Ordinal),"an authored choice illustrates the visible action with the chapter's cast reference");
        Check.That(plan!.IllustratedBrief is { } alternative &&
            alternative.Contains("unfolded the page by the window",StringComparison.Ordinal) &&
            alternative.Contains("reference shows",StringComparison.Ordinal) &&
            !alternative.Contains("five tons of gold",StringComparison.Ordinal) &&
            !alternative.Contains("photographic composition",StringComparison.Ordinal),
            "the illustration alternate retains the portrait and the visible evidence without future text");
        Check.That(ReaderImagePlan.For(edition,receipt,1) is null,"an additional source page does not start another image");
        var fork = await reader.ForkAsync(folded.Id,charts.History.Count-1);
        var typed = await reader.CustomAsync(fork.Id,fork.Revision,"read the note");
        Check.That(ReaderImagePlan.For(edition,await Saved(typed),0)==plan,"the same resolved custom action shares the authored choice's image plan");
        var replay = await reader.ForkAsync(folded.Id,folded.History.Count-1);
        Check.That(ReaderImagePlan.For(edition,await Saved(replay),0)==plan,"replaying a saved moment gives the same durable image key inputs");
        Console.WriteLine("Passed reader illustration planning for Gold Rush authored choices, custom actions and replay.");
    }

    private sealed class LocalInterpreter : ILocalActionInterpreter
    {
        public bool Enabled => true;
        public int Calls { get; private set; }
        public string Passage { get; private set; } = "";

        public Task<int?> SuggestAsync(string request,string passage,IReadOnlyList<string> choices)
        {
            Calls++;
            Passage = passage;
            return Task.FromResult<int?>(Array.IndexOf(choices.ToArray(),"Read the folded letter"));
        }
    }
}
