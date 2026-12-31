using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class MenuReferenceChecks
{
    internal static async Task RunAsync()
    {
        var catalog = new BookCatalog(Program.LatestBookPath(Program.NikaId));
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, true);
        var reader = new ReaderLibrary(catalog, new MemoryStore(), new TestIdentity("reader-a", registered:true),writer,menus);
        var opening = await reader.StartAsync(Program.NikaId);
        var max = opening.Personas.Single(p => p.Name == "Max");
        var view = await reader.ChoosePersonaAsync(opening.Id,opening.Revision,max.ActionId,opening.SubmissionId);
        foreach (var (position, phrase) in new (int, string)[]
        {
            (0,"Je choisis la première option."), (0,"Le premier, s’il vous plaît."),
            (1,"Choix numéro deux"), (1,"L’option n° 2, s'il te plaît !"), (1,"Select the second choice"),
            (2,"La troisième, s’il te plaît."), (2,"Troisième choix, svp."),
            (3,"Je prends le quatrième."), (3,"Option #4"), (3,"The fourth one, please.")
        })
        {
            var expected = view.Choices[position];
            var prompt = reader.ReviewMenuRequest(view,phrase,0);
            Check.That(prompt?.Label == expected.Label && prompt.Choice == expected,
                $"a numbered request names the exact visible choice for {phrase}");
            try
            {
                await reader.CustomAsync(view.Id,view.Revision,phrase,view.SubmissionId);
                throw new InvalidDataException($"An ordinal committed a turn for {phrase}");
            }
            catch (ClarificationNeeded query)
            {
                Check.That(query.Options.SequenceEqual([expected.Label]), $"the reader asks about only that choice for {phrase}");
            }
        }
        foreach (var invalid in new[] { "3", "option -1", "choix 2,5", "option 1 si elle arrive",
            "le deuxième en silence", "la troisième balle", "choix 5", "option 2 puis le premier",
            "« la première »", "Choix 2\noption 1" })
            Check.That(reader.ReviewMenuRequest(view,invalid,0) == null, $"not a menu selection: {invalid}");

        var filtered = ActionBrowser.Open(view)!.Filter("lapel", "", null);
        var first = filtered.Choices.Single();
        Check.That(reader.ReviewMenuRequest(view,"La première",0,filtered)?.Choice == first &&
            reader.ReviewMenuRequest(view,"La deuxième",0,filtered) is { Label:null } &&
            reader.ReviewMenuRequest(view,"option 1",0,filtered.Filter("not a match","",null)) is { Label:null },
            "a filtered page, including its empty state, cannot fall through to the earlier suggestions");
        var resumed = await reader.GetAsync(view.Id);
        Check.That(resumed.Revision == view.Revision && resumed.Minute == view.Minute &&
            reader.ReviewMenuRequest(resumed,"choice 1",0,filtered) is { Label:null } && provider.Calls == 0,
            "a browser belongs to one projection and the question does not bill or advance");
        var other = await reader.ChooseRelatedAsync(view.Id,view.Revision,first,view.SubmissionId);
        Check.That(other.History[^1].Title == first.Label, "the confirmed action uses the saved prepared command");
        Console.WriteLine("Passed Nika number references, polite ordinals, filtered positions and stale menu checks.");
    }

    internal static void CheckPage(ReaderLibrary reader, ReadingView view, ActionBrowser page)
    {
        var second = page.Choices[1];
        Check.That(page.Page > 0 && reader.ReviewMenuRequest(view,"Option 2",0,page)?.Choice == second,
            "option two follows the displayed page, including a page beyond the first four actions");
        string[] answers = [page.Choices[2].Label,page.Choices[0].Label];
        Check.That(reader.ReviewMenuRequest(view,"Choix 2",0,answers:answers) is { Choice:null } answer &&
            answer.Label == answers[1] && reader.ReviewMenuRequest(view,"Choice 3",0,answers:answers) is { Label:null },
            "a reply to a clarification respects the question's order and length");
    }
}
