using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DeliberationChecks
{
    internal static async Task RunAsync()
    {
        await GoldRushAsync();
        await HarbourAsync(false);
        await HarbourAsync(true);
        await PrivateMotiveAsync();
        Console.WriteLine("Passed bilingual action questions, preferences, verb corrections and eligibility checks.");
    }

    private static async Task OptionsAsync(Func<string,Task> submit, string request, params string[] expected)
    {
        try { await submit(request); }
        catch (ClarificationNeeded question)
        {
            Check.That(expected.Length > 0 && question.Options.SequenceEqual(expected),
                $"Unexpected options for '{request}': {string.Join(", ",question.Options)}");
            return;
        }
        catch (InvalidOperationException) when (expected.Length == 0) { return; }
        throw new InvalidDataException($"The reader committed '{request}' before confirmation.");
    }

    private static async Task GoldRushAsync()
    {
        var catalog = new BookCatalog(Program.LatestBookPath(Program.NikaId));
        var book = catalog.Current(Program.NikaId);
        var store = new MemoryStore();
        const string owner = "deliberation";
        await store.GrantBookAsync(owner,book.Book.Id,CancellationToken.None);
        using var provider = new ProviderStub();
        using var client = new HttpClient(provider);
        var (writer,menus) = ProviderStub.Services(client,false);
        var reader = new ReaderLibrary(catalog,store,new TestIdentity(owner,registered:true),writer,menus);
        var run = await reader.StartAsync(book.Book.Id);
        var max = run.Personas.Single(p => p.Name == "Max");
        run = await reader.ChoosePersonaAsync(run.Id,run.Revision,max.ActionId,run.SubmissionId);
        for (int chapter = 1; chapter < 5; chapter++)
        {
            var state = (await store.GetAsync(owner,run.Id)).Save.State;
            var scene = book.Scene(state.SceneId);
            var next = run.ContinueReading ?? run.Choices.First(c => scene.Actions.Any(a =>
                a.Id == c.Id && a.To != null && book.Scene(a.To).ViewpointId == scene.ViewpointId));
            run = await reader.ChooseAsync(run.Id,run.Revision,next.Id,run.SubmissionId);
        }
        Check.That(run.Chapter == 5,"Max reached the photograph.");
        const string study = "Study the photograph", fix = "Fix the eyeliner first";
        Check.That(run.Choices.Any(c => c.Label == study), "A visible action can name an object before discovery.");
        Task Submit(string request) => reader.CustomAsync(run.Id,run.Revision,request,run.SubmissionId);
        await OptionsAsync(Submit,"Would it be possible to study the photograph?",study);
        await OptionsAsync(Submit,"How about looking at the photo?",study);
        await OptionsAsync(Submit,"Should I fix the eyeliner first or examine Nika's picture?",fix,study);
        await OptionsAsync(Submit,"Fix the eyeliner first instead of looking at the photo.",fix);
        await OptionsAsync(Submit,"Stduy the photograph",study);
        await OptionsAsync(Submit,"Should I study the photograph or check your reflection?");
        await OptionsAsync(Submit,"Check your reflection instead of studying the photograph.");
        await OptionsAsync(Submit,"Study the photograph instead of checking your reflection.");
        Check.That((await reader.GetAsync(run.Id)).Revision == run.Revision && provider.Calls == 0,
            "Neither a tentative action nor an unavailable alternative can spend a turn or call a provider.");
        var revision = run.Revision;
        run = await reader.CustomAsync(run.Id,run.Revision,study,run.SubmissionId);
        await OptionsAsync(Submit,"How about checking your reflection?","Compare in the mirror");
        await OptionsAsync(Submit,"How about studying the photograph?");
        Check.That((await reader.GetAsync(run.Id)).Revision == revision + 1,
            "Only explicit confirmation records the discovery. New questions use the updated eligibility.");
    }

    private static async Task HarbourAsync(bool french)
    {
        var book = UnseenIntentHarbour.Edition(french);
        var scene = book.Scenes[0];
        if (!french) scene.Actions.Single(a => a.Id == "board").Aliases.Add("Reed the tide chart");
        var edition = new PublishedBook(book,new(),"deliberation",new Dictionary<string,string>());
        var start = PreviewNavigation.Open(edition,StoryEngine.Start(book));
        var before = JsonSerializer.SerializeToUtf8Bytes(start);
        Task Submit(string request) => PreviewNavigation.AdvanceAsync(edition,start,null,request,() => null);
        string L(string en,string fr) => french ? fr : en;
        var read = L("Read the tide chart","Lire la table des marées");
        var inspect = L("Examine the brass compass","Examiner la boussole en laiton");
        await OptionsAsync(Submit,L("Is it possible to read the tide chart?","Serait-il possible de lire la table des marées ?"),read);
        await OptionsAsync(Submit,L("How about examining the brass compass?","Que diriez-vous d’examiner la boussole en laiton ?"),inspect);
        await OptionsAsync(Submit,L("Should I examine the brass compass or read the tide chart?",
            "Devrais-je examiner la boussole en laiton ou lire la table des marées ?"),inspect,read);
        await OptionsAsync(Submit,L("Read the tide chart instead of examining the brass compass.",
            "Lire la table des marées plutôt que d’examiner la boussole en laiton."),read);
        await OptionsAsync(Submit,L("Instead of reading the tide chart, examine the brass compass.",
            "Au lieu de lire la table des marées, examiner la boussole en laiton."),inspect);
        await OptionsAsync(Submit,L("Examine the brass compass instead of reading the train schedule.",
            "Examiner la boussole en laiton au lieu de lire les horaires du train."));
        await OptionsAsync(Submit,L("Should I follow Ada or follow Ada?","Dois-je suivre Ada ou suivre Ada ?"));
        await OptionsAsync(Submit,L("How about reading the tide chart unless Ada objects?",
            "Que diriez-vous de lire la table des marées si Ada est d’accord ?"));
        await OptionsAsync(Submit,L("Would it be possible to not follow Ada?","Serait-il possible de ne pas suivre Ada ?"));
        await OptionsAsync(Submit,L("Raed the tide chart","Lrie la table des marées"),read);
        await OptionsAsync(Submit,L("Exomine the brass compass","Exominer la boussole en laiton"),inspect);
        Check.That(before.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(start)),
            "Deliberation leaves Studio's current passage and reading unchanged.");
        var follow = await PreviewNavigation.AdvanceAsync(edition,start,null,read,() => null);
        Check.That(follow.State.Turns.Single().ActionId == "tides","Confirmation goes through ordinary action resolution.");
        if (!french)
        {
            var exact = await PreviewNavigation.AdvanceAsync(edition,start,null,"Reed the tide chart",() => null);
            Check.That(exact.State.Turns.Single().ActionId == "board","An exact authored alias takes precedence over a verb correction.");
            foreach (var input in new[] { "Raed the tide map", "Raed the tide chart instead", "Lead the tide chart and follow Ada",
                "Look the east shutter", "Raed the tide chart slowly", "Tell Ada, “Raed the tide chart.”" })
                Check.That(ReaderIntentions.Deliberation(book,start.State,scene.Actions,input) == null,
                    $"A verb correction cannot change another part of '{input}'.");
        }
    }

    private static async Task PrivateMotiveAsync()
    {
        const string motive = "Ada plans to steal the ferry";
        var book = UnseenIntentHarbour.Edition(false);
        book.Characters.Add(new() { Id="ada", Name="Ada", ViewpointTraits=[motive] });
        var note = new StoryAction
        {
            Id="note", Label="Read why " + motive, Aliases=["Read the sealed note"], Passage="I unfold the note."
        };
        var scene = book.Scenes[0];
        scene.Actions.Add(note);
        var edition = new PublishedBook(book,new(),"disclosure",new Dictionary<string,string>());
        var start = PreviewNavigation.Open(edition,StoryEngine.Start(book));
        Check.That(StoryEngine.MatchAction(StoryEngine.Available(book,start.State),"Read the sealed note") == note.Id &&
            PassageSafety.Check(book,scene,start.State,note.Label) == PassageIssue.Disclosure,
            "The sealed note is eligible, but its label contains another character's private motive.");
        foreach (var request in new[] { "How about reading the sealed note?",
            "Should I read the tide chart or read the sealed note?",
            "Read the tide chart instead of reading the sealed note.", "Raed why " + motive })
        {
            try { await PreviewNavigation.AdvanceAsync(edition,start,null,request,() => null); }
            catch (InvalidOperationException failure) when (failure is not ClarificationNeeded &&
                !failure.Message.Contains(motive,StringComparison.OrdinalIgnoreCase)) { continue; }
            throw new InvalidDataException("A private motive was offered or acted on.");
        }
    }
}
